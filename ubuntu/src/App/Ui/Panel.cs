using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using Tasklark.Body;
using Tasklark.Voice;
using Tasklark.Win;

// The names are those that the shared part of the app has for them.
namespace Tasklark.App.Ui;

/// <summary>Rings around the controls in question: one for a step, several for "circle Copy and Paste".</summary>
public sealed class Rings
{
    private readonly DispatcherTimer _end = new();
    private string _shown = "[]";

    public event Action? Gone;

    public Rings() => _end.Tick += (_, _) => { _end.Stop(); Gone?.Invoke(); };

    public void Show(IReadOnlyList<(Box Around, string Name)> marks, int ms)
    {
        _shown = JsonSerializer.Serialize(marks.Where(m => !m.Around.IsEmpty).Take(12).Select(m => new { box = new[] { m.Around.X, m.Around.Y, m.Around.Width, m.Around.Height }, name = Tasklark.Text.OneLine(m.Name, 60) }));
        Keep(ms);
    }

    /// <summary>For something shown and not done: leaves time to look.</summary>
    public void Stay() { if (_end.IsEnabled) Keep(5000); }

    private void Keep(int ms)
    {
        GnomeShell.Here.Rings(_shown, (uint)ms);
        _end.Stop();
        _end.Interval = TimeSpan.FromMilliseconds(ms);
        _end.Start();
    }
}

/// <summary>
/// The bird, and the panel that opens at the top of the screen when Tasklark is called: one line with what it hears or
/// does, and under it, for a moment, a question or an answer that needs more room. What they show is decided here, and
/// the part of Tasklark in the desktop draws it.
/// </summary>
public sealed class BarWindow
{
    /// <summary>What still fits in the line.</summary>
    private const int OneLine = 44;
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private sealed class StepRow(string title) { public string Title { get; } = title; public string State { get; set; } = "Now"; }

    private readonly Host _host;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly List<StepRow> _steps = [];
    private readonly List<string> _earlier = [];
    private readonly DispatcherTimer _wordTimer = new(), _cardTimer = new();
    /// <summary>"I'm listening" and being awake run out by the clock, and nothing else tells.</summary>
    private readonly DispatcherTimer _attentionTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private TaskCompletionSource<string?>? _answer;
    private (string Label, string Value)[] _choices = [];
    private bool _risky, _running, _listening, _isBig, _thinks, _isCardOpen, _isOver, _isStarted, _isDue;
    private bool _canUndo, _canCopy, _canFix, _canBig;
    private int _stepsBefore;
    private string _by = "", _word = "", _status = "", _title = "", _reply = "", _question = "", _detail = "", _note = "", _big = "", _where = "", _sent = "";
    private IReadOnlyList<Box> _marks = [];
    private long _levelAt;

    public bool IsTyping { get; private set; }
    public bool IsAsking => _answer is not null;
    /// <summary>Nobody types, and it says nothing that somebody may still be reading.</summary>
    public bool IsQuiet => !IsTyping && !IsAsking && _word.Length == 0 && !_isCardOpen;

    public BarWindow(Host host)
    {
        _host = host;
        _wordTimer.Tick += (_, _) => { _wordTimer.Stop(); (_word, _thinks) = ("", false); Refresh(); };
        _cardTimer.Tick += (_, _) => HideCard();
        _attentionTimer.Tick += (_, _) => { if (_host.Voice is not ({ IsAwake: true } or { WaitsForWords: true })) _attentionTimer.Stop(); Refresh(); };
        GnomeShell.Here.Happened += (what, value) => _ui.BeginInvoke(() => Hear(what, value));
        GnomeShell.Here.Changed += isThere => _ui.BeginInvoke(() => { _sent = ""; if (isThere) { IsTyping = false; Refresh(); } });
    }

