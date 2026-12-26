using System.Text.Json;

namespace Tasklark;

/// <summary>Shortcuts of each app, from keymap.json. A command an app does not have is declined, not guessed.</summary>
public sealed class Keymap
{
    private readonly Dictionary<string, HashSet<string>> _groups = [];
    private readonly Dictionary<string, Dictionary<string, KeyCombo>> _commands = [];

    public static Keymap Default { get; } = Load();

    private static Keymap Load()
    {
        using var stream = typeof(Keymap).Assembly.GetManifestResourceStream("Tasklark.keymap.json")!;
        using var json = JsonDocument.Parse(stream);
        var map = new Keymap();
        foreach (var group in json.RootElement.GetProperty("groups").EnumerateObject())
            map._groups[group.Name] = [.. group.Value.EnumerateArray().Select(v => v.GetString()!)];
        foreach (var app in json.RootElement.GetProperty("commands").EnumerateObject())
            map._commands[app.Name] = app.Value.EnumerateObject().ToDictionary(c => c.Name,
                c => KeyCombo.Parse(c.Value.GetString()) ?? throw new FormatException($"keymap.json: {app.Name}.{c.Name}"));
        return map;
    }

    public bool IsBrowser(string exe) => _groups["browsers"].Contains(Name(exe));

    private static string Name(string exe) => Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();

    public KeyCombo? Find(string exe, string command)
    {
        var name = Name(exe);
        foreach (var key in new[] { name }.Concat(_groups.Where(g => g.Value.Contains(name)).Select(g => g.Key)).Append("*"))
            if (_commands.TryGetValue(key, out var commands) && commands.TryGetValue(command, out var keys)) return keys;
        return null;
    }
}
