using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using HidForgePro.Models;
using HidForgePro.Protocol;
using Microsoft.Win32;

namespace HidForgePro;

public sealed class LogRowVm
{
    public string TimeText { get; init; } = "";
    public string TagText { get; init; } = "";
    public string Message { get; init; } = "";
    public string Badge { get; init; } = "";
    public Brush TagBrush { get; init; } = Brushes.Gray;
    public Brush MsgBrush { get; init; } = Brushes.LightGray;
    public Brush BadgeBg { get; init; } = Brushes.Transparent;
    public Brush BadgeFg { get; init; } = Brushes.White;
    public Visibility BadgeVisibility => string.IsNullOrEmpty(Badge) ? Visibility.Collapsed : Visibility.Visible;
}

public partial class MainWindow : Window
{
    private readonly HidDeviceTransport _transport = new();
    private readonly Dictionary<int, BankState> _banks = new();
    private readonly List<LogEntry> _allLogs = new();
    private readonly ObservableCollection<LogRowVm> _visibleLogs = new();
    private readonly DispatcherTimer _pollTimer;

    private MacropadDeviceInfo? _device;
    private byte[] _lastCountResp = Array.Empty<byte>();
    private int _activeLayer = 1;
    private byte _selectedKeyId = 1;
    private PadOrientation _orientation = PadOrientation.Portrait0;
    private bool _isBusy;
    private bool _autoReadDone;
    private bool _suppressUiEvents;
    private bool _isRecordingMacro;
    private bool _showWelcomeOnStartup = true;

    private readonly List<ToggleButton> _modButtons = new();
    private readonly List<ToggleButton> _macroModButtons = new();
    private readonly List<Button> _ledModeButtons = new();
    private readonly List<Border> _ledColorSwatches = new();
    private readonly List<(Button Btn, ushort Code)> _mediaButtons = new();
    private readonly List<(Button Btn, MouseOption Opt)> _mouseButtons = new();

    private static Brush BrushHex(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    private static readonly Brush BgCard = BrushHex("#1F242E");
    private static readonly Brush BgKey = BrushHex("#232934");
    private static readonly Brush BgKeySelected = BrushHex("#102533");
    private static readonly Brush BgKeyMod = BrushHex("#2B2311");
    private static readonly Brush BorderHair = BrushHex("#2A303C");
    private static readonly Brush BorderSky = BrushHex("#38BDF8");
    private static readonly Brush BorderOk = BrushHex("#1C5A48");
    private static readonly Brush BorderWarn = BrushHex("#FBBF24");
    private static readonly Brush AccentOk = BrushHex("#34D399");
    private static readonly Brush AccentOkBg = BrushHex("#102B24");
    private static readonly Brush AccentWarn = BrushHex("#FBBF24");
    private static readonly Brush AccentWarnBg = BrushHex("#2B2311");
    private static readonly Brush AccentSky = BrushHex("#38BDF8");
    private static readonly Brush AccentErr = BrushHex("#F87171");
    private static readonly Brush AccentErrBg = BrushHex("#2F1418");
    private static readonly Brush TextPrimary = BrushHex("#E6EAF2");
    private static readonly Brush TextMuted = BrushHex("#8E97A8");
    private static readonly Brush TextFaint = BrushHex("#5B6475");

    public MainWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _visibleLogs;

        InitializeEmptyBanks();
        BuildLedControls();
        BuildEditorControls();
        RefreshAllUi();

        AddLog("SYS", "MacroForge v1.0.0.3 initialized.", "READY", "Info");
        TryLoadLatestBackupQuietly();

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _pollTimer.Tick += (_, _) => PollDeviceConnection();
        _pollTimer.Start();

        Loaded += async (_, _) =>
        {
            PollDeviceConnection();
            if (_showWelcomeOnStartup)
            {
                var welcome = new WelcomeWindow(dontShowAgain: false) { Owner = this };
                welcome.ShowDialog();
                _showWelcomeOnStartup = !welcome.DontShowAgain;
                SaveWindowPlacement();
            }
            if (_device != null && AutoReadToggle.IsChecked == true && !_autoReadDone)
            {
                _autoReadDone = true;
                await ReadAllBanksAsync();
            }
        };

        LoadWindowPlacement();

        Closing += (_, _) => SaveWindowPlacement();
        Closed += (_, _) => _transport.Dispose();
    }

    private sealed class WindowPlacementSettings
    {
        public double Left { get; set; }
        public double Top { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public bool IsMaximized { get; set; }
        public bool ShowWelcomeOnStartup { get; set; } = true;
    }

