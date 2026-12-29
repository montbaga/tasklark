using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Tasklark.Agents;
using Tasklark.App.Ui;
using Tasklark.Models;
using Tasklark.Win;

namespace Tasklark.App;

/// <summary>Holds the parts together: what the person asks for goes in here, what happens comes out in the bar.</summary>
public sealed class Host : IPerson, IDisposable
{
    private readonly Application _app;
    private readonly Rings _rings = new();
    private IReadOnlyList<Box> _pointed = [];
    private readonly HotKeys _hotKeys = new();
    private readonly Tray _tray;
    private readonly InputWatch _watch = new();
    private readonly Dispatcher _watcher;
    private readonly DispatcherTimer _idle;
    private Task<AppIndex> _apps;
    private DateTime _appsRead = DateTime.Now;
    private CancellationTokenSource? _stop;
    private SettingsWindow? _settingsWindow;
    private DateTime _lastUse = DateTime.Now;

    public Settings Settings { get; } = Settings.Load();
    public ModelStore Store { get; } = new();
    public LlamaModel Model { get; }
    public WindowsDesktop Desktop { get; }
    public History History { get; }
    public Session Session { get; }
    public AgentServer Agents { get; }
    /// <summary>The AIs that can do big jobs, and the one the person chose.</summary>
    public AiRouter Ai { get; }
    public VoiceControl Voice { get; }
    public Updater Updater { get; }
    public BarWindow Bar { get; }
    public AppIndex Apps => _apps.GetAwaiter().GetResult();
    public IReadOnlyCollection<string> TakenHotKeys => _hotKeys.Taken;

    public Host(Application app)
    {
        _app = app;
        _apps = Task.Run(AppCatalog.Load);
        Model = new LlamaModel(Store, () => Settings);
        Desktop = new WindowsDesktop();
        History = new History(Settings);
        Session = new Session(Desktop, Model, () => _apps.GetAwaiter().GetResult(), Keymap.Default, Settings, this, History);
        Agents = new AgentServer(Desktop, Session, () => _apps.GetAwaiter().GetResult(), Settings);
        Ai = new AiRouter(Install.ForAgents, Log.Folder, Settings, WindowsKeys.Here(), () => Agents.Lend());
        Agents.IsOwn = Ai.Owns;
        Agents.OwnName = () => Ai.Name;
        Voice = new VoiceControl(this);
        Updater = new Updater(this);
        Bar = new BarWindow(this);
        _rings.Gone += () => Bar.GiveWay([]);
        _tray = new Tray(this);

        // Windows drops a hook that answers late, so it gets a thread where nothing else happens.
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() => { ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run(); }) { IsBackground = true, Name = "input" };
        thread.Start();
        _watcher = ready.Task.GetAwaiter().GetResult();
        _watch.Escaped += () => _app.Dispatcher.BeginInvoke(() => { if (Session.IsRunning) Stop(); });
        _watch.TookOver += () => _app.Dispatcher.BeginInvoke(OnTakeover, DispatcherPriority.Background);

