using System.Text.Json;
using System.Text.Json.Serialization;
using Tasklark.Win;

namespace Tasklark;

public enum ActingPolicy { AskEachApp, ShowOnly, AllApps, NeverAsk }
public enum ListeningMode { WhileHeld, WakePhrase, Always }

/// <summary>What one agent may do. They take away, and never add to, what agents may do in general.</summary>
public sealed class AgentLimits
{
    public bool OnlyRead { get; set; }
    /// <summary>Empty: any app.</summary>
    public List<string> OnlyApps { get; set; } = [];
    public DateTime? Until { get; set; }

    [JsonIgnore] public bool IsOver => Until is { } until && until < DateTime.Now;
    [JsonIgnore] public string Says => $"The person lets you use only {string.Join(", ", OnlyApps)}.";
    public bool Has(string app) => OnlyApps.Count == 0 || OnlyApps.Any(a => Text.Normalized(a) == Text.Normalized(app));
}

/// <summary>Whether long jobs may go to Claude on the internet.</summary>
public enum BigJobs { AskFirst, GoAhead, Off }

public sealed class Settings
{
    public ActingPolicy Policy { get; set; } = ActingPolicy.AllApps;
    public List<string> AllowedApps { get; set; } = [];
    /// <summary>Never opened, clicked or typed in, whatever the policy.</summary>
    public List<string> BlockedApps { get; set; } = [];
    public bool AskBeforeOpening { get; set; }

    public string AskHotKey { get; set; } = "ctrl+alt+space";
    public string TalkHotKey { get; set; } = "ctrl+shift+space";
    public string StopHotKey { get; set; } = "ctrl+alt+escape";
    public bool HideWhenIdle { get; set; }
    /// <summary>Where the bird sits: the middle of it, on the screen. Null: the lower right corner.</summary>
    public double? BirdX { get; set; }
    public double? BirdY { get; set; }
    /// <summary>Where the panel opens: the middle of its upper edge. Null: at the top of the screen.</summary>
    public double? PanelX { get; set; }
    public double? PanelY { get; set; }
    /// <summary>The list of steps shows as well, not only the last one.</summary>
    public bool ShowSteps { get; set; }

    public bool UseGpu { get; set; } = true;
    public bool KeepModelLoaded { get; set; } = true;

    public bool VoiceOn { get; set; }
    /// <summary>What Tasklark is called by: "Hey Taski, …".</summary>
    public string WakeName { get; set; } = Voice.WakeName.Default;
    public ListeningMode Listening { get; set; } = ListeningMode.WhileHeld;
    public int Microphone { get; set; } = -1;
    /// <summary>A second recognizer listens for Hindi, and for Hindi mixed with English.</summary>
    public bool Hindi { get; set; }
    /// <summary>One more language, by its code, that Whisper listens for. Empty: none, and Whisper only helps with Hindi.</summary>
    public string Language { get; set; } = "";
    public bool SpeakReplies { get; set; }
    /// <summary>While the PC plays a video or music, listening all the time takes only what starts with the name.</summary>
    public bool IgnoreOwnSound { get; set; } = true;

    public bool AgentsOn { get; set; }
    public bool AgentPictures { get; set; }
    public bool AgentsUseMyApps { get; set; }
    /// <summary>An agent's first look into an app is asked about, not only its first step in it.</summary>
    public bool AgentsAskToRead { get; set; } = true;
    public bool SecondOpinion { get; set; } = true;
    public Dictionary<string, AgentLimits> AgentLimits { get; set; } = [];

    public BigJobs BigJobs { get; set; } = BigJobs.AskFirst;
    public string BigJobModel { get; set; } = "claude-opus-5-6";
    public string BigJobEffort { get; set; } = "low";
    /// <summary>Where one job ends at the latest, in dollars as Claude counts them, whatever the account pays.</summary>
    public double BigJobBudget { get; set; } = 5;

