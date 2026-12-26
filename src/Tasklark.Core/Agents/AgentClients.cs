using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tasklark.Agents;

/// <summary>
/// The coding agents of this PC that Tasklark can put itself on the list of. Each is asked through its own
/// command, or through the file it keeps its list in, and only when the person presses the button for it.
/// </summary>
public sealed class AgentClients(string home, string search, string exe)
{
    public sealed record Client(string Name, bool IsConnected);

    public static AgentClients Here() =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("PATH") ?? "", Environment.ProcessPath ?? "Tasklark.exe");

    private string CursorFile => Path.Combine(home, ".cursor", "mcp.json");

    public List<Client> Found()
    {
        var found = new List<Client>();
        if (Program("claude") is not null) found.Add(new("Claude Code", Lists(Path.Combine(home, ".claude.json"))));
        if (Program("codex") is not null) found.Add(new("Codex", ReadText(Path.Combine(home, ".codex", "config.toml"))?.Contains("[mcp_servers.tasklark]", StringComparison.Ordinal) == true));
        if (Directory.Exists(Path.GetDirectoryName(CursorFile))) found.Add(new("Cursor", Lists(CursorFile)));
        return found;
    }

    /// <summary>Null when it worked, or else what went wrong.</summary>
    public async Task<string?> ConnectAsync(string name) => name switch
    {
        "Claude Code" => await RunAsync("claude", "mcp", "add", "tasklark", "--scope", "user", "--", exe, "--mcp"),
        "Codex" => await RunAsync("codex", "mcp", "add", "tasklark", "--", exe, "--mcp"),
        "Cursor" => AddTo(CursorFile),
        _ => "I don't know that one.",
    };

    private string? Program(string name) =>
        search.Split(';', StringSplitOptions.RemoveEmptyEntries).SelectMany(folder => new[] { ".exe", ".cmd" }.Select(end => Path.Combine(folder.Trim('"'), name + end))).FirstOrDefault(File.Exists);

    private static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool Lists(string path)
    {
        try { return ReadText(path) is { Length: > 0 } text && (JsonNode.Parse(text) as JsonObject)?["mcpServers"] is JsonObject servers && servers.ContainsKey("tasklark"); }
        catch (JsonException) { return false; }
    }

    private async Task<string?> RunAsync(string program, params string[] arguments)
    {
        if (Program(program) is not { } path) return $"{program} is no longer there.";
        var start = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = home };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return $"{program} did not start.";
            var said = process.StandardError.ReadToEndAsync();
            _ = process.StandardOutput.ReadToEndAsync();
            using var late = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await process.WaitForExitAsync(late.Token); }
            catch (OperationCanceledException) { process.Kill(true); return $"{program} did not answer."; }
            return process.ExitCode == 0 ? null : Tasklark.Text.OneLine(await said, 200) is { Length: > 0 } why ? why : $"{program} said no.";
        }
        catch (System.ComponentModel.Win32Exception e) { return e.Message; }
    }

    /// <summary>What else is on the list stays, and the old file is kept beside the new one.</summary>
    private string? AddTo(string path)
    {
        try
        {
            var text = ReadText(path);
            if (string.IsNullOrWhiteSpace(text)) text = "{}";
            if (JsonNode.Parse(text) is not JsonObject all || (all["mcpServers"] ?? new JsonObject()) is not JsonObject servers) return $"I don't understand {path}, so I left it as it is.";
            servers["tasklark"] = new JsonObject { ["command"] = exe, ["args"] = new JsonArray("--mcp") };
            if (all["mcpServers"] is null) all["mcpServers"] = servers;
            if (File.Exists(path)) File.Copy(path, path + ".before-tasklark", true);
            File.WriteAllText(path, all.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            return null;
        }
        catch (JsonException) { return $"I don't understand {path}, so I left it as it is."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }
}