        Desktop.StepAside = () => _app.Dispatcher.Invoke(Bar.StepAside);
        Session.HasHelp = () => _isSure && CanDoBig;
        Session.MayLookUp = () => _isSure;
        // Where the words alone did not settle it, the AI for big jobs may well be next.
        Model.Asked += () => { if (_stop is not null) _ = Task.Run(Ready); };
        Session.Happened += e => _app.Dispatcher.BeginInvoke(() => OnSession(e));
        Model.StateChanged += () => _app.Dispatcher.BeginInvoke(() => { Bar.ShowModel(); _settingsWindow?.Refresh(); });
        Agents.AgentsChanged += () => _app.Dispatcher.BeginInvoke(() => _settingsWindow?.Refresh());
        Settings.Changed += () => _app.Dispatcher.BeginInvoke(Apply);
        _idle = new DispatcherTimer(TimeSpan.FromMinutes(1), DispatcherPriority.Background, (_, _) => WhenIdle(), app.Dispatcher);
    }

    /// <summary>`isNew`: it just took the place of an older one; false when a newer one could not take its place.</summary>
    public void Start(bool quiet, bool? isNew = null)
    {
        Apply();
        Agents.Start();
        Bar.Start();
        Ducker.Recover();
        Alarms.Rang += alarm => _app.Dispatcher.BeginInvoke(() => Ring(alarm));
        Alarms.Start();
        if (!Settings.SetupDone && !quiet) OpenSettings("Welcome");
        else if (isNew is { } worked) Bar.Say(worked ? $"I am on version {Updater.Updates.Now.ToString(3)} now." : $"The update failed. I am still on {Updater.Updates.Now.ToString(3)}.");
        Log.Write("app", $"started, version {typeof(Host).Assembly.GetName().Version?.ToString(3)}, model={Model.IsInstalled}, voice={Store.HasGroup("voice")}");
    }

    private void Apply()
    {
        _hotKeys.Set([(Settings.AskHotKey, Ask), (Settings.TalkHotKey, () => Voice.HoldToTalk(Settings.TalkHotKey)), (Settings.StopHotKey, Stop)]);
        Voice.Apply();
        Bar.Apply();
        _settingsWindow?.Refresh();
    }

    // Requests ---------------------------------------------------------------------------

    /// <summary>The hotkey: the bar comes to the front, ready to type in; pressed again it goes back.</summary>
    public void Ask()
    {
        // "Click this" means what the mouse was on before it went to the bar.
        if (Native.GetCursorPos(out var at)) Desktop.LastPointer = (at.X, at.Y);
        if (DateTime.Now - _appsRead > TimeSpan.FromMinutes(5)) (_apps, _appsRead) = (Refreshed(_apps), DateTime.Now);
        Bar.ToggleTyping();
        Warm();
    }

    /// <summary>The old list serves until the new one is there.</summary>
    private static async Task<AppIndex> Refreshed(Task<AppIndex> old)
    {
        var fresh = Task.Run(AppCatalog.Load);
        return await Task.WhenAny(fresh, Task.Delay(2500)) == fresh ? await fresh : await old;
    }

    public void Warm()
    {
        _lastUse = DateTime.Now;
        if (!Model.IsInstalled || Model.IsLoaded) return;
        _ = Task.Run(async () =>
        {
            try { await Model.WarmAsync(default); }
            catch (ModelUnavailableException e) { Log.Write("model", e.Message); }
        });
    }

    /// <summary>`isSure`: it was typed, or said to Tasklark by its name. What it only overheard never goes to the internet.</summary>
    public void Run(string request, bool isSure = true) { _isSure = isSure; Run(request, isBig: false, isSure); }

    private volatile bool _isSure = true, _isDone;
    private string? _topic;
    private string? _next, _then;

    /// <summary>What to do after what is being done, if that works out.</summary>
    public void Then(string request)
    {
        if (_stop is null) Run(request, _isSure);
        else _then = _then is null ? request : _then + ", then " + request;
    }

    /// <summary>Breaks off what is being done, and does this.</summary>
    public void Instead(string request)
    {
        if (_stop is null) { Run(request); return; }
        _next = request;
        Stop();
    }

    /// <summary>"Taski, no…": it stops, and what is asked for next is what was meant.</summary>
    public void No()
    {
        _saidNo = DateTime.Now;
        Stop();
    }

    private DateTime _saidNo;

    /// <summary>What was asked for last, for "do that again". Only in memory.</summary>
    private string _again = "";

    /// <summary>From the history: the settings go out of the way, and the window below them is worked in.</summary>
    public void RunAgain(string request, bool isBig)
    {
        if (_stop is not null) { Bar.Say("One moment, I am still busy."); return; }
        _settingsWindow?.Hide();
        if (Desktop.FrontWindow() is { } window) WindowsDesktop.Activate(window.Handle);
        Run(isBig ? AsBig(request) : request);
    }

    private static string AsBig(string request) => BigWork.Named(request) is null ? "big job: " + request : request;

    /// <summary>The small planner gave up, and the AI for big jobs takes over at once, or Tasklark asks whether it may.</summary>
    public bool WillPassOn(Outcome outcome) => outcome.CanPassOn && _isSure && CanDoBig && !BigWork.IsScrap(_small);

    /// <summary>What is done on this PC now, or was done last.</summary>
    private string _small = "";

    /// <summary>What just failed here goes to the AI for big jobs.</summary>
    public void RunLastBig() { if (_last.Length > 0) Run(_last, isBig: true, isSure: true); }

    private void Run(string request, bool isBig, bool isSure)
    {
        var said = Voice.Name.Without(request.Trim());
        var corrects = DateTime.Now - _saidNo < TimeSpan.FromSeconds(20);
        if (Corrections.Begins(said) is { } meant)
        {
            // The AI asked, and "no, the blue one" is the answer: nothing went wrong, and the "no" is part of it.
            corrects |= Open is null or BrokenOff;
            if (Open is null || Grammar.Parse(meant) is not null) said = meant;
        }
        request = Hindi.InEnglish(said, Apps) ?? said;
        if (request.Length == 0 || (Session.IsRunning && _stop is not null)) return;
        // In a moment another version is here, and would find it half done.
        if (Updater.Updates.State == UpdateState.Placing) { Bar.Say("One moment, I am changing to the new version."); return; }
        if (!isBig && UpdateWords.Asked(request, Voice.Name) is { } about) { Updater.Answer(about, isSure); return; }
        if (!isBig && AiWords.Asked(request) is { } ai) { Answer(ai); return; }
        if (Grammar.Parse(request) is [Command.Repeat { All: true }])
        {
            if (_again.Length == 0) { Bar.Say("I have done nothing yet that I could do again."); return; }
            request = _again;
        }
        else request = Topic.Named(request, ref _topic);
        _again = isBig ? AsBig(request) : request;
        _saidNo = default;
        _lastUse = DateTime.Now;
        // Whoever asks for something needs no welcome any more.
        if (!Settings.SetupDone) { Settings.SetupDone = true; Settings.Save(); }
        // What no phrase table knows is put into English first; a question is answered in the words it was asked in.
        var isHindi = Hindi.Is(request);
        var isForeign = !isBig && (isHindi && !Hindi.IsQuestion(request) || Foreign.Is(request));
        var job = isBig ? (request, Sure.Said, Settings.Ai) : isForeign ? null : JobIn(request);
        if (job is { Text: "" }) { Bar.Say("What is the big job? Say it after \u201Cbig job\u201D."); return; }
        var stop = _stop = new CancellationTokenSource();
        _isDone = false;
        _ = Task.Run(async () =>
        {
            try
            {
                if (corrects) Session.Correct();
                if (isForeign)
                {
                    Session.Tell("Working\u2026");
                    request = isHindi ? await Hindi.InEnglishAsync(request, Model, stop.Token) : await Foreign.InEnglishAsync(request, Foreign.NameOf(Settings.Language), Settings.WakeName, Model, stop.Token);
                    if (request.Length == 0) { await _app.Dispatcher.InvokeAsync(() => Bar.Say("I did not understand that.")); return; }
                    if (UpdateWords.Asked(request, Voice.Name) is { } ask) { await _app.Dispatcher.InvokeAsync(() => Updater.Answer(ask, isSure)); return; }
                    job = await _app.Dispatcher.InvokeAsync(() => JobIn(request));
                }
                if (!isBig && (Clock.Answer(request, DateTime.Now) ?? PcState.Answer(request) ?? PcState.Storage(request) ?? Alarms.Answer(request) ?? SmallTalk.Answer(request, Settings.WakeName)) is { } time) await Session.JobAsync(request, _ => Task.FromResult(new Outcome(OutcomeKind.Answered, time)), stop.Token, by: null);
                else if (job is not { } big || !await BigAsync(big.Text, big.Sure, big.Who, stop.Token)) await SmallAsync(request, stop.Token);
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (ReferenceEquals(_stop, stop)) _stop = null;
                _ = _app.Dispatcher.BeginInvoke(() =>
                {
                    Voice.StayAwake();
                    var (next, then) = (_next, _then);
                    _next = _then = null;
                    if (next is not null) Run(next);
                    else if (then is not null && _isDone) Run(then, _isSure);
                });
            }
        });
    }

    private async Task SmallAsync(string request, CancellationToken ct)
    {
        _small = request;
        var outcome = await Session.RunAsync(request, ct);
        _last = request;
        _isDone = outcome.Kind == OutcomeKind.Done;
        _failed = outcome.Kind == OutcomeKind.Failed ? (request, DateTime.Now) : null;
        _before = outcome.Kind == OutcomeKind.Failed ? (new BigJob.Before(request, "Tasklark's small planner on this PC tried it first and stopped: " + outcome.Message), DateTime.Now) : null;
        if (WillPassOn(outcome)) await BigAsync(request, Sure.Failed, Settings.Ai, ct);
    }

    // Big jobs -----------------------------------------------------------------------------

    /// <summary>Why this is a big job: the person said so, it goes on with the last one, it looks big, or the small planner gave up.</summary>
    private enum Sure { Said, Answers, Looks, Failed }

    private const string BrokenOff = "The person broke it off half way, to say what comes next.";
    private string _last = "", _by = "";
    /// <summary>The AI that does the job runs on this PC.</summary>
    public bool IsJobHere { get; private set; }
    private (BigJob.Before What, DateTime At)? _before;
    /// <summary>What the AI asked last, or that it was broken off; null when it waits for nothing.</summary>
    private string? Open => _before is { } before && DateTime.Now - before.At < TimeSpan.FromMinutes(5) && (before.What.Answer.TrimEnd().EndsWith('?') || before.What.Answer == BrokenOff) ? before.What.Answer : null;
    /// <summary>What the AI made last, and where: small requests in between do not end that.</summary>
    private (BigJob.Before What, nint Window, DateTime At)? _made;

    /// <summary>What the small planner just gave up on: "big job" and no more is about that. Empty when there is none.</summary>
    private string LastFailed => _failed is { } failed && DateTime.Now - failed.At < TimeSpan.FromMinutes(2) ? failed.Request : "";
    private (string Request, DateTime At)? _failed;

    /// <summary>"Big job", and nothing yet that it could be.</summary>
    public bool NeedsTheJob(string request) => BigWork.Named(request) is "" && LastFailed.Length == 0;

    public bool CanDoBig => Settings.BigJobs != BigJobs.Off && Settings.Policy != ActingPolicy.ShowOnly && Ai.IsThere;

    /// <summary>The big job in a request; null for one that is done on this PC.</summary>
    private (string Text, Sure Sure, string Who)? JobIn(string request)
    {
        if (BigWork.Named(request) is { } named) return (named.Length == 0 ? LastFailed : BigWork.MeansTheLast(named) ? _last : named, Sure.Said, BigWork.Who(request)?.Id ?? Settings.Ai);
        if (!CanDoBig) return null;
        // "The second one" right after the AI asked which: a plain command is one all the same.
        if (_isSure && Open is not null && BigWork.Answers(request)) return (request, Sure.Answers, _by);
        // What the AI just made is still in front, and this is about it.
        if (_isSure && _made is { } made && DateTime.Now - made.At < TimeSpan.FromMinutes(5) && BigWork.GoesOn(request) && Grammar.Parse(request) is null && Desktop.FrontWindow()?.Handle == made.Window) return (request, Sure.Answers, _by);
        return _isSure && BigWork.Looks(request) ? (request, Sure.Looks, Settings.Ai) : null;
    }

    /// <summary>The AI for big jobs gets ready, so that a job that comes to it need not wait for that.</summary>
    private void Ready()
    {
        if (_isSure && CanDoBig && !Ai.IsHere(Settings.Ai)) Ai.Prepare(Settings.Ai, Settings.Policy != ActingPolicy.NeverAsk);
    }

    /// <summary>False when the person would rather have it tried on this PC.</summary>
    private async Task<bool> BigAsync(string job, Sure sure, string who, CancellationToken ct)
    {
        // What answers a question goes to the one that asked, unless it is gone.
        if (sure == Sure.Answers && Ai.ProblemOf(who) is not null) who = Settings.Ai;
        var name = Ai.NameOf(who);
        IsJobHere = Ai.IsHere(who);
        var here = false;
        var outcome = await Session.JobAsync(job, async stop =>
        {
            if (Settings.BigJobs == BigJobs.Off) return new(OutcomeKind.Failed, "Big jobs are switched off. You can change that in Settings, Big jobs.");
            if (Ai.ProblemOf(who) is { } problem) return new(OutcomeKind.Failed, problem);
            if (Settings.Policy == ActingPolicy.ShowOnly) return new(OutcomeKind.Failed, "Settings says that I only show things, and a big job needs more. You can change that in Settings, Actions.");
            // Whoever says "big job" has said yes already.
            if (Settings.BigJobs == BigJobs.AskFirst && Settings.Policy != ActingPolicy.NeverAsk && sure is Sure.Looks or Sure.Failed)
            {
                var answer = await _app.Dispatcher.InvokeAsync(() => Bar.AskAsync(sure == Sure.Failed ? $"I can't do that alone. Let {name} do it?" : $"Let {name} do this?", $"It {(IsJobHere ? "thinks on this PC" : "thinks on the internet")}, and sees the windows it works in. I ask this only once.", true, stop,
                    ("Yes", "always"), ("Just this time", "yes"), ("No", "no"))).Task.Unwrap();
                if (answer == "always") { Settings.BigJobs = BigJobs.GoAhead; Settings.Save(); }
                else if (answer != "yes")
                {
                    here = sure == Sure.Looks;
                    // Not to be asked a second time when the small planner fails.
                    if (here) _isSure = false;
                    return new(OutcomeKind.Stopped, here ? "" : "All right, I left it.");
                }
            }
            Session.Tell("Thinking about it\u2026");
            var before = _before is { } b && DateTime.Now - b.At < TimeSpan.FromMinutes(15) ? b.What : sure == Sure.Answers ? _made?.What : null;
            var open = Desktop.Windows().Where(w => !Safety.IsPasswordApp(w)).Select(w => w.AppName).ToList();
            var front = Desktop.FrontWindow() is { } window && !Safety.IsPasswordApp(window) ? window.AppName : null;
            var shows = Agents.Begin(sure == Sure.Answers || BigWork.IsHere(job));
            return await Ai.RunAsync(who, BigJob.Message(Hindi.Original(job) is { } said && said != job ? $"{said}\n(In English, put roughly: {job})" : job, before, front, open, BigJob.ForDocuments(Apps.Names), DateTime.Now, shows), Settings.Policy != ActingPolicy.NeverAsk, Session.Tell, stop);
        }, ct, name);
        if (here) return false;
        (_last, _by, _failed) = (job, who, null);
        _made = outcome.Kind == OutcomeKind.Answered && Desktop.FrontWindow() is { } last ? (new BigJob.Before(job, outcome.Message), last.Handle, DateTime.Now) : null;
        _before = outcome.Kind == OutcomeKind.Answered ? (new BigJob.Before(job, outcome.Message), DateTime.Now)
            : outcome.Kind == OutcomeKind.Stopped && _next is not null ? (new BigJob.Before(job, BrokenOff), DateTime.Now) : null;
        // One big job is often followed by the next.
        if (outcome.Kind != OutcomeKind.Failed) Ready();
        return true;
    }

    /// <summary>Something about the AIs themselves: which one is used, or another one from now on.</summary>
    private void Answer(AiAsk ask)
    {
        switch (ask)
        {
            case AiAsk.Which: Bar.Say(Ai.ProblemOf(Settings.Ai) ?? $"{Tasklark.Text.Capital(Ai.NameOf(Settings.Ai))} does the big jobs. The small ones are done on this PC."); break;
            case AiAsk.Use { Maker: var maker } when Ai.ProblemOf(maker.Id) is null: Ai.Use(maker.Id); Bar.Say($"{Tasklark.Text.Capital(Ai.NameOf(maker.Id))} does the big jobs from now on."); break;
            case AiAsk.Use { Maker: var maker }: OpenAi(maker.Id); Bar.Say($"Connect {Ai.NameOf(maker.Id)} here first."); break;
            case AiAsk.Show { Maker: var maker }: OpenAi(maker?.Id); break;
        }
    }

    private void OpenAi(string? id)
    {
        OpenSettings("AI");
        _settingsWindow?.ShowAi(id);
    }

    /// <summary>A timer is up: it rings for a minute, or until "stop".</summary>
    private void Ring(Alarms.Alarm alarm)
    {
        Bar.Tell(alarm.Told);
        _tray.Show(alarm.Told);
        Voice.Ring();
    }

    /// <summary>Something is being done, or is about to be.</summary>
    public bool IsBusy => _stop is not null || Session.IsRunning || Voice.WaitsForWords || Voice.IsRinging || _settingsWindow?.Gets == true;

    /// <summary>There is a new version, or it is on its way.</summary>
    public void ShowUpdate()
    {
        Bar.ShowUpdate();
        _tray.ShowUpdate(Updater.Updates.New?.Name);
        _settingsWindow?.Refresh();
    }

    public void Stop()
    {
        if (_stop is null) Updater.Stop();
        _stop?.Cancel();
        Agents.StopStep();
        Voice.Quiet();
    }

    private void OnTakeover()
    {
        // The keys of our own shortcuts, and answers to a question, are not somebody taking over.
        if (!Session.IsRunning || Session.IsPaused || Bar.IsAsking || Bar.IsTyping || _hotKeys.PressedJustNow) return;
        Session.Pause();
    }

    private void OnSession(SessionEvent e)
    {
        switch (e)
        {
            case SessionEvent.Started: _pointed = []; _watcher.BeginInvoke(_watch.Start); break;
            case SessionEvent.Proposed { Step: Step.Point point }:
                _pointed = [.. point.Others.Prepend(point.Element).Select(o => o.Bounds)];
                _rings.Show([.. point.Others.Prepend(point.Element).Select(o => (o.Bounds, o.Label))], 5000);
                break;
            case SessionEvent.Proposed { Step: { Target: { } target } }: _rings.Show([(target.Bounds, target.Label)], 1100); break;
            case SessionEvent.Proposed { Step: Step.ClickPoint at }: _rings.Show([(new Box(at.X - 30, at.Y - 14, 60, 28), at.Name)], 1100); break;
            case SessionEvent.Ended ended:
                _watcher.BeginInvoke(_watch.Stop);
                if (ended.Outcome.Kind == OutcomeKind.Shown)
                {
                    _rings.Stay();
                    // Once the card has its size, and only for what is shown: a question has to stay readable.
                    if (_pointed.Count > 0) _app.Dispatcher.BeginInvoke(() => Bar.GiveWay(_pointed), DispatcherPriority.Background);
                }
                Voice.Speak(ended.Outcome);
                Updater.Tell();
                break;
        }
        Bar.OnSession(e);
    }

    public async void Undo()
    {
        var done = await Task.Run(() => Session.UndoAsync(default));
        Bar.Say(done ? "Taken back." : "There is nothing I can take back.");
    }

    // Questions ----------------------------------------------------------------------------

    public async Task<AppAnswer> AllowAppAsync(WindowInfo app, Step step, string? agent, CancellationToken ct)
    {
        if (agent is not null && Session.IsJob)
        {
            var said = await _app.Dispatcher.InvokeAsync(() => Bar.AskAsync($"May {agent} work in {app.AppName}?", "It sees what the window shows. Sending, deleting and buying are asked about each time.", true, ct,
                ("Yes", "once"), ("Always", "always"), ("No", "no"))).Task.Unwrap();
            return said switch { "once" => AppAnswer.Once, "always" => AppAnswer.Always, _ => AppAnswer.No };
        }
        var question = step is Step.Look ? $"May {agent} read {app.AppName}?" : agent is null ? $"May I work in {app.AppName}?" : $"May {agent} work in {app.AppName}?";
        // An agent is let in by the person only, as for a risky step.
        AsksForAgent = agent is not null;
        var answer = await _app.Dispatcher.InvokeAsync(() => Bar.AskAsync(question, step is Step.Look ? "What the window shows goes to the agent, and to the company that runs it." : step.Title, agent is not null, ct,
            agent is null ? [("Yes", "once"), ("Always", "always"), ("Just show me", "show"), ("No", "no")] : [("Yes", "once"), ("No", "no")])).Task.Unwrap();
        return answer switch { "once" or "yes" => AppAnswer.Once, "always" => AppAnswer.Always, "show" => AppAnswer.JustShow, _ => AppAnswer.No };
    }

    public async Task<bool> ConfirmAsync(string question, Step step, WindowInfo app, Harm harm, string? agent, CancellationToken ct)
    {
        var risky = harm != Harm.None;
        var detail = agent is null ? $"In {app.AppName}" : $"{Tasklark.Text.Capital(agent)} asks for this, in {app.AppName}";
        if (risky) detail = $"{Safety.Why(harm)} {detail}";
        if (agent is not null && Session.IsJob && step is Step.ClickPoint && harm == Harm.Unknown) detail = $"This app does not tell what its buttons do, so {agent} goes by what it sees. Your yes counts for this whole job; please watch.";
        if (step is Step.OpenUrl url) detail += $": {Tasklark.Text.OneLine(url.Url, 200)}";
        AsksForAgent = agent is not null && !Session.IsJob;
        var answer = await _app.Dispatcher.InvokeAsync(() => Bar.AskAsync(question, detail, risky, ct, [("Yes", "yes"), ("No", "no")])).Task.Unwrap();
        return answer == "yes";
    }

    /// <summary>The question is about what a coding agent wants, and such a program could make the PC say "yes" itself.</summary>
    public bool AsksForAgent { get; private set; }

    /// <summary>Only a click or key of the person themselves counts, not one that a program sent.</summary>
    public bool AnsweredByHand => _watch.AnsweredJustNow;

    // Windows and leaving --------------------------------------------------------------------

    public void OpenSettings(string page = "General")
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(this);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        _settingsWindow.Open(page);
    }

    private void WhenIdle()
    {
        if (!Settings.KeepModelLoaded && Model.IsLoaded && !Session.IsRunning && DateTime.Now - _lastUse > TimeSpan.FromMinutes(5))
        {
            Model.Unload();
            Bar.ShowModel();
        }
        Updater.WhenIdle();
    }

    public void Quit() => _app.Shutdown();

    public void Dispose()
    {
        Ducker.RestoreNow();
        _stop?.Cancel();
        Updater.Updates.Stop();
        _idle.Stop();
        _watcher.Invoke(_watch.Stop);
        _watcher.InvokeShutdown();
        _hotKeys.Dispose();
        _tray.Dispose();
        Voice.Dispose();
        Agents.Dispose();
        Ai.Dispose();
        Desktop.Dispose();
        Model.Dispose();
    }
}

