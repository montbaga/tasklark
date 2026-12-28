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

/// <summary>Whether long jobs may go to the AI that the person chose for them.</summary>
public enum BigJobs { AskFirst, GoAhead, Off }

/// <summary>How the person connected one AI. A key is not in here: Windows keeps it.</summary>
public sealed class AiSetup
{
    public Agents.AiWay Way { get; set; }
    /// <summary>Empty: what the app of that AI takes by itself.</summary>
    public string Model { get; set; } = "";
    /// <summary>Where it answers, for one that is not in the list of Tasklark, or runs on this PC.</summary>
    public string Address { get; set; } = "";
    public Agents.AiForm Form { get; set; }
    /// <summary>What the person, or the program it runs in, calls it.</summary>
    public string Name { get; set; } = "";
    /// <summary>The person disconnected it. Kept for Claude alone, which needs no setup when its app is there.</summary>
    public bool IsOff { get; set; }
}

public sealed class Settings
{
    public ActingPolicy Policy { get; set; } = ActingPolicy.AllApps;
    public List<string> AllowedApps { get; set; } = [];
    /// <summary>Never opened, clicked or typed in, whatever the policy.</summary>
    public List<string> BlockedApps { get; set; } = [];
    public bool AskBeforeOpening { get; set; }
    /// <summary>The app in which the last chat was opened by name: "message Alex" looks there first.</summary>
    public string? ChatApp { get; set; }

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
    /// <summary>While somebody talks to Tasklark, music and videos play softer, so that it hears the end of the sentence.</summary>
    public bool TurnDownSound { get; set; } = true;

    public bool AgentsOn { get; set; }
    public bool AgentPictures { get; set; }
    public bool AgentsUseMyApps { get; set; }
    /// <summary>An agent's first look into an app is asked about, not only its first step in it.</summary>
    public bool AgentsAskToRead { get; set; } = true;
    public bool SecondOpinion { get; set; } = true;
    public Dictionary<string, AgentLimits> AgentLimits { get; set; } = [];

    public BigJobs BigJobs { get; set; } = BigJobs.AskFirst;
    /// <summary>Which AI does the big jobs, by its id in `AiCatalog`. Empty: none, until the person chooses one.</summary>
    public string Ai { get; set; } = Agents.AiCatalog.Claude;
    public Dictionary<string, AiSetup> Ais { get; set; } = [];
    public string BigJobModel { get; set; } = "claude-opus-5-6";
    public string BigJobEffort { get; set; } = "low";
    /// <summary>Where one job ends at the latest, in dollars as Claude Code counts them, whatever the account pays.</summary>
    public double BigJobBudget { get; set; } = 5;

    public bool KeepHistory { get; set; } = true;
    /// <summary>What was asked for is kept too, in its own words.</summary>
    public bool KeepRequests { get; set; }
    public int HistoryDays { get; set; } = 30;
    public bool SetupDone { get; set; }

    /// <summary>Asks GitHub once a day whether there is a new version. It is put in place only when the person says so.</summary>
    public bool LookForUpdates { get; set; } = true;
    /// <summary>When the answer was last that there is none.</summary>
    public DateTime? LookedForUpdates { get; set; }
    /// <summary>The new version that the person was told of.</summary>
    public string ToldUpdate { get; set; } = "";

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

/// <summary>What became of a request, or of a step, in the end.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Fate>))]
public enum Fate
{
    Worked,
    Failed,
    /// <summary>The person broke it off, or said no to a question.</summary>
    Stopped,
    /// <summary>"No, open Edge": it was not what the person meant.</summary>
    Corrected,
    /// <summary>The person had it taken back.</summary>
    Undone,
}

public sealed record HistoryEntry(DateTime Time, string App, string Step, string? Agent, bool Ok)
{
    /// <summary>Why it was not done, or what came of a request.</summary>
    public string? Note { get; init; }
    /// <summary>What was asked for; null for a step.</summary>
    public string? Said { get; init; }
    /// <summary>The same number for a request and all its steps; 0 for what an agent did on its own.</summary>
    public long Run { get; init; }
    /// <summary>Null for a step that nobody took back, and in lines from before there were marks.</summary>
    public Fate? Mark { get; init; }