    public bool KeepHistory { get; set; } = true;
    /// <summary>What was asked for is kept too, in its own words.</summary>
    public bool KeepRequests { get; set; }
    public int HistoryDays { get; set; } = 30;
    public bool SetupDone { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static string DefaultPath => Path.Combine(Log.Folder, "settings.json");
    private string? _path;

    public event Action? Changed;

    public static Settings Load(string? path = null)
    {
        path ??= DefaultPath;
        Settings settings;
        try { settings = File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new() : new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Settings that cannot be read start over as the careful ones, agents off; the old file is kept.
            Log.Write("settings", "unreadable, starting over: " + e.GetType().Name);
            try { File.Copy(path, path + ".broken", true); } catch (IOException) { }
            settings = new();
        }
        settings._path = path;
        return settings;
    }

    public void Save()
    {
        var path = _path ?? DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var draft = path + ".new";
        File.WriteAllText(draft, JsonSerializer.Serialize(this, Json));
        File.Move(draft, path, true);
        Changed?.Invoke();
    }

    /// <summary>The name an app is remembered by.</summary>
    public static string KeyOf(WindowInfo window) =>
        window.Exe.Length > 0 ? Path.GetFileNameWithoutExtension(window.Exe).ToLowerInvariant() : Text.Normalized(window.AppName);

    public bool IsAllowed(WindowInfo window) => AllowedApps.Contains(KeyOf(window));
    public bool IsBlocked(string app) => BlockedApps.Any(b => b.Equals(app, StringComparison.OrdinalIgnoreCase) || Text.Normalized(b) == Text.Normalized(app));
    public bool IsBlocked(WindowInfo window) => IsBlocked(KeyOf(window)) || IsBlocked(window.AppName);

    public void Allow(WindowInfo window)
    {
        if (IsAllowed(window)) return;
        AllowedApps.Add(KeyOf(window));
        Save();
    }
}

public sealed record HistoryEntry(DateTime Time, string App, string Step, string? Agent, bool Ok)
{
    /// <summary>Why it was not done, or what came of a request.</summary>
    public string? Note { get; init; }
    /// <summary>What was asked for; null for a step.</summary>
    public string? Said { get; init; }
}

/// <summary>What Tasklark did, on this PC only. Text typed into fields is not kept, and what was asked for only when Settings says so.</summary>
public sealed class History(Settings settings, string? path = null)
{
    private readonly string _path = path ?? Path.Combine(Log.Folder, "history.jsonl");
    private readonly Lock _gate = new();

    public void Add(Step step, string app, string? agent, bool ok, string? note = null)
    {
        if (!settings.KeepHistory) return;
        var title = step is Step.Type { Empties: false } type ? $"Type {type.Text.Length} characters" + (type.Into is { } into ? $" in {into.Label}" : "") : step.Title;
        Write(new(DateTime.Now, app, title, agent, ok) { Note = note });
    }

    /// <summary>A request, once it is over: its steps stand before it.</summary>
    public void Asked(string said, Outcome outcome, bool byClaude = false)
    {
        if (!settings.KeepHistory || !settings.KeepRequests) return;
        Write(new(DateTime.Now, "", byClaude ? "Big job" : "Request", byClaude ? "Claude" : null, outcome.Kind is not (OutcomeKind.Failed or OutcomeKind.Stopped)) { Said = said, Note = outcome.Message.Length > 0 ? Text.OneLine(outcome.Message, 200) : null });
    }

    private void Write(HistoryEntry entry)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.AppendAllText(_path, JsonSerializer.Serialize(entry) + "\n");
        }
    }

    public List<HistoryEntry> Read()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return [];
            var oldest = DateTime.Now.AddDays(-settings.HistoryDays);
            var all = File.ReadAllLines(_path).Select(Parse).OfType<HistoryEntry>().ToList();
            var kept = all.Where(e => e.Time >= oldest).ToList();
            if (kept.Count < all.Count) File.WriteAllLines(_path, kept.Select(e => JsonSerializer.Serialize(e)));
            kept.Reverse();
            return kept;
        }
    }

    private static HistoryEntry? Parse(string line)
    {
        try { return JsonSerializer.Deserialize<HistoryEntry>(line); }
        catch (JsonException) { return null; }
    }

    public void Clear() { lock (_gate) File.Delete(_path); }
}
