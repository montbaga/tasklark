using System.Diagnostics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Tasklark.Agents;

/// <summary>
/// How the other apps that can do a big job are started and what they report. Each gets the tools of Tasklark and at
/// most a web search: no files, no command line. An app that can't be held to that has no place here.
/// </summary>
public static partial class HelperApps
{
    public static bool Searches(string id) => id != "kiro";
    /// <summary>It reads the job from a file, not from its input.</summary>
    public static bool TakesFile(string id) => id == "grok";

    public static (string Program, string[] First)? Find(string id, IReadOnlyList<string> folders)
    {
        var (name, script) = id switch { "chatgpt" or "codex" => ("codex", @"@openai\codex\bin\codex.js"), "grok" => ("grok", @"@xai-official\grok\bin\grok"), "kiro" => ("kiro-cli", ""), _ => ("", "") };
        if (name.Length == 0) return null;
        foreach (var folder in folders)
        {
            if (Path.Combine(folder, name + ".exe") is var direct && File.Exists(direct)) return (direct, []);
            // What npm puts there is a script; behind it is one for Node.
            if (script.Length == 0 || !File.Exists(Path.Combine(folder, name + ".cmd"))) continue;
            if (Path.Combine(folder, "node_modules", script) is var behind && File.Exists(behind) && folders.Select(f => Path.Combine(f, "node.exe")).FirstOrDefault(File.Exists) is { } node) return (node, [behind]);
        }
        return null;
    }

