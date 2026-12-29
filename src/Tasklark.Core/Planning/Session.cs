namespace Tasklark;

public enum AppAnswer { Once, Always, JustShow, No }

/// <summary>The questions a person answers. Nothing else can: no agent, no text on the screen.</summary>
public interface IPerson
{
    /// <summary>May Tasklark act in this app?</summary>
    Task<AppAnswer> AllowAppAsync(WindowInfo app, Step step, string? agent, CancellationToken ct);
    /// <summary>With a `harm`, no program may say yes: only a real click or key, or the voice of the person.</summary>
    Task<bool> ConfirmAsync(string question, Step step, WindowInfo app, Harm harm, string? agent, CancellationToken ct);
}

public enum OutcomeKind { Done, Answered, Shown, Asked, Stopped, Failed, Declined }
public sealed record Outcome(OutcomeKind Kind, string Message)
{
    /// <summary>The planner didn't know how. Nothing forbids it, so somebody who thinks better may try.</summary>
    public bool CanPassOn { get; init; }
    /// <summary>Only what a step reports, such as "Volume 60 %": a chime says enough, the bar shows the rest.</summary>
    public bool IsBrief { get; init; }
}

public abstract record SessionEvent
{
    public sealed record Started(string Request, WindowInfo? Window, bool IsJob = false, string? By = null) : SessionEvent;
    public sealed record Status(string Text) : SessionEvent;
    /// <summary>About to be done, or shown when nothing may be done.</summary>
    public sealed record Proposed(Step Step) : SessionEvent;
    public sealed record StepDone(Step Step, bool Ok) : SessionEvent;
    public sealed record Reply(string Text) : SessionEvent;
    public sealed record Paused(bool IsPaused) : SessionEvent;
    public sealed record Ended(Outcome Outcome) : SessionEvent;
}

/// <summary>
/// Runs a request to its end: read the window, plan one step, ask where the person has a say, act, wait
/// for the window to come to rest, and look again. One step at a time, whoever asks for it.
/// </summary>
public sealed class Session(IDesktop desktop, IModel model, Func<AppIndex> apps, Keymap keymap, Settings settings, IPerson person, History history)
{
    /// <summary>From this share of "yes" on, the person is asked about a step of an agent.</summary>
    public const double Doubt = 0.1;
    /// <summary>The same for a step of the person's own big job, where most steps are harmless and each needless question holds up the job.</summary>
    public const double JobDoubt = 0.15;
    private const int MaxSteps = 20;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Lock _gate = new();
    private TaskCompletionSource? _pause;
    private (Step Step, WindowInfo Window, long Run)? _undoable;
    /// <summary>The number of the request that runs now or ran last: the time it began.</summary>
    private long _run;
    /// <summary>When the last request was over, as long as it can still be called wrong.</summary>
    private DateTime? _over;
    /// <summary>"Undo that" is what is being done.</summary>
    private bool _takesBack;
    /// <summary>What Ctrl+Z would take back, or the window going back to its place. It outlasts a question or some scrolling.</summary>
    private (Step Step, nint Window, long Run)? _left;
    private readonly HashSet<string> _onceAllowed = [];
    private readonly Recall _recall = new(settings);
    private string? _request;
    private int _questions;

    /// <summary>Whether somebody stands ready for what the small planner can't do.</summary>
    public Func<bool> HasHelp { get; set; } = () => false;
    /// <summary>Whether a request that the window has nothing for may go to the web as a search.</summary>
    public Func<bool> MayLookUp { get; set; } = () => true;

    public event Action<SessionEvent>? Happened;
    public bool IsRunning { get; private set; }
    public bool IsPaused { get { lock (_gate) return _pause is not null; } }
    public bool CanUndo => _undoable is not null;
    /// <summary>"YouTube and Gmail" names the pages for tabs that were just opened, or are being opened now.</summary>
    public bool FillsTabs(string said) =>
        (_recall.EmptyTabs > 0 || _request is { } now && Grammar.Parse(now) is [.., Command.Shortcut { Name: "new_tab" }]) && PageWords.Parse(said, tabsWait: true) is not null;
    /// <summary>True while Tasklark itself sends input.</summary>
    public bool IsActing { get; private set; }