/// <summary>Shortcuts that work in every app.</summary>
public sealed class HotKeys : IDisposable
{
    private readonly System.Windows.Interop.HwndSource _source = new(new System.Windows.Interop.HwndSourceParameters("Tasklark keys") { ParentWindow = -3, WindowStyle = 0 });
    private readonly Dictionary<int, Action> _actions = [];
    private readonly List<string> _taken = [];
    private List<string> _set = [];
    private long _pressed;

    public IReadOnlyCollection<string> Taken => _taken;
    public bool PressedJustNow => Environment.TickCount64 - _pressed < 400;

    public HotKeys() => _source.AddHook((nint _, int message, nint id, nint _, ref bool handled) =>
    {
        if (message != 0x0312 || !_actions.TryGetValue((int)id, out var act)) return 0;
        _pressed = Environment.TickCount64;
        handled = true;
        act();
        return 0;
    });

    public void Set(IReadOnlyList<(string Keys, Action Act)> all)
    {
        if (_set.SequenceEqual(all.Select(a => a.Keys))) return;
        Clear();
        _set = [.. all.Select(a => a.Keys)];
        foreach (var (text, act) in all)
        {
            if (KeyCombo.Parse(text) is not { HasModifiers: true } keys) continue;
            uint modifiers = 0x4000u | (keys.Alt ? 1u : 0) | (keys.Ctrl ? 2u : 0) | (keys.Shift ? 4u : 0) | (keys.Win ? 8u : 0);
            var id = _actions.Count + 1;
            _actions[id] = act;
            if (Native.RegisterHotKey(_source.Handle, id, modifiers, keys.VirtualKey)) continue;
            _taken.Add(text);
            Log.Write("keys", $"{keys.Display} is taken: {Marshal.GetLastPInvokeError()}");
        }
    }