    /// <summary>What the person did with the bird or the panel.</summary>
    private void Hear(string what, string value)
    {
        switch (what)
        {
            case "bird": _host.Ask(); break;
            case "menu": Menu().FirstOrDefault(m => m?.Id == value)?.Act(); break;
            case "mic": GiveBack(); _host.Voice.Toggle(); break;
            case "stop": _host.Stop(); break;
            case "resume": GiveBack(); _host.Session.Resume(); break;
            case "close": if (IsAsking) _answer?.TrySetResult("no"); HideCard(); break;
            case "undo": HideCard(); GiveBack(); _host.Undo(); break;
            case "copy": Say(GnomeShell.Here.Copy(_reply) ? "Copied." : "That did not work. Try again."); break;
            case "fix": _host.OpenSettings("Models"); break;
            case "big": HideCard(); GiveBack(); _host.RunLastBig(); break;
            case "choice": Answer(value); break;
            // Typing: a rest, the end of it, or going away from it.
            case "typing": _host.Session.ReadAhead(); break;
            case "leave": if (_running) _host.Stop(); else { HideCard(); GiveBack(); } break;
            case "left": StopTyping(); break;
            case "text" when !_running && value.Trim() is { Length: > 0 } request:
                _earlier.Remove(request);
                _earlier.Add(request);
                GiveBack();
                _host.Run(request);
                break;
            case "over":
                _isOver = value == "1";
                if (_isOver) _cardTimer.Stop(); else if (_isCardOpen && !IsAsking && !_running) _cardTimer.Start();
                break;
            case "birdat" when At(value) is { } at: (_host.Settings.BirdX, _host.Settings.BirdY) = at; _host.Settings.Save(); break;
            case "panelat" when At(value) is { } at: (_host.Settings.PanelX, _host.Settings.PanelY) = at; _host.Settings.Save(); break;
        }
    }

    private static (double, double)? At(string value) =>
        value.Split(' ') is [var x, var y] && double.TryParse(x, CultureInfo.InvariantCulture, out var left) && double.TryParse(y, CultureInfo.InvariantCulture, out var top) ? (left, top) : null;

    /// <summary>The panel or the bird lies over a thing that it points at: it lets that show through.</summary>
    public void GiveWay(IReadOnlyList<Box> marks) { _marks = marks; Refresh(); }

    /// <summary>Settings may have changed.</summary>
    public void Apply() => ShowModel();

    /// <summary>A dot on the bird, and words for it, when there is a new version.</summary>
    public void ShowUpdate() => Refresh();

    /// <summary>The bird shows from now on.</summary>
    public void Start() { _isStarted = true; Refresh(); }

    // Typing -----------------------------------------------------------------------------

    public void ToggleTyping()
    {
        if (IsTyping && !IsAsking) { StopTyping(); GiveBack(); }
        else { IsTyping = true; Refresh(); }
    }

    private void StopTyping()
    {
        if (!IsTyping) return;
        IsTyping = false;
        Refresh();
    }

    /// <summary>The window the person came from gets the keyboard back, before anything is typed into it.</summary>
    private void GiveBack()
    {
        StopTyping();
        Push();
    }

    // What shows ---------------------------------------------------------------------------

    /// <summary>Drawn once for all that changes together.</summary>
    private void Refresh()
    {
        if (_isDue) return;
        _isDue = true;
        _ui.BeginInvoke(Push);
    }

    private void Push()
    {
        _isDue = false;
        if (!_isStarted || !GnomeShell.Here.IsThere) return;
        var state = JsonSerializer.Serialize(State(), Json);
        if (state == _sent) return;
        if (GnomeShell.Here.Show(state)) _sent = state;
    }