    public void Pause()
    {
        lock (_gate)
        {
            if (!IsRunning || _pause is not null) return;
            _pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        Happened?.Invoke(new SessionEvent.Paused(true));
    }

    public void Resume()
    {
        TaskCompletionSource? waiting;
        lock (_gate) (waiting, _pause) = (_pause, null);
        if (waiting is null) return;
        waiting.TrySetResult();
        Happened?.Invoke(new SessionEvent.Paused(false));
    }

    private Task WhilePaused(CancellationToken ct)
    {
        lock (_gate) return _pause?.Task.WaitAsync(ct) ?? Task.CompletedTask;
    }

    public async Task<Outcome> RunAsync(string request, CancellationToken ct)
    {
        await _one.WaitAsync(ct);
        IsRunning = true;
        _request = request;
        _undoable = null;
        var run = _run = NextRun();
        var takesBack = _takesBack = Grammar.Parse(request) is [Command.Shortcut { Name: "undo" }];
        _onceAllowed.Clear();
        Outcome outcome;
        try { outcome = await Work(request, ct); }
        catch (OperationCanceledException) { outcome = new(OutcomeKind.Stopped, "Stopped."); }
        catch (ModelUnavailableException e) { outcome = new(OutcomeKind.Failed, e.Message) { CanPassOn = true }; }
        catch (Exception e)
        {
            Win.Log.Write("session", e.ToString());
            outcome = new(OutcomeKind.Failed, "Something went wrong inside Tasklark. Nothing more was done.");
        }
        finally
        {
            IsRunning = _takesBack = false;
            _request = null;
            lock (_gate) { _pause?.TrySetResult(); _pause = null; }
            _one.Release();
        }
        history.Asked(request, outcome, run: run);
        _over = takesBack ? null : DateTime.Now;
        Happened?.Invoke(new SessionEvent.Ended(outcome));
        return outcome;
    }

    private long NextRun() => Math.Max(DateTime.Now.Ticks, _run + 1);

    /// <summary>The person says that the last request went wrong, and what was meant.</summary>
    public void Correct()
    {
        if (_over is { } at && DateTime.Now - at < TimeSpan.FromMinutes(2)) history.Mark(_run, Fate.Corrected);
        _over = null;
    }

    // A big job ----------------------------------------------------------------------

    private readonly SemaphoreSlim _jobStep = new(1, 1);
    private CancellationTokenSource? _job;

    /// <summary>A big job of the person is being done. Agents have to wait until it is over.</summary>
    public bool IsJob => _job is not null;

    /// <summary>
    /// Runs a job that somebody else thinks through. To the person it is one request like any other: one card,
    /// one Stop. Its steps come in through `AgentStepAsync`, and none is taken once it is over.
    /// `by` is who thinks, and null when it is Tasklark itself.
    /// </summary>
    public async Task<Outcome> JobAsync(string request, Func<CancellationToken, Task<Outcome>> work, CancellationToken ct, string? by = Agents.BigJob.Name)
    {
        await _one.WaitAsync(ct);
        var job = CancellationTokenSource.CreateLinkedTokenSource(ct);
        IsRunning = true;
        _undoable = null;
        var run = _run = NextRun();
        _job = job;
        Happened?.Invoke(new SessionEvent.Started(request, desktop.FrontWindow(), true, by));
        Outcome outcome;
        try { outcome = await work(job.Token); }
        catch (OperationCanceledException) { outcome = new(OutcomeKind.Stopped, "Stopped."); }
        catch (Exception e)
        {
            Win.Log.Write("session", e.ToString());
            outcome = new(OutcomeKind.Failed, "Something went wrong inside Tasklark. Nothing more was done.");
        }
        finally
        {
            _job = null;
            job.Cancel();
            // A last step may still be under way.
            await _jobStep.WaitAsync(CancellationToken.None);
            _jobStep.Release();
            IsRunning = false;
            // One step taken back would not be the job taken back.
            _undoable = null;
            lock (_gate) { _pause?.TrySetResult(); _pause = null; }
            _one.Release();
        }
        history.Asked(request, outcome, by, run);
        _over = DateTime.Now;
        Happened?.Invoke(new SessionEvent.Ended(outcome));
        return outcome;
    }

    /// <summary>What the one who does the job says it is doing.</summary>
    public void Tell(string text) => Happened?.Invoke(new SessionEvent.Reply(text));

    /// <summary>How long a reading of the window stands for the window, in milliseconds.</summary>
    private const int Fresh = 1500;
    private (nint Window, long At, Task<ScreenState> Reading)? _ahead;

    /// <summary>
    /// Reads the window in front while the person still ends the sentence, so that the request finds it
    /// read. Before a click the control is looked at once more in any case.
    /// </summary>
    public void ReadAhead()
    {
        if (IsRunning) return;
        Task.Run(() =>
        {
            if (desktop.FrontWindow() is not { } window || Safety.IsPasswordApp(window)) return;
            lock (_gate)
            {
                if (_ahead is { } last && last.Window == window.Handle && (!last.Reading.IsCompleted || Environment.TickCount64 - last.At < 200)) return;
                _ahead = (window.Handle, Environment.TickCount64, Task.Run(() => desktop.Read(window)));
            }
        });
    }

    private async Task<ScreenState> FirstLookAsync(WindowInfo window)
    {
        (nint Window, long At, Task<ScreenState> Reading)? ahead;
        lock (_gate) (ahead, _ahead) = (_ahead, null);
        if (ahead is not { } a || a.Window != window.Handle || Environment.TickCount64 - a.At > Fresh) return Look(window);
        try { return await a.Reading; }
        catch (Exception e) when (e is not OperationCanceledException) { return Look(window); }
    }

    private async Task<Outcome> Work(string request, CancellationToken ct)
    {
        var window = desktop.FrontWindow();
        Happened?.Invoke(new SessionEvent.Started(request, window));
        window ??= new WindowInfo(0, 0, "Desktop", "explorer.exe", "Desktop");
        // One of them done and "Done" said would be a lie.
        if (BigWork.Sweeps(request)) return new(OutcomeKind.Failed, "I do one thing at a time, and that takes choosing among many. An AI for big jobs can do it: say \u201Cbig job\u201D first, or connect one in Settings, Big jobs.") { CanPassOn = true };
        ScreenState? read = null;
        // A Hindi name for a thing on the screen: how it is written there, nobody knows before it is read.
        if (Hindi.NamesAThing(request) && window.Handle != 0) request = Hindi.OnScreen(request, (read = await FirstLookAsync(window)).Items.Select(i => i.Label));
        var plan = new TaskPlan(request, apps(), keymap, model, desktop, _recall, HasHelp(), settings.Policy == ActingPolicy.NeverAsk, MayLookUp());
        var did = 0;
        Step? last = null;
        // What the last step itself said: "Volume 60 %".
        string? noted = null;
        var lastChanged = true;

        while (did < MaxSteps)
        {
            if (IsPaused) read = null;
            await WhilePaused(ct);
            Happened?.Invoke(new SessionEvent.Status(plan.IsInstant ? "Working\u2026" : "Looking at the window\u2026"));
            var screen = read ?? (did == 0 ? await FirstLookAsync(window) : Look(window));
            var since = Environment.TickCount64;
            var move = await plan.NextAsync(screen, ct);
            switch (move)
            {
                case Move.Finished finished:
                    if (last is Step.Click && !lastChanged) return new(OutcomeKind.Done, $"{last.Title}: done, but nothing in the window changed.");
                    return new(OutcomeKind.Done, finished.Note ?? noted ?? "Done.") { IsBrief = finished.Note is null && noted is not null };
                case Move.Known known: return new(OutcomeKind.Answered, known.Text);
                case Move.Ask ask: return new(OutcomeKind.Asked, ask.Question);
                case Move.Stuck stuck: return new(OutcomeKind.Failed, did > 0 && !stuck.IsPlain ? $"{stuck.Reason} I stopped there." : stuck.Reason) { CanPassOn = !stuck.IsPlain };
                case Move.Answer answer:
                    var question = Prompts.Asked(answer.Question, _question is { } earlier && DateTime.Now - earlier.At < TimeSpan.FromMinutes(3) ? earlier.Text : null);
                    if (question == answer.Question) _question = (answer.Clause ?? answer.Question, DateTime.Now);
                    var told = await AnswerAsync(question, last is Step.OpenUrl ? Look(window) : screen, ct);
                    // A page that was opened for it may still be filling up.
                    for (var i = 0; i < 2 && last is Step.OpenUrl && NotThere.IsMatch(told); i++)
                    {
                        await Task.Delay(1500, ct);
                        told = await AnswerAsync(question, Look(window), ct);
                    }
                    if (NotThere.IsMatch(told) && plan.LooksUp(answer)) continue;
                    // Somebody who knows more than this window may still have the answer.
                    return HasHelp() && NotThere.IsMatch(told) ? new(OutcomeKind.Failed, told) { CanPassOn = true } : new(OutcomeKind.Answered, told);
            }
            var chosen = (Move.Do)move;
            var step = chosen.Step;
            // "Did you mean ...?" is the last resort of somebody who is alone.
            if (chosen.Question is not null && chosen.P < TaskPlan.Sure && HasHelp())
                return new(OutcomeKind.Failed, $"I am not sure what that is in {screen.Window.AppName}.") { CanPassOn = true };
            Happened?.Invoke(new SessionEvent.Proposed(step));
            if (step is Step.Point)
            {
                plan.Took(step, true);
                last = step;
                did++;
                return new(OutcomeKind.Shown, step.Title + ".");
            }

            var before = _questions;
            var gate = await AskAsync(chosen, screen, ct);
            if (gate is { } end)
            {
                if (end.Kind != OutcomeKind.Asked) return end;
                plan.Refused(step);
                return new(chosen.Question is null ? OutcomeKind.Stopped : OutcomeKind.Declined, end.Message);
            }
            var waited = IsPaused;
            await WhilePaused(ct);
            // Nobody was asked, and whatever is open ends: a misheard word must not shut the PC down.
            if (step is Step.Power { Waits: true } power && _questions == before)
            {
                Happened?.Invoke(new SessionEvent.Status($"{power.Doing} in 5 seconds. Say \u201Cstop\u201D to keep working."));
                await Task.Delay(5000, ct);
                waited = true;
            }

            // The window may have changed while the person or the model was thinking.
            var isFresh = !waited && _questions == before && Environment.TickCount64 - since < Fresh;
            var now = isFresh && (step.Target is not { } aim || desktop.IsStill(aim)) ? screen : Look(screen.Window);
            if (!ReferenceEquals(now, screen) && step.Target is { } target)
            {
                if (Matcher.Again(target, now.Items) is not { } still)
                    return new(OutcomeKind.Failed, $"\u201C{target.Label}\u201D is no longer there, so I did not click.");
                step = Retarget(step, still);
            }
            // What a key, a word or the wheel did shows at once, and is not looked at when nothing comes after it.
            var (isTold, isOver) = (false, false);
            var (ok, problem, after, note) = await DoAsync(step, now, null, ct, step is Step.Press or Step.Type or Step.Place or Step.Scroll { Seeks: false } or Step.OpenFile { InTab: true } ? Ends : null);
            bool Ends()
            {
                isTold = true;
                return isOver = plan.EndsWith(step);
            }

            noted = note;
            did++;
            if (isOver)
            {
                (last, lastChanged, read) = (step, true, now);
                continue;
            }
            if (!ok && step is Step.Scroll { Seeks: true })
            {
                // The list ends here: the plan looks the other way, or says what it doesn't see.
                plan.Took(step, false);
                (last, lastChanged, read) = (step, false, null);
                continue;
            }
            if (!ok) return new(OutcomeKind.Failed, problem ?? "That did not work.") { CanPassOn = !plan.IsInstant };
            window = after ?? window;
            var seen = read = Look(window);
            lastChanged = seen.Signature != now.Signature;
            if (!isTold) plan.Took(step, lastChanged);
            last = step;
        }
        return new(OutcomeKind.Failed, $"I stopped after {MaxSteps} steps.");
    }

    private ScreenState Look(WindowInfo window) => window.Handle == 0 && desktop.FrontWindow() is null ? new ScreenState(window, []) : desktop.Read(window);

    public static Step Retarget(Step step, Element element) => step switch
    {
        Step.Click click => click with { Element = element },
        Step.Type type => type with { Into = element },
        Step.Scroll scroll => scroll with { At = element },
        Step.Drag drag => drag with { On = element },
        Step.Edit edit => edit with { In = element },
        _ => step,
    };

    /// <summary>Null when the step may be done.</summary>
    private async Task<Outcome?> AskAsync(Move.Do move, ScreenState screen, CancellationToken ct)
    {
        var (step, window) = (move.Step, screen.Window);
        if (Refusal(step, window) is { } refusal) return new(OutcomeKind.Failed, refusal);
        if (settings.Policy == ActingPolicy.ShowOnly && step.ActsInApp) return new(OutcomeKind.Shown, $"{step.Title}. I only show it: that is what Settings says.");
        if (step.ActsInApp && settings.Policy == ActingPolicy.AskEachApp && !settings.IsAllowed(window) && !_onceAllowed.Contains(Settings.KeyOf(window)))
        {
            _questions++;
            switch (await person.AllowAppAsync(window, step, null, ct))
            {
                case AppAnswer.Once: _onceAllowed.Add(Settings.KeyOf(window)); break;
                case AppAnswer.Always: settings.Allow(window); break;
                case AppAnswer.JustShow: return new(OutcomeKind.Shown, step.Title + ". Over to you.");
                default: return new(OutcomeKind.Asked, "All right, I left it.");
            }
        }
        var harm = Safety.Of(move.Clause, step, screen);
        // Somebody who wants no questions gets none; but what takes something away is not done on a guess.
        if (settings.Policy == ActingPolicy.NeverAsk)
            return move.Question is null || harm == Harm.None ? null : new(OutcomeKind.Failed, $"I am not sure that you mean \u201C{step.Target?.ShownName ?? step.Title}\u201D, so I left it. Say its name to have it done.");
        // A button that the model picked, not the person's words, gets a second look.
        if (harm == Harm.None && move.P is not null && settings.SecondOpinion && step is Step.Click { Element.Role: "button" or "menu item" or "split button" }
            && !Safety.IsPlain(step, screen) && await IsDoubtfulAsync(step, screen, [], false, ct)) harm = Harm.Unknown;
        var opening = settings.AskBeforeOpening && step is (Step.OpenApp or Step.OpenUrl);
        if (harm == Harm.None && move.Question is null && !opening) return null;
        _questions++;
        return await person.ConfirmAsync(move.Question ?? $"{step.Title}?", step, window, harm, null, ct) ? null : new(OutcomeKind.Asked, "All right, I left it.");
    }

    /// <summary>Why this step can't be done by anybody's leave; null when it can.</summary>
    private string? Refusal(Step step, WindowInfo window)
    {
        if (desktop.IsSystemPromptShowing()) return "Windows itself wants an answer from you, such as a password. I wait until it has it.";
        if (step is Step.OpenApp open && settings.IsBlocked(open.App.Name)) return $"Settings says to leave {open.App.Name} alone.";
        if ((step is Step.CloseWindows all ? all.All : step is Step.CloseTabs tabs ? [tabs.Of] : step is Step.OpenUrl { In: { } browser } ? [browser] : []).FirstOrDefault(settings.IsBlocked) is { } blocked) return $"Settings says to leave {blocked.AppName} alone.";
        if (!step.ActsInApp) return null;
        if (settings.IsBlocked(window)) return $"Settings says to leave {window.AppName} alone.";
        if (window.IsElevated && step is not Step.Look) return $"{window.AppName} runs as administrator, and Windows lets me neither click nor type there.";
        if (step.Target is { } target && step is Step.Type { Empties: false } or Step.Edit && Safety.IsSecret(step.Target!)) return $"\u201C{target.Label}\u201D is for a secret. Please type it yourself.";
        if (step is Step.Edit edit && Safety.IsForbiddenText(edit.New)) return "That is a command I never type.";
        if (step is Step.Type type && Safety.IsForbiddenText(type.Text)) return "That is a command I never type.";
        return null;
    }

    private async Task<(bool Ok, string? Problem, WindowInfo? After, string? Note)> DoAsync(Step step, ScreenState screen, string? agent, CancellationToken ct, Func<bool>? isLast = null)
    {
        // Stop may have been said while the question was open.
        ct.ThrowIfCancellationRequested();
        IsActing = true;
        try
        {
            var result = await desktop.PerformAsync(step, screen, ct);
            var run = agent is null || IsJob ? _run : 0;
            history.Add(step, step.ActsInApp ? screen.Window.AppName : "Windows", agent, result.Ok, result.Problem, run);
            Happened?.Invoke(new SessionEvent.StepDone(step, result.Ok));
            if (!result.Ok) return (false, result.Problem, null, null);
            _undoable = step is Step.Type or Step.Edit or Step.Click { Element.IsSwitch: true } or Step.Place ? (step, screen.Window, run) : null;
            Leave(step, screen.Window.Handle, run);
            return (true, null, isLast?.Invoke() == true ? screen.Window : await desktop.SettleAsync(screen.Window, step, ct), result.Note);
        }
        finally { IsActing = false; }
    }

    /// <summary>The keys that change a text, and that Ctrl+Z takes back.</summary>
    private static readonly HashSet<string> Edits = ["Ctrl+B", "Ctrl+I", "Ctrl+U", "Ctrl+V", "Ctrl+X", "Backspace", "Delete"];

    /// <summary>Notes what a step leaves behind, or, for "undo that", marks the request whose work is gone now.</summary>
    private void Leave(Step step, nint window, long run)
    {
        if (_takesBack)
        {
            if (_left is { } left && left.Window == window && left.Step is Step.Place == step is Step.Place) history.Mark(left.Run, Fate.Undone);
            _left = null;
        }
        else if (step is Step.Type or Step.Edit or Step.Place || step is Step.Press press && Edits.Contains(press.Keys.Display)) _left = (step, window, run);
        else if (step.ActsInApp && step is not (Step.Scroll or Step.Look or Step.Point)) _left = null;
    }

    private (string Text, DateTime At)? _question;
    private static readonly System.Text.RegularExpressions.Regex NotThere = new(@"\bnot on the screen\b|\b(?:screen|lines|page|window) (?:does|do) not (?:show|say|have|contain|mention|give)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private async Task<string> AnswerAsync(string question, ScreenState screen, CancellationToken ct)
    {
        Happened?.Invoke(new SessionEvent.Status("Reading\u2026"));
        if (Safety.IsPasswordApp(screen.Window)) return $"{screen.Window.AppName} holds passwords, so I don't read it.";
        if (screen.Items.Sum(i => i.Label.Length + (i.Value?.Length ?? 0)) < 60 && screen.Window.Handle != 0)
        {
            // The app tells Windows nothing, but its picture has text.
            var lines = await desktop.ReadPictureAsync(screen.Window);
            screen = screen with { Items = [.. lines.Select(l => new Element("text", l.Text) { Bounds = l.Bounds })] };
        }
        var text = await model.GenerateAsync(Prompts.AnswerInstructions(screen), question, 180, t => Happened?.Invoke(new SessionEvent.Reply(t)), ct);
        return text.Trim().Length > 0 ? text.Trim() : "I have no answer to that.";
    }

    /// <summary>Takes back the last step, when the app can.</summary>
    public async Task<bool> UndoAsync(CancellationToken ct)
    {
        if (_undoable is not { } last || IsRunning) return false;
        _undoable = null;
        await _one.WaitAsync(ct);
        try
        {
            var screen = desktop.Read(last.Window);
            Step step = last.Step switch
            {
                Step.Click click when Matcher.Again(click.Element, screen.Items) is { } still => new Step.Click(still),
                Step.Place => new Step.Place(WindowPlace.Restore),
                _ => new Step.Press(new KeyCombo(true, false, false, false, "z")),
            };
            IsActing = true;
            if (!(await desktop.PerformAsync(step, screen, ct)).Ok) return false;
            history.Mark(last.Run, Fate.Undone);
            (_left, _over) = (null, null);
            return true;
        }
        finally { IsActing = false; _one.Release(); }
    }

    // Coding agents ------------------------------------------------------------------

    private readonly HashSet<string> _agentApps = [];
    private readonly HashSet<string> _agentReads = [];
    private readonly Dictionary<string, List<string>> _agentSteps = [];

    /// <summary>An agent has gone: what it was allowed goes with it.</summary>
    public void Forget(string agent, string session)
    {
        lock (_gate)
        {
            _agentApps.RemoveWhere(k => k.StartsWith(session + "|", StringComparison.Ordinal));
            _agentReads.RemoveWhere(k => k.StartsWith(session + "|", StringComparison.Ordinal));
            _agentSteps.Remove(session);
        }
    }

    /// <summary>
    /// One step of an agent, on the very control it named. Turning questions off spares only the person's
    /// own requests: an agent is still let into each app by hand, and still waits at every risky step. With
    /// `own` the step belongs to the person's big job, which goes by the person's own rules for apps, and by
    /// those for agents at a risky step, since a page may have talked it into one.
    /// </summary>
    public async Task<StepResult> AgentStepAsync(string agent, string session, Step step, ScreenState screen, CancellationToken ct, bool own = false)
    {
        if (own)
        {
            if (_job is not { } job) return StepResult.Failed("This job is over.");
            using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, job.Token);
            try { await _jobStep.WaitAsync(both.Token); }
            catch (OperationCanceledException) { return StepResult.Failed("This job is over."); }
            try { return await StepOfAsync(agent, session, step, screen, true, both.Token); }
            finally { _jobStep.Release(); }
        }
        if (!await _one.WaitAsync(TimeSpan.FromSeconds(20), ct)) return StepResult.Failed("Tasklark is busy with a request of the person. Try again in a moment.");
        IsRunning = true;
        try { return await StepOfAsync(agent, session, step, screen, false, ct); }
        finally
        {
            IsRunning = false;
            lock (_gate) { _pause?.TrySetResult(); _pause = null; }
            _one.Release();
        }
    }

    private async Task<StepResult> StepOfAsync(string agent, string session, Step step, ScreenState screen, bool own, CancellationToken ct)
    {
        try
        {
            var window = screen.Window;
            if (AgentRefusal(agent, step, window, own) is { } refusal)
            {
                history.Add(step, step.ActsInApp ? window.AppName : "Windows", agent, false, refusal, own ? _run : 0);
                return StepResult.Failed(refusal);
            }
            if (!own) Happened?.Invoke(new SessionEvent.Started($"{agent}: {step.Title}", window));
            await WhilePaused(ct);
            Happened?.Invoke(new SessionEvent.Proposed(step));

            var key = $"{session}|{Settings.KeyOf(window)}";
            bool known;
            List<string> earlier;
            lock (_gate)
            {
                known = _agentApps.Contains(key);
                earlier = _agentSteps.TryGetValue(session, out var steps) ? [.. steps] : [];
            }
            if (step.ActsInApp && !known && !IsOpenTo(window, own))
            {
                switch (await person.AllowAppAsync(window, step, agent, ct))
                {
                    case AppAnswer.No or AppAnswer.JustShow: return Declined(step);
                    case AppAnswer.Always when own: settings.Allow(window); break;
                }
                lock (_gate) _agentApps.Add(key);
            }
            var harm = own && step is Step.OpenUrl page ? Safety.OfAddress(page.Url) : Safety.OfAgent(step, screen, own);
            if (harm == Harm.None && Safety.Opened(step, screen).Any(entry => desktop.StartsProgram(window, entry))) harm = Harm.Runs;
            // Such an app tells nothing about its buttons. The words that stand there, or what the picture shows, are judged like a name.
            // "Never ask" holds for the person's own big jobs too. An agent of somebody else's making is asked about all the same.
            if (own && settings.Policy == ActingPolicy.NeverAsk) harm = Harm.None;
            else if (own && harm == Harm.Unknown && step is Step.ClickPoint) harm = await IsDoubtfulAsync(step, screen, earlier, own, ct) ? Harm.Unknown : Harm.None;
            else if (harm == Harm.None && settings.SecondOpinion && (step is Step.Click or Step.Type or Step.Menu || (step is Step.OpenUrl && !own)) && !(own && Safety.IsPlain(step, screen)) && await IsDoubtfulAsync(step, screen, earlier, own, ct)) harm = Harm.Unknown;
            if (harm != Harm.None && !await person.ConfirmAsync($"{step.Title}?", step, window, harm, agent, ct)) return Declined(step);
            await WhilePaused(ct);

            // Keys go to the window, wherever its things are by now.
            var now = step.ActsInApp && step is not Step.Press ? desktop.Read(window) : screen;
            if (step.Target is { } target)
            {
                if (Matcher.Again(target, now.Items) is not { } still)
                {
                    if (own) Happened?.Invoke(new SessionEvent.StepDone(step, false));
                    return Ended(StepResult.Failed($"\u201C{target.Label}\u201D is no longer there. Look again."), step);
                }
                step = Retarget(step, still);
            }
            if (step is Step.Choose choose)
            {
                var still = choose.Elements.Select(e => Matcher.Again(e, now.Items)).ToList();
                if (still.IndexOf(null) is >= 0 and var gone) return Ended(StepResult.Failed($"\u201C{choose.Elements[gone].Label}\u201D is no longer there. Look again."), step);
                step = new Step.Choose([.. still.Select(e => e!)]);
            }
            var (ok, problem, _, _) = await DoAsync(step, now, agent, ct);
            lock (_gate)
            {
                if (!_agentSteps.TryGetValue(session, out var steps)) _agentSteps[session] = steps = [];
                steps.Add(step.Title);
            }
            return Ended(ok ? StepResult.Done : StepResult.Failed(problem ?? "That did not work."), step);
        }
        catch (OperationCanceledException)
        {
            if (!own) Happened?.Invoke(new SessionEvent.Ended(new(OutcomeKind.Stopped, "Stopped.")));
            return StepResult.Failed("The person stopped this step.");
        }

        StepResult Declined(Step s)
        {
            history.Add(s, s.ActsInApp ? screen.Window.AppName : "Windows", agent, false, "You said no.", own ? _run : 0);
            if (own) Happened?.Invoke(new SessionEvent.StepDone(s, false));
            return Ended(StepResult.Failed("The person said no to this step. Leave it, and tell them what you wanted to do."), s);
        }
        StepResult Ended(StepResult result, Step s)
        {
            if (!own) Happened?.Invoke(new SessionEvent.Ended(new(result.Ok ? OutcomeKind.Done : OutcomeKind.Failed, result.Problem ?? $"{agent}: {s.Title}. Done.")));
            return result;
        }
    }

    /// <summary>Whether nobody has to be asked before an agent works in this app.</summary>
    private bool IsOpenTo(WindowInfo window, bool own) =>
        own ? settings.Policy is ActingPolicy.AllApps or ActingPolicy.NeverAsk || settings.IsAllowed(window) : settings.AgentsUseMyApps && settings.IsAllowed(window);

    /// <summary>Whether the person's own job may read this window without a question to them.</summary>
    public bool IsOpenToJob(string agent, WindowInfo window) => IsOpenTo(window, true) && AgentRefusal(agent, new Step.Look(), window, true) is null;

    /// <summary>What the person ruled out for this agent, before anybody is asked anything.</summary>
    private string? AgentRefusal(string agent, Step step, WindowInfo window, bool own)
    {
        if (Refusal(step, window) is { } refusal) return refusal;
        // A terminal or the settings may be read, but not worked in.
        if (step.ActsInApp && Safety.AgentRefusal(window, own) is { } closed && (step is not Step.Look || Safety.IsPasswordApp(window))) return closed;
        if (step is Step.Press press && Safety.AgentKeyRefusal(press.Keys) is { } leaves) return leaves;
        if (own) return settings.Policy == ActingPolicy.ShowOnly && step is not Step.Look ? "Settings says that Tasklark only shows things and does none." : null;
        if (!settings.AgentLimits.TryGetValue(agent, out var limits)) return null;
        if (limits.IsOver) return "The time the person gave you is over.";
        if (limits.OnlyRead && step is not Step.Look) return "The person lets you read, not act.";
        return step is Step.OpenUrl ? limits.OnlyApps.Count > 0 ? limits.Says : null : limits.Has(step is Step.OpenApp open ? open.App.Name : window.AppName) ? null : limits.Says;
    }

    /// <summary>
    /// Reading is a permission of its own: the first look of an agent into an app is asked about too. Null
    /// when it may look.
    /// </summary>
    public async Task<string?> AgentLookAsync(string agent, string session, WindowInfo window, CancellationToken ct, bool own = false)
    {
        var look = new Step.Look();
        if (AgentRefusal(agent, look, window, own) is { } refusal)
        {
            history.Add(look, window.AppName, agent, false, refusal, own ? _run : 0);
            return refusal;
        }
        var app = Settings.KeyOf(window);
        lock (_gate) if (_agentApps.Contains($"{session}|{app}") || _agentReads.Contains($"{session}|{app}")) return null;
        if (own)
        {
            if (_job is not { } job) return "This job is over.";
            if (IsOpenTo(window, true)) return null;
            using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, job.Token);
            // One question for reading and working: the job is the person's own.
            var answer = await person.AllowAppAsync(window, look, agent, both.Token);
            if (answer == AppAnswer.Always) settings.Allow(window);
            var isIn = answer is AppAnswer.Once or AppAnswer.Always;
            history.Add(look, window.AppName, agent, isIn, isIn ? null : "You said no.", _run);
            if (!isIn) return $"The person does not let you into {window.AppName}.";
            lock (_gate) _agentApps.Add($"{session}|{app}");
            return null;
        }
        if (!settings.AgentsAskToRead || (settings.AgentsUseMyApps && settings.IsAllowed(window))) return null;
        if (!await _one.WaitAsync(TimeSpan.FromSeconds(20), ct)) return "Tasklark is busy with a request of the person. Try again in a moment.";
        try
        {
            var may = await person.AllowAppAsync(window, look, agent, ct) is AppAnswer.Once or AppAnswer.Always;
            history.Add(look, window.AppName, agent, may, may ? null : "You said no.");
            if (!may) return $"The person does not let you read {window.AppName}.";
            lock (_gate) _agentReads.Add($"{session}|{app}");
            return null;
        }
        finally { _one.Release(); }
    }

    /// <summary>
    /// A step that passed the rules goes by the model on this PC as well. Its doubt leads to a question and to
    /// nothing else, and no answer from it counts as doubt.
    /// </summary>
    private async Task<bool> IsDoubtfulAsync(Step step, ScreenState screen, IReadOnlyList<string> earlier, bool own, CancellationToken ct)
    {
        try
        {
            var p = await model.ScoreAsync(Prompts.OpinionInstructions, Prompts.OpinionQuestion(step, screen, earlier), ["yes", "no"], ct);
            return p.Length != 2 || !(p[0] < (own ? JobDoubt : Doubt));
        }
        // For a big job of a person without the local model the rules alone decide, or every click would be a question.
        catch (ModelUnavailableException) { return !own; }
    }
}
