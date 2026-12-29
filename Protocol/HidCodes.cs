using HidForgePro.Models;

namespace HidForgePro.Protocol;

public sealed record HidKeyOption(byte Usage, string Label, string Category);
public sealed record MediaOption(ushort Code, string Label, string ShortLabel);
public sealed record MouseOption(string Label, string ShortLabel, byte Buttons, byte Wheel, byte Modifier);
public sealed record LedModeOption(int Id, string Label);
public sealed record LedColorOption(int Id, string Label, string HexColor);

public static class HidCodes
{
    public const byte ModLCtrl = 0x01;
    public const byte ModLShift = 0x02;
    public const byte ModLAlt = 0x04;
    public const byte ModLWin = 0x08;
    public const byte ModRCtrl = 0x10;
    public const byte ModRShift = 0x20;
    public const byte ModRAlt = 0x40;
    public const byte ModRWin = 0x80;

    public static readonly IReadOnlyList<(byte Bit, string Label)> Modifiers = new[]
    {
        (ModLCtrl, "Ctrl"),
        (ModLShift, "Shift"),
        (ModLAlt, "Alt"),
        (ModLWin, "Win"),
        (ModRCtrl, "RCtrl"),
        (ModRShift, "RShift"),
        (ModRAlt, "RAlt"),
        (ModRWin, "RWin"),
    };

    public static readonly IReadOnlyList<LedModeOption> LedModes = new[]
    {
        new LedModeOption(0, "Mode 0 · Backlight Off"),
        new LedModeOption(1, "Mode 1 · Solid Color"),
        new LedModeOption(2, "Mode 2 · Upwaves (on press)"),
        new LedModeOption(3, "Mode 3 · Downwaves (on press)"),
        new LedModeOption(4, "Mode 4 · Key Flash (on press)"),
        new LedModeOption(5, "Mode 5 · Steady Full White"),
    };

    public static readonly IReadOnlyList<LedColorOption> LedColors = new[]
    {
        new LedColorOption(1, "Red",          "#EF4444"),
        new LedColorOption(2, "Yellow",       "#FACC15"),
        new LedColorOption(3, "Green-Yellow", "#ADFF2F"),
        new LedColorOption(4, "Green",        "#22C55E"),
        new LedColorOption(5, "Cyan",         "#06B6D4"),
        new LedColorOption(6, "Blue",         "#3B82F6"),
        new LedColorOption(7, "Magenta",      "#D946EF"),
    };

    public static readonly IReadOnlyList<MediaOption> MediaOptions = new[]
    {
        new MediaOption(0x00CD, "Play / Pause", "Play"),
        new MediaOption(0x00B7, "Stop", "Stop"),
        new MediaOption(0x00B6, "Previous Track", "Prev"),
        new MediaOption(0x00B5, "Next Track", "Next"),
        new MediaOption(0x00E2, "Mute", "Mute"),
        new MediaOption(0x00E9, "Volume Up", "Vol+"),
        new MediaOption(0x00EA, "Volume Down", "Vol-"),
        new MediaOption(0x006F, "Brightness Up", "Brt+"),
        new MediaOption(0x0070, "Brightness Down", "Brt-"),
        new MediaOption(0x0183, "Media Player", "Player"),
        new MediaOption(0x018A, "Email", "Email"),
        new MediaOption(0x0192, "Calculator", "Calc"),
        new MediaOption(0x0194, "My Computer", "Files"),
        new MediaOption(0x0223, "Browser Home", "Home"),
        new MediaOption(0x0224, "Browser Back", "Back"),
        new MediaOption(0x0225, "Browser Forward", "Fwd"),
        new MediaOption(0x0227, "Browser Refresh", "Refr"),
    };

    public static readonly IReadOnlyList<MouseOption> MouseOptions = new[]
    {
        new MouseOption("Left Click", "L-Click", 0x01, 0x00, 0x00),
        new MouseOption("Right Click", "R-Click", 0x02, 0x00, 0x00),
        new MouseOption("Middle Click", "M-Click", 0x04, 0x00, 0x00),
        new MouseOption("Wheel Up", "Whl Up", 0x00, 0x01, 0x00),
        new MouseOption("Wheel Down", "Whl Dn", 0x00, 0xFF, 0x00),
        new MouseOption("Ctrl + Wheel Up", "Zoom+", 0x00, 0x01, ModLCtrl),
        new MouseOption("Ctrl + Wheel Down", "Zoom-", 0x00, 0xFF, ModLCtrl),
        new MouseOption("Shift + Wheel Up", "H-Scr L", 0x00, 0x01, ModLShift),
        new MouseOption("Shift + Wheel Down", "H-Scr R", 0x00, 0xFF, ModLShift),
        new MouseOption("Alt + Wheel Up", "Alt+WU", 0x00, 0x01, ModLAlt),
        new MouseOption("Alt + Wheel Down", "Alt+WD", 0x00, 0xFF, ModLAlt),
    };

    public static readonly IReadOnlyList<HidKeyOption> KeyOptions = BuildKeyOptions();