    private object State()
    {
        var types = IsTyping && !IsAsking;
        var (awake, waits) = (_host.Voice.IsAwake, _host.Voice.WaitsForWords);
        if ((awake || waits) && !_attentionTimer.IsEnabled) _attentionTimer.Start();
        var line = _running ? _host.Session.IsPaused ? "Paused, because you took over" : _status
            : _word.Length > 0 ? _word : waits ? "I\u2019m listening" : _isCardOpen ? _title : "";
        // Awake, and nobody says anything: only a small sign of it, that hides nothing.
        var isSmall = line.Length == 0 && !types && !_isCardOpen;
        var isOpen = !isSmall || awake && _listening;
        var isDone = !_running && _word == "Done.";
        var isBusy = (_running || _thinks) && !IsAsking;
        var news = _host.Updater.Updates.New?.Name;
        var stops = _listening && _host.Settings.Listening == ListeningMode.WhileHeld;
        var name = _host.Voice.Name.Name;
        return new
        {
            Bird = new
            {
                Shown = !_host.Settings.HideWhenIdle || _running || types || IsAsking || _isCardOpen || _word.Length > 0 || waits,
                X = _host.Settings.BirdX, Y = _host.Settings.BirdY,
                Ring = awake || waits || _running ? 2 : _listening ? 1 : 0, Flies = _running, News = news is not null,
                Tip = (_host.Voice.IsListening ? $"Say \u201CHey {name}\u201D, or click me." : $"Click me, or press {KeyCombo.Parse(_host.Settings.AskHotKey)?.Display}.") + (news is null ? "" : $"\nVersion {news} is here: right-click me to get it."),
            },
            Panel = !isOpen ? null : new
            {
                X = _host.Settings.PanelX, Y = _host.Settings.PanelY, Small = isSmall,
                Line = types ? "" : line, Types = types, Focus = IsTyping, Hint = "What should I do?", Earlier = types ? _earlier.TakeLast(30).ToArray() : null,
                Request = _running && !types && _title.Length > 0 && _status != _title.Trim('\u201C', '\u201D') ? _title : "",
                Mic = types && _host.Settings.VoiceOn, MicTip = stops ? "Stop listening" : "Speak",
                Stop = _running && !types, Resume = _host.Session.IsPaused && !types, Close = _isCardOpen && !_running && !types && !IsAsking, Tick = isDone,
                Wave = !types && !isDone && !_host.Session.IsPaused && (_running || _listening) && !(_isCardOpen && !_running && !IsAsking) ? isBusy ? "works" : "hears" : "",
                Flies = isBusy && !_host.Session.IsPaused,
                Card = !_isCardOpen ? null : new
                {
                    Steps = _host.Settings.ShowSteps && _steps.Count > 0 && !IsAsking ? _steps.Select(s => new { s.Title, s.State }).ToArray() : null,
                    Reply = IsAsking ? "" : _reply,
                    Question = IsAsking ? new
                    {
                        Text = _question, Detail = _detail, Note = _note,
                        Hint = _listening ? "Say " + string.Join(", ", _choices[..^1].Select(c => $"\u201C{c.Label.ToLowerInvariant()}\u201D")) + $" or \u201C{_choices[^1].Label.ToLowerInvariant()}\u201D." : "",
                        Choices = _choices.Select(c => new { c.Label, c.Value }).ToArray(),
                    } : null,
                    Buttons = IsAsking || _running ? null : new[] { (_canUndo, "undo", "Undo"), (_canCopy, "copy", "Copy"), (_canBig, "big", _big), (_canFix, "fix", "Get the model\u2026") }.Where(b => b.Item1).Select(b => new { Id = b.Item2, Label = b.Item3 }).ToArray(),
                    Where = IsAsking || _running ? "" : _where,
                },
            },
            Menu = Menu().Select(m => m is null ? null : new { m.Id, m.Label, m.On }).ToArray(),
            Marks = _marks.Select(m => new[] { m.X, m.Y, m.Width, m.Height }).ToArray(),
        };
    }

    private sealed record Item(string Id, string Label, Action Act, bool On = false);

    /// <summary>What a right click on the bird offers, and the bird in the bar at the top; null is a line between.</summary>
    private List<Item?> Menu()
    {
        List<Item?> menu = [];
        var s = _host.Settings;
        if (_host.Updater.Updates.New is { } news) menu.AddRange([new("update", $"Update to {news.Name}", () => _ = _host.Updater.UpdateAsync()), null]);
        menu.Add(new("ask", "Type a request", _host.Ask));
        if (s.VoiceOn) menu.Add(new("speak", "Speak", _host.Voice.Toggle));
        menu.Add(new("steps", "Show each step", () => { s.ShowSteps = !s.ShowSteps; s.Save(); }, s.ShowSteps));
        if (s.VoiceOn) menu.Add(new("heard", "What I heard\u2026", () => Tell(_host.Voice.Lately)));
        menu.Add(new("did", "What I did\u2026", () => _host.OpenSettings("History")));
        menu.Add(new("settings", "Settings\u2026", () => _host.OpenSettings()));
        if (s.BirdX is not null || s.PanelX is not null) menu.Add(new("home", "Back to its place", () => { (s.BirdX, s.BirdY, s.PanelX, s.PanelY) = (null, null, null, null); s.Save(); }));
        menu.AddRange([null, new("quit", "Quit Tasklark", _host.Quit)]);
        return menu;
    }

