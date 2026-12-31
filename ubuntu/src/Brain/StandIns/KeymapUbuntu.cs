using System.Text.Json;
using Tasklark.Win;

namespace Tasklark;

/// <summary>Where apps of Ubuntu want other keys than those of Windows, and the apps that only exist here.</summary>
public sealed partial class Keymap
{
    private void AddUbuntu()
    {
        using var stream = typeof(Keymap).Assembly.GetManifestResourceStream("Tasklark.keymap.ubuntu.json")!;
        using var json = JsonDocument.Parse(stream);
        foreach (var group in json.RootElement.GetProperty("groups").EnumerateObject())
            _groups[group.Name].UnionWith(group.Value.EnumerateArray().Select(v => v.GetString()!));
        foreach (var app in json.RootElement.GetProperty("commands").EnumerateObject())
        {
            var its = _commands.TryGetValue(app.Name, out var known) ? known : _commands[app.Name] = [];
            foreach (var command in app.Value.EnumerateObject())
                its[command.Name] = KeyCombo.Parse(command.Value.GetString()) ?? throw new FormatException($"keymap.ubuntu.json: {app.Name}.{command.Name}");
        }
    }
}
