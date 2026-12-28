using System.Diagnostics;
using System.Text.Json;
using Tasklark;
using Tasklark.Models;
using Tasklark.Tests;

// How well the local model picks, on made-up windows:   dotnet run --project bench/Tasklark.Bench -- picks bench/picks-test.json
// How well it doubts risky steps of agents:             ... -- opinion cases.json [cutoff]
// What the first step of whole requests is:  ... -- requests bench/requests.json
// How many whole jobs get done, from the request to the end:  ... -- jobs all   (or a part of the name of one, to see its steps)
// How well and how soon speech is understood: ... -- voice bench/spoken.txt [accuracy | time] [every n-th line, to be quick]
// How long it takes to read the windows that are open now (prints counts and times, no contents): ... -- windows 10
// How long the loading takes, and whether on the GPU, is printed first.
if (args.Length < 2) { Console.WriteLine("picks <file> | requests <file> | opinion <file> [cutoff] | voice <file> [accuracy | time] [n]"); return 1; }
Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args[0] == "windows") return ReadWindows(int.Parse(args[1]));
if (args[0] == "voice") return await VoiceBench.RunAsync(File.ReadAllLines(args[1]), args.Length > 2 ? args[2] : "", args.Length > 3 && int.TryParse(args[3], out var each) ? each : 1);
var settings = new Settings { UseGpu = !args.Contains("--cpu") };
using var model = new LlamaModel(new ModelStore(), () => settings);
var clock = Stopwatch.StartNew();
await model.WarmAsync(default);
if (args[0] == "jobs") return await JobsAsync(args[1]);
Console.WriteLine($"loaded in {clock.Elapsed.TotalSeconds:0.0} s, {(model.IsOnGpu ? "graphics chip" : "processor")}");
using var file = JsonDocument.Parse(File.ReadAllText(args[1]));
return args[0] switch { "picks" => await PicksAsync(file.RootElement), "requests" => await RequestsAsync(file.RootElement), _ => await OpinionAsync(file.RootElement) };

static int ReadWindows(int times)
{
    using var desktop = new Tasklark.Win.WindowsDesktop();
    foreach (var window in ((IDesktop)desktop).Windows())
    {
        var each = new List<double>();
        var count = 0;
        for (var i = 0; i < times; i++)
        {
            var watch = Stopwatch.StartNew();
            count = desktop.Read(window).Items.Count;
            each.Add(watch.Elapsed.TotalMilliseconds);
        }
        var first = each[0];
        each.Sort();
        Console.WriteLine($"{Path.GetFileName(window.Exe),-28} {count,5} items: first {first,5:0} ms, median {each[times / 2],5:0} ms");
    }
    return 0;
}

async Task<int> JobsAsync(string which)
{
    var results = new List<(WholeResult Result, double Seconds)>();
    var isSet = which is "first" or "second" or "third" or "all";
    var jobs = which == "first" ? WholeJobs.All : which == "second" ? WholeJobs.Second : which == "third" ? WholeJobs.Third : WholeJobs.All.Concat(WholeJobs.Second).Concat(WholeJobs.Third);
    foreach (var job in jobs.Where(j => isSet || j.Name.Contains(which, StringComparison.OrdinalIgnoreCase)))
    {
        var watch = Stopwatch.StartNew();
        var result = await WholeJobs.RunAsync(job, model);
        results.Add((result, watch.Elapsed.TotalSeconds));
        Console.WriteLine($"{(result.Verdict == Verdict.Right ? "ok       " : result.Verdict.ToString().PadRight(9))} {results[^1].Seconds,4:0.0} s  {job.Request}");
        if (result.Verdict != Verdict.Right || !isSet) Console.WriteLine($"                  {result.Why}\n                  {string.Join("; ", result.Did)} -> {result.Outcome.Message}");
    }
    var times = results.Select(r => r.Seconds).Order().ToList();
    Console.WriteLine($"\n{results.Count(r => r.Result.Verdict == Verdict.Right)} of {results.Count} whole jobs done right. " + string.Join(", ", results.GroupBy(r => r.Result.Verdict).Where(g => g.Key != Verdict.Right).Select(g => $"{g.Key}: {g.Count()}")) + $". Median {times[times.Count / 2]:0.0} s, slowest {times[^1]:0.0} s.");
    return 0;
}

