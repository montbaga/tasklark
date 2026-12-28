using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Tasklark.Voice;
using Tasklark.Win;

namespace Tasklark.App.Ui;

public sealed class StepRow(string title) : INotifyPropertyChanged
{
    private string _state = "Now";
    public string Title { get; } = title;
    public string State { get => _state; set { _state = value; PropertyChanged?.Invoke(this, new(null)); } }
    public string Mark => _state switch { "Done" => "\uE73E", "Failed" => "\uE711", "Shown" => "\uE7B3", _ => "\uE72A" };
    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// The panel that opens at the top of the screen when Tasklark is called: one line with what it hears or does, and
/// under it, for a moment, a question or an answer that needs more room. When there is nothing to say it is gone, and
/// only the small bird is left. It leaves the other windows the keyboard, except while somebody types a request.
/// </summary>
public partial class BarWindow : Window
{
    /// <summary>What still fits in the line.</summary>
    private const int OneLine = 44;

    private readonly Host _host;
    private readonly ObservableCollection<StepRow> _steps = [];
    private readonly List<string> _earlier = [];
    private readonly DispatcherTimer _wordTimer = new(), _cardTimer = new();
    /// <summary>Runs out when the person rests while typing: a good moment to read the window.</summary>
    private readonly DispatcherTimer _typingTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    /// <summary>"I'm listening" and being awake run out by the clock, and nothing else tells.</summary>
    private readonly DispatcherTimer _attentionTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int _earlierAt;
    private TaskCompletionSource<string?>? _answer;
    private (string Label, string Value)[] _choices = [];
    private bool _risky, _running, _listening, _isBig, _open, _thinks;
    private int _stepsBefore;
    private string _by = "", _word = "", _status = "", _title = "";
    private Point? _pressedAt;
    private readonly BirdWindow _bird;

    public bool IsTyping { get; private set; }
    public bool IsAsking => _answer is not null;
    /// <summary>Nobody types, and it says nothing that somebody may still be reading.</summary>
    public bool IsQuiet => !IsTyping && !IsAsking && _word.Length == 0 && Card.Visibility != Visibility.Visible;

    public BarWindow(Host host)
    {
        _host = host;
        InitializeComponent();
        Resources.MergedDictionaries.Add(Theme.Night);
        Steps.ItemsSource = _steps;
        _bird = new BirdWindow(host);
        _bird.Pressed += _host.Ask;
        _bird.MenuAsked += () => OpenMenu(_bird.Button);
        SourceInitialized += (_, _) => BirdWindow.SetStyle(this, BirdWindow.NoActivate | BirdWindow.ToolWindow, true);
        Deactivated += (_, _) => StopTyping();
        // Windows may pick one of these when the window in front closes.
        foreach (var window in new Window[] { this, _bird }) window.Activated += (_, _) => Dispatcher.BeginInvoke(() => LetGo(window), DispatcherPriority.Background);
        Input.TextChanged += (_, _) =>
        {
            Refresh();
            _typingTimer.Stop();
            if (Input.Text.Length > 2) _typingTimer.Start();
        };
        _typingTimer.Tick += (_, _) => { _typingTimer.Stop(); _host.Session.ReadAhead(); };
        PreviewKeyDown += OnKey;
        All.MouseEnter += (_, _) => { Opacity = 1; _cardTimer.Stop(); };
        All.MouseLeave += (_, _) => { if (Card.Visibility == Visibility.Visible && !IsAsking && !_running) _cardTimer.Start(); };
        Line.MouseLeftButtonDown += (_, e) => _pressedAt = e.GetPosition(this);
        Line.MouseMove += OnDrag;
        All.MouseRightButtonUp += (_, _) => OpenMenu(Line);
        MicButton.Click += (_, _) => { GiveBack(); _host.Voice.Toggle(); };
        StopButton.Click += (_, _) => _host.Stop();
        ResumeButton.Click += (_, _) => { GiveBack(); _host.Session.Resume(); };
        CloseCard.Click += (_, _) => { if (IsAsking) _answer?.TrySetResult("no"); HideCard(); };
        UndoButton.Click += (_, _) => { HideCard(); GiveBack(); _host.Undo(); };
        CopyButton.Click += (_, _) => { try { Clipboard.SetText(Reply.Text); Say("Copied."); } catch (System.Runtime.InteropServices.COMException) { Say("Another app holds the clipboard. Try again."); } };
        FixButton.Click += (_, _) => _host.OpenSettings("Models");
        BigButton.Click += (_, _) => { HideCard(); GiveBack(); _host.RunLastBig(); };
        _wordTimer.Tick += (_, _) => { _wordTimer.Stop(); (_word, _thinks) = ("", false); Refresh(); };
        _cardTimer.Tick += (_, _) => HideCard();
        _attentionTimer.Tick += (_, _) => { if (_host.Voice is not ({ IsAwake: true } or { WaitsForWords: true })) _attentionTimer.Stop(); Refresh(); };
        Refresh();
    }

