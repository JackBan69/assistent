using System.Windows.Input;
using System.Windows.Interop;

namespace Assistent;

internal readonly record struct HotkeyShortcut(ModifierKeys Modifiers, Key KeyCode)
{
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWindows = 0x0008;

    public static HotkeyShortcut DefaultTopmost { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.T);
    public static HotkeyShortcut DefaultMinimizeRestore { get; } = new(ModifierKeys.Control | ModifierKeys.Alt, Key.M);

    public uint VirtualKey => (uint)KeyInterop.VirtualKeyFromKey(KeyCode);

    public uint NativeModifiers =>
        (Modifiers.HasFlag(ModifierKeys.Alt) ? ModAlt : 0) |
        (Modifiers.HasFlag(ModifierKeys.Control) ? ModControl : 0) |
        (Modifiers.HasFlag(ModifierKeys.Shift) ? ModShift : 0) |
        (Modifiers.HasFlag(ModifierKeys.Windows) ? ModWindows : 0);

    public string ToStorageString() => string.Join("+", GetModifierNames().Append(KeyCode.ToString()));

    public string ToDisplayString() => string.Join("+", GetModifierNames().Append(GetDisplayKeyName()));

    public static bool TryParse(string? value, out HotkeyShortcut shortcut)
    {
        shortcut = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return false;
        }

        var modifiers = ModifierKeys.None;
        foreach (var part in parts[..^1])
        {
            modifiers |= part.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => ModifierKeys.Control,
                "ALT" => ModifierKeys.Alt,
                "SHIFT" => ModifierKeys.Shift,
                "WIN" or "WINDOWS" => ModifierKeys.Windows,
                _ => ModifierKeys.None
            };

            if (!IsModifierName(part))
            {
                return false;
            }
        }

        var keyName = parts[^1];
        Key key;
        if (keyName.Equals("ENTER", StringComparison.OrdinalIgnoreCase))
        {
            key = Key.Return;
        }
        else if (keyName.Length == 1 && char.IsDigit(keyName[0]))
        {
            key = (Key)((int)Key.D0 + (keyName[0] - '0'));
        }
        else if (!Enum.TryParse(keyName, ignoreCase: true, out key))
        {
            return false;
        }

        return TryCreate(modifiers, key, out shortcut);
    }

    public static bool TryCreate(ModifierKeys modifiers, Key key, out HotkeyShortcut shortcut)
    {
        const ModifierKeys allowedModifiers = ModifierKeys.Control | ModifierKeys.Alt |
                                               ModifierKeys.Shift | ModifierKeys.Windows;
        shortcut = default;
        if (modifiers == ModifierKeys.None || (modifiers & ~allowedModifiers) != 0 || IsModifierKey(key))
        {
            return false;
        }

        var candidate = new HotkeyShortcut(modifiers, key);
        if (candidate.VirtualKey == 0)
        {
            return false;
        }

        shortcut = candidate;
        return true;
    }

    private IEnumerable<string> GetModifierNames()
    {
        if (Modifiers.HasFlag(ModifierKeys.Control)) yield return "Ctrl";
        if (Modifiers.HasFlag(ModifierKeys.Alt)) yield return "Alt";
        if (Modifiers.HasFlag(ModifierKeys.Shift)) yield return "Shift";
        if (Modifiers.HasFlag(ModifierKeys.Windows)) yield return "Win";
    }

    private string GetDisplayKeyName()
    {
        if (KeyCode is >= Key.D0 and <= Key.D9)
        {
            return ((int)KeyCode - (int)Key.D0).ToString();
        }

        return KeyCode switch
        {
            Key.Return => "Enter",
            Key.Back => "Backspace",
            Key.Escape => "Esc",
            Key.Space => "Space",
            _ => KeyCode.ToString()
        };
    }

    private static bool IsModifierName(string value) => value.ToUpperInvariant() is
        "CTRL" or "CONTROL" or "ALT" or "SHIFT" or "WIN" or "WINDOWS";

    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None or Key.System;
}
