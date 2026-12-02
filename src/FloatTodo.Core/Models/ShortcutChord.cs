namespace FloatTodo.Core.Models;

public readonly record struct ShortcutChord(uint Modifiers, uint Key)
{
    public static bool TryParse(string? text, out ShortcutChord chord)
    {
        chord = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.ToUpperInvariant().Split('+', StringSplitOptions.TrimEntries);
        var key = parts[^1];
        if (parts.Length < 2 || key.Length != 1 || !char.IsAsciiLetterOrDigit(key[0])) return false;
        uint modifiers = 0;
        foreach (var part in parts[..^1])
        {
            uint flag = part switch { "ALT" => 1, "CTRL" => 2, "SHIFT" => 4, _ => 0 };
            if (flag == 0 || (modifiers & flag) != 0) return false;
            modifiers |= flag;
        }
        if ((modifiers & 3) == 0) return false;
        chord = new(modifiers, key[0]);
        return true;
    }

    public override string ToString() => ((Modifiers & 2) != 0 ? "Ctrl+" : "")
        + ((Modifiers & 1) != 0 ? "Alt+" : "") + ((Modifiers & 4) != 0 ? "Shift+" : "") + (char)Key;
}