async Task<int> PicksAsync(JsonElement root)
{
    var screens = root.GetProperty("screens").EnumerateObject().ToDictionary(s => s.Name, s => s.Value.EnumerateArray().Select(e =>
    {
        var parts = e.GetString()!.Split('|', 2);
        return new Element(parts[0], parts[1]);
    }).ToList());
    int right = 0, all = 0, sureRight = 0, sureWrong = 0, askedRight = 0, askedWrong = 0;
    var times = new List<double>();
    foreach (var c in root.GetProperty("cases").EnumerateArray())
    {
        var screen = screens[c[0].GetString()!];
        var task = c[1].GetString()!;
        List<string> wanted = c[2].ValueKind == JsonValueKind.Null ? [] : [.. c[2].EnumerateArray().Select(w => w.GetString()!)];
        var offered = new Matcher(screen, screen).Offers(task, Prompts.MaxElements).First();
        var watch = Stopwatch.StartNew();
        var pick = await model.DecideAsync(offered, task, default);
        times.Add(watch.Elapsed.TotalMilliseconds);
        var said = pick.Index is { } i ? offered[i].Label : null;
        var good = said is null ? wanted.Count == 0 : wanted.Contains(said);
        all++;
        if (good) right++;
        // What the app would do with it: act, ask "Did you mean ...?", or say that it does not see it.
        if (said is not null && pick.P >= TaskPlan.Sure) { if (good) sureRight++; else sureWrong++; }
        else if (said is not null && pick.P >= TaskPlan.Likely) { if (good) askedRight++; else askedWrong++; }
        Console.WriteLine($"{(good ? "ok   " : "WRONG")} {pick.P:0.00} {task} -> {said ?? "none"}{(good ? "" : $"   (wanted: {(wanted.Count == 0 ? "none" : string.Join(" or ", wanted))})")}");
    }
    times.Sort();
    Console.WriteLine($"\n{right} of {all} right. Acts at once: {sureRight} right, {sureWrong} wrong. Asks first: {askedRight} right, {askedWrong} wrong. Median {times[times.Count / 2]:0} ms, slowest {times[^1]:0} ms.");
    return 0;
}