    private static string SettingsPath =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MacroForge", "settings.json");

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref NativeRect lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    private static List<Rect> GetMonitorWorkAreasInDip(double dpiX, double dpiY)
    {
        var areas = new List<Rect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeRect _, IntPtr _) =>
        {
            var mi = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(hMon, ref mi))
            {
                double x = mi.rcWork.Left / dpiX;
                double y = mi.rcWork.Top / dpiY;
                double w = (mi.rcWork.Right - mi.rcWork.Left) / dpiX;
                double h = (mi.rcWork.Bottom - mi.rcWork.Top) / dpiY;
                if (w > 0 && h > 0) areas.Add(new Rect(x, y, w, h));
            }
            return true;
        }, IntPtr.Zero);

        if (areas.Count == 0)
            areas.Add(SystemParameters.WorkArea);
        return areas;
    }

    private static bool IsValidRect(double left, double top, double width, double height) =>
        double.IsFinite(left) && double.IsFinite(top) &&
        double.IsFinite(width) && double.IsFinite(height) &&
        left > -30000 && top > -30000 &&
        width > 0 && height > 0;

    private void LoadWindowPlacement()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            var s = JsonSerializer.Deserialize<WindowPlacementSettings>(File.ReadAllText(SettingsPath));
            if (s == null) return;
            _showWelcomeOnStartup = s.ShowWelcomeOnStartup;
            if (!IsValidRect(s.Left, s.Top, s.Width, s.Height)) return;

            var dpi = VisualTreeHelper.GetDpi(this);
            double dpiX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double dpiY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            var target = new Rect(s.Left, s.Top, Math.Max(s.Width, MinWidth), Math.Max(s.Height, MinHeight));
            var monitors = GetMonitorWorkAreasInDip(dpiX, dpiY);

            // Pick the monitor with the largest visible overlap (avoids dead zones between mismatched displays)
            Rect? bestMonitor = null;
            double bestArea = 0;
            foreach (var mon in monitors)
            {
                var inter = Rect.Intersect(mon, target);
                if (!inter.IsEmpty)
                {
                    double area = inter.Width * inter.Height;
                    if (area > bestArea)
                    {
                        bestArea = area;
                        bestMonitor = mon;
                    }
                }
            }

            if (bestMonitor is not { } work)
            {
                // Fallback: center on primary monitor work area if saved monitor is gone
                var primary = SystemParameters.WorkArea;
                Width = Math.Min(1360, primary.Width);
                Height = Math.Min(820, primary.Height);
                Left = primary.Left + Math.Max(0, (primary.Width - Width) / 2);
                Top = primary.Top + Math.Max(0, (primary.Height - Height) / 2);
                WindowStartupLocation = WindowStartupLocation.Manual;
                WindowState = s.IsMaximized ? WindowState.Maximized : WindowState.Normal;
                return;
            }

            // Clamp size & position strictly inside the chosen monitor's work area (keeps title bar reachable)
            double clampedW = Math.Clamp(target.Width, Math.Min(MinWidth, work.Width), work.Width);
            double clampedH = Math.Clamp(target.Height, Math.Min(MinHeight, work.Height), work.Height);
            double clampedL = Math.Clamp(target.Left, work.Left, Math.Max(work.Left, work.Right - clampedW));
            double clampedT = Math.Clamp(target.Top, work.Top, Math.Max(work.Top, work.Bottom - clampedH));

            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = clampedL;
            Top = clampedT;
            Width = clampedW;
            Height = clampedH;
            // Never restore minimized; only Normal or Maximized
            WindowState = s.IsMaximized ? WindowState.Maximized : WindowState.Normal;
        }
        catch
        {
            // Ignore corrupt settings file
        }
    }

    private void SaveWindowPlacement()
    {
        try
        {
            bool wasMaximized = WindowState == WindowState.Maximized;
            var bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            // Ignore invalid or minimized sentinel bounds (-32000, -32000)
            if (!IsValidRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height))
                return;

            var s = new WindowPlacementSettings
            {
                Left = bounds.Left,
                Top = bounds.Top,
                Width = Math.Max(bounds.Width, MinWidth),
                Height = Math.Max(bounds.Height, MinHeight),
                IsMaximized = wasMaximized,
                ShowWelcomeOnStartup = _showWelcomeOnStartup
            };
            var dir = System.IO.Path.GetDirectoryName(SettingsPath)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Ignore write errors
        }
    }

    private void InitializeEmptyBanks()
    {
        _banks.Clear();
        for (int layer = 1; layer <= 3; layer++)
        {
            var bank = new BankState { Layer = layer };
            foreach (var kid in AllControlIds())
            {
                bank.Current[kid] = new ControlSlot
                {
                    KeyId = kid,
                    Name = HidCodes.ControlNameFromId(kid),
                    Layer = layer,
                    ActionType = ControlActionType.Empty
                };
                bank.Hardware[kid] = bank.Current[kid].Clone();
            }
            _banks[layer] = bank;
        }
    }

    private static IEnumerable<byte> AllControlIds()
    {
        for (byte k = 1; k <= 12; k++) yield return k;
        for (byte e = 0x10; e <= 0x18; e++) yield return e;
    }

    private void TryLoadLatestBackupQuietly()
    {
        try
        {
            var dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "backups"));
            if (!Directory.Exists(dir)) return;
            var latest = new DirectoryInfo(dir).GetFiles("backup_*.json").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (latest == null) return;

            var loaded = MacropadProtocol.LoadBackup(latest.FullName);
            foreach (var (layer, map) in loaded)
            {
                if (!_banks.TryGetValue(layer, out var bank)) continue;
                foreach (var (kid, slot) in map)
                {
                    bank.Current[kid] = slot.Clone();
                    bank.Hardware[kid] = slot.Clone();
                }
            }
            AddLog("SYS", $"Preloaded latest backup snapshot: {latest.Name}", "CACHE", "Muted");
            RefreshAllUi();
        }
        catch
        {
            // Ignore optional preload failures
        }
    }

    // ════════════════════ DEVICE DETECTION & IO ════════════════════

    private void PollDeviceConnection()
    {
        if (_isBusy) return;
        var list = HidDeviceTransport.EnumerateCompatibleDevices();
        if (list.Count > 0)
        {
            var first = list[0];
            bool wasDisconnected = _device == null;
            if (_device == null || _device.DevicePath != first.DevicePath)
            {
                _device = first;
                AddLog("SYS", $"Detected USB HID device {first.DisplayId} (SN: {first.SerialNumber})", "CONNECTED", "Ok");
                UpdateConnectionPill(true);
                if (wasDisconnected && AutoReadToggle.IsChecked == true && !_autoReadDone)
                {
                    _autoReadDone = true;
                    _ = ReadAllBanksAsync();
                }
            }
        }
        else if (_device != null)
        {
            _device = null;
            _autoReadDone = false;
            _transport.Close();
            UpdateConnectionPill(false);
            AddLog("SYS", "Device disconnected.", "OFFLINE", "Err");
        }
    }

    private void UpdateConnectionPill(bool connected)
    {
        if (connected && _device != null)
        {
            ConnectionPill.Background = AccentOkBg;
            ConnectionPill.BorderBrush = BorderOk;
            ConnectionDot.Fill = AccentOk;
            ConnectionText.Text = $"{_device.DisplayId} ({_device.KeyCount}K {_device.KnobCount}E)";
        }
        else
        {
            ConnectionPill.Background = AccentErrBg;
            ConnectionPill.BorderBrush = BrushHex("#6B232B");
            ConnectionDot.Fill = AccentErr;
            ConnectionText.Text = "Disconnected";
        }
    }

    private void SetBusy(bool busy, string text = "")
    {
        _isBusy = busy;
        BusyPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusyText.Text = text;
        BtnReadAll.IsEnabled = !busy;
        BtnFlashVerify.IsEnabled = !busy;
        BtnApplyLed.IsEnabled = !busy;
        BtnRestore.IsEnabled = !busy;
    }

    private async Task ReadAllBanksAsync()
    {
        if (_isBusy) return;
        var list = HidDeviceTransport.EnumerateCompatibleDevices();
        if (list.Count == 0)
        {
            AddLog("ERR", "No compatible 1189:8840/883x mini keyboard detected on MI_00.", "ERROR", "Err");
            UpdateConnectionPill(false);
            return;
        }

        _device = list[0];
        SetBusy(true, "Reading all 3 banks...");
        PipelineBanner.Text = "READ 03 FB -> READ 03 FA (Banks 1–3)";

        try
        {
            await Task.Run(() =>
            {
                if (!_transport.Open(_device))
                    throw new IOException("Failed to open vendor HID interface MI_00.");

                try
                {
                    var proto = new MacropadProtocol(_transport, e => Dispatcher.Invoke(() => AddLogEntry(e)));
                    var (keys, knobs, raw) = proto.QueryCounts();
                    _device.KeyCount = keys;
                    _device.KnobCount = knobs;
                    _lastCountResp = raw;

                    for (int layer = 1; layer <= 3; layer++)
                    {
                        var map = proto.ReadBank(keys, knobs, layer);
                        Dispatcher.Invoke(() =>
                        {
                            var bank = _banks[layer];
                            bank.LoadedFromDevice = true;
                            foreach (var (kid, slot) in map)
                            {
                                bank.Hardware[kid] = slot.Clone();
                                bank.Current[kid] = slot.Clone();
                            }
                            AddLog("READ", $"Bank {layer} loaded ({map.Count} controls).", "OK", "Ok");
                        });
                    }
                }
                finally
                {
                    _transport.Close();
                }
            });

            UpdateConnectionPill(true);
            PipelineBanner.Text = "READ COMPLETE · All 3 banks synchronized (63/63 controls)";
            RefreshAllUi();
        }
        catch (Exception ex)
        {
            AddLog("ERR", $"Read failed: {ex.Message}", "FAIL", "Err");
            PipelineBanner.Text = "READ FAILED";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task FlashAndVerifyAsync()
    {
        if (_isBusy) return;
        var list = HidDeviceTransport.EnumerateCompatibleDevices();
        if (list.Count == 0)
        {
            AddLog("ERR", "Device not connected. Connect 1189:8840 to flash.", "OFFLINE", "Err");
            return;
        }

        // Gather modified controls across all 3 banks
        var dirtySlots = new List<ControlSlot>();
        foreach (var bank in _banks.Values.OrderBy(b => b.Layer))
        {
            foreach (var slot in bank.Current.Values.OrderBy(s => s.KeyId))
            {
                if (!bank.Hardware.TryGetValue(slot.KeyId, out var hw) || !slot.SemanticallyEquals(hw))
                    dirtySlots.Add(slot.Clone());
            }
        }

        if (dirtySlots.Count == 0)
        {
            AddLog("VERIFY", "No pending modifications across Banks 1–3.", "UP TO DATE", "Ok");
            PipelineBanner.Text = "NO CHANGES · Hardware matches all 3 banks";
            return;
        }

        var affectedLayers = dirtySlots.Select(s => s.Layer).Distinct().OrderBy(x => x).ToList();
        _device = list[0];
        SetBusy(true, $"Flashing {dirtySlots.Count} change(s)...");
        PipelineBanner.Text = $"WRITE 03 FE ({dirtySlots.Count}) -> COMMIT 03 FD FE FF -> VERIFY 03 FA";

        try
        {
            int matchedTotal = 0;
            int expectedTotal = 0;

            await Task.Run(() =>
            {
                if (!_transport.Open(_device))
                    throw new IOException("Failed to open vendor HID interface MI_00.");

                try
                {
                    var proto = new MacropadProtocol(_transport, e => Dispatcher.Invoke(() => AddLogEntry(e)));
                    var (keys, knobs, raw) = proto.QueryCounts();
                    _device.KeyCount = keys;
                    _device.KnobCount = knobs;
                    _lastCountResp = raw;

                    foreach (var s in dirtySlots)
                        proto.WriteSlot(s);

                    proto.CommitFlash();

                    foreach (var layer in affectedLayers)
                    {
                        var verifyMap = proto.ReadBank(keys, knobs, layer);
                        expectedTotal += verifyMap.Count;

                        Dispatcher.Invoke(() =>
                        {
                            var bank = _banks[layer];
                            bank.LoadedFromDevice = true;
                            int layerMatch = 0;
                            foreach (var (kid, hwSlot) in verifyMap)
                            {
                                bank.Hardware[kid] = hwSlot.Clone();
                                if (bank.Current.TryGetValue(kid, out var cur) && cur.SemanticallyEquals(hwSlot))
                                {
                                    cur.IsVerified = true;
                                    cur.IsDirty = false;
                                    layerMatch++;
                                }
                                else if (bank.Current.TryGetValue(kid, out var curBad))
                                {
                                    curBad.IsVerified = false;
                                }
                            }
                            matchedTotal += layerMatch;
                            AddLog("VERIFY", $"Bank {layer} integrity check: {layerMatch}/{verifyMap.Count} matched.",
                                layerMatch == verifyMap.Count ? $"{layerMatch}/{verifyMap.Count}" : "MISMATCH",
                                layerMatch == verifyMap.Count ? "Ok" : "Err");
                        });
                    }
                }
                finally
                {
                    _transport.Close();
                }
            });

            bool allOk = matchedTotal == expectedTotal;
            PipelineBanner.Text = allOk
                ? $"VERIFY MATCH {matchedTotal}/{expectedTotal} · Hardware synchronized"
                : $"VERIFY MISMATCH {matchedTotal}/{expectedTotal} · Inspect Diff tab";
            RefreshAllUi();
        }
        catch (Exception ex)
        {
            AddLog("ERR", $"Flash & verify failed: {ex.Message}", "FAIL", "Err");
            PipelineBanner.Text = "FLASH FAILED";
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ════════════════════ LOGGING & DIFF ════════════════════

    private void AddLog(string tag, string message, string badge = "", string accent = "Muted", bool isHex = false) =>
        AddLogEntry(new LogEntry { Tag = tag, Message = message, Badge = badge, Accent = accent, IsHex = isHex });

    private void AddLogEntry(LogEntry entry)
    {
        _allLogs.Add(entry);
        if (_allLogs.Count > 600) _allLogs.RemoveAt(0);

        bool showHex = ConsoleTabHex.IsChecked == true;
        bool showSummary = ConsoleTabSummary.IsChecked == true;
        if ((showSummary && !entry.IsHex) || (showHex && entry.IsHex))
        {
            _visibleLogs.Add(ToLogVm(entry));
            if (LogList.Items.Count > 0)
                LogList.ScrollIntoView(LogList.Items[^1]);
        }
    }

    private static LogRowVm ToLogVm(LogEntry e)
    {
        var (tagBrush, badgeBg, badgeFg) = e.Accent switch
        {
            "Ok" => (AccentOk, AccentOkBg, AccentOk),
            "Info" => (AccentSky, BgKeySelected, AccentSky),
            "Warn" => (AccentWarn, AccentWarnBg, AccentWarn),
            "Err" => (AccentErr, AccentErrBg, AccentErr),
            _ => (TextMuted, BgCard, TextMuted)
        };
        return new LogRowVm
        {
            TimeText = e.TimeText,
            TagText = $"[{e.Tag}]",
            Message = e.Message,
            Badge = e.Badge,
            TagBrush = tagBrush,
            MsgBrush = e.IsHex ? TextMuted : TextPrimary,
            BadgeBg = badgeBg,
            BadgeFg = badgeFg
        };
    }

    private void RebuildConsoleView()
    {
        if (ConsoleTabDiff == null || LogList == null || DiffGrid == null) return;

        if (ConsoleTabDiff.IsChecked == true)
        {
            LogList.Visibility = Visibility.Collapsed;
            DiffGrid.Visibility = Visibility.Visible;
            RefreshDiffGrid();
            return;
        }

        DiffGrid.Visibility = Visibility.Collapsed;
        LogList.Visibility = Visibility.Visible;
        _visibleLogs.Clear();
        bool wantHex = ConsoleTabHex.IsChecked == true;
        foreach (var e in _allLogs)
        {
            if (e.IsHex == wantHex)
                _visibleLogs.Add(ToLogVm(e));
        }
        if (LogList.Items.Count > 0)
            LogList.ScrollIntoView(LogList.Items[^1]);
    }

    private void RefreshDiffGrid()
    {
        var rows = new List<DiffRow>();
        foreach (var bank in _banks.Values.OrderBy(b => b.Layer))
        {
            foreach (var cur in bank.Current.Values.OrderBy(c => c.KeyId))
            {
                bank.Hardware.TryGetValue(cur.KeyId, out var hw);
                bool modified = hw == null ? !cur.IsEmpty : !cur.SemanticallyEquals(hw);
                if (!modified) continue;

                rows.Add(new DiffRow
                {
                    Bank = $"Bank {bank.Layer}",
                    Control = cur.Name,
                    Status = cur.IsEmpty ? "CLEAR" : "MODIFIED",
                    HardwareValue = hw == null ? "(unknown)" : HidCodes.FormatSlotSummary(hw),
                    PendingValue = HidCodes.FormatSlotSummary(cur),
                    DelayChange = hw == null ? $"{cur.DelayMs} ms" : $"{hw.DelayMs} ms → {cur.DelayMs} ms"
                });
            }
        }
        DiffGrid.ItemsSource = rows;
    }

    // ════════════════════ BUILD DYNAMIC CONTROLS ════════════════════

    private void BuildLedControls()
    {
        LedModeGrid.Children.Clear();
        _ledModeButtons.Clear();
        string[] shortNames = { "Off", "Solid", "Upwave", "Dnwave", "Flash", "White" };
        string[] tips = GetLedModeTooltips();
        foreach (var mode in HidCodes.LedModes)
        {
            var btn = new Button
            {
                Content = shortNames[mode.Id],
                ToolTip = tips[mode.Id],
                Tag = mode.Id,
                Style = (Style)FindResource("ForgeButton"),
                Padding = new Thickness(4, 5, 4, 5),
                Margin = new Thickness(2),
                FontSize = 11
            };
            btn.Click += (_, _) =>
            {
                _banks[_activeLayer].LedMode = mode.Id;
                UpdateLedSelectionVisuals();
            };
            _ledModeButtons.Add(btn);
            LedModeGrid.Children.Add(btn);
        }

        LedColorPanel.Children.Clear();
        _ledColorSwatches.Clear();
        foreach (var color in HidCodes.LedColors)
        {
            var dot = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Margin = new Thickness(3, 0, 3, 0),
                Background = BrushHex(color.HexColor),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = $"{color.Label} (0x{color.Id * 0x10:X2})",
                Tag = color.Id
            };
            dot.MouseLeftButtonDown += (_, _) =>
            {
                _banks[_activeLayer].LedColor = color.Id;
                UpdateLedSelectionVisuals();
            };
            _ledColorSwatches.Add(dot);
            LedColorPanel.Children.Add(dot);
        }
        UpdateLedSelectionVisuals();
    }

    private void UpdateLedSelectionVisuals()
    {
        var bank = _banks[_activeLayer];
        int code = ((bank.LedColor & 0x07) << 4) | (bank.LedMode & 0x0F);
        LedCodeLabel.Text = $"0x{code:X2}";

        foreach (var btn in _ledModeButtons)
        {
            bool sel = (int)btn.Tag == bank.LedMode;
            btn.BorderBrush = sel ? BorderSky : BorderHair;
            btn.Background = sel ? BgKeySelected : BrushHex("#232934");
            btn.Foreground = sel ? AccentSky : TextPrimary;
        }
        foreach (var sw in _ledColorSwatches)
        {
            bool sel = (int)sw.Tag == bank.LedColor;
            sw.BorderBrush = sel ? Brushes.White : Brushes.Transparent;
        }
    }

    private void BuildEditorControls()
    {
        // Modifier toggle grids (Single Key + Macro Add)
        BuildModGrid(ModifierGrid, _modButtons);
        BuildModGrid(MacroModGrid, _macroModButtons);

        SingleKeyCombo.ItemsSource = HidCodes.KeyOptions;
        SingleKeyCombo.DisplayMemberPath = "Label";
        SingleKeyCombo.SelectedValuePath = "Usage";
        SingleKeyCombo.SelectedIndex = 0;

        MacroKeyCombo.ItemsSource = HidCodes.KeyOptions;
        MacroKeyCombo.DisplayMemberPath = "Label";
        MacroKeyCombo.SelectedValuePath = "Usage";
        MacroKeyCombo.SelectedIndex = 0;

        // Quick key presets
        var presets = new (string Label, byte Mod, byte Usage)[]
        {
            ("Ctrl+C", 0x01, 0x06), ("Ctrl+V", 0x01, 0x19), ("Ctrl+X", 0x01, 0x1B),
            ("Ctrl+A", 0x01, 0x04), ("Ctrl+Z", 0x01, 0x1D), ("Ctrl+S", 0x01, 0x16),
            ("Esc", 0x00, 0x29), ("Tab", 0x00, 0x2B), ("Enter", 0x00, 0x28),
            ("Del", 0x00, 0x4C), ("Home", 0x00, 0x4A), ("End", 0x00, 0x4D),
        };
        foreach (var p in presets)
        {
            var b = new Button
            {
                Content = p.Label,
                Style = (Style)FindResource("ForgeButton"),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 5, 5),
                FontSize = 11
            };
            b.Click += (_, _) =>
            {
                var slot = SelectedSlot;
                slot.ActionType = ControlActionType.Keyboard;
                slot.Keys = new List<KeyPair> { new(p.Mod, p.Usage) };
                MarkSlotEdited(slot);
            };
            KeyQuickPresets.Children.Add(b);
        }

        // Media buttons
        _mediaButtons.Clear();
        foreach (var m in HidCodes.MediaOptions)
        {
            var b = new Button
            {
                Content = m.Label,
                Style = (Style)FindResource("ForgeButton"),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(3),
                FontSize = 11.5
            };
            b.Click += (_, _) =>
            {
                var slot = SelectedSlot;
                slot.ActionType = ControlActionType.Multimedia;
                slot.MediaCode = m.Code;
                slot.Keys.Clear();
                MarkSlotEdited(slot);
            };
            _mediaButtons.Add((b, m.Code));
            MediaButtonsGrid.Children.Add(b);
        }

        // Mouse buttons
        _mouseButtons.Clear();
        foreach (var m in HidCodes.MouseOptions)
        {
            var b = new Button
            {
                Content = m.Label,
                Style = (Style)FindResource("ForgeButton"),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(3),
                FontSize = 11.5
            };
            b.Click += (_, _) =>
            {
                var slot = SelectedSlot;
                slot.ActionType = ControlActionType.Mouse;
                slot.MouseButtons = m.Buttons;
                slot.MouseWheel = m.Wheel;
                slot.MouseModifier = m.Modifier;
                slot.MouseX = 0;
                slot.MouseY = 0;
                slot.Keys.Clear();
                MarkSlotEdited(slot);
            };
            _mouseButtons.Add((b, m));
            MouseButtonsGrid.Children.Add(b);
        }
    }

    private void BuildModGrid(UniformGrid grid, List<ToggleButton> target)
    {
        grid.Children.Clear();
        target.Clear();
        foreach (var (bit, label) in HidCodes.Modifiers)
        {
            var tb = new ToggleButton
            {
                Content = label,
                Tag = bit,
                Margin = new Thickness(2),
                Padding = new Thickness(4, 5, 4, 5),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Foreground = TextMuted,
                Background = BrushHex("#232934"),
                BorderBrush = BorderHair,
                BorderThickness = new Thickness(1)
            };
            tb.Checked += (_, _) =>
            {
                tb.Background = BgKeySelected;
                tb.BorderBrush = BorderSky;
                tb.Foreground = AccentSky;
            };
            tb.Unchecked += (_, _) =>
            {
                tb.Background = BrushHex("#232934");
                tb.BorderBrush = BorderHair;
                tb.Foreground = TextMuted;
            };
            target.Add(tb);
            grid.Children.Add(tb);
        }
    }

    private static byte ReadModBits(List<ToggleButton> buttons)
    {
        byte mask = 0;
        foreach (var b in buttons)
            if (b.IsChecked == true)
                mask |= (byte)b.Tag;
        return mask;
    }

    // ════════════════════ MACROPAD RENDERING & ROTATION ════════════════════

    private ControlSlot SelectedSlot => _banks[_activeLayer].Current[_selectedKeyId];

    private void RefreshAllUi()
    {
        UpdateBankCards();
        UpdateLedSelectionVisuals();
        RenderMacropad();
        LoadSelectedSlotIntoEditor();
        if (ConsoleTabDiff.IsChecked == true)
            RefreshDiffGrid();
    }

    private void UpdateBankCards()
    {
        var cards = new[]
        {
            (1, BankCard1, BankBadge1, BankBadgeText1),
            (2, BankCard2, BankBadge2, BankBadgeText2),
            (3, BankCard3, BankBadge3, BankBadgeText3),
        };

        foreach (var (layer, card, badge, txt) in cards)
        {
            var bank = _banks[layer];
            bool active = layer == _activeLayer;
            card.BorderBrush = active ? BorderSky : BorderHair;
            card.BorderThickness = active ? new Thickness(1.6) : new Thickness(1);
            card.Background = active ? BrushHex("#1C222D") : BgCard;

            int mod = bank.ModifiedCount;
            if (mod > 0)
            {
                badge.Background = AccentWarnBg;
                txt.Foreground = AccentWarn;
                txt.Text = $"{mod} Modified";
            }
            else if (bank.LoadedFromDevice)
            {
                badge.Background = AccentOkBg;
                txt.Foreground = AccentOk;
                txt.Text = $"Synced {bank.TotalCount}/{bank.TotalCount}";
            }
            else
            {
                badge.Background = BrushHex("#232934");
                txt.Foreground = TextMuted;
                txt.Text = "Cached";
            }
        }

        CanvasTitle.Text = $"Bank {_activeLayer} · {(_device?.KeyCount ?? 12)} Keys + {(_device?.KnobCount ?? 3)} Encoders";

        int totalMod = _banks.Values.Sum(b => b.ModifiedCount);
        BtnFlashVerify.Content = totalMod > 0 ? $"⚡ Flash & Verify ({totalMod})" : "⚡ Flash & Verify";
    }

    private void RenderMacropad()
    {
        MacropadContent.Children.Clear();
        MacropadContent.RowDefinitions.Clear();
        MacropadContent.ColumnDefinitions.Clear();

        // Factory matrix (90° Landscape: knobs on right, USB on top)
        byte[,] landscapeKeys =
        {
            { 1, 2, 3, 4 },
            { 5, 6, 7, 8 },
            { 9, 10, 11, 12 }
        };

        var rotated = RotateMatrix(landscapeKeys, _orientation);
        int rows = rotated.GetLength(0);
        int cols = rotated.GetLength(1);

        var keyGrid = new UniformGrid { Rows = rows, Columns = cols, Margin = new Thickness(4) };
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                keyGrid.Children.Add(CreateKeycapElement(rotated[r, c]));

        // Knobs strip (horizontal when Portrait 0/180, vertical when Landscape 90/270)
        bool knobsHorizontal = _orientation is PadOrientation.Portrait0 or PadOrientation.Portrait180;
        var knobOrder = _orientation is PadOrientation.Portrait180 or PadOrientation.Landscape270
            ? new[] { 3, 2, 1 }
            : new[] { 1, 2, 3 };

        var knobPanel = new StackPanel
        {
            Orientation = knobsHorizontal ? Orientation.Horizontal : Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        foreach (var k in knobOrder)
            knobPanel.Children.Add(CreateKnobElement(k));

        // Arrange knobs relative to key grid
        switch (_orientation)
        {
            case PadOrientation.Portrait0:
                MacropadContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                MacropadContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(knobPanel, 0);
                Grid.SetRow(keyGrid, 1);
                knobPanel.Margin = new Thickness(0, 0, 0, 14);
                break;

            case PadOrientation.Portrait180:
                MacropadContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                MacropadContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(keyGrid, 0);
                Grid.SetRow(knobPanel, 1);
                knobPanel.Margin = new Thickness(0, 14, 0, 0);
                break;

            case PadOrientation.Landscape90:
                MacropadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                MacropadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(keyGrid, 0);
                Grid.SetColumn(knobPanel, 1);
                knobPanel.Margin = new Thickness(16, 0, 0, 0);
                break;

            case PadOrientation.Landscape270:
                MacropadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                MacropadContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(knobPanel, 0);
                Grid.SetColumn(keyGrid, 1);
                knobPanel.Margin = new Thickness(0, 0, 16, 0);
                break;
        }

        MacropadContent.Children.Add(knobPanel);
        MacropadContent.Children.Add(keyGrid);
    }

    private static byte[,] RotateMatrix(byte[,] m90, PadOrientation orient)
    {
        // m90 is 3x4 (Landscape90)
        int r90 = 3, c90 = 4;
        if (orient == PadOrientation.Landscape90) return m90;

        if (orient == PadOrientation.Portrait0)
        {
            // Rotate 90° CCW -> 4x3: top row = [4, 8, 12], bottom row = [1, 5, 9]
            var outM = new byte[c90, r90];
            for (int r = 0; r < r90; r++)
                for (int c = 0; c < c90; c++)
                    outM[c90 - 1 - c, r] = m90[r, c];
            return outM;
        }
        if (orient == PadOrientation.Portrait180)
        {
            // Rotate 90° CW -> 4x3
            var outM = new byte[c90, r90];
            for (int r = 0; r < r90; r++)
                for (int c = 0; c < c90; c++)
                    outM[c, r90 - 1 - r] = m90[r, c];
            return outM;
        }
        // Landscape270: rotate 180° from m90
        var o270 = new byte[r90, c90];
        for (int r = 0; r < r90; r++)
            for (int c = 0; c < c90; c++)
                o270[r90 - 1 - r, c90 - 1 - c] = m90[r, c];
        return o270;
    }

    private Border CreateKeycapElement(byte keyId)
    {
        var bank = _banks[_activeLayer];
        var slot = bank.Current[keyId];
        bool isSelected = keyId == _selectedKeyId;
        bool isModified = bank.Hardware.TryGetValue(keyId, out var hw) ? !slot.SemanticallyEquals(hw) : !slot.IsEmpty;

        var border = new Border
        {
            Width = 90,
            Height = 76,
            Margin = new Thickness(5),
            CornerRadius = new CornerRadius(10),
            Background = isSelected ? BgKeySelected : isModified ? BgKeyMod : BgKey,
            BorderBrush = isSelected ? BorderSky : isModified ? BorderWarn : BrushHex("#343C4C"),
            BorderThickness = isSelected ? new Thickness(2.2) : new Thickness(1.2),
            Cursor = Cursors.Hand,
            Padding = new Thickness(8, 6, 8, 6)
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Top: Key ID + status dot
        var topRow = new Grid();
        topRow.Children.Add(new TextBlock
        {
            Text = $"K{keyId}",
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = isSelected ? AccentSky : TextFaint
        });
        topRow.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = isModified ? AccentWarn : slot.IsEmpty ? TextFaint : AccentOk
        });
        Grid.SetRow(topRow, 0);
        grid.Children.Add(topRow);

        // Center: Command label
        var center = new TextBlock
        {
            Text = HidCodes.FormatSlotSummary(slot, compact: true),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = slot.IsEmpty ? TextFaint : TextPrimary,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetRow(center, 1);
        grid.Children.Add(center);

        // Bottom: micro telemetry badge
        string badgeTxt = isModified ? "MOD" : slot.IsEmpty ? "EMPTY" : $"{slot.DelayMs}ms";
        var badge = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1, 6, 1),
            Background = isModified ? AccentWarnBg : slot.IsEmpty ? BrushHex("#1B1F27") : AccentOkBg,
            Child = new TextBlock
            {
                Text = badgeTxt,
                FontSize = 9.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = isModified ? AccentWarn : slot.IsEmpty ? TextFaint : AccentOk
            }
        };
        Grid.SetRow(badge, 2);
        grid.Children.Add(badge);

        border.Child = grid;
        border.MouseLeftButtonDown += (_, _) =>
        {
            _selectedKeyId = keyId;
            RenderMacropad();
            LoadSelectedSlotIntoEditor();
        };
        return border;
    }

    private string[] GetLedModeTooltips()
    {
        var (wave2, wave3) = _orientation switch
        {
            PadOrientation.Portrait0 => ("up toward the knobs", "down away from the knobs"),
            PadOrientation.Landscape90 => ("right toward the knobs", "left away from the knobs"),
            PadOrientation.Portrait180 => ("down toward the knobs", "up away from the knobs"),
            PadOrientation.Landscape270 => ("left toward the knobs", "right away from the knobs"),
            _ => ("toward the knobs", "away from the knobs")
        };
        return new[]
        {
            "Mode 0: Backlight OFF",
            "Mode 1: Backlight ON (selected color)",
            $"Mode 2: 3 waves moving {wave2} on keypress (selected color)",
            $"Mode 3: 3 waves moving {wave3} on keypress (selected color)",
            "Mode 4: Color flashes behind the pressed key",
            "Mode 5: Steady full white backlight ON"
        };
    }

    private void UpdateLedOrientationTooltips()
    {
        var tips = GetLedModeTooltips();
        foreach (var btn in _ledModeButtons)
        {
            if (btn.Tag is int id && id >= 0 && id < tips.Length)
                btn.ToolTip = tips[id];
        }
    }

    private Border CreateKnobElement(int knobNum)
    {
        bool isBig = knobNum == 3;
        byte idL = (byte)(0x10 + (knobNum - 1) * 3);
        byte idP = (byte)(idL + 1);
        byte idR = (byte)(idL + 2);

        var wrap = new Border
        {
            Background = BrushHex("#1D222C"),
            BorderBrush = BrushHex("#31394A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(5)
        };

        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };

        // Knob dial visual
        double sz = isBig ? 48 : 36;
        var dial = new Border
        {
            Width = sz,
            Height = sz,
            CornerRadius = new CornerRadius(sz / 2),
            Background = new RadialGradientBrush(Color.FromRgb(64, 72, 88), Color.FromRgb(22, 26, 34)),
            BorderBrush = BrushHex("#4B5568"),
            BorderThickness = new Thickness(1.5),
            Margin = new Thickness(0, 0, 0, 6),
            HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = isBig ? $"Knob {knobNum} (Large Encoder)" : $"Knob {knobNum}",
            Child = new TextBlock
            {
                Text = $"E{knobNum}",
                FontSize = isBig ? 12 : 10,
                FontWeight = FontWeights.Bold,
                Foreground = TextMuted,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        stack.Children.Add(dial);

        // Curved Rotate Left (CCW) | Press | Curved Rotate Right (CW) micro-pills
        var pills = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var actions = new (byte Id, string Tip, string Kind)[]
        {
            (idL, "Rotate Left (CCW)", "CCW"),
            (idP, "Press (Center Click)", "PRESS"),
            (idR, "Rotate Right (CW)", "CW")
        };

        foreach (var (id, actionTip, kind) in actions)
        {
            var bank = _banks[_activeLayer];
            var slot = bank.Current[id];
            bool sel = id == _selectedKeyId;
            bool mod = bank.Hardware.TryGetValue(id, out var hw) ? !slot.SemanticallyEquals(hw) : !slot.IsEmpty;
            Brush fg = sel ? AccentSky : mod ? AccentWarn : TextMuted;

            UIElement icon = kind switch
            {
                // Diagonal down-right arrow (tail top-left, head bottom-right)
                "CCW" => new System.Windows.Shapes.Path
                {
                    Width = 11,
                    Height = 11,
                    Stretch = Stretch.Uniform,
                    Stroke = fg,
                    StrokeThickness = 1.7,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Data = Geometry.Parse("M 2.5,2.5 L 9.5,9.5 M 4.5,9.5 L 9.5,9.5 L 9.5,4.5")
                },
                // Diagonal down-left arrow (tail top-right, head bottom-left)
                "CW" => new System.Windows.Shapes.Path
                {
                    Width = 11,
                    Height = 11,
                    Stretch = Stretch.Uniform,
                    Stroke = fg,
                    StrokeThickness = 1.7,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    Data = Geometry.Parse("M 9.5,2.5 L 2.5,9.5 M 2.5,4.5 L 2.5,9.5 L 7.5,9.5")
                },
                // Center press glyph
                _ => new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = fg,
                    Margin = new Thickness(2, 2.5, 2, 2.5)
                }
            };

            var pill = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 3, 5, 3),
                Margin = new Thickness(1.5, 0, 1.5, 0),
                Cursor = Cursors.Hand,
                Background = sel ? BgKeySelected : mod ? AccentWarnBg : BrushHex("#252C38"),
                BorderBrush = sel ? BorderSky : mod ? BorderWarn : BorderHair,
                BorderThickness = new Thickness(1),
                ToolTip = $"Knob {knobNum} · {actionTip}\n{HidCodes.FormatSlotSummary(slot)}",
                Child = icon
            };
            pill.MouseLeftButtonDown += (_, _) =>
            {
                _selectedKeyId = id;
                RenderMacropad();
                LoadSelectedSlotIntoEditor();
            };
            pills.Children.Add(pill);
        }
        stack.Children.Add(pills);
        wrap.Child = stack;
        return wrap;
    }

    // ════════════════════ RIGHT EDITOR LOGIC ════════════════════

    private void LoadSelectedSlotIntoEditor()
    {
        _suppressUiEvents = true;
        try
        {
            var bank = _banks[_activeLayer];
            var slot = SelectedSlot;
            bool modified = bank.Hardware.TryGetValue(slot.KeyId, out var hw)
                ? !slot.SemanticallyEquals(hw)
                : !slot.IsEmpty;

            SelectedTitle.Text = $"Selected: {slot.Name} · Bank {_activeLayer}";
            if (modified)
            {
                SelectedStatusDot.Fill = AccentWarn;
                SelectedBadge.Background = AccentWarnBg;
                SelectedBadgeText.Foreground = AccentWarn;
                SelectedBadgeText.Text = "MODIFIED";
                SelectedHintText.Text = "Not saved to keyboard yet — click ⚡ Flash & Verify to write & check.";
            }
            else if (slot.IsEmpty)
            {
                SelectedStatusDot.Fill = TextFaint;
                SelectedBadge.Background = BrushHex("#232934");
                SelectedBadgeText.Foreground = TextMuted;
                SelectedBadgeText.Text = "EMPTY";
                SelectedHintText.Text = "Nothing assigned. Pick a tab below (Key, Text, Macro, Media, or Mouse).";
            }
            else
            {
                SelectedStatusDot.Fill = AccentOk;
                SelectedBadge.Background = AccentOkBg;
                SelectedBadgeText.Foreground = AccentOk;
                SelectedBadgeText.Text = "SYNCED";
                SelectedHintText.Text = "Matches keyboard memory. Edit below and click ⚡ Flash & Verify to update.";
            }

            SelectedMeaningText.Text = BuildPlainEnglishMeaning(slot);

            DelayTextBox.Text = slot.DelayMs.ToString();

            // Select matching tab automatically
            switch (slot.ActionType)
            {
                case ControlActionType.Multimedia: TabMedia.IsChecked = true; break;
                case ControlActionType.Mouse: TabMouse.IsChecked = true; break;
                case ControlActionType.Keyboard when slot.Keys.Count > 1:
                    var summary = HidCodes.FormatSlotSummary(slot, compact: false);
                    bool looksLikeText = !summary.Contains(" → ");
                    if (looksLikeText)
                    {
                        TabText.IsChecked = true;
                        PlainTextInput.Text = summary;
                        PlainTextCountLabel.Text = $"{PlainTextInput.Text.Length} / 19 chars";
                    }
                    else
                    {
                        TabMacro.IsChecked = true;
                    }
                    break;
                default: TabKeys.IsChecked = true; break;
            }
            UpdateEditTabVisibility();

            // Populate Single Key editor
            if (slot.ActionType == ControlActionType.Keyboard && slot.Keys.Count >= 1)
            {
                byte mod = slot.Keys[0].Modifier;
                foreach (var b in _modButtons) b.IsChecked = (mod & (byte)b.Tag) != 0;
                SingleKeyCombo.SelectedValue = slot.Keys[0].Usage;
            }
            else
            {
                foreach (var b in _modButtons) b.IsChecked = false;
            }

            RenderMacroTimeline(slot);
            UpdateMediaAndMouseHighlights(slot);
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void UpdateMediaAndMouseHighlights(ControlSlot slot)
    {
        foreach (var (btn, code) in _mediaButtons)
        {
            bool active = slot.ActionType == ControlActionType.Multimedia && slot.MediaCode == code;
            btn.Background = active ? BgKeySelected : BrushHex("#232934");
            btn.BorderBrush = active ? BorderSky : BorderHair;
            btn.Foreground = active ? AccentSky : TextPrimary;
            btn.BorderThickness = active ? new Thickness(1.5) : new Thickness(1);
        }

        foreach (var (btn, opt) in _mouseButtons)
        {
            bool active = slot.ActionType == ControlActionType.Mouse &&
                          slot.MouseButtons == opt.Buttons &&
                          slot.MouseWheel == opt.Wheel &&
                          slot.MouseModifier == opt.Modifier;
            btn.Background = active ? BgKeySelected : BrushHex("#232934");
            btn.BorderBrush = active ? BorderSky : BorderHair;
            btn.Foreground = active ? AccentSky : TextPrimary;
            btn.BorderThickness = active ? new Thickness(1.5) : new Thickness(1);
        }
    }

    private void RenderMacroTimeline(ControlSlot slot)
    {
        MacroTimelinePanel.Children.Clear();
        int stepCount = slot.ActionType == ControlActionType.Keyboard ? slot.Keys.Count : 0;
        if (MacroStepCountText != null)
            MacroStepCountText.Text = $"{stepCount} / 19 steps";
        if (slot.ActionType != ControlActionType.Keyboard || slot.Keys.Count == 0)
        {
            MacroTimelinePanel.Children.Add(new TextBlock
            {
                Text = _isRecordingMacro
                    ? "Listening... press any key or shortcut on your keyboard."
                    : "No steps yet. Click ● Record or use \"+ Add Step\" below.",
                Foreground = _isRecordingMacro ? AccentErr : TextFaint,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center
            });
            return;
        }

        for (int i = 0; i < slot.Keys.Count; i++)
        {
            var kp = slot.Keys[i];
            int idx = i;
            var chip = new Border
            {
                Background = BrushHex("#1F2633"),
                BorderBrush = BorderSky,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 3, 4, 3),
                Cursor = Cursors.Hand,
                ToolTip = "Click to remove this step",
                Child = new TextBlock
                {
                    Text = HidCodes.FormatKeyPair(kp),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    Foreground = TextPrimary
                }
            };
            chip.MouseLeftButtonDown += (_, _) =>
            {
                if (idx < slot.Keys.Count)
                {
                    slot.Keys.RemoveAt(idx);
                    if (slot.Keys.Count == 0) slot.ActionType = ControlActionType.Empty;
                    MarkSlotEdited(slot);
                }
            };
            MacroTimelinePanel.Children.Add(chip);

            if (i < slot.Keys.Count - 1)
            {
                MacroTimelinePanel.Children.Add(new TextBlock
                {
                    Text = "→",
                    Foreground = TextFaint,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 3, 0)
                });
                if (slot.DelayMs > 0)
                {
                    MacroTimelinePanel.Children.Add(new Border
                    {
                        Background = AccentWarnBg,
                        BorderBrush = BrushHex("#634B17"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 2, 5, 2),
                        Margin = new Thickness(0, 3, 3, 3),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = $"{slot.DelayMs}ms",
                            FontSize = 9.5,
                            Foreground = AccentWarn,
                            FontFamily = new FontFamily("Consolas")
                        }
                    });
                    MacroTimelinePanel.Children.Add(new TextBlock
                    {
                        Text = "→",
                        Foreground = TextFaint,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 3, 0)
                    });
                }
            }
        }
    }

    private void MarkSlotEdited(ControlSlot slot)
    {
        slot.IsDirty = true;
        slot.IsVerified = false;
        RefreshAllUi();
    }

    private static string BuildPlainEnglishMeaning(ControlSlot slot)
    {
        if (slot.IsEmpty) return "Does nothing when triggered (empty slot).";
        string delaySuffix = slot.DelayMs > 0 ? $" ({slot.DelayMs} ms delay)" : "";
        return slot.ActionType switch
        {
            ControlActionType.Multimedia => $"Triggers media action: {HidCodes.FormatSlotSummary(slot)}",
            ControlActionType.Mouse => $"Triggers mouse action: {HidCodes.FormatSlotSummary(slot)}",
            ControlActionType.Keyboard when slot.Keys.Count == 1 => $"Sends key / shortcut: {HidCodes.FormatSlotSummary(slot)}{delaySuffix}",
            ControlActionType.Keyboard =>
                HidCodes.FormatSlotSummary(slot) is var s && !s.Contains(" → ")
                    ? $"Types text: \"{s}\"{delaySuffix}"
                    : $"Runs {slot.Keys.Count}-step macro: {s}{delaySuffix}",
            _ => "Empty"
        };
    }

    private void UpdateEditTabVisibility()
    {
        if (PanelKeys == null || PanelText == null || PanelMacro == null || PanelMedia == null || PanelMouse == null) return;
        PanelKeys.Visibility = TabKeys.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelText.Visibility = TabText.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMacro.Visibility = TabMacro.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMedia.Visibility = TabMedia.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelMouse.Visibility = TabMouse.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ════════════════════ EVENT HANDLERS ════════════════════

    private void BankCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (_isRecordingMacro) StopMacroRecording("Stopped because bank changed.");
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int layer))
        {
            _activeLayer = layer;
            RefreshAllUi();
        }
    }

    private void Orientation_Changed(object sender, RoutedEventArgs e)
    {
        if (OrientationCaption == null || MacropadContent == null) return;
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int deg))
        {
            _orientation = (PadOrientation)deg;
            OrientationCaption.Text = _orientation switch
            {
                PadOrientation.Portrait0 => "Portrait · Knobs top, USB left",
                PadOrientation.Landscape90 => "Landscape · Knobs right, USB top",
                PadOrientation.Portrait180 => "Portrait 180° · Knobs bottom, USB right",
                PadOrientation.Landscape270 => "Landscape 270° · Knobs left, USB bottom",
                _ => ""
            };
            UpdateLedOrientationTooltips();
            RenderMacropad();
        }
    }

    private void EditTab_Checked(object sender, RoutedEventArgs e)
    {
        if (_isRecordingMacro && TabMacro?.IsChecked != true)
            StopMacroRecording("Stopped because tab changed.");
        UpdateEditTabVisibility();
    }

    private void ConsoleTab_Checked(object sender, RoutedEventArgs e) => RebuildConsoleView();

    private async void BtnReadAll_Click(object sender, RoutedEventArgs e) => await ReadAllBanksAsync();

    private async void BtnFlashVerify_Click(object sender, RoutedEventArgs e) => await FlashAndVerifyAsync();

    private void BtnDiffView_Click(object sender, RoutedEventArgs e)
    {
        ConsoleTabDiff.IsChecked = true;
        RebuildConsoleView();
    }

    private async void BtnApplyLed_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var list = HidDeviceTransport.EnumerateCompatibleDevices();
        if (list.Count == 0)
        {
            AddLog("ERR", "Device not connected. Cannot apply LED.", "OFFLINE", "Err");
            return;
        }
        var bank = _banks[_activeLayer];
        int color = bank.LedColor;
        int mode = bank.LedMode;
        int layer = bank.Layer;

        SetBusy(true, $"Applying LED to Bank {layer}...");
        try
        {
            await Task.Run(() =>
            {
                if (!_transport.Open(list[0]))
                    throw new IOException("Failed to open MI_00.");
                try
                {
                    var proto = new MacropadProtocol(_transport, entry => Dispatcher.Invoke(() => AddLogEntry(entry)));
                    proto.WriteLed(layer, color, mode);
                }
                finally
                {
                    _transport.Close();
                }
            });
            AddLog("LED", $"Bank {layer} LED set to Color={color}, Mode={mode} (0x{((color << 4) | mode):X2}).", "APPLIED", "Ok");
        }
        catch (Exception ex)
        {
            AddLog("ERR", $"LED apply failed: {ex.Message}", "FAIL", "Err");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void BtnBackup_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Filter = "JSON Backup (*.json)|*.json",
            FileName = $"backup_{_device?.SerialNumber ?? "macropad"}_{DateTime.Now:yyyyMMdd_HHmmss}.json"
        };
        if (dlg.ShowDialog() != true) return;

        var devInfo = _device ?? new MacropadDeviceInfo { VendorId = 0x1189, ProductId = 0x8840, KeyCount = 12, KnobCount = 3 };
        var doc = MacropadProtocol.CreateBackupDocument(devInfo, _lastCountResp, _banks);
        MacropadProtocol.SaveBackup(dlg.FileName, doc);
        AddLog("BACKUP", $"Saved 3-bank JSON backup: {System.IO.Path.GetFileName(dlg.FileName)}", "SAVED", "Ok");
    }

    private void BtnRestore_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "JSON Backup (*.json)|*.json" };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var loaded = MacropadProtocol.LoadBackup(dlg.FileName);
            int count = 0;
            foreach (var (layer, map) in loaded)
            {
                if (!_banks.TryGetValue(layer, out var bank)) continue;
                foreach (var (kid, slot) in map)
                {
                    bank.Current[kid] = slot.Clone();
                    bank.Current[kid].IsDirty = true;
                    count++;
                }
            }
            AddLog("RESTORE", $"Loaded {count} controls from {System.IO.Path.GetFileName(dlg.FileName)}. Click 'Flash & Verify' to write.", "STAGED", "Warn");
            ConsoleTabDiff.IsChecked = true;
            RefreshAllUi();
        }
        catch (Exception ex)
        {
            AddLog("ERR", $"Restore failed: {ex.Message}", "FAIL", "Err");
        }
    }

    private void BtnApplySingleKey_Click(object sender, RoutedEventArgs e)
    {
        if (SingleKeyCombo.SelectedValue is not byte usage) return;
        byte mod = ReadModBits(_modButtons);
        var slot = SelectedSlot;
        slot.ActionType = ControlActionType.Keyboard;
        slot.Keys = new List<KeyPair> { new(mod, usage) };
        MarkSlotEdited(slot);
    }

    private void BtnMacroRecord_Click(object sender, RoutedEventArgs e)
    {
        if (_isRecordingMacro)
        {
            StopMacroRecording($"Recording stopped ({SelectedSlot.Keys.Count} step(s) ready to edit).");
            return;
        }

        _isRecordingMacro = true;
        var slot = SelectedSlot;
        slot.ActionType = ControlActionType.Keyboard;

        MacroRecorderCard.Background = BrushHex("#2A1317");
        MacroRecorderCard.BorderBrush = AccentErr;
        MacroTimelineBorder.BorderBrush = AccentErr;
        RecordDot.Fill = BrushHex("#FF4D4F");
        RecordTitleText.Text = "RECORDING LIVE";
        RecordTitleText.Foreground = AccentErr;
        RecordStatusText.Text = "Press keys or shortcuts now — mouse clicks & delays are ignored. Click Stop when done.";
        RecordStatusText.Foreground = TextPrimary;
        BtnMacroRecord.Content = "■ Stop";
        BtnMacroRecord.Background = BrushHex("#991B1B");
        BtnMacroRecord.BorderBrush = AccentErr;
        BtnMacroRecord.Foreground = Brushes.White;

        AddLog("MACRO", $"Live recording started on {slot.Name} · Bank {_activeLayer} (no delays, mouse ignored).", "REC", "Warn");
        RenderMacroTimeline(slot);
    }

    private void StopMacroRecording(string reason)
    {
        _isRecordingMacro = false;
        MacroRecorderCard.Background = BgCard;
        MacroRecorderCard.BorderBrush = BorderHair;
        MacroTimelineBorder.BorderBrush = BorderHair;
        RecordDot.Fill = BrushHex("#EF4444");
        RecordTitleText.Text = "LIVE RECORDER";
        RecordTitleText.Foreground = TextFaint;
        RecordStatusText.Text = "Click Record, press keys or shortcuts, then Stop. Mouse clicks & delays are ignored.";
        RecordStatusText.Foreground = TextFaint;
        BtnMacroRecord.Content = "● Record";
        BtnMacroRecord.Background = BrushHex("#232934");
        BtnMacroRecord.BorderBrush = BorderHair;
        BtnMacroRecord.Foreground = TextPrimary;

        AddLog("MACRO", reason, "DONE", "Ok");
        RefreshAllUi();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_isRecordingMacro) return;

        // Ignore auto-repeats when a key is held down
        if (e.IsRepeat)
        {
            e.Handled = true;
            return;
        }

        // Resolve actual key when Alt/System modifier is held
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        // Skip standalone modifier presses; they attach to the next real key
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            e.Handled = true;
            return;
        }

        if (!TryMapWpfKeyToHidUsage(key, out byte usage))
        {
            e.Handled = true;
            RecordStatusText.Text = $"Ignored unsupported key: {key}";
            return;
        }

        byte mod = 0;
        if (Keyboard.IsKeyDown(Key.LeftCtrl)) mod |= HidCodes.ModLCtrl;
        if (Keyboard.IsKeyDown(Key.RightCtrl)) mod |= HidCodes.ModRCtrl;
        if (Keyboard.IsKeyDown(Key.LeftShift)) mod |= HidCodes.ModLShift;
        if (Keyboard.IsKeyDown(Key.RightShift)) mod |= HidCodes.ModRShift;
        if (Keyboard.IsKeyDown(Key.LeftAlt)) mod |= HidCodes.ModLAlt;
        if (Keyboard.IsKeyDown(Key.RightAlt)) mod |= HidCodes.ModRAlt;
        if (Keyboard.IsKeyDown(Key.LWin)) mod |= HidCodes.ModLWin;
        if (Keyboard.IsKeyDown(Key.RWin)) mod |= HidCodes.ModRWin;

        var slot = SelectedSlot;
        slot.ActionType = ControlActionType.Keyboard;
        var kp = new KeyPair(mod, usage);
        slot.Keys.Add(kp);
        slot.IsDirty = true;
        slot.IsVerified = false;

        RecordStatusText.Text = $"Captured: {HidCodes.FormatKeyPair(kp)}  ({slot.Keys.Count} / 19 steps) — click ■ Stop when done.";
        SelectedMeaningText.Text = BuildPlainEnglishMeaning(slot);
        UpdateBankCards();
        RenderMacropad();
        RenderMacroTimeline(slot);

        e.Handled = true;

        if (slot.Keys.Count >= 19)
            StopMacroRecording("Auto-stopped at 19-step hardware limit.");
    }

    private static bool TryMapWpfKeyToHidUsage(Key key, out byte usage)
    {
        usage = 0;
        if (key >= Key.A && key <= Key.Z) { usage = (byte)(0x04 + (key - Key.A)); return true; }
        if (key >= Key.D1 && key <= Key.D9) { usage = (byte)(0x1E + (key - Key.D1)); return true; }
        if (key == Key.D0) { usage = 0x27; return true; }
        if (key >= Key.F1 && key <= Key.F12) { usage = (byte)(0x3A + (key - Key.F1)); return true; }
        if (key >= Key.F13 && key <= Key.F24) { usage = (byte)(0x68 + (key - Key.F13)); return true; }
        if (key >= Key.NumPad1 && key <= Key.NumPad9) { usage = (byte)(0x59 + (key - Key.NumPad1)); return true; }
        if (key == Key.NumPad0) { usage = 0x62; return true; }

        usage = key switch
        {
            Key.Enter => 0x28,
            Key.Escape => 0x29,
            Key.Back => 0x2A,
            Key.Tab => 0x2B,
            Key.Space => 0x2C,
            Key.OemMinus => 0x2D,
            Key.OemPlus => 0x2E,
            Key.OemOpenBrackets => 0x2F,
            Key.OemCloseBrackets => 0x30,
            Key.OemPipe => 0x31,
            Key.OemSemicolon => 0x33,
            Key.OemQuotes => 0x34,
            Key.OemTilde => 0x35,
            Key.OemComma => 0x36,
            Key.OemPeriod => 0x37,
            Key.OemQuestion => 0x38,
            Key.CapsLock => 0x39,
            Key.PrintScreen => 0x46,
            Key.Scroll => 0x47,
            Key.Pause => 0x48,
            Key.Insert => 0x49,
            Key.Home => 0x4A,
            Key.PageUp => 0x4B,
            Key.Delete => 0x4C,
            Key.End => 0x4D,
            Key.PageDown => 0x4E,
            Key.Right => 0x4F,
            Key.Left => 0x50,
            Key.Down => 0x51,
            Key.Up => 0x52,
            Key.NumLock => 0x53,
            Key.Divide => 0x54,
            Key.Multiply => 0x55,
            Key.Subtract => 0x56,
            Key.Add => 0x57,
            Key.Decimal => 0x63,
            Key.Apps => 0x65,
            _ => 0x00
        };
        return usage != 0;
    }

    private void BtnMacroAddStep_Click(object sender, RoutedEventArgs e)
    {
        if (MacroKeyCombo.SelectedValue is not byte usage) return;
        var slot = SelectedSlot;
        if (slot.Keys.Count >= 19)
        {
            AddLog("WARN", "Macro slot limit reached (19 steps max per key).", "LIMIT", "Warn");
            return;
        }
        slot.ActionType = ControlActionType.Keyboard;
        slot.Keys.Add(new KeyPair(ReadModBits(_macroModButtons), usage));
        MarkSlotEdited(slot);
    }

    private void BtnMacroRemoveLast_Click(object sender, RoutedEventArgs e)
    {
        var slot = SelectedSlot;
        if (slot.Keys.Count > 0)
        {
            slot.Keys.RemoveAt(slot.Keys.Count - 1);
            if (slot.Keys.Count == 0) slot.ActionType = ControlActionType.Empty;
            MarkSlotEdited(slot);
        }
    }

    private void BtnMacroClear_Click(object sender, RoutedEventArgs e)
    {
        var slot = SelectedSlot;
        slot.Keys.Clear();
        slot.ActionType = ControlActionType.Empty;
        MarkSlotEdited(slot);
    }

    private void PlainTextInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (PlainTextCountLabel != null)
            PlainTextCountLabel.Text = $"{(PlainTextInput.Text ?? "").Length} / 19 chars";
    }

    private void BtnApplyPlainText_Click(object sender, RoutedEventArgs e)
    {
        var text = PlainTextInput.Text ?? "";
        var pairs = HidCodes.EncodeText(text, 19);
        var slot = SelectedSlot;
        if (pairs.Count == 0)
        {
            slot.ActionType = ControlActionType.Empty;
            slot.Keys.Clear();
        }
        else
        {
            slot.ActionType = ControlActionType.Keyboard;
            slot.Keys = pairs;
        }
        MarkSlotEdited(slot);
    }

    private void DelayPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && ushort.TryParse(b.Tag?.ToString(), out ushort ms))
        {
            SelectedSlot.DelayMs = ms;
            DelayTextBox.Text = ms.ToString();
            MarkSlotEdited(SelectedSlot);
        }
    }

    private void DelayTextBox_LostFocus(object sender, RoutedEventArgs e) => ApplyDelayFromText();

    private void DelayTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) ApplyDelayFromText();
    }

    private void ApplyDelayFromText()
    {
        if (_suppressUiEvents) return;
        if (ushort.TryParse(DelayTextBox.Text, out ushort ms) && SelectedSlot.DelayMs != ms)
        {
            SelectedSlot.DelayMs = ms;
            MarkSlotEdited(SelectedSlot);
        }
        else
        {
            DelayTextBox.Text = SelectedSlot.DelayMs.ToString();
        }
    }

    private void BtnRevertKey_Click(object sender, RoutedEventArgs e)
    {
        var bank = _banks[_activeLayer];
        if (bank.Hardware.TryGetValue(_selectedKeyId, out var hw))
        {
            bank.Current[_selectedKeyId] = hw.Clone();
            RefreshAllUi();
        }
    }

    private void BtnClearKey_Click(object sender, RoutedEventArgs e)
    {
        var slot = SelectedSlot;
        slot.ActionType = ControlActionType.Empty;
        slot.Keys.Clear();
        slot.MediaCode = 0;
        slot.MouseButtons = 0;
        slot.MouseWheel = 0;
        slot.MouseModifier = 0;
        slot.DelayMs = 0;
        MarkSlotEdited(slot);
    }

    private void BtnWelcome_Click(object sender, RoutedEventArgs e)
    {
        var welcome = new WelcomeWindow(dontShowAgain: !_showWelcomeOnStartup) { Owner = this };
        welcome.ShowDialog();
        _showWelcomeOnStartup = !welcome.DontShowAgain;
        SaveWindowPlacement();
    }

    private void BtnAbout_Click(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow { Owner = this };
        about.ShowDialog();
    }

    private void BtnClearLog_Click(object sender, RoutedEventArgs e)
    {
        _allLogs.Clear();
        _visibleLogs.Clear();
    }
}
