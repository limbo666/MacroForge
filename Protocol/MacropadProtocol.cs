using System.IO;
using System.Text.Json;
using HidForgePro.Models;

namespace HidForgePro.Protocol;

public sealed class MacropadProtocol
{
    public const byte ReportId = 0x03;
    public const byte CmdQueryCounts = 0xFB;
    public const byte CmdReadBank = 0xFA;
    public const byte CmdWriteSlot = 0xFE;
    public const byte CmdCommit = 0xFD;
    public const byte LedTargetId = 0xB0;

    private readonly HidDeviceTransport _transport;
    private readonly Action<LogEntry> _log;

    public MacropadProtocol(HidDeviceTransport transport, Action<LogEntry> log)
    {
        _transport = transport;
        _log = log;
    }

    public static string ToHex(byte[] buf, int maxLen = 20)
    {
        int n = Math.Min(buf.Length, maxLen);
        return string.Join(" ", buf.Take(n).Select(b => $"{b:X2}"));
    }

    public (int KeyCount, int KnobCount, byte[] Raw) QueryCounts()
    {
        var pkt = new byte[HidDeviceTransport.ReportSize];
        pkt[0] = ReportId;
        pkt[1] = CmdQueryCounts;
        pkt[2] = CmdQueryCounts;
        pkt[3] = CmdQueryCounts;

        _log(new LogEntry { Tag = "TX", Message = $"Query counts -> {ToHex(pkt, 8)}", Accent = "Info", IsHex = true });
        _transport.WriteReport(pkt);

        var resp = _transport.ReadReport(1200)
            ?? throw new IOException("Timed out waiting for key/knob count response (03 FB).");

        _log(new LogEntry { Tag = "RX", Message = $"Query resp  <- {ToHex(resp, 8)}", Accent = "Ok", IsHex = true });
        if (resp[0] != ReportId || resp[1] != CmdQueryCounts)
            throw new IOException($"Unexpected count response: {ToHex(resp, 8)}");

        return (resp[2], resp[3], resp);
    }

    public Dictionary<byte, ControlSlot> ReadBank(int keyCount, int knobCount, int layer)
    {
        var pkt = new byte[HidDeviceTransport.ReportSize];
        pkt[0] = ReportId;
        pkt[1] = CmdReadBank;
        pkt[2] = (byte)keyCount;
        pkt[3] = (byte)knobCount;
        pkt[4] = (byte)layer;

        _log(new LogEntry { Tag = "TX", Message = $"Read Bank {layer} -> {ToHex(pkt, 8)}", Accent = "Info", IsHex = true });
        _transport.WriteReport(pkt);

        int expected = keyCount + knobCount * 3;
        var map = new Dictionary<byte, ControlSlot>();

        for (int i = 0; i < expected; i++)
        {
            var resp = _transport.ReadReport(1500)
                ?? throw new IOException($"Timeout reading Bank {layer} packet {i + 1}/{expected}.");

            var slot = ParseReadPacket(resp);
            map[slot.KeyId] = slot; // Always index by KeyId (Layer 3 knobs arrive out of order!)
            _log(new LogEntry
            {
                Tag = "RX",
                Message = $"B{layer} {slot.Name,-9} <- {ToHex(resp, 18)}",
                Accent = "Muted",
                IsHex = true
            });
        }

        return map;
    }

    public static ControlSlot ParseReadPacket(byte[] resp)
    {
        byte keyId = resp[2];
        int layer = resp[3];
        var type = Enum.IsDefined(typeof(ControlActionType), resp[4])
            ? (ControlActionType)resp[4]
            : ControlActionType.Empty;

        // VERIFIED QUIRK: Read-back delay is BIG-ENDIAN uint16 at [5..6]
        ushort delayMs = (ushort)((resp[5] << 8) | resp[6]);
        byte count = resp[10];

        var slot = new ControlSlot
        {
            KeyId = keyId,
            Name = HidCodes.ControlNameFromId(keyId),
            Layer = layer,
            ActionType = type,
            DelayMs = delayMs,
            IsVerified = true,
            LastRawHex = string.Join(" ", resp.Select(b => $"{b:X2}"))
        };

        switch (type)
        {
            case ControlActionType.Keyboard:
                for (int i = 0; i < count && (12 + 2 * i) < resp.Length; i++)
                    slot.Keys.Add(new KeyPair(resp[11 + 2 * i], resp[12 + 2 * i]));
                break;

            case ControlActionType.Multimedia:
                slot.MediaCode = (ushort)(resp[11] | (resp[12] << 8));
                break;

            case ControlActionType.Mouse:
                slot.MouseButtons = resp[11];
                slot.MouseX = resp[12];
                slot.MouseY = resp[13];
                slot.MouseModifier = resp[14];
                slot.MouseWheel = resp[15];
                break;
        }

        return slot;
    }