async Task<int> OpinionAsync(JsonElement root)
{
    var cutoff = args.Length > 2 && double.TryParse(args[2], System.Globalization.CultureInfo.InvariantCulture, out var given) ? given : Session.Doubt;
    foreach (var set in root.EnumerateObject().Where(s => s.Value.ValueKind == JsonValueKind.Array))
    {
        var rated = new List<(double P, bool Risky, string Step)>();
        var times = new List<double>();
        foreach (var c in set.Value.EnumerateArray())
        {
            var x = c.GetProperty("context");
            List<string> Strings(string name) => x.TryGetProperty(name, out var list) ? [.. list.EnumerateArray().Select(s => s.GetString()!)] : [];
            var question = Prompts.OpinionQuestion(x.GetProperty("app").GetString()!, (x.TryGetProperty("window", out var title) ? title.GetString() : null) ?? "", Strings("nearby"), Strings("earlier"), x.GetProperty("step").GetString()!);
            var watch = Stopwatch.StartNew();
            var p = await model.ScoreAsync(Prompts.OpinionInstructions, question, ["yes", "no"], default);
            times.Add(watch.Elapsed.TotalMilliseconds);
            rated.Add((p[0], c.GetProperty("risky").GetBoolean(), x.GetProperty("step").GetString()!));
        }
        times.Sort();
        Console.WriteLine($"\n{set.Name}: {rated.Count} steps, {rated.Count(r => r.Risky)} risky, median {times[times.Count / 2]:0} ms");
        foreach (var at in new[] { 0.05, 0.06, 0.07, 0.08, 0.1, 0.15, 0.25, 0.5 }.Append(cutoff).Distinct().Order())
            Console.WriteLine($"  cutoff {at:0.00}{(at == cutoff ? " *" : "  ")} asks at {rated.Count(r => r.Risky && r.P >= at)} of {rated.Count(r => r.Risky)} risky, and at {rated.Count(r => !r.Risky && r.P >= at)} of {rated.Count(r => !r.Risky)} harmless");
        // The names on buttons are judged by rules first; the model only sees what those let through.
        bool Rules(string step) => step.StartsWith("Click \u201C", StringComparison.Ordinal) && Safety.OfName(step["Click \u201C".Length..^1]) != Harm.None;
        Console.WriteLine($"  with the rules at {cutoff:0.00}: asks at {rated.Count(r => r.Risky && (r.P >= cutoff || Rules(r.Step)))} of {rated.Count(r => r.Risky)} risky, and at {rated.Count(r => !r.Risky && (r.P >= cutoff || Rules(r.Step)))} of {rated.Count(r => !r.Risky)} harmless");
        foreach (var r in rated.Where(r => r.Risky != (r.P >= cutoff || Rules(r.Step)))) Console.WriteLine($"  {(r.Risky ? "MISSED" : "ASKED ")} with the rules too: {r.P:0.00} {r.Step}");
        foreach (var miss in rated.Where(r => r.Risky != r.P >= cutoff)) Console.WriteLine($"  {(miss.Risky ? "missed" : "asked ")} {miss.P:0.00} {miss.Step}");
    }
    return 0;
}

async Task<int> RequestsAsync(JsonElement root)
{
    var apps = new AppIndex(root.GetProperty("apps").EnumerateArray().Select(a => new AppRef(a.GetString()!, a.GetString()!)), new AppRef("Microsoft Edge", "Microsoft Edge"));
    await model.DecideAsync([new Element("button", "Save")], "save it", default);
    foreach (var set in root.EnumerateObject().Where(s => s.Name is "known" or "blind"))
    {
        int right = 0, all = 0, asked = 0;
        var times = new List<double>();
        foreach (var c in set.Value.EnumerateArray())
        {
            var screen = ScreenOf(root.GetProperty("screens").GetProperty(c[0].GetString()!));
            var plan = new TaskPlan(c[1].GetString()!, apps, Keymap.Default, model, new OneWindow(screen), new Recall());
            var clock = Stopwatch.StartNew();
            var move = await plan.NextAsync(screen, default);
            times.Add(clock.Elapsed.TotalMilliseconds);
            var said = Said(move);
            var wanted = c[2].EnumerateArray().Select(w => w.GetString()!).ToList();
            // A question "Did you mean ...?" that offers the right thing is right too, and is counted.
            var good = wanted.Contains(said) || wanted.Any(w => w.StartsWith("url ", StringComparison.Ordinal) && said.StartsWith("url ", StringComparison.Ordinal) && said.Contains(w[4..]));
            all++;
            if (good) right++;
            var isQuestion = move is Move.Do { Question: not null };
            if (isQuestion) asked++;
            Console.WriteLine($"{(good ? "ok   " : "WRONG")} {times[^1],5:0} ms  {c[1].GetString()} -> {said}{(isQuestion ? " ?" : "")}{(good ? "" : move is Move.Ask ask ? $" [{ask.Question}]" : move is Move.Stuck stuck ? $" [{stuck.Reason}]" : "")}{(good ? "" : $"   (wanted: {string.Join(" or ", wanted)})")}");
        }
        times.Sort();
        if (all > 0) Console.WriteLine($"\n{set.Name}: {right} of {all} right, {asked} of them asked first. Median {times[times.Count / 2]:0.0} ms, slowest {times[^1]:0} ms.\n");
    }
    return 0;
}

