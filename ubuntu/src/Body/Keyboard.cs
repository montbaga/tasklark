using System.Runtime.InteropServices;

namespace Tasklark.Body;

/// <summary>Where on the keyboard a letter is. That depends on the layout: Z and Y have changed places on a German one.</summary>
public sealed class Keyboard : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct Names { public nint Rules, Model, Layout, Variant, Options; }
    [DllImport("libxkbcommon.so.0")] private static extern nint xkb_context_new(int flags);
    [DllImport("libxkbcommon.so.0")] private static extern void xkb_context_unref(nint context);
    [DllImport("libxkbcommon.so.0")] private static extern nint xkb_keymap_new_from_names(nint context, ref Names names, int flags);
    [DllImport("libxkbcommon.so.0")] private static extern void xkb_keymap_unref(nint keymap);
    [DllImport("libxkbcommon.so.0")] private static extern uint xkb_keymap_min_keycode(nint keymap);
    [DllImport("libxkbcommon.so.0")] private static extern uint xkb_keymap_max_keycode(nint keymap);
    [DllImport("libxkbcommon.so.0")] private static extern uint xkb_keymap_num_levels_for_key(nint keymap, uint key, uint layout);
    [DllImport("libxkbcommon.so.0")] private static extern int xkb_keymap_key_get_syms_by_level(nint keymap, uint key, uint layout, uint level, out nint symbols);
    [DllImport("libxkbcommon.so.0")] private static extern uint xkb_utf32_to_keysym(uint letter);

    public const uint Ctrl = 29, Shift = 42, Alt = 56, Super = 125, AltGr = 100, Enter = 28, Tab = 15;

    // Names of KeyCombo, by the place that every keyboard has for them.
    private static readonly Dictionary<string, uint> Fixed = new()
    {
        ["enter"] = 28, ["escape"] = 1, ["tab"] = 15, ["space"] = 57, ["backspace"] = 14, ["delete"] = 111, ["insert"] = 110, ["home"] = 102, ["end"] = 107, ["pageup"] = 104, ["pagedown"] = 109,
        ["left"] = 105, ["up"] = 103, ["right"] = 106, ["down"] = 108, ["printscreen"] = 99, ["menu"] = 127,
        ["f1"] = 59, ["f2"] = 60, ["f3"] = 61, ["f4"] = 62, ["f5"] = 63, ["f6"] = 64, ["f7"] = 65, ["f8"] = 66, ["f9"] = 67, ["f10"] = 68, ["f11"] = 87, ["f12"] = 88,
    };

    private static readonly Lock Gate = new();
    private static Keyboard? _now;

    /// <summary>`layout`: "xkb:de+nodeadkeys", as the desktop names it.</summary>
    public static Keyboard For(string layout)
    {
        lock (Gate)
        {
            if (_now?._layout == layout) return _now;
            _now?.Dispose();
            return _now = new Keyboard(layout);
        }
    }

    private readonly string _layout;
    private readonly nint _context, _keymap;
    private readonly Dictionary<uint, (uint Code, uint Held)> _places = [];

    private Keyboard(string layout)
    {
        _layout = layout;
        // An input method, as for Chinese, sits on a plain keyboard.
        var parts = (layout.StartsWith("xkb:", StringComparison.Ordinal) ? layout[4..] : "us").Split('+', 2);
        _context = xkb_context_new(0);
        if (_context == 0) return;
        var names = new Names { Layout = Marshal.StringToCoTaskMemUTF8(parts[0]), Variant = Marshal.StringToCoTaskMemUTF8(parts.Length > 1 ? parts[1] : "") };
        try { _keymap = xkb_keymap_new_from_names(_context, ref names, 0); }
        finally { Marshal.FreeCoTaskMem(names.Layout); Marshal.FreeCoTaskMem(names.Variant); }
        if (_keymap == 0) return;
        // The simplest way to each letter: without anything held, then with Shift, with AltGr, with both.
        for (uint level = 0; level < 4; level++)
            for (var key = xkb_keymap_min_keycode(_keymap); key <= xkb_keymap_max_keycode(_keymap); key++)
            {
                // Keys of the number pad depend on Num Lock.
                if (key - 8 is >= 71 and <= 83 or 55 or 96 or 98 || level >= xkb_keymap_num_levels_for_key(_keymap, key, 0)) continue;
                if (xkb_keymap_key_get_syms_by_level(_keymap, key, 0, level, out var symbols) == 1) _places.TryAdd((uint)Marshal.ReadInt32(symbols), (key - 8, level));
            }
    }

    /// <summary>The key and what is held for it: 1 is Shift, 2 is AltGr. Null for a letter that is not on this keyboard.</summary>
    public (uint Code, uint Held)? Of(char letter) => letter switch
    {
        '\n' => (Enter, 0), '\t' => (Tab, 0), ' ' => (57, 0),
        _ => _places.TryGetValue(xkb_utf32_to_keysym(letter), out var place) ? place : null,
    };

    /// <summary>The whole text key by key; null when one of its letters has no key here.</summary>
    public IReadOnlyList<uint>? Keys(string text)
    {
        var all = new List<uint>(text.Length * 2);
        foreach (var letter in text)
        {
            if (letter == '\r') continue;
            if (Of(letter) is not { } key) return null;
            all.Add(key.Code);
            all.Add(key.Held);
        }
        return all;
    }

    /// <summary>What to press for "Ctrl+Shift+T"; null when there is no key for it.</summary>
    public IReadOnlyList<uint>? Keys(KeyCombo combo)
    {
        var (shift, altGr) = (combo.Shift, false);
        if (!Fixed.TryGetValue(combo.Key, out var code))
        {
            if (Of(combo.Key switch { "plus" => '+', "minus" => '-', { Length: 1 } one => one[0], _ => '\0' }) is not { } key) return null;
            (code, shift, altGr) = (key.Code, shift || (key.Held & 1) != 0, (key.Held & 2) != 0);
        }
        List<uint> all = [];
        if (combo.Ctrl) all.Add(Ctrl);
        if (combo.Alt) all.Add(Alt);
        if (combo.Win) all.Add(Super);
        if (shift) all.Add(Shift);
        if (altGr) all.Add(AltGr);
        all.Add(code);
        return all;
    }

    public void Dispose()
    {
        if (_keymap != 0) xkb_keymap_unref(_keymap);
        if (_context != 0) xkb_context_unref(_context);
    }
}