    [JsonIgnore] public Fate Fate => Mark ?? (Ok ? Fate.Worked : Fate.Failed);
    [JsonIgnore] public string Result => Fate switch
    {
        Fate.Failed => Said is null && Note is not null ? "Not done" : "Didn\u2019t work",
        var fate => fate.ToString(),
    };

    /// <summary>Whether every word of `search`, or its beginning, is in what was asked for, what was done, where, by whom, or what came of it.</summary>
    public bool Has(string search)
    {
        var text = Text.Normalized($"{Said} {Step} {App} {Agent} {Note} {Result}");
        return Text.Words(search).All(w => text.Contains(w, StringComparison.Ordinal));
    }
}

/// <summary>What Tasklark did, on this PC only. Text typed into fields is not kept, and what was asked for only when Settings says so.</summary>
public sealed class History(Settings settings, string? path = null)
{
    private readonly string _path = path ?? Path.Combine(Log.Folder, "history.jsonl");
    private readonly Lock _gate = new();

    public void Add(Step step, string app, string? agent, bool ok, string? note = null, long run = 0)
    {
        if (!settings.KeepHistory) return;
        var title = step switch
        {
            Step.Type { Empties: false } type => $"Type {type.Text.Length} characters" + (type.Into is { } into ? $" in {into.Label}" : ""),
            Step.Edit edit => $"Change text in {edit.In.Label}",
            _ => step.Title,
        };
        Write(new(DateTime.Now, app, title, agent, ok) { Note = note, Run = run });
    }

    /// <summary>A request, once it is over: its steps stand before it. `by` is the AI that did a big job.</summary>
    public void Asked(string said, Outcome outcome, string? by = null, long run = 0)
    {
        if (!settings.KeepHistory || !settings.KeepRequests) return;
        // Not a big job after all, and it is about to be tried on this PC: that is what counts.
        if (outcome is { Kind: OutcomeKind.Stopped, Message: "" }) return;
        var fate = outcome.Kind switch
        {
            OutcomeKind.Done or OutcomeKind.Answered or OutcomeKind.Shown => Fate.Worked,
            OutcomeKind.Stopped => Fate.Stopped,
            _ => Fate.Failed,
        };
        Write(new(DateTime.Now, "", by is null ? "Request" : "Big job", by, fate == Fate.Worked) { Said = said, Note = outcome.Message.Length > 0 ? Text.OneLine(outcome.Message, 200) : null, Run = run, Mark = fate });
    }

    /// <summary>It turned out otherwise: the request, where it is kept, and the last thing that was done for it get this mark.</summary>
    public void Mark(long run, Fate fate)
    {
        if (run == 0 || !settings.KeepHistory) return;
        try
        {
            lock (_gate)
            {
                if (!File.Exists(_path)) return;
                var lines = File.ReadAllLines(_path);
                var (request, step) = (false, false);
                for (var i = lines.Length - 1; i >= 0 && !(request && step); i--)
                {
                    if (Parse(lines[i]) is not { } entry) continue;
                    // The number is the time it began, and nothing before that is part of it.
                    if (entry.Time.Ticks < run) break;
                    if (entry.Run != run || (entry.Said is null ? step || !entry.Ok : request)) continue;
                    if (entry.Said is null) step = true; else request = true;
                    lines[i] = JsonSerializer.Serialize(entry with { Mark = fate });
                }
                if (request || step) Replace(lines);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("history", "no mark: " + e.GetType().Name); }
    }

    /// <summary>All at once, so that a crash half way loses nothing.</summary>
    private void Replace(IEnumerable<string> lines)
    {
        var draft = _path + ".new";
        File.WriteAllLines(draft, lines);
        File.Move(draft, _path, true);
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
            if (kept.Count < all.Count) Replace(kept.Select(e => JsonSerializer.Serialize(e)));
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