    /// <summary>A short word in the line, for a few seconds. More of them open the card.</summary>
    public void Say(string text)
    {
        if (text.Length > OneLine && !_running) { Tell(text); return; }
        ShowWord(text, text.Length < 12 ? 2 : 4.5);
    }

    /// <summary>What was heard, at once: whether it was right can be seen before anything is done.</summary>
    public void ShowHeard(string text) { if (!IsTaken) ShowWord($"\u201C{Tasklark.Text.OneLine(text.TrimEnd('.'), 80)}\u201D", 3); }

    /// <summary>It heard its name, and the sentence goes on.</summary>
    public void ShowCalled() { if (!IsTaken) ShowWord("I\u2019m listening", 6); }

    /// <summary>It was no language of the quick ears: the patient one takes a few seconds.</summary>
    public void ShowThinking() { if (!IsTaken) ShowWord("One moment\u2026", 9, thinks: true); }

    private bool IsTaken => _running || IsAsking || IsTyping;

    /// <summary>`wasCalled`: somebody waits for an answer, and nothing came of the sentence.</summary>
    public void StopThinking(bool wasCalled)
    {
        if (!_thinks) return;
        if (wasCalled) { Say("Say that again, please."); return; }
        _wordTimer.Stop();
        (_word, _thinks) = ("", false);
        Refresh();
    }

    private void ShowWord(string text, double seconds, bool thinks = false)
    {
        (_word, _thinks) = (text, thinks);
        _wordTimer.Stop();
        _wordTimer.Interval = TimeSpan.FromSeconds(seconds);
        _wordTimer.Start();
        Refresh();
    }

    /// <summary>More than a word: in the card, until it is closed or the next request.</summary>
    public void Tell(string text) { _title = _host.Voice.Name.Name; ShowReply(text); }

    /// <summary>Whether it is awake may have changed.</summary>
    public void ShowAwake() => Refresh();

    public void ShowModel()
    {
        _where = _isBig ? $"By {_by}, {(_host.IsJobHere ? "on this PC" : "on the internet")}" : _host.Model.IsInstalled ? "On this PC" : "No model yet: only plain commands work";
        Refresh();
    }

    public void ShowListening(bool on) { _listening = on; Refresh(); }

    public void ShowLevel(float level)
    {
        // Twenty times a second is as much as anybody sees.
        if (!_listening || _running && !IsAsking || Environment.TickCount64 - _levelAt < 50) return;
        _levelAt = Environment.TickCount64;
        GnomeShell.Here.Level(level);
    }

    public void OnSession(SessionEvent e)
    {
        switch (e)
        {
            case SessionEvent.Started started:
                _running = true;
                _wordTimer.Stop();
                (_word, _thinks) = ("", false);
                _steps.Clear();
                _stepsBefore = 0;
                (_isBig, _by) = (started.By is not null, started.By ?? "");
                ShowModel();
                _title = $"\u201C{Tasklark.Text.OneLine(started.Request, 80)}\u201D";
                _status = started.IsJob ? "Thinking\u2026" : Tasklark.Text.OneLine(started.Request, 80);
                HideCard(force: true);
                break;
            case SessionEvent.Proposed proposed:
                _steps.Add(new StepRow(Tasklark.Text.OneLine(proposed.Step.Title, 120)));
                _status = Tasklark.Text.OneLine(proposed.Step.Title, 80);
                Shorten();
                if (_host.Settings.ShowSteps) OpenCard();
                break;
            case SessionEvent.StepDone done:
                if (_steps.LastOrDefault(s => s.State == "Now") is { } row) row.State = done.Ok ? "Done" : "Failed";
                break;
            // Of a big job it is what is done now; of a question to this PC the answer, as far as it is written.
            case SessionEvent.Reply reply when _isBig: _status = Tasklark.Text.OneLine(reply.Text, 120); break;
            case SessionEvent.Reply reply when reply.Text.Length > OneLine: _reply = reply.Text; OpenCard(); break;
            case SessionEvent.Ended ended: End(ended.Outcome); break;
        }
        Refresh();
    }