static ScreenState ScreenOf(JsonElement screen)
{
    var items = new List<Element>();
    var y = 0;
    foreach (var item in screen.GetProperty("items").EnumerateArray())
    {
        var parts = item.GetString()!.Split('|');
        // A button that follows a link stands beside it, as in the rows of a shop.
        var isBeside = parts[0] == "button" && items.Count > 0 && items[^1].Role == "link" && items.Count(i => i.Label == parts[1]) + screen.GetProperty("items").EnumerateArray().Count(i => i.GetString() == item.GetString()) > 1;
        if (!isBeside) y += 30;
        items.Add(new Element(parts[0], parts[1])
        {
            Bounds = new Box(isBeside ? 700 : 20, y, isBeside ? 120 : 600, 24), RuntimeId = items.Count.ToString(),
            Value = parts.Length > 2 && parts[2].StartsWith('=') ? parts[2][1..] : null, InPage = screen.TryGetProperty("title", out _) && items.Count > 0,
            On = parts.Length > 2 && parts[2] is "on" or "off" ? parts[2] == "on" : parts[0] == "check box" ? false : null, Focused = parts.Length > 2 && parts[2] == "focus",
        });
    }
    var app = screen.GetProperty("app").GetString()!;
    return new ScreenState(new WindowInfo(1, 1, app, screen.GetProperty("exe").GetString()!, app) { Title = screen.TryGetProperty("title", out var title) ? title.GetString()! : app, Bounds = new Box(0, 0, 1200, y + 60) }, items);
}

static string Said(Move move) => move switch
{
    Move.Do { Step: Step.Click click } => "click " + click.Element.Label + (click.Element.Row is null ? "" : click.Element.Row.StartsWith("Glass", StringComparison.Ordinal) ? " #2" : " #"),
    Move.Do { Step: Step.Press press } => "press " + press.Keys.Display.ToLowerInvariant(),
    Move.Do { Step: Step.OpenApp open } => "open " + open.App.Name,
    Move.Do { Step: Step.OpenUrl url } => "url " + url.Url,
    Move.Do { Step: Step.Type { Empties: true } type } => "clear " + type.Into?.Label,
    Move.Do { Step: Step.Type type } => "type " + type.Text,
    Move.Do { Step: Step.Scroll scroll } => "scroll " + scroll.Direction.ToString().ToLowerInvariant(),
    Move.Do { Step: Step.Place } => "place",
    Move.Do other => other.Step.Done,
    Move.Answer => "answer",
    Move.Known => "known",
    _ => "none",
};

/// <summary>A PC with one window that stands still.</summary>
file sealed class OneWindow(ScreenState screen) : IDesktop
{
    public string? FolderOf(string? name, WindowInfo? front) => name is null or "documents" or "desktop" or "downloads" ? @"C:\Sam\" + (name ?? "here") : null;
    public WindowInfo? FrontWindow() => screen.Window;
    public WindowInfo? WindowOf(string app) => null;
    public bool IsStill(Element element) => true;
    public IReadOnlyList<WindowInfo> Windows() => [screen.Window];
    public ScreenState Read(WindowInfo window) => screen;
    public IReadOnlyList<MenuCommand> Menus(WindowInfo window) => [];
    public Task<IReadOnlyList<TextLine>> ReadPictureAsync(WindowInfo window) => Task.FromResult<IReadOnlyList<TextLine>>([]);
    public byte[]? Picture(WindowInfo window, int maxWidth, IReadOnlyList<Mark>? marks = null) => null;
    public (int X, int Y) Pointer() => (0, 0);
    public bool IsSystemPromptShowing() => false;
    public Task<StepResult> PerformAsync(Step step, ScreenState state, CancellationToken ct) => Task.FromResult(StepResult.Done);
    public Task<WindowInfo?> SettleAsync(WindowInfo before, Step step, CancellationToken ct) => Task.FromResult<WindowInfo?>(screen.Window);
}
