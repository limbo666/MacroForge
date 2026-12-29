namespace HidForgePro.Models;

public enum ControlActionType : byte
{
    Empty = 0x00,
    Keyboard = 0x01,
    Multimedia = 0x02,
    Mouse = 0x03
}

public enum PadOrientation
{
    Portrait0 = 0,     // Knobs on top, USB on left (user's desk layout)
    Landscape90 = 90,  // Knobs on right, USB on top (factory layout)
    Portrait180 = 180, // Knobs on bottom, USB on right
    Landscape270 = 270 // Knobs on left, USB on bottom
}

public sealed class KeyPair
{
    public byte Modifier { get; set; }
    public byte Usage { get; set; }

    public KeyPair() { }

    public KeyPair(byte modifier, byte usage)
    {
        Modifier = modifier;
        Usage = usage;
    }

    public KeyPair Clone() => new(Modifier, Usage);

    public bool EqualsValue(KeyPair other) => Modifier == other.Modifier && Usage == other.Usage;
}

public sealed class ControlSlot
{
    public byte KeyId { get; set; }
    public string Name { get; set; } = "";
    public int Layer { get; set; }
    public ControlActionType ActionType { get; set; } = ControlActionType.Empty;
    public ushort DelayMs { get; set; }
    public List<KeyPair> Keys { get; set; } = new();

    // Multimedia (ActionType == Multimedia)
    public ushort MediaCode { get; set; }

    // Mouse (ActionType == Mouse)
    public byte MouseButtons { get; set; }
    public byte MouseX { get; set; }
    public byte MouseY { get; set; }
    public byte MouseModifier { get; set; }
    public byte MouseWheel { get; set; }

    // Tracking & UI state
    public bool IsDirty { get; set; }
    public bool IsVerified { get; set; }
    public string LastRawHex { get; set; } = "";

    public bool IsEmpty =>
        ActionType == ControlActionType.Empty ||
        (ActionType == ControlActionType.Keyboard && Keys.Count == 0) ||
        (ActionType == ControlActionType.Multimedia && MediaCode == 0) ||
        (ActionType == ControlActionType.Mouse && MouseButtons == 0 && MouseWheel == 0 && MouseX == 0 && MouseY == 0);

    public bool IsKnob => KeyId >= 0x10;

    public ControlSlot Clone() => new()
    {
        KeyId = KeyId,
        Name = Name,
        Layer = Layer,
        ActionType = ActionType,
        DelayMs = DelayMs,
        Keys = Keys.Select(k => k.Clone()).ToList(),
        MediaCode = MediaCode,
        MouseButtons = MouseButtons,
        MouseX = MouseX,
        MouseY = MouseY,
        MouseModifier = MouseModifier,
        MouseWheel = MouseWheel,
        IsDirty = IsDirty,
        IsVerified = IsVerified,
        LastRawHex = LastRawHex
    };

    public bool SemanticallyEquals(ControlSlot other)
    {
        if (KeyId != other.KeyId || Layer != other.Layer) return false;
        if (IsEmpty && other.IsEmpty) return true;
        if (ActionType != other.ActionType) return false;
        if (DelayMs != other.DelayMs) return false;

        return ActionType switch
        {
            ControlActionType.Keyboard => Keys.Count == other.Keys.Count &&
                Keys.Zip(other.Keys).All(p => p.First.EqualsValue(p.Second)),
            ControlActionType.Multimedia => MediaCode == other.MediaCode,
            ControlActionType.Mouse => MouseButtons == other.MouseButtons &&
                MouseX == other.MouseX && MouseY == other.MouseY &&
                MouseModifier == other.MouseModifier && MouseWheel == other.MouseWheel,
            _ => true
        };
    }
}

public sealed class BankState
{
    public int Layer { get; set; }
    public Dictionary<byte, ControlSlot> Current { get; set; } = new();
    public Dictionary<byte, ControlSlot> Hardware { get; set; } = new();
    public bool LoadedFromDevice { get; set; }
    public int LedMode { get; set; } = 0;
    public int LedColor { get; set; } = 1;

    public int TotalCount => Current.Count;
    public int ModifiedCount => Current.Values.Count(c =>
        Hardware.TryGetValue(c.KeyId, out var hw) ? !c.SemanticallyEquals(hw) : !c.IsEmpty);
    public int VerifiedCount => Current.Values.Count(c => c.IsVerified);
}

public sealed class MacropadDeviceInfo
{
    public ushort VendorId { get; set; }
    public ushort ProductId { get; set; }
    public string SerialNumber { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string DevicePath { get; set; } = "";
    public int KeyCount { get; set; } = 12;
    public int KnobCount { get; set; } = 3;
    public int TotalControls => KeyCount + KnobCount * 3;
    public string DisplayId => $"{VendorId:X4}:{ProductId:X4}";
}

public sealed class LogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Tag { get; set; } = "SYS";
    public string Message { get; set; } = "";
    public string Badge { get; set; } = "";
    public string Accent { get; set; } = "Muted"; // Ok, Info, Warn, Err, Muted
    public bool IsHex { get; set; }

    public string TimeText => $"[{Timestamp:HH:mm:ss.fff}]";
}

public sealed class DiffRow
{
    public string Bank { get; set; } = "";
    public string Control { get; set; } = "";
    public string Status { get; set; } = "";
    public string HardwareValue { get; set; } = "";
    public string PendingValue { get; set; } = "";
    public string DelayChange { get; set; } = "";
}

public sealed class BackupDocument
{
    public int schema_version { get; set; } = 1;
    public string timestamp_utc { get; set; } = "";
    public BackupDeviceMeta device { get; set; } = new();
    public string count_response_hex { get; set; } = "";
    public Dictionary<string, List<BackupControlRecord>> layers { get; set; } = new();
}

public sealed class BackupDeviceMeta
{
    public string vendor_id { get; set; } = "0x1189";
    public string product_id { get; set; } = "0x8840";
    public string serial_number { get; set; } = "";
    public string product_string { get; set; } = "";
    public string manufacturer_string { get; set; } = "";
    public int interface_number { get; set; }
    public string usage_page { get; set; } = "0xFF00";
    public int key_count { get; set; } = 12;
    public int knob_count { get; set; } = 3;
}

public sealed class BackupControlRecord
{
    public int index { get; set; }
    public string control { get; set; } = "";
    public string raw_hex { get; set; } = "";
    public List<byte> bytes { get; set; } = new();
}
