using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tasklark.Win;

namespace Tasklark.Agents;

/// <summary>
/// The AI apps of this PC that Tasklark can put itself on the list of, and take itself off again. Each is asked through
/// its own command, or through the file it keeps its list in, and only when the person presses the button for it.
/// </summary>
public sealed class AgentClients(string home, string search, string exe, string? appData = null)
{
    /// <summary>`Page`: where to get one that is not here.</summary>
    public sealed record Client(string Name, bool IsHere, bool IsConnected, string Page);

    public static AgentClients Here() =>
        new(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.GetEnvironmentVariable("PATH") ?? "", StorePackage.Command ?? Environment.ProcessPath ?? "Tasklark.exe", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    private string Home(params string[] parts) => Path.Combine([home, .. parts]);
    private string Data(params string[] parts) => Path.Combine([appData ?? Home("AppData", "Roaming"), .. parts]);

    /// <summary>One app: either a command that adds and removes, or a file and the name of the list in it.</summary>
    private sealed record Known(string Name, string Page, Func<bool> IsHere, Func<bool> IsConnected)
    {
        public (string Program, string[] Add, string[] Remove)? Command { get; init; }
        public (string Path, string List)? File { get; init; }
        /// <summary>What it wants to know beside the command.</summary>
        public (string Name, JsonNode Value)[] More { get; init; } = [];
    }

    private Known[] All()
    {
        Known InFile(string name, string page, string path, Func<bool> isHere, string list = "mcpServers", params (string, JsonNode)[] more) =>
            new(name, page, isHere, () => Lists(path, list)) { File = (path, list), More = more };
        bool InToml(string folder) => ReadText(Home(folder, "config.toml"))?.Contains("[mcp_servers.tasklark]", StringComparison.Ordinal) == true;
        return
        [
            new("Claude Code", "https://claude.com/claude-code", () => Program("claude") is not null, () => Lists(Home(".claude.json"), "mcpServers"))
                { Command = ("claude", ["mcp", "add", "tasklark", "--scope", "user", "--", exe, "--mcp"], ["mcp", "remove", "tasklark", "--scope", "user"]) },
            InFile("Claude Desktop", "https://claude.com/download", Data("Claude", "claude_desktop_config.json"), () => Directory.Exists(Data("Claude"))),
            new("Codex", "https://developers.openai.com/codex/cli", () => Program("codex") is not null, () => InToml(".codex"))
                { Command = ("codex", ["mcp", "add", "tasklark", "--", exe, "--mcp"], ["mcp", "remove", "tasklark"]) },
            InFile("Cursor", "https://cursor.com", Home(".cursor", "mcp.json"), () => Directory.Exists(Home(".cursor"))),
            InFile("VS Code", "https://code.visualstudio.com", Data("Code", "User", "mcp.json"), () => Directory.Exists(Data("Code", "User")), "servers", ("type", "stdio")),
            // A question to the person takes longer than the minute it would wait.
            InFile("Antigravity", "https://antigravity.google", Home(".gemini", "config", "mcp_config.json"), () => Program("agy") is not null || Directory.Exists(Home(".gemini", "config")) || Directory.Exists(Home(".gemini", "antigravity")), "mcpServers", ("timeoutSeconds", 3600)),
            InFile("Gemini CLI", "https://geminicli.com", Home(".gemini", "settings.json"), () => Program("gemini") is not null, "mcpServers", ("timeout", 3_600_000)),
            new("Grok Build", "https://x.ai/cli", () => Program("grok") is not null, () => InToml(".grok"))
                { Command = ("grok", ["mcp", "add", "tasklark", "--", exe, "--mcp"], ["mcp", "remove", "tasklark"]) },
            InFile("Kiro", "https://kiro.dev", Home(".kiro", "settings", "mcp.json"), () => Directory.Exists(Home(".kiro")) || Program("kiro-cli") is not null),
        ];
    }

    /// <summary>Every app that Tasklark knows, those on this PC first.</summary>
    public List<Client> Everyone() => [.. All().Select(k => (Known: k, IsHere: k.IsHere())).OrderByDescending(k => k.IsHere).Select(k => new Client(k.Known.Name, k.IsHere, k.IsHere && k.Known.IsConnected(), k.Known.Page))];
    public List<Client> Found() => [.. Everyone().Where(c => c.IsHere)];

    /// <summary>What to put on the list of an app that is not known here.</summary>
    public string Entry => new JsonObject { ["mcpServers"] = new JsonObject { ["tasklark"] = Ours([]) } }.ToJsonString(Plainly);

    private JsonObject Ours((string Name, JsonNode Value)[] more) => new([.. more.Select(m => KeyValuePair.Create(m.Name, (JsonNode?)m.Value.DeepClone())), new("command", exe), new("args", new JsonArray("--mcp"))]);

    /// <summary>Null when it worked, or else what went wrong.</summary>
    public Task<string?> ConnectAsync(string name) => ChangeAsync(name, true);
    public Task<string?> DisconnectAsync(string name) => ChangeAsync(name, false);

    private async Task<string?> ChangeAsync(string name, bool adds)
    {
        if (All().FirstOrDefault(k => k.Name == name) is not { } known) return "I don't know that one.";
        if (known.Command is { } command) return await RunAsync(command.Program, adds ? command.Add : command.Remove);
        return Write(known.File!.Value.Path, known.File.Value.List, adds ? Ours(known.More) : null);
    }

    private string? Program(string name) =>
        search.Split(';', StringSplitOptions.RemoveEmptyEntries).SelectMany(folder => new[] { ".exe", ".cmd" }.Select(end => Path.Combine(folder.Trim('"'), name + end))).FirstOrDefault(File.Exists);

    private static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool Lists(string path, string list)
    {
        try { return ReadText(path) is { Length: > 0 } text && (JsonNode.Parse(text) as JsonObject)?[list] is JsonObject servers && servers.ContainsKey("tasklark"); }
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

    private static readonly JsonSerializerOptions Plainly = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>`ours` null: taken off the list. What else is on it stays, and the old file is kept beside the new one.</summary>
    private static string? Write(string path, string list, JsonObject? ours)
    {
        var strange = $"I don't understand {path}, so I left it as it is. You can add the text below by hand.";
        try
        {
            // One that is there and can't be read must not be taken for an empty one.
            var text = File.Exists(path) ? File.ReadAllText(path) : "";
            if (string.IsNullOrWhiteSpace(text)) text = "{}";
            if (JsonNode.Parse(text) is not JsonObject all || (all[list] ?? new JsonObject()) is not JsonObject servers) return strange;
            if (ours is null) { if (!servers.Remove("tasklark")) return null; }
            else servers["tasklark"] = ours;
            if (all[list] is null) all[list] = servers;
            if (StorePackage.IsOutOfReach(path)) return "The Tasklark from the Microsoft Store can't make a new file for that app. Open its own settings for MCP servers and paste the text below.";
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path)) File.Copy(path, path + ".before-tasklark", true);
            File.WriteAllText(path, all.ToJsonString(Plainly));
            return null;
        }
        catch (JsonException) { return strange; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return e.Message; }
    }
}