    private void End(Outcome outcome)
    {
        _running = false;
        foreach (var row in _steps.Where(s => s.State == "Now")) row.State = outcome.Kind == OutcomeKind.Shown ? "Shown" : "Failed";
        // The AI for big jobs goes on where the small planner stopped: there is nothing to say yet.
        if (_host.WillPassOn(outcome) || outcome.Message.Length == 0) return;
        var offers = outcome.Kind is OutcomeKind.Failed or OutcomeKind.Declined && !_isBig && (_host.CanDoBig || !_host.Model.IsInstalled);
        if (outcome.Message.Length <= OneLine && !offers) { _isCardOpen = false; Say(outcome.Message); return; }
        ShowReply(outcome.Message);
        _canUndo = _host.Session.CanUndo;
        _canCopy = outcome.Kind == OutcomeKind.Answered;
        _canFix = offers && !_host.Model.IsInstalled;
        _big = $"Let {_host.Ai.NameOf(_host.Settings.Ai)} do it";
        _canBig = offers && _host.CanDoBig;
    }

    /// <summary>A big job has many steps: the last few show, and how many there were before them.</summary>
    private void Shorten()
    {
        while (_steps.Count > 5)
        {
            _steps.RemoveAt(_stepsBefore > 0 ? 1 : 0);
            _stepsBefore++;
            var before = new StepRow(_stepsBefore == 1 ? "1 step before" : $"{_stepsBefore} steps before") { State = "Done" };
            if (_stepsBefore > 1) _steps[0] = before; else _steps.Insert(0, before);
        }
    }

    // The card -----------------------------------------------------------------------------

    private void OpenCard()
    {
        _cardTimer.Stop();
        _isCardOpen = true;
    }

    /// <summary>It goes by itself once there was time to read it. The mouse on it keeps it.</summary>
    private void ShowReply(string text)
    {
        _canUndo = _canCopy = _canFix = _canBig = false;
        _reply = text;
        OpenCard();
        Refresh();
        _cardTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(4 + text.Length / 14.0, 6, 30));
        if (!_isOver) _cardTimer.Start();
    }

    private void HideCard(bool force = false)
    {
        _cardTimer.Stop();
        if (!force && (_running || IsAsking)) return;
        _isCardOpen = false;
        _reply = "";
        Refresh();
    }

    // Questions ----------------------------------------------------------------------------

    /// <summary>`risky`: no program may say yes, only a real click or key, or the voice of the person. No is always taken.</summary>
    public async Task<string?> AskAsync(string question, string detail, bool risky, CancellationToken ct, params (string Label, string Value)[] choices)
    {
        (_risky, _choices, _question, _detail, _note) = (risky, choices, question, detail, "");
        var answer = _answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        OpenCard();
        Refresh();
        _host.Voice.ListenForAnswer(true);
        try
        {
            await using var stop = ct.Register(() => answer.TrySetCanceled(ct));
            return await answer.Task;
        }
        finally
        {
            _answer = null;
            _host.Voice.ListenForAnswer(false);
            if (!_host.Settings.ShowSteps) _isCardOpen = false;
            GiveBack();
            Refresh();
        }
    }

    private void Answer(string value)
    {
        if (_risky && value != "no" && !_host.AnsweredByHand)
        {
            Refuse("That was no click of yours. Please click it yourself.");
            return;
        }
        _answer?.TrySetResult(value);
    }

    /// <summary>"Always", "yes", "no, leave it". False when it is no answer.</summary>
    public bool AnswerByVoice(string said)
    {
        if (SpeechGate.Choose(said, _choices) is not { } value) return false;
        _answer?.TrySetResult(value);
        return true;
    }

    public void Refuse(string why) { _note = why; Refresh(); }

    /// <summary>Clicks go through to the window below until the result is disposed.</summary>
    public IDisposable StepAside()
    {
        GnomeShell.Here.Aside(true);
        return new Aside();
    }

    private sealed class Aside : IDisposable { public void Dispose() => GnomeShell.Here.Aside(false); }
}
