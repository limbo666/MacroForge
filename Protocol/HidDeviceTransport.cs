using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using HidForgePro.Models;
using Microsoft.Win32.SafeHandles;

namespace HidForgePro.Protocol;

public sealed class HidDeviceTransport : IDisposable
{
    public const ushort SupportedVendorId = 0x1189;
    public static readonly ushort[] SupportedProductIds = { 0x8840, 0x8830, 0x8831, 0x8832, 0x8833 };
    public const ushort VendorUsagePage = 0xFF00;
    public const int ReportSize = 65;

    private SafeFileHandle? _handle;
    private FileStream? _stream;
    public MacropadDeviceInfo? CurrentDevice { get; private set; }
    public bool IsOpen => _handle is { IsInvalid: false, IsClosed: false } && _stream != null;

    public static List<MacropadDeviceInfo> EnumerateCompatibleDevices()
    {
        var found = new List<MacropadDeviceInfo>();
        Guid hidGuid = Guid.Empty;
        HidD_GetHidGuid(ref hidGuid);

        IntPtr infoSet = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1))
            return found;

        try
        {
            var ifaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };

            uint index = 0;
            while (SetupDiEnumDeviceInterfaces(infoSet, IntPtr.Zero, ref hidGuid, index++, ref ifaceData))
            {
                uint required = 0;
                SetupDiGetDeviceInterfaceDetail(infoSet, ref ifaceData, IntPtr.Zero, 0, out required, IntPtr.Zero);
                if (required == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)required);
                try
                {
                    // cbSize is 8 on 64-bit Windows, 6 on 32-bit Windows (Unicode)
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(infoSet, ref ifaceData, detailBuf, required, out _, IntPtr.Zero))
                        continue;

                    string? path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                    if (string.IsNullOrEmpty(path)) continue;

                    using var h = CreateFile(
                        path,
                        GENERIC_READ | GENERIC_WRITE,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        OPEN_EXISTING,
                        FILE_FLAG_OVERLAPPED,
                        IntPtr.Zero);

                    if (h.IsInvalid) continue;

                    if (!HidD_GetAttributes(h, out var attr)) continue;
                    if (attr.VendorID != SupportedVendorId) continue;
                    if (!SupportedProductIds.Contains(attr.ProductID)) continue;

                    // Verify vendor-defined usage page 0xFF00 (MI_00)
                    if (!HidD_GetPreparsedData(h, out var preparsed)) continue;
                    try
                    {
                        if (HidP_GetCaps(preparsed, out var caps) != HIDP_STATUS_SUCCESS) continue;
                        if (caps.UsagePage != VendorUsagePage) continue;
                    }
                    finally
                    {
                        HidD_FreePreparsedData(preparsed);
                    }

                    var serial = ReadHidString(h, HidD_GetSerialNumberString);
                    var product = ReadHidString(h, HidD_GetProductString);

                    found.Add(new MacropadDeviceInfo
                    {
                        VendorId = attr.VendorID,
                        ProductId = attr.ProductID,
                        SerialNumber = serial,
                        ProductName = string.IsNullOrWhiteSpace(product) ? "Mini Keyboard" : product,
                        DevicePath = path
                    });
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(infoSet);
        }

        return found;
    }

    public bool Open(MacropadDeviceInfo info)
    {
        Close();
        var h = CreateFile(
            info.DevicePath,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (h.IsInvalid)
        {
            h.Dispose();
            return false;
        }

        _handle = h;
        _stream = new FileStream(_handle, FileAccess.ReadWrite, ReportSize, isAsync: true);
        CurrentDevice = info;
        return true;
    }

    public void Close()
    {
        _stream?.Dispose();
        _stream = null;
        _handle?.Dispose();
        _handle = null;
        CurrentDevice = null;
    }

    public void WriteReport(byte[] report65)
    {
        if (_stream == null) throw new InvalidOperationException("Device is not open.");
        byte[] buf = new byte[ReportSize];
        Array.Copy(report65, buf, Math.Min(report65.Length, ReportSize));
        _stream.Write(buf, 0, ReportSize);
        _stream.Flush();
    }

    public byte[]? ReadReport(int timeoutMs = 1000)
    {
        if (_stream == null) throw new InvalidOperationException("Device is not open.");
        byte[] buf = new byte[ReportSize];
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            var task = _stream.ReadAsync(buf, 0, ReportSize, cts.Token);
            int read = task.GetAwaiter().GetResult();
            if (read <= 0) return null;
            return buf;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose() => Close();

    private delegate bool HidStringGetter(SafeFileHandle handle, StringBuilder buffer, int length);

    private static string ReadHidString(SafeFileHandle handle, HidStringGetter getter)
    {
        var sb = new StringBuilder(256);
        try
        {
            return getter(handle, sb, sb.Capacity * 2) ? sb.ToString().TrimEnd('\0') : "";
        }
        catch
        {
            return "";
        }
    }

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint HIDP_STATUS_SUCCESS = 0x00110000;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(ref Guid hidGuid);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData, uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, out HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern uint HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool HidD_GetSerialNumberString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);

    [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);
}