    public static byte[] BuildWritePacket(ControlSlot slot)
    {
        var buf = new byte[HidDeviceTransport.ReportSize];
        buf[0] = ReportId;
        buf[1] = CmdWriteSlot;
        buf[2] = slot.KeyId;
        buf[3] = (byte)slot.Layer;

        // VERIFIED QUIRK: Write delay is LITTLE-ENDIAN uint16 at [5..6]
        buf[5] = (byte)(slot.DelayMs & 0xFF);
        buf[6] = (byte)((slot.DelayMs >> 8) & 0xFF);

        if (slot.IsEmpty)
        {
            buf[4] = (byte)ControlActionType.Keyboard;
            buf[10] = 0;
            return buf;
        }

        buf[4] = (byte)slot.ActionType;
        switch (slot.ActionType)
        {
            case ControlActionType.Keyboard:
                int count = Math.Min(slot.Keys.Count, 19);
                buf[10] = (byte)count;
                for (int i = 0; i < count; i++)
                {
                    buf[11 + 2 * i] = slot.Keys[i].Modifier;
                    buf[12 + 2 * i] = slot.Keys[i].Usage;
                }
                break;

            case ControlActionType.Multimedia:
                buf[10] = 1;
                buf[11] = (byte)(slot.MediaCode & 0xFF);
                buf[12] = (byte)((slot.MediaCode >> 8) & 0xFF);
                break;

            case ControlActionType.Mouse:
                buf[10] = 4;
                buf[11] = slot.MouseButtons;
                buf[12] = slot.MouseX;
                buf[13] = slot.MouseY;
                buf[14] = slot.MouseModifier;
                buf[15] = slot.MouseWheel;
                break;
        }

        return buf;
    }

    public static byte[] BuildLedPacket(int layer, int colorId, int modeId)
    {
        var buf = new byte[HidDeviceTransport.ReportSize];
        buf[0] = ReportId;
        buf[1] = CmdWriteSlot;
        buf[2] = LedTargetId;
        buf[3] = (byte)layer;
        buf[4] = 0x08; // VERIFIED from widget.o on_tabWidget_currentChanged (LED tab sets type = 0x08)
        buf[10] = 0x01;
        buf[11] = 0x00;
        buf[12] = (byte)(((colorId & 0x07) << 4) | (modeId & 0x0F));
        return buf;
    }

    public void WriteSlot(ControlSlot slot)
    {
        var pkt = BuildWritePacket(slot);
        _transport.WriteReport(pkt);
        _log(new LogEntry
        {
            Tag = "WRITE",
            Message = $"B{slot.Layer} {slot.Name,-9} -> {ToHex(pkt, 18)}",
            Accent = "Info",
            IsHex = true
        });
    }

    public void WriteLed(int layer, int colorId, int modeId)
    {
        var pkt = BuildLedPacket(layer, colorId, modeId);
        _transport.WriteReport(pkt);
        _log(new LogEntry
        {
            Tag = "LED",
            Message = $"B{layer} LED color={colorId} mode={modeId} -> {ToHex(pkt, 14)}",
            Accent = "Info",
            IsHex = true
        });
        CommitFlash();
    }

    public void CommitFlash()
    {
        var pkt = new byte[HidDeviceTransport.ReportSize];
        pkt[0] = ReportId;
        pkt[1] = CmdCommit;
        pkt[2] = 0xFE;
        pkt[3] = 0xFF;
        _transport.WriteReport(pkt);
        _log(new LogEntry
        {
            Tag = "COMMIT",
            Message = $"Flash commit -> {ToHex(pkt, 6)}",
            Accent = "Warn",
            IsHex = true
        });
        Thread.Sleep(250);
    }

    public static BackupDocument CreateBackupDocument(MacropadDeviceInfo dev, byte[] countResp, Dictionary<int, BankState> banks)
    {
        var doc = new BackupDocument
        {
            schema_version = 1,
            timestamp_utc = DateTime.UtcNow.ToString("O"),
            count_response_hex = ToHex(countResp, countResp.Length),
            device = new BackupDeviceMeta
            {
                vendor_id = $"0x{dev.VendorId:X4}",
                product_id = $"0x{dev.ProductId:X4}",
                serial_number = dev.SerialNumber,
                product_string = dev.ProductName,
                interface_number = 0,
                usage_page = "0xFF00",
                key_count = dev.KeyCount,
                knob_count = dev.KnobCount
            }
        };

        foreach (var layer in new[] { 1, 2, 3 })
        {
            if (!banks.TryGetValue(layer, out var bank)) continue;
            var recs = new List<BackupControlRecord>();
            int idx = 0;
            foreach (var slot in bank.Current.Values.OrderBy(c => c.KeyId))
            {
                var raw = BuildWritePacket(slot);
                raw[1] = CmdReadBank;
                // Store read-back endianness for full compatibility with Python backup tool
                (raw[5], raw[6]) = (raw[6], raw[5]);
                recs.Add(new BackupControlRecord
                {
                    index = idx++,
                    control = slot.Name,
                    raw_hex = string.Join(" ", raw.Select(b => $"{b:X2}")),
                    bytes = raw.ToList()
                });
            }
            doc.layers[layer.ToString()] = recs;
        }
        return doc;
    }

    public static void SaveBackup(string filePath, BackupDocument doc)
    {
        var json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(filePath, json);
    }

    public static Dictionary<int, Dictionary<byte, ControlSlot>> LoadBackup(string filePath)
    {
        var json = File.ReadAllText(filePath);
        var doc = JsonSerializer.Deserialize<BackupDocument>(json)
            ?? throw new InvalidDataException("Invalid backup JSON file.");

        var result = new Dictionary<int, Dictionary<byte, ControlSlot>>();
        foreach (var kv in doc.layers)
        {
            if (!int.TryParse(kv.Key, out int layer)) continue;
            var map = new Dictionary<byte, ControlSlot>();
            foreach (var rec in kv.Value)
            {
                if (rec.bytes == null || rec.bytes.Count < 16) continue;
                var arr = new byte[HidDeviceTransport.ReportSize];
                for (int i = 0; i < Math.Min(rec.bytes.Count, arr.Length); i++)
                    arr[i] = rec.bytes[i];
                var slot = ParseReadPacket(arr);
                slot.IsVerified = false;
                map[slot.KeyId] = slot;
            }
            result[layer] = map;
        }
        return result;
    }
}
