using System.Text.Json;

namespace Tasklark.Win;

/// <summary>
/// Timers, alarms and reminders, kept by Tasklark itself. They ring while it runs; one that came due while it was
/// closed rings at the next start.
/// </summary>
public static class Alarms
{
    public sealed record Alarm(DateTime Due, string Text, bool IsTimer)
    {
        public string Told => IsTimer ? "Time is up." : Text.Length > 0 ? $"Reminder: {Text}" : $"It is {Due:t}.";
    }

    /// <summary>One that rang while Tasklark was closed counts for half a day, not longer.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromHours(12);
    private static readonly Lock _gate = new();
    private static List<Alarm>? _all;
    private static Timer? _timer;

    /// <summary>A timer is over, or it is time. On a thread of its own.</summary>
    public static event Action<Alarm>? Rang;

    /// <summary>Where they are kept. The tests keep theirs somewhere else.</summary>
    public static string File { get; set; } = Path.Combine(Log.Folder, "alarms.json");

    /// <summary>At the start: what is due rings, the rest is waited for.</summary>
    public static void Start()
    {
        lock (_gate) { Load(); Plan(); }
        Check();
    }

    public static StepResult Add(DateTime due, string text, bool isTimer)
    {
        lock (_gate)
        {
            Load();
            _all!.Add(new(due, text, isTimer));
            Save();
            Plan();
        }
        var left = SystemWords.Told(Round(due - DateTime.Now));
        return StepResult.Told(isTimer ? $"Timer set for {left}." : text.Length > 0 ? $"I will remind you {When(due)}: {text}." : $"Alarm set for {When(due)}.");
    }

    public static StepResult CancelAll()
    {
        int count;
        lock (_gate)
        {
            Load();
            count = _all!.Count;
            _all.Clear();
            Save();
            Plan();
        }
        return StepResult.Told(count switch { 0 => "Nothing was set.", 1 => "Cancelled it.", _ => $"Cancelled all {count}." });
    }

    /// <summary>"How much time is left?", "when is my alarm?". Null for other questions.</summary>
    public static string? Answer(string request)
    {
        if (!SystemWords.IsAboutAlarms(request)) return null;
        List<Alarm> all;
        lock (_gate) { Load(); all = [.. _all!.OrderBy(a => a.Due)]; }
        if (all.Count == 0) return "No timer, alarm or reminder is set.";
        return string.Join(" ", all.Select(a => a.IsTimer ? $"Timer: {SystemWords.Told(Round(a.Due - DateTime.Now))} left." : a.Text.Length > 0 ? $"Reminder {When(a.Due)}: {a.Text}." : $"Alarm {When(a.Due)}."));
    }

    private static string When(DateTime due) => due.Date == DateTime.Today ? $"at {due:t}" : due.Date == DateTime.Today.AddDays(1) ? $"at {due:t} tomorrow" : $"on {due:g}";

    /// <summary>To the second only when it is short.</summary>
    private static TimeSpan Round(TimeSpan left) => left < TimeSpan.Zero ? TimeSpan.Zero : TimeSpan.FromSeconds(left.TotalMinutes < 10 ? Math.Round(left.TotalSeconds) : Math.Round(left.TotalMinutes) * 60);

    /// <summary>Once a second while something is set: a timer of the system goes wrong when the PC sleeps.</summary>
    private static void Plan()
    {
        if (_all!.Count == 0) { _timer?.Dispose(); _timer = null; }
        else _timer ??= new Timer(_ => Check(), null, 1000, 1000);
    }

    private static void Check()
    {
        List<Alarm> due;
        lock (_gate)
        {
            if (_all is null) return;
            var now = DateTime.Now;
            due = [.. _all.Where(a => a.Due <= now)];
            if (due.Count == 0) return;
            _all.RemoveAll(due.Contains);
            Save();
            Plan();
            due.RemoveAll(a => now - a.Due > Kept);
        }
        foreach (var alarm in due) Rang?.Invoke(alarm);
    }

    private static void Load()
    {
        if (_all is not null) return;
        try { _all = System.IO.File.Exists(File) ? JsonSerializer.Deserialize<List<Alarm>>(System.IO.File.ReadAllText(File)) ?? [] : []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { _all = []; }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            if (_all!.Count == 0) System.IO.File.Delete(File);
            else System.IO.File.WriteAllText(File, JsonSerializer.Serialize(_all));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("alarms", e.Message); }
    }
}