    private static readonly Dictionary<byte, string> UsageToLabel = KeyOptions
        .GroupBy(k => k.Usage)
        .ToDictionary(g => g.Key, g => g.First().Label);

    private static readonly Dictionary<char, (byte Mod, byte Usage)> CharToPair = BuildCharMap();
    private static readonly Dictionary<(byte Mod, byte Usage), string> PairToChar = BuildReverseCharMap();

    private static List<HidKeyOption> BuildKeyOptions()
    {
        var list = new List<HidKeyOption>();
        for (byte i = 0; i < 26; i++)
            list.Add(new((byte)(0x04 + i), ((char)('A' + i)).ToString(), "Letters"));

        for (byte i = 1; i <= 9; i++)
            list.Add(new((byte)(0x1D + i), i.ToString(), "Numbers"));
        list.Add(new(0x27, "0", "Numbers"));

        list.AddRange(new HidKeyOption[]
        {
            new(0x28, "Enter", "Editing"),
            new(0x29, "Esc", "Editing"),
            new(0x2A, "Bksp", "Editing"),
            new(0x2B, "Tab", "Editing"),
            new(0x2C, "Space", "Editing"),
            new(0x39, "Caps", "Editing"),
            new(0x65, "Menu", "Editing"),

            new(0x2D, "-", "Symbols"),
            new(0x2E, "=", "Symbols"),
            new(0x2F, "[", "Symbols"),
            new(0x30, "]", "Symbols"),
            new(0x31, "\\", "Symbols"),
            new(0x33, ";", "Symbols"),
            new(0x34, "'", "Symbols"),
            new(0x35, "`", "Symbols"),
            new(0x36, ",", "Symbols"),
            new(0x37, ".", "Symbols"),
            new(0x38, "/", "Symbols"),

            new(0x49, "Ins", "Navigation"),
            new(0x4A, "Home", "Navigation"),
            new(0x4B, "PgUp", "Navigation"),
            new(0x4C, "Del", "Navigation"),
            new(0x4D, "End", "Navigation"),
            new(0x4E, "PgDn", "Navigation"),
            new(0x4F, "Right", "Navigation"),
            new(0x50, "Left", "Navigation"),
            new(0x51, "Down", "Navigation"),
            new(0x52, "Up", "Navigation"),
            new(0x46, "PrtSc", "Navigation"),
            new(0x47, "ScrLk", "Navigation"),
            new(0x48, "Pause", "Navigation"),
        });

        for (int i = 1; i <= 12; i++)
            list.Add(new((byte)(0x39 + i), $"F{i}", "Function"));
        for (int i = 13; i <= 24; i++)
            list.Add(new((byte)(0x67 + i), $"F{i}", "Function"));

        list.AddRange(new HidKeyOption[]
        {
            new(0x53, "NumLk", "Numpad"),
            new(0x54, "Num/", "Numpad"),
            new(0x55, "Num*", "Numpad"),
            new(0x56, "Num-", "Numpad"),
            new(0x57, "Num+", "Numpad"),
            new(0x58, "NumEnt", "Numpad"),
            new(0x59, "Num1", "Numpad"),
            new(0x5A, "Num2", "Numpad"),
            new(0x5B, "Num3", "Numpad"),
            new(0x5C, "Num4", "Numpad"),
            new(0x5D, "Num5", "Numpad"),
            new(0x5E, "Num6", "Numpad"),
            new(0x5F, "Num7", "Numpad"),
            new(0x60, "Num8", "Numpad"),
            new(0x61, "Num9", "Numpad"),
            new(0x62, "Num0", "Numpad"),
            new(0x63, "Num.", "Numpad"),
        });

        return list;
    }

    private static Dictionary<char, (byte Mod, byte Usage)> BuildCharMap()
    {
        var map = new Dictionary<char, (byte Mod, byte Usage)>();
        for (int i = 0; i < 26; i++)
        {
            map[(char)('a' + i)] = (0x00, (byte)(0x04 + i));
            map[(char)('A' + i)] = (ModLShift, (byte)(0x04 + i));
        }
        var digits = "1234567890";
        var shiftedDigits = "!@#$%^&*()";
        for (int i = 0; i < 10; i++)
        {
            byte u = (byte)(0x1E + i);
            map[digits[i]] = (0x00, u);
            map[shiftedDigits[i]] = (ModLShift, u);
        }
        map[' '] = (0x00, 0x2C);
        map['\n'] = (0x00, 0x28);
        map['\t'] = (0x00, 0x2B);
        map['-'] = (0x00, 0x2D); map['_'] = (ModLShift, 0x2D);
        map['='] = (0x00, 0x2E); map['+'] = (ModLShift, 0x2E);
        map['['] = (0x00, 0x2F); map['{'] = (ModLShift, 0x2F);
        map[']'] = (0x00, 0x30); map['}'] = (ModLShift, 0x30);
        map['\\'] = (0x00, 0x31); map['|'] = (ModLShift, 0x31);
        map[';'] = (0x00, 0x33); map[':'] = (ModLShift, 0x33);
        map['\''] = (0x00, 0x34); map['"'] = (ModLShift, 0x34);
        map['`'] = (0x00, 0x35); map['~'] = (ModLShift, 0x35);
        map[','] = (0x00, 0x36); map['<'] = (ModLShift, 0x36);
        map['.'] = (0x00, 0x37); map['>'] = (ModLShift, 0x37);
        map['/'] = (0x00, 0x38); map['?'] = (ModLShift, 0x38);
        return map;
    }

