using System.Text.Json.Serialization;

namespace LunaCapture.Services;

internal readonly record struct CaptureHotkey(uint Key, uint Modifiers)
{
    public const uint Alt = 1, Control = 2, Shift = 4, Windows = 8, PrintScreen = 0x2C;
    public static CaptureHotkey DefaultCapture => new(PrintScreen, 0);
    public static CaptureHotkey DefaultRepeat => new(PrintScreen, Control);
    public static CaptureHotkey NormalizeRepeat(CaptureHotkey repeat, CaptureHotkey capture, CaptureHotkey history)
    {
        if (repeat.IsValid && repeat != capture && repeat != history) return repeat;
        foreach (var key in new[] { DefaultRepeat, new CaptureHotkey(PrintScreen, Control | Shift), new CaptureHotkey(PrintScreen, Control | Alt) })
            if (key != capture && key != history) return key;
        throw new InvalidOperationException();
    }
    public static CaptureHotkey DefaultHistory => new(PrintScreen, Shift);
    [JsonIgnore] public bool IsWindowsSnip => Key == 'S' && Modifiers == (Windows | Shift);
    [JsonIgnore] public bool CanPreferPrintScreen => Key == PrintScreen && Modifiers is 0 or Shift or Control;

    [JsonIgnore]
    public bool IsValid
    {
        get
        {
            if ((Modifiers & ~15u) != 0 || Key == 0x7B) return false; // F12 is reserved by Windows.
            if (Key == PrintScreen || Key is >= 0x70 and <= 0x87) return true;
            return (Modifiers & (Control | Alt | Windows)) != 0 && KeyName != null;
        }
    }

    string? KeyName => Key switch
    {
        >= '0' and <= '9' or >= 'A' and <= 'Z' => ((char)Key).ToString(),
        >= 0x60 and <= 0x69 => $"Num {Key - 0x60}",
        >= 0x70 and <= 0x87 => $"F{Key - 0x6F}",
        PrintScreen => "PrtSc", 0x20 => "Space", 0x09 => "Tab", 0x0D => "Enter",
        0x21 => "Page Up", 0x22 => "Page Down", 0x23 => "End", 0x24 => "Home",
        0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓",
        0x2D => "Insert", 0x2E => "Delete", 0x08 => "Backspace",
        0xBA => ";", 0xBB => "+", 0xBC => ",", 0xBD => "-", 0xBE => ".",
        0xBF => "/", 0xC0 => "`", 0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
        _ => null,
    };

    public override string ToString() =>
        ((Modifiers & Windows) != 0 ? "Win+" : "") + ((Modifiers & Control) != 0 ? "Ctrl+" : "") +
        ((Modifiers & Alt) != 0 ? "Alt+" : "") + ((Modifiers & Shift) != 0 ? "Shift+" : "") +
        (KeyName ?? $"0x{Key:X2}");

    public static (CaptureHotkey Capture, CaptureHotkey History) Normalize(CaptureHotkey capture, CaptureHotkey history)
    {
        if (!capture.IsValid) capture = DefaultCapture;
        if (!history.IsValid) history = DefaultHistory;
        if (capture == history) history = capture == DefaultHistory ? DefaultCapture : DefaultHistory;
        return (capture, history);
    }
}