    private void Clear()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
        _taken.Clear();
    }

    public void Dispose() { Clear(); _source.Dispose(); }
}

public sealed class Tray : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _icon;
    private readonly System.Windows.Forms.ToolStripMenuItem _update = new() { Visible = false };

    public Tray(Host host)
    {
        using var picture = Application.GetResourceStream(new Uri("/Tasklark;component/Tasklark.ico", UriKind.Relative))!.Stream;
        var menu = new System.Windows.Forms.ContextMenuStrip();
        _update.Click += (_, _) => _ = host.Updater.UpdateAsync();
        menu.Items.Add(_update);
        menu.Items.Add("Ask\u2026", null, (_, _) => host.Ask());
        menu.Items.Add("Stop", null, (_, _) => host.Stop());
        menu.Items.Add("Settings\u2026", null, (_, _) => host.OpenSettings());
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Quit Tasklark", null, (_, _) => host.Quit());
        _icon = new System.Windows.Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(picture, System.Windows.Forms.SystemInformation.SmallIconSize), Text = "Tasklark", Visible = true, ContextMenuStrip = menu,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) host.Ask(); };
    }

    public void ShowUpdate(string? version) => (_update.Visible, _update.Text) = (version is not null, $"Update to {version}");

    public void Show(string text) => _icon.ShowBalloonTip(10_000, "Tasklark", text, System.Windows.Forms.ToolTipIcon.None);

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }
}