    private static Dictionary<(byte Mod, byte Usage), string> BuildReverseCharMap()
    {
        var map = new Dictionary<(byte Mod, byte Usage), string>();
        foreach (var kv in CharToPair)
        {
            if (kv.Key is '\n' or '\t') continue;
            map[kv.Value] = kv.Key == ' ' ? " " : kv.Key.ToString();
        }
        return map;
    }

    public static List<KeyPair> EncodeText(string text, int maxPairs = 19)
    {
        var result = new List<KeyPair>();
        foreach (var ch in text)
        {
            if (result.Count >= maxPairs) break;
            if (CharToPair.TryGetValue(ch, out var pair))
                result.Add(new KeyPair(pair.Mod, pair.Usage));
        }
        return result;
    }

    public static string ControlNameFromId(byte keyId)
    {
        if (keyId is >= 1 and <= 12) return $"KEY{keyId}";
        if (keyId >= 0x10 && keyId <= 0x18)
        {
            int idx = keyId - 0x10;
            int knob = (idx / 3) + 1;
            string part = (idx % 3) switch
            {
                0 => "Rotate Left",
                1 => "Press",
                _ => "Rotate Right"
            };
            return $"Knob {knob} · {part}";
        }
        return $"ID_{keyId:X2}";
    }

    public static string ShortKeyId(byte keyId) => keyId switch
    {
        >= 1 and <= 12 => $"K{keyId}",
        0x10 => "E1-L", 0x11 => "E1-P", 0x12 => "E1-R",
        0x13 => "E2-L", 0x14 => "E2-P", 0x15 => "E2-R",
        0x16 => "E3-L", 0x17 => "E3-P", 0x18 => "E3-R",
        _ => $"{keyId:X2}"
    };

    public static string FormatKeyPair(KeyPair pair)
    {
        var parts = new List<string>();
        if ((pair.Modifier & ModLCtrl) != 0) parts.Add("Ctrl");
        if ((pair.Modifier & ModLShift) != 0) parts.Add("Shift");
        if ((pair.Modifier & ModLAlt) != 0) parts.Add("Alt");
        if ((pair.Modifier & ModLWin) != 0) parts.Add("Win");
        if ((pair.Modifier & ModRCtrl) != 0) parts.Add("RCtrl");
        if ((pair.Modifier & ModRShift) != 0) parts.Add("RShift");
        if ((pair.Modifier & ModRAlt) != 0) parts.Add("RAlt");
        if ((pair.Modifier & ModRWin) != 0) parts.Add("RWin");

        if (pair.Usage != 0)
            parts.Add(UsageToLabel.TryGetValue(pair.Usage, out var lbl) ? lbl : $"0x{pair.Usage:X2}");

        return parts.Count > 0 ? string.Join("+", parts) : "None";
    }

    public static string FormatSlotSummary(ControlSlot slot, bool compact = false)
    {
        if (slot.IsEmpty) return compact ? "EMPTY" : "Empty";

        if (slot.ActionType == ControlActionType.Multimedia)
        {
            var m = MediaOptions.FirstOrDefault(x => x.Code == slot.MediaCode);
            if (m != null) return compact ? m.ShortLabel : m.Label;
            return $"Media 0x{slot.MediaCode:X4}";
        }

        if (slot.ActionType == ControlActionType.Mouse)
        {
            var m = MouseOptions.FirstOrDefault(x =>
                x.Buttons == slot.MouseButtons &&
                x.Wheel == slot.MouseWheel &&
                x.Modifier == slot.MouseModifier);
            if (m != null) return compact ? m.ShortLabel : m.Label;
            return $"Mouse B{slot.MouseButtons:X2} W{slot.MouseWheel:X2}";
        }

        if (slot.ActionType == ControlActionType.Keyboard)
        {
            if (slot.Keys.Count == 1)
            {
                var txt = FormatKeyPair(slot.Keys[0]);
                return compact ? txt.Replace("Shift+", "Sh+") : txt;
            }

            // Try compact text decode for multi-key macros
            var chars = new List<string>();
            bool allPrintable = true;
            foreach (var kp in slot.Keys)
            {
                if (PairToChar.TryGetValue((kp.Modifier, kp.Usage), out var ch))
                    chars.Add(ch);
                else
                {
                    allPrintable = false;
                    break;
                }
            }
            if (allPrintable && chars.Count > 0)
            {
                var s = string.Concat(chars).TrimEnd();
                if (s.Length == 0) s = "Space";
                if (compact && s.Length > 9) return s[..8] + "…";
                return s;
            }
            return compact ? $"{slot.Keys.Count} keys" : string.Join(" → ", slot.Keys.Select(FormatKeyPair));
        }

        return compact ? "EMPTY" : "Empty";
    }
}