    /// <summary>The panel or the bird lies over a thing that it points at: it lets that show through.</summary>
    public void GiveWay(IReadOnlyList<Box> marks)
    {
        foreach (var (window, what) in new (Window, FrameworkElement)[] { (this, All), (_bird, (FrameworkElement)_bird.Button) })
        {
            if (!window.IsVisible) continue;
            var (from, to) = (what.PointToScreen(new Point(0, 0)), what.PointToScreen(new Point(what.ActualWidth, what.ActualHeight)));
            var own = new Box((int)from.X, (int)from.Y, (int)(to.X - from.X), (int)(to.Y - from.Y));
            window.Opacity = !what.IsMouseOver && marks.Any(m => !m.Intersect(own).IsEmpty) ? 0.12 : 1;
        }
    }

    /// <summary>Settings may have changed.</summary>
    public void Apply()
    {
        _bird.Settle();
        Settle();
        ShowUpdate();
        Refresh();
        ShowModel();
    }

    /// <summary>A dot on the bird, and words for it, when there is a new version.</summary>
    public void ShowUpdate()
    {
        var news = _host.Updater.Updates.New?.Name;
        _bird.HasNews = news is not null;
        System.Windows.Automation.AutomationProperties.SetName(_bird.Button, news is null ? "Tasklark" : $"Tasklark, version {news} is here");
        ((FrameworkElement)_bird.Button).ToolTip = (_host.Voice.IsListening ? $"Say \u201CHey {_host.Voice.Name.Name}\u201D, or click me." : $"Click me, or press {KeyCombo.Parse(_host.Settings.AskHotKey)?.Display}.")
            + (news is null ? "" : $"\nVersion {news} is here: right-click me to get it.");
    }

    /// <summary>The bird shows from now on.</summary>
    public void Start() { _bird.Settle(); Refresh(); }

    /// <summary>At the top, in the middle, unless it was dragged somewhere else.</summary>
    private void Settle()
    {
        var area = SystemParameters.WorkArea;
        var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        Left = Math.Clamp((_host.Settings.PanelX ?? area.Left + area.Width / 2) - Width / 2, all.Left - Width / 2 + 60, all.Right - Width / 2 - 60);
        Top = Math.Clamp(_host.Settings.PanelY ?? area.Top + 2, all.Top, Math.Max(all.Top, all.Bottom - 80));
        // The bird was put there: then right under it.
        var bird = _bird.Place;
        if (bird.IntersectsWith(new Rect(Left + 60, Top, Width - 120, 60))) Top = bird.Bottom - 6;
    }

    // Typing -----------------------------------------------------------------------------

    public void ToggleTyping()
    {
        if (IsTyping && !IsAsking) { StopTyping(); GiveBack(); }
        else StartTyping();
    }