    private static readonly JsonSerializerOptions Plainly = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };
    /// <summary>A text in quotes, as both JSON and TOML take it.</summary>
    private static string Quoted(string text) => JsonSerializer.Serialize(text, Plainly);

    public static ProcessStartInfo Start(string id, (string Program, string[] First) app, string exe, string work, string message, string model, string instructions)
    {
        Directory.CreateDirectory(work);
        var start = new ProcessStartInfo(app.Program)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = work, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in app.First.Concat(id switch
        {
            "chatgpt" or "codex" => Codex(exe, work, model, instructions),
            "grok" => Grok(exe, work, message, model, instructions),
            "kiro" => Kiro(exe, work, model, instructions),
            _ => throw new ArgumentException(id),
        })) start.ArgumentList.Add(argument);
        if (id == "grok")
        {
            // The servers and the notes that the person has for coding are not for this.
            foreach (var name in (string[])["GROK_CLAUDE_MCPS_ENABLED", "GROK_CURSOR_MCPS_ENABLED", "GROK_MEMORY"]) start.Environment[name] = "0";
            start.Environment["GROK_DISABLE_AUTOUPDATER"] = "1";
        }
        return start;
    }

    /// <summary>Without one the app takes what the person has chosen there.</summary>
    private static string[] Model(string option, string model) => model.Length > 0 ? [option, model] : [];

    private static IEnumerable<string> Codex(string exe, string work, string model, string instructions)
    {
        var told = Path.Combine(work, "instructions.md");
        File.WriteAllText(told, instructions);
        string[] settings =
        [
            "approval_policy=\"never\"", $"model_instructions_file={Quoted(told)}",
            $"mcp_servers.tasklark.command={Quoted(exe)}", "mcp_servers.tasklark.args=[\"--mcp\"]", "mcp_servers.tasklark.required=true",
            // Tasklark itself asks the person, and that takes as long as it takes.
            "mcp_servers.tasklark.default_tools_approval_mode=\"approve\"", "mcp_servers.tasklark.tool_timeout_sec=3600",
            .. new[] { "shell_tool", "apps", "view_image", "hooks", "plugins", "goals", "memories", "browser_use", "computer_use", "multi_agent", "image_generation" }.Select(f => $"features.{f}=false"),
        ];
        return ["exec", "--json", "--ephemeral", "--ignore-user-config", "--ignore-rules", "--skip-git-repo-check", "--sandbox", "read-only", "--web-search", "live", .. settings.SelectMany(s => new[] { "-c", s }), .. Model("-m", model), "-"];
    }

    private static IEnumerable<string> Grok(string exe, string work, string message, string model, string instructions)
    {
        Directory.CreateDirectory(Path.Combine(work, ".grok"));
        File.WriteAllText(Path.Combine(work, ".grok", "config.toml"), $"[mcp_servers.tasklark]\ncommand = {Quoted(exe)}\nargs = [\"--mcp\"]\ntool_timeout_sec = 3600\n");
        var job = Path.Combine(work, "job.txt");
        File.WriteAllText(job, message);
        return ["--prompt-file", job, "--output-format", "streaming-messages-json", "--no-auto-update", "--no-plan", "--no-subagents", "--trust", "--system-prompt-override", instructions,
            "--tools", "web_search", "--allow", "MCPTool(tasklark__*)", "--deny", "Bash", "--deny", "Edit", "--deny", "Read", "--deny", "Grep", .. Model("-m", model)];
    }

    private static IEnumerable<string> Kiro(string exe, string work, string model, string instructions)
    {
        var agents = Directory.CreateDirectory(Path.Combine(work, ".kiro", "agents")).FullName;
        var agent = new JsonObject
        {
            ["name"] = "tasklark", ["description"] = "Does the big jobs of Tasklark", ["prompt"] = instructions,
            ["mcpServers"] = new JsonObject { ["tasklark"] = new JsonObject { ["command"] = exe, ["args"] = new JsonArray("--mcp"), ["requestTimeout"] = 3_600_000 } },
            ["tools"] = new JsonArray("@tasklark"), ["includeMcpJson"] = false, ["includePowers"] = false,
            ["permissions"] = new JsonObject { ["rules"] = new JsonArray(new JsonObject { ["capability"] = "builtin", ["match"] = new JsonArray("*"), ["effect"] = "deny" }) },
        };
        File.WriteAllText(Path.Combine(agents, "tasklark.json"), agent.ToJsonString(Plainly));
        return ["chat", "--v3", "--no-interactive", "--agent", "tasklark", "--trust-tools=@tasklark", "--require-mcp-startup", .. Model("--model", model)];
    }

    [GeneratedRegex(@"\x1B(?:\[[0-?]*[ -/]*[@-~]|\][^\x07\x1B]*(?:\x07|\x1B\\)|[@-Z\\-_])")]
    private static partial Regex Colours();

    /// <summary>Without the codes that colour a terminal.</summary>
    public static string Bare(string text) => Colours().Replace(text, "");

    /// <summary>What Codex reports line by line, and what Kiro simply writes.</summary>
    public sealed class Report(AiMaker maker)
    {
        private readonly StringBuilder _all = new();
        private string _last = "";

        /// <summary>The answer of one that only writes: what stands after the last empty line.</summary>
        public string Said => BigJob.Plain(maker.Id == "kiro" ? _all.ToString().Replace("\r", "").Trim().Split("\n\n", StringSplitOptions.RemoveEmptyEntries).LastOrDefault() : _last);

        public Outcome? Read(string line, Action<string> says)
        {
            if (maker.Id == "kiro")
            {
                var bare = Bare(line).TrimEnd();
                if (bare.StartsWith("> ", StringComparison.Ordinal)) bare = bare[2..];
                _all.Append(bare).Append('\n');
                if (BigJob.Plain(bare) is { Length: > 0 } words) says(words);
                return null;
            }
            JsonObject? o;
            try { o = JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { return null; }
            var item = o?["item"] as JsonObject ?? [];
            var kind = item["type"]?.ToString();
            switch (o?["type"]?.ToString())
            {
                case "item.started" or "item.completed" when kind == "web_search" && item["query"]?.ToString() is { Length: > 0 } query: says($"Searching the web: {Text.OneLine(query, 120)}"); return null;
                case "item.completed" when kind == "agent_message":
                    _last = item["text"]?.ToString() ?? "";
                    if (BigJob.Plain(_last) is { Length: > 0 } said) says(said);
                    return null;
                case "turn.completed": return new(OutcomeKind.Answered, Said.Length > 0 ? Said : "Done.");
                case "turn.failed":
                    var why = Text.OneLine(o["error"]?["message"]?.ToString() ?? "", 300);
                    Win.Log.Write("big job", $"{maker.AppName}: {why}");
                    return new(OutcomeKind.Failed, BigJob.Explain(why, maker) ?? (why.Length > 0 ? $"{maker.Name} could not go on: {why}" : $"{maker.Name} could not go on. Try again in a while."));
                default: return null;
            }
        }
    }
}
