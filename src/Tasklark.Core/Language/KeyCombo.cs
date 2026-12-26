namespace Tasklark;

/// <summary>A key with its modifiers, such as Ctrl+Shift+T.</summary>
public sealed record KeyCombo(bool Ctrl, bool Alt, bool Shift, bool Win, string Key)
{
    private static readonly Dictionary<string, ushort> Named = new()
    {
        ["enter"] = 0x0D, ["escape"] = 0x1B, ["tab"] = 0x09, ["space"] = 0x20, ["backspace"] = 0x08, ["delete"] = 0x2E,
        ["insert"] = 0x2D, ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22,
        ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
        ["printscreen"] = 0x2C, ["plus"] = 0xBB, ["minus"] = 0xBD, ["menu"] = 0x5D,
        ["f1"] = 0x70, ["f2"] = 0x71, ["f3"] = 0x72, ["f4"] = 0x73, ["f5"] = 0x74, ["f6"] = 0x75,
        ["f7"] = 0x76, ["f8"] = 0x77, ["f9"] = 0x78, ["f10"] = 0x79, ["f11"] = 0x7A, ["f12"] = 0x7B,
    };

    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["return"] = "enter", ["esc"] = "escape", ["del"] = "delete", ["ins"] = "insert", ["spacebar"] = "space",
        ["space bar"] = "space", ["page up"] = "pageup", ["page down"] = "pagedown", ["pgup"] = "pageup",
        ["pgdn"] = "pagedown", ["left arrow"] = "left", ["right arrow"] = "right", ["up arrow"] = "up",
        ["down arrow"] = "down", ["arrow left"] = "left", ["arrow right"] = "right", ["arrow up"] = "up",
        ["arrow down"] = "down", ["back space"] = "backspace", ["="] = "plus", ["-"] = "minus",
        ["context menu"] = "menu", ["print screen"] = "printscreen",
    };

    public bool HasModifiers => Ctrl || Alt || Win;

    /// <summary>The virtual key; 0 for a character that has to be typed as one, such as "!".</summary>
    public ushort VirtualKey =>
        Named.TryGetValue(Key, out var code) ? code
        : Key.Length == 1 && char.IsAsciiLetterOrDigit(Key[0]) ? char.ToUpperInvariant(Key[0])
        : (ushort)0;

    /// <summary>The name of a virtual key; null for one that can't be part of a shortcut here.</summary>
    public static string? NameOf(ushort code) =>
        code is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A ? ((char)code).ToString().ToLowerInvariant() : Named.FirstOrDefault(n => n.Value == code).Key;

    /// <summary>"ctrl+shift+t", "control c", "alt left arrow", "enter", "7". Null for "save", which is no key.</summary>
    public static KeyCombo? Parse(string? text)
    {
        var said = (text ?? "").Trim().ToLowerInvariant();
        if (said.Length == 0) return null;
        bool ctrl = false, alt = false, shift = false, win = false;
        // "ctrl++" and "ctrl+-" end in the key itself.
        while (true)
        {
            var end = said.IndexOfAny(['+', ' ', '-']);
            if (end <= 0 || end == said.Length - 1) break;
            var head = said[..end];
            if (head is "ctrl" or "control") ctrl = true;
            else if (head is "alt" or "option") alt = true;
            else if (head is "shift") shift = true;
            else if (head is "win" or "windows" or "super") win = true;
            else break;
            said = said[(end + 1)..].TrimStart();
            if (said.StartsWith("+ ", StringComparison.Ordinal)) said = said[2..];
        }
        if (Aliases.TryGetValue(said, out var alias)) said = alias;
        if (said == "+") said = "plus";
        var known = Named.ContainsKey(said)
            || (said.Length == 1 && !char.IsWhiteSpace(said[0]) && !char.IsControl(said[0]));
        return known ? new KeyCombo(ctrl, alt, shift, win, said) : null;
    }

    public string Display
    {
        get
        {
            var parts = new List<string>();
            if (Ctrl) parts.Add("Ctrl");
            if (Alt) parts.Add("Alt");
            if (Shift) parts.Add("Shift");
            if (Win) parts.Add("Win");
            parts.Add(Key switch
            {
                "pageup" => "Page Up", "pagedown" => "Page Down", "plus" => "+", "minus" => "-",
                _ => Key.Length == 1 ? Key.ToUpperInvariant() : char.ToUpperInvariant(Key[0]) + Key[1..],
            });
            return string.Join('+', parts);
        }
    }

    public override string ToString() => Display;
}