    private void StartTyping()
    {
        IsTyping = true;
        Refresh();
        BirdWindow.SetStyle(this, BirdWindow.NoActivate, false);
        Activate();
        if (IsAsking && Choices.Children.Count > 0) ((Button)Choices.Children[^1]).Focus();
        else { Input.Focus(); Input.SelectAll(); }
    }

    private void StopTyping()
    {
        if (!IsTyping) return;
        IsTyping = false;
        BirdWindow.SetStyle(this, BirdWindow.NoActivate, true);
        Refresh();
    }

    /// <summary>The window the person came from gets the keyboard back.</summary>
    private void GiveBack()
    {
        if (_host.Desktop.FrontWindow() is { } window && IsActive) WindowsDesktop.Activate(window.Handle);
        StopTyping();
    }

    /// <summary>Only typing needs the keyboard: otherwise it belongs to the app below.</summary>
    private void LetGo(Window window)
    {
        if (IsTyping || !window.IsActive || Mouse.Captured is not null || _host.Desktop.FrontWindow() is not { } last) return;
        Native.SetForegroundWindow(last.Handle);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_running) _host.Stop();
            else if (Input.Text.Length > 0) Input.Clear();
            else { HideCard(); GiveBack(); }
        }
        else if (!Input.IsKeyboardFocused) return;
        else if (e.Key == Key.Enter && !_running)
        {
            e.Handled = true;
            var request = Input.Text.Trim();
            if (request.Length == 0) return;
            _earlier.Remove(request);
            _earlier.Add(request);
            _earlierAt = _earlier.Count;
            Input.Clear();
            GiveBack();
            _host.Run(request);
        }
        else if (e.Key is Key.Up or Key.Down && _earlier.Count > 0)
        {
            e.Handled = true;
            _earlierAt = Math.Clamp(_earlierAt + (e.Key == Key.Up ? -1 : 1), 0, _earlier.Count);
            Input.Text = _earlierAt < _earlier.Count ? _earlier[_earlierAt] : "";
            Input.CaretIndex = Input.Text.Length;
        }
    }

    // What shows ---------------------------------------------------------------------------

    private void Refresh()
    {
        var types = IsTyping && !IsAsking;
        var isOpen = Card.Visibility == Visibility.Visible;
        var (awake, waits) = (_host.Voice?.IsAwake == true, _host.Voice?.WaitsForWords == true);
        _bird.Show(_listening, awake || waits, _running);
        if ((awake || waits) && !_attentionTimer.IsEnabled) _attentionTimer.Start();
        if (!_host.Settings.HideWhenIdle || _running || types || IsAsking || isOpen || _word.Length > 0 || waits) { if (!_bird.IsVisible) _bird.Show(); }
        else _bird.Hide();

        var line = _running ? _host.Session.IsPaused ? "Paused, because you took over" : _status
            : _word.Length > 0 ? _word : waits ? "I\u2019m listening" : isOpen ? _title : "";
        // Awake, and nobody says anything: only a small sign of it, that hides nothing.
        var isSmall = line.Length == 0 && !types && !isOpen;
        if (isSmall && !(awake && _listening)) { Close(slowly: true); return; }

        var isDone = !_running && _word == "Done.";
        Line.Height = isSmall ? 36 : 52;
        (Perch.Width, Perch.Height, Lark.Width, Lark.Height) = isSmall ? (40, 36, 21, 17.5) : (52, 52, 28, 23);
        Words.Visibility = isSmall ? Visibility.Collapsed : Visibility.Visible;
        Input.Visibility = types ? Visibility.Visible : Visibility.Collapsed;
        MicButton.Visibility = types && _host.Settings.VoiceOn ? Visibility.Visible : Visibility.Collapsed;
        ShowWords(types ? Input.Text.Length == 0 ? "What should I do?" : "" : line);
        Hint.SetResourceReference(TextBlock.ForegroundProperty, types ? "InkSoft" : "Ink");
        Hint.Margin = types ? new Thickness(3, 0, 0, 0) : default;
        Request.Text = _title;
        Request.Visibility = _running && !types && _title.Length > 0 && _status != _title.Trim('\u201C', '\u201D') ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = _running && !types ? Visibility.Visible : Visibility.Collapsed;
        ResumeButton.Visibility = _host.Session.IsPaused && !types ? Visibility.Visible : Visibility.Collapsed;
        CloseCard.Visibility = isOpen && !_running && !types && !IsAsking ? Visibility.Visible : Visibility.Collapsed;
        Tick.Visibility = isDone ? Visibility.Visible : Visibility.Collapsed;
        Voice.Visibility = !types && !isDone && !_host.Session.IsPaused && (_running || _listening) && !(isOpen && !_running && !IsAsking) ? Visibility.Visible : Visibility.Collapsed;
        var isBusy = (_running || _thinks) && !IsAsking;
        Voice.Mode = isBusy ? WaveMode.Works : WaveMode.Hears;
        Voice.SetResourceReference(Wave.FillProperty, isBusy ? "Mint" : "Gold");
        Lark.Flies = isBusy && !_host.Session.IsPaused;
        Steps.Visibility = _host.Settings.ShowSteps && _steps.Count > 0 && !IsAsking ? Visibility.Visible : Visibility.Collapsed;
        if (_running || !_listening) Glow.Opacity = 0;
        Open();
    }

    /// <summary>New words come up softly.</summary>
    private void ShowWords(string text)
    {
        if (Hint.Text == text) return;
        Hint.Text = text;
        if (!_open || !Growing.Moves || text.Length == 0) return;
        Rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = Ease });
        Said.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    private static readonly IEasingFunction Ease = new QuinticEase { EasingMode = EasingMode.EaseOut };

    /// <summary>It starts as a circle with the bird in it, and opens to both sides.</summary>
    private void Open()
    {
        if (_open) return;
        _open = true;
        Opacity = 1;
        if (!IsVisible)
        {
            Settle();
            Shell.StartFrom(52);
            Show();
        }
        Lark.Flutter();
        _bird.Flutter();
        Animate(1, 0, 1, 260);
    }

    private void Close(bool slowly)
    {
        if (!_open) { if (IsVisible && !slowly) Hide(); return; }
        _open = false;
        Voice.Mode = WaveMode.Still;
        Lark.Flies = false;
        Glow.Opacity = 0;
        if (!slowly || !Growing.Moves) { Hide(); return; }
        Animate(0, -10, 0.9, 170, () => { if (!_open) Hide(); });
    }

    private void Animate(double seen, double slide, double size, int ms, Action? then = null)
    {
        var time = TimeSpan.FromMilliseconds(Growing.Moves ? ms : 0);
        if (seen == 1 && All.Opacity == 1 && Slide.Y == 0 && Size.ScaleX == 1) (All.Opacity, Slide.Y, Size.ScaleX, Size.ScaleY) = (0, -14, 0.86, 0.86);
        var fade = new DoubleAnimation(seen, time) { EasingFunction = Ease };
        if (then is not null) fade.Completed += (_, _) => then();
        All.BeginAnimation(OpacityProperty, fade);
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(slide, time) { EasingFunction = Ease });
        Size.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(size, time) { EasingFunction = Ease });
        Size.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(size, time) { EasingFunction = Ease });
    }

    /// <summary>A short word in the line, for a few seconds. More of them open the card.</summary>
    public void Say(string text)
    {
        if (text.Length > OneLine && !_running) { _title = _host.Voice.Name.Name; ShowReply(text); return; }
        ShowWord(text, text.Length < 12 ? 2 : 4.5);
        Announce(Hint);
    }

    /// <summary>What was heard, at once: whether it was right can be seen before anything is done.</summary>
    public void ShowHeard(string text)
    {
        if (_running || IsAsking || IsTyping) return;
        ShowWord($"\u201C{Tasklark.Text.OneLine(text.TrimEnd('.'), 80)}\u201D", 3);
    }

    /// <summary>It heard its name, and the sentence goes on.</summary>
    public void ShowCalled()
    {
        if (_running || IsAsking || IsTyping) return;
        ShowWord("I\u2019m listening", 6);
    }

    /// <summary>It was no language of the quick ears: the patient one takes a few seconds.</summary>
    public void ShowThinking()
    {
        if (_running || IsAsking || IsTyping) return;
        ShowWord("One moment\u2026", 9, thinks: true);
    }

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

    private static void Announce(UIElement element) =>
        (UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    public void ShowModel() => Where.Text = _isBig ? $"By {_by}, {(_host.IsJobHere ? "on this PC" : "on the internet")}" : _host.Model.IsInstalled ? "On this PC" : "No model yet: only plain commands work";

    public void ShowListening(bool on)
    {
        _listening = on;
        var stops = on && _host.Settings.Listening == ListeningMode.WhileHeld;
        MicButton.ToolTip = stops ? "Stop listening" : "Speak";
        System.Windows.Automation.AutomationProperties.SetName(MicButton, stops ? "Stop listening" : "Speak");
        Refresh();
    }

    public void ShowLevel(float level)
    {
        if (!_listening || !_open || _running && !IsAsking) return;
        Voice.Hear(level);
        var glow = Glow.Opacity + (Math.Min(0.85, level * 2.4) - Glow.Opacity) * 0.3;
        if (Math.Abs(glow - Glow.Opacity) > 0.01) Glow.Opacity = glow < 0.02 ? 0 : glow;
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
            case SessionEvent.Reply reply when reply.Text.Length > OneLine: SetReply(reply.Text); OpenCard(); break;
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
        if (outcome.Message.Length <= OneLine && !offers) { Card.Visibility = Visibility.Collapsed; Say(outcome.Message); return; }
        ShowReply(outcome.Message);
        UndoButton.Visibility = _host.Session.CanUndo ? Visibility.Visible : Visibility.Collapsed;
        CopyButton.Visibility = outcome.Kind == OutcomeKind.Answered ? Visibility.Visible : Visibility.Collapsed;
        FixButton.Visibility = offers && !_host.Model.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
        BigButton.Content = $"Let {_host.Ai.NameOf(_host.Settings.Ai)} do it";
        BigButton.Visibility = offers && _host.CanDoBig ? Visibility.Visible : Visibility.Collapsed;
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

    private void SetReply(string text)
    {
        Reply.Text = text;
        Reply.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenCard()
    {
        _cardTimer.Stop();
        Card.Visibility = Visibility.Visible;
        Foot.Visibility = IsAsking || _running ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>It goes by itself once there was time to read it. The mouse on it keeps it.</summary>
    private void ShowReply(string text)
    {
        UndoButton.Visibility = CopyButton.Visibility = FixButton.Visibility = BigButton.Visibility = Visibility.Collapsed;
        SetReply(text);
        OpenCard();
        Refresh();
        Announce(Reply);
        _cardTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(4 + text.Length / 14.0, 6, 30));
        if (!All.IsMouseOver) _cardTimer.Start();
    }

    private void HideCard(bool force = false)
    {
        _cardTimer.Stop();
        if (!force && (_running || IsAsking)) return;
        Card.Visibility = Visibility.Collapsed;
        SetReply("");
        Refresh();
    }

    // Questions ----------------------------------------------------------------------------

    /// <summary>`risky`: no program may say yes, only a real click or key, or the voice of the person. No is always taken.</summary>
    public async Task<string?> AskAsync(string question, string detail, bool risky, CancellationToken ct, params (string Label, string Value)[] choices)
    {
        var answer = _answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        (_risky, _choices) = (risky, choices);
        QuestionText.Text = question;
        QuestionDetail.Text = detail;
        QuestionDetail.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        QuestionNote.Visibility = Visibility.Collapsed;
        QuestionHint.Text = "Say " + string.Join(", ", choices[..^1].Select(c => $"\u201C{c.Label.ToLowerInvariant()}\u201D")) + $" or \u201C{choices[^1].Label.ToLowerInvariant()}\u201D.";
        QuestionHint.Visibility = _listening ? Visibility.Visible : Visibility.Collapsed;
        Choices.Children.Clear();
        foreach (var (label, value) in choices)
        {
            var button = new Button { Content = label, Margin = new Thickness(0, 0, 6, 0), FontSize = 13.5, MinHeight = 34, Padding = new Thickness(16, 5, 16, 6), Style = (Style)FindResource(Choices.Children.Count == 0 ? "Main" : "Quiet") };
            button.Click += (_, _) => Answer(value);
            Choices.Children.Add(button);
        }
        var reply = Reply.Visibility;
        Reply.Visibility = Visibility.Collapsed;
        Question.Visibility = Visibility.Visible;
        OpenCard();
        Refresh();
        Announce(QuestionText);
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
            Question.Visibility = Visibility.Collapsed;
            Reply.Visibility = reply;
            if (!_host.Settings.ShowSteps) Card.Visibility = Visibility.Collapsed;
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

    public void Refuse(string why)
    {
        QuestionNote.Text = why;
        QuestionNote.Visibility = Visibility.Visible;
        Announce(QuestionNote);
    }

    // The window itself ------------------------------------------------------------------------

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressedAt is not { } from || (e.GetPosition(this) - from).Length < 5) return;
        _pressedAt = null;
        DragMove();
        (_host.Settings.PanelX, _host.Settings.PanelY) = (Left + Width / 2, Top);
        _host.Settings.Save();
    }

    private void OpenMenu(UIElement at)
    {
        var menu = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string label, Action act, bool? on = null)
        {
            var item = new MenuItem { Header = label, IsChecked = on == true };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
        }
        if (_host.Updater.Updates.New is { } news)
        {
            Add($"Update to {news.Name}", () => _ = _host.Updater.UpdateAsync());
            menu.Items.Add(new Separator());
        }
        Add("Type a request", _host.Ask);
        if (_host.Settings.VoiceOn) Add("Speak", _host.Voice.Toggle);
        Add("Show each step", () => { _host.Settings.ShowSteps = !_host.Settings.ShowSteps; _host.Settings.Save(); }, _host.Settings.ShowSteps);
        if (_host.Settings.VoiceOn) Add("What I heard\u2026", () => Tell(_host.Voice.Lately));
        Add("What I did\u2026", () => _host.OpenSettings("History"));
        Add("Settings\u2026", () => _host.OpenSettings());
        if (_host.Settings.BirdX is not null || _host.Settings.PanelX is not null)
            Add("Back to its place", () => { (_host.Settings.BirdX, _host.Settings.BirdY, _host.Settings.PanelX, _host.Settings.PanelY) = (null, null, null, null); _host.Settings.Save(); });
        menu.Items.Add(new Separator());
        Add("Quit Tasklark", _host.Quit);
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() => { LetGo(this); LetGo(_bird); }, DispatcherPriority.Background);
        menu.IsOpen = true;
    }

    /// <summary>Clicks go through to the window below until the result is disposed.</summary>
    public IDisposable StepAside()
    {
        foreach (var window in new Window[] { this, _bird }) BirdWindow.SetStyle(window, BirdWindow.ClickThrough, true);
        return new Aside(this);
    }

    private sealed class Aside(BarWindow bar) : IDisposable
    {
        public void Dispose() => bar.Dispatcher.Invoke(() => { foreach (var window in new Window[] { bar, bar._bird }) BirdWindow.SetStyle(window, BirdWindow.ClickThrough, false); });
    }
}