/// <summary>"Start with Windows", for this person only.</summary>
public static class Startup
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>The one from the Store has no entry there: Windows keeps it in its own list, where the person has the last word.</summary>
    private static T Ask<T>(Func<Windows.ApplicationModel.StartupTask, Task<T>> what) =>
        Task.Run(async () => await what(await Windows.ApplicationModel.StartupTask.GetAsync(StorePackage.StartTask))).GetAwaiter().GetResult();
    private static bool Runs(Windows.ApplicationModel.StartupTaskState state) => state is Windows.ApplicationModel.StartupTaskState.Enabled or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;

    /// <summary>Windows started it, and not the person.</summary>
    public static bool IsByWindows
    {
        get
        {
            try { return StorePackage.IsHere && Windows.ApplicationModel.AppInstance.GetActivatedEventArgs()?.Kind == Windows.ApplicationModel.Activation.ActivationKind.StartupTask; }
            catch (System.Runtime.InteropServices.COMException) { return false; }
        }
    }

    private static bool InStore
    {
        get
        {
            try { return Ask(task => Task.FromResult(Runs(task.State))); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException) { Log.Write("startup", e.Message); return false; }
        }
        set
        {
            try
            {
                if (!value) { Ask(task => { task.Disable(); return Task.FromResult(true); }); return; }
                // Switched off in Windows, only the person can switch it on again, and there.
                if (!Runs(Ask(async task => await task.RequestEnableAsync()))) using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true })) { }
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException) { Log.Write("startup", e.Message); }
        }
    }

    public static bool IsOn
    {
        get { if (StorePackage.IsHere) return InStore; using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Key); return key?.GetValue("Tasklark") is not null; }
        set
        {
            if (StorePackage.IsHere) { InStore = value; return; }
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
            if (value) key.SetValue("Tasklark", $"\"{Install.Target}\" --quiet");
            else key.DeleteValue("Tasklark", false);
        }
    }
}
