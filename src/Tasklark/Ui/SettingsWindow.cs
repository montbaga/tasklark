#pragma warning disable WPF0001 // ThemeMode: the look of Windows 11 for the standard controls.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Tasklark.Agents;
using Tasklark.Models;
using Tasklark.Voice;
using Tasklark.Win;

namespace Tasklark.App.Ui;

/// <summary>Every page is drawn anew from the settings, so nothing in it can be out of date.</summary>
public sealed partial class SettingsWindow : Window
{
    private readonly Host _host;
    private readonly ListBox _pages = new() { Width = 190, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Margin = new Thickness(8, 12, 0, 12) };
    private readonly ScrollViewer _view = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(28, 20, 28, 28) };
    private readonly Dictionary<string, (CancellationTokenSource Stop, string Text, double Share)> _downloads = [];
    private readonly Dictionary<string, string> _problems = [];
    private StackPanel _page = new();
    private bool _drawing;

    private Settings S => _host.Settings;
    /// <summary>A model is on its way here.</summary>
    public bool Gets => _downloads.Count > 0;

    public SettingsWindow(Host host)
    {
        _host = host;
        ThemeMode = ThemeMode.System;
        (Title, Width, Height, MinWidth, MinHeight, WindowStartupLocation) = ("Tasklark", 860, 700, 640, 420, WindowStartupLocation.CenterScreen);
        FontFamily = (FontFamily)FindResource("TextFont");
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Tasklark;component/Tasklark.ico"));
        foreach (var name in (string[])["Welcome", "General", "Actions", "AI", "Voice", "Models", "Agents", "History"]) _pages.Items.Add(new ListBoxItem { Content = name switch { "Agents" => "Agents (MCP)", "AI" => "Big jobs", _ => name }, Tag = name, Style = (Style)FindResource("Page") });
        AutomationProperties.SetName(_pages, "Pages");
        _pages.SelectionChanged += (_, _) => { if (!_drawing) Draw(); };
        var both = new DockPanel();
        DockPanel.SetDock(_pages, Dock.Left);
        both.Children.Add(_pages);
        both.Children.Add(_view);
        Content = both;
        // Whoever scrolls the page with the mouse over a closed list wants to scroll, and not another language.
        PreviewMouseWheel += (_, e) =>
        {
            var at = e.OriginalSource as DependencyObject;
            while (at is not null and not ComboBox) at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
            if (at is not ComboBox { IsDropDownOpen: false }) return;
            e.Handled = true;
            _view.ScrollToVerticalOffset(_view.VerticalOffset - e.Delta);
        };
        _host.Updater.Updates.Moved += OnArriving;
        Closed += (_, _) => { _host.Updater.Updates.Moved -= OnArriving; foreach (var d in _downloads.Values) d.Stop.Cancel(); _trying?.Stop.Cancel(); };
    }

    public void Open(string page)
    {
        _search = "";
        var item = _pages.Items.OfType<ListBoxItem>().First(i => (string)i.Tag == page);
        // Much may have happened since this page was drawn.
        if (_pages.SelectedItem == item) Draw(); else _pages.SelectedItem = item;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    /// <summary>The buttons, boxes, dots and bars that Windows would draw in the person's own accent colour, which may be any.</summary>
    private void Tint()
    {
        foreach (var (color, parts) in new[]
        {
            ("Accent", "CheckBoxCheckBackgroundFillChecked CheckBoxCheckBackgroundStrokeChecked CheckBoxCheckBackgroundStrokeCheckedPointerOver RadioButtonOuterEllipseCheckedFill RadioButtonOuterEllipseCheckedStroke RadioButtonOuterEllipseCheckedStrokePointerOver ComboBoxItemPillFillBrush TextControlElevationBorderFocusedBrush TextControlBorderBrushFocused ProgressBarForeground AccentButtonBackground AccentButtonBorderBrush"),
            ("AccentHover", "CheckBoxCheckBackgroundFillCheckedPointerOver CheckBoxCheckBackgroundFillCheckedPressed CheckBoxCheckBackgroundStrokeCheckedPressed RadioButtonCheckOuterEllipseCheckedFillPointerOver RadioButtonCheckOuterEllipseCheckedFillPressed RadioButtonCheckOuterEllipseCheckedStrokePressed AccentButtonBackgroundPointerOver AccentButtonBackgroundPressed AccentButtonBorderBrushPointerOver AccentButtonBorderBrushPressed"),
            ("OnAccent", "AccentButtonForeground AccentButtonForegroundPointerOver AccentButtonForegroundPressed"),
        })
            foreach (var part in parts.Split(' '))
                if (SystemParameters.HighContrast) Resources.Remove(part); else Resources[part] = FindResource(color);
    }

    /// <summary>Something outside of this window changed.</summary>
    public void Refresh()
    {
        // Not under the person's hands.
        if (IsLoaded && Keyboard.FocusedElement is not (TextBox { IsReadOnly: false } or PasswordBox)) Draw();
    }

    private void Draw()
    {
        if (_drawing || _pages.SelectedItem is not ListBoxItem { Tag: string name }) return;
        _drawing = true;
        try
        {
            Tint();
            var at = _view.VerticalOffset;
            var focused = (Keyboard.FocusedElement as FrameworkElement)?.Name;
            var same = _page.Tag as string == name;
            _page = new StackPanel { MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, Tag = name };
            switch (name)
            {
                case "Welcome": Welcome(); break;
                case "General": General(); break;
                case "Actions": Actions(); break;
                case "AI": AiPage(); break;
                case "Voice": VoicePage(); break;
                case "Models": Models(); break;
                case "Agents": AgentsPage(); break;
                case "History": HistoryPage(); break;
            }
            _view.Content = _page;
            if (!same) { _view.ScrollToTop(); return; }
            _view.ScrollToVerticalOffset(at);
            if (string.IsNullOrEmpty(focused)) return;
            _page.UpdateLayout();
            Find(_page, focused)?.Focus();
        }
        finally { _drawing = false; }
    }

    private static FrameworkElement? Find(DependencyObject from, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is FrameworkElement { } f && f.Name == name) return f;
            if (Find(child, name) is { } deeper) return deeper;
        }
        return null;
    }

    // Pieces ---------------------------------------------------------------------------------

    private T Add<T>(T element, double top = 0, Panel? to = null) where T : FrameworkElement
    {
        element.Margin = new Thickness(element.Margin.Left, top, element.Margin.Right, element.Margin.Bottom);
        (to ?? _page).Children.Add(element);
        return element;
    }

    private void Title_(string text, string? about = null)
    {
        var title = Add(new TextBlock { Text = text, FontSize = 26, FontFamily = (FontFamily)FindResource("HeadFont"), TextWrapping = TextWrapping.Wrap });
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        if (about is not null) Note(about, 6);
    }

    private void Head(string text, Panel? to = null) =>
        AutomationProperties.SetHeadingLevel(Add(new TextBlock { Text = text, FontSize = 15, FontWeight = FontWeights.SemiBold }, 26, to), AutomationHeadingLevel.Level2);

    private TextBlock Note(string text, double top = 4, bool bad = false, Panel? to = null)
    {
        var note = Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20 }, top, to);
        note.SetResourceReference(TextBlock.ForegroundProperty, bad ? "Bad" : "InkSoft");
        return note;
    }

    private void Toggle(string id, string label, bool on, Action<bool> set, string? about = null, bool enabled = true)
    {
        var box = Add(new CheckBox { Name = id, IsChecked = on, IsEnabled = enabled, Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap } }, 14);
        AutomationProperties.SetName(box, label);
        if (about is not null) AutomationProperties.SetHelpText(box, about);
        // Not Click: a screen reader switches it without one.
        box.Checked += (_, _) => Change(() => set(true));
        box.Unchecked += (_, _) => Change(() => set(false));
        if (about is not null) Note(about, 2).Margin = new Thickness(28, 2, 0, 0);
    }

    private void Choice(string id, string group, string label, bool on, Action set, string? about = null)
    {
        var button = Add(new RadioButton { Name = id, GroupName = group, IsChecked = on, Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap } }, 12);
        AutomationProperties.SetName(button, label);
        button.Checked += (_, _) => Change(set);
        if (about is not null) Note(about, 0).Margin = new Thickness(28, 2, 0, 0);
    }

    private Button Press(string label, Action act, double top = 12, Panel? to = null, bool main = false)
    {
        var button = Add(new Button { Content = label, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 6, 14, 7) }, top, to);
        if (main) button.SetResourceReference(StyleProperty, "AccentButtonStyle");
        button.Click += (_, _) => act();
        return button;
    }

    private void Change(Action change)
    {
        change();
        S.Save();
    }

    private void KeyField(string id, string label, string value, Action<string> set)
    {
        var row = Add(new DockPanel(), 12);
        var name = new TextBlock { Text = label, Width = 240, VerticalAlignment = VerticalAlignment.Center };
        var field = new TextBox { Name = id, Text = KeyCombo.Parse(value)?.Display ?? value, IsReadOnly = true, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(field, label);
        AutomationProperties.SetHelpText(field, "Press the new keys here");
        field.GotKeyboardFocus += (_, _) => field.Text = "Press the new keys";
        field.LostKeyboardFocus += (_, _) => field.Text = KeyCombo.Parse(value)?.Display ?? value;
        field.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Tab) return;
            e.Handled = true;
            var code = KeyInterop.VirtualKeyFromKey(key);
            var said = KeyCombo.NameOf((ushort)code);
            if (said is null) return;
            var m = Keyboard.Modifiers;
            var keys = new KeyCombo(m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Alt), m.HasFlag(ModifierKeys.Shift), false, said);
            if (!keys.Ctrl && !keys.Alt) { field.Text = "With Ctrl or Alt, please"; return; }
            Change(() => set(keys.Display.ToLowerInvariant().Replace("page up", "pageup").Replace("page down", "pagedown")));
            Keyboard.ClearFocus();
            Draw();
        };
        row.Children.Add(name);
        row.Children.Add(field);
        if (_host.TakenHotKeys.Contains(value)) Note("Another app already uses these keys. Choose others.", 2, bad: true);
    }

    // Pages -----------------------------------------------------------------------------------

    private void Welcome()
    {
        Title_("Tell your PC what to do",
            "Tasklark reads the window in front of you and works it as you would: it opens, clicks, types and answers questions about what is there. The model runs on this PC, and what is on your screen stays here. Only a big job goes to a stronger AI, if you let it: Claude, ChatGPT, Gemini or another one that you choose under Big jobs.");
        if (Install.IsHome) Note("Tasklark is in your Start menu and on your desktop now, and starts with Windows. Once a day it asks GitHub whether there is a new version. You can turn off both under General. The setup file or zip you downloaded can go.", 8);
        Head("1. Get the model");
        Download("model", "Gemma 4 E2B understands requests that are no plain command. Without it, \u201Copen Notepad\u201D, \u201Cscroll down\u201D or \u201Cclick Save\u201D still work.");
        Head("2. Speak, if you like");
        Download("voice", "Parakeet writes down what you say, on this PC too.");
        var canSpeak = false;
        if (_host.Store.HasGroup("voice"))
        {
            Toggle("VoiceOn", "Let me speak to Tasklark", S.VoiceOn, on => S.VoiceOn = on, $"Hold {KeyCombo.Parse(S.TalkHotKey)?.Display} while you speak.");
            canSpeak = S.VoiceOn;
        }
        var follows = canSpeak && S.Listening != ListeningMode.WhileHeld;
        if (canSpeak) Toggle("Follows", $"Listen for \u201CHey {S.WakeName}\u201D", follows, on => S.Listening = on ? ListeningMode.WakePhrase : ListeningMode.WhileHeld, "Then you need no keys. The microphone stays on, and what is not meant for it is dropped at once. Without this it is on only while you hold the keys.");
        Head("3. Try it");
        if (canSpeak) Note($"{(follows ? "Say" : $"Hold {KeyCombo.Parse(S.TalkHotKey)?.Display} and say")} \u201C{(follows ? $"Hey {S.WakeName}, o" : "O")}pen Calculator\u201D, then \u201Ctwelve plus thirty\u201D, then \u201Cclose it\u201D.");
        Note($"{(canSpeak ? "Or press" : "Press")} {KeyCombo.Parse(S.AskHotKey)?.Display}, then type, for example:");
        foreach (var example in (string[])["open calculator and add 12 and 30", "what is this window about?", "scroll down", "turn on dark mode"]) Note("\u2022  " + example, 4);
        Note("Before it sends, deletes, buys or installs anything, Tasklark asks, and a spoken yes is enough. Esc stops it, and it pauses when you use the mouse or keyboard yourself.", 14);
        Press("Start", () => { Change(() => S.SetupDone = true); Close(); if (follows) _host.Bar.Say($"Say \u201CHey {S.WakeName}, open Calculator\u201D."); else _host.Ask(); }, 20, main: true);
    }

    private void General()
    {
        Title_("General");
        Head("Shortcuts");
        KeyField("AskKeys", "Type a request", S.AskHotKey, k => S.AskHotKey = k);
        KeyField("TalkKeys", "Hold to speak", S.TalkHotKey, k => S.TalkHotKey = k);
        KeyField("StopKeys", "Stop at once", S.StopHotKey, k => S.StopHotKey = k);
        Head("The bird");
        Toggle("Steps", "Show each step while it works", S.ShowSteps, on => S.ShowSteps = on, "Otherwise the panel has one line that says what it does now.");
        Toggle("Hide", "Hide the bird when I don't use it", S.HideWhenIdle, on => S.HideWhenIdle = on, "The shortcuts and the icon beside the clock bring it back.");
        Toggle("AutoStart", "Start with Windows", Startup.IsOn, on =>
        {
            Startup.IsOn = on;
            // Windows may have said no, and the box is not to claim otherwise.
            if (Startup.IsOn != on) Refresh();
        });
        Head("Updates");
        if (StorePackage.IsHere)
        {
            Note($"This is version {_host.Updater.Updates.Now.ToString(3)}. The Microsoft Store keeps it up to date.", 8);
            Press("Open the Microsoft Store", () => OpenPage("ms-windows-store://downloadsandupdates"));
        }
        else { ShowUpdates(); LookDaily(); }
        Head("Help");
        Note("Something went wrong, or an AI gave you an answer that is false or harmful? Tell me on GitHub. Nothing is sent by itself: you see and write all of it.", 8);
        Press("Report a problem", () => OpenPage("https://github.com/montbaga/tasklark/issues/new")).Name = "Report";
    }

    private void LookDaily()
    {
        Toggle("LookForUpdates", "Look for a new version once a day", S.LookForUpdates, on => S.LookForUpdates = on, "It asks GitHub for the number of the newest version, and tells nothing about you or this PC. GitHub sees your internet address, as every website does. A new version is put in place only when you say so.");
    }

    private void ShowUpdates()
    {
        var (updater, updates) = (_host.Updater, _host.Updater.Updates);
        var now = updates.Now.ToString(3);
        var state = Note(updates.State switch
        {
            UpdateState.Asking => "Looking for a new version\u2026",
            UpdateState.Newest => $"This is version {now}, the newest one.",
            UpdateState.Placing => $"Changing to {updates.New?.Name}. Tasklark starts again in a moment.",
            _ when updater.Waits => $"Version {updates.New?.Name} starts as soon as nothing else runs.",
            UpdateState.Getting => $"Getting version {updates.New?.Name}. You can go on working.",
            _ when updates.New is { } news => $"Version {news.Name} is here. This is version {now}.",
            _ => $"This is version {now}.",
        }, 8);
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);
        if (updates.State == UpdateState.Getting)
        {
            var bar = Add(new ProgressBar { Value = updates.Share * 100, Height = 6, Name = "UpdateBar" }, 12);
            AutomationProperties.SetName(bar, "Download of the new version");
        }
        if (updater.IsBusy)
        {
            if (updates.State is UpdateState.Getting || updater.Waits && updates.State != UpdateState.Placing) Press("Stop", updater.Stop, 10).Name = "StopUpdate";
            return;
        }
        if (updates.Problem is { } problem) Note(problem, 6, bad: true);
        var row = Add(new StackPanel { Orientation = Orientation.Horizontal }, 12);
        if (updates.New is { } release)
        {
            Press($"Update to {release.Name}, {release.Bytes / 1e6:0} MB", () => _ = updater.UpdateAsync(), 0, row, main: true).Name = "UpdateNow";
            Press("What is new", () => { using var page = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(release.Page) { UseShellExecute = true }); }, 0, row).Margin = new Thickness(8, 0, 0, 0);
        }
        else Press("Look for a new version", () => _ = updater.LookAsync(), 0, row).Name = "LookNow";
    }

    /// <summary>Only the bar moves.</summary>
    private void OnArriving() => Dispatcher.BeginInvoke(() => { if (Find(_page, "UpdateBar") is ProgressBar bar) bar.Value = _host.Updater.Updates.Share * 100; });

    private void Actions()
    {
        Title_("Actions", "Windows' own questions for a password or an administrator are always yours to answer, and so are password fields.");
        Head("When I ask for something");
        Choice("AllApps", "policy", "Work in every app", S.Policy == ActingPolicy.AllApps, () => S.Policy = ActingPolicy.AllApps, "Asks only before it sends, deletes, buys or installs something, or closes several programs at once. A spoken yes is enough.");
        Choice("AskEach", "policy", "Ask once for each app", S.Policy == ActingPolicy.AskEachApp, () => S.Policy = ActingPolicy.AskEachApp);
        Choice("ShowOnly", "policy", "Only show me where to click", S.Policy == ActingPolicy.ShowOnly, () => S.Policy = ActingPolicy.ShowOnly);
        Choice("Never", "policy", "Never ask", S.Policy == ActingPolicy.NeverAsk, () => S.Policy = ActingPolicy.NeverAsk, "It goes on until I say \u201Cstop\u201D. It does not ask before it deletes, sends or buys either, so a misheard word can do harm. Other coding agents are still asked about.");
        Toggle("Opening", "Ask before opening an app or a website", S.AskBeforeOpening, on => S.AskBeforeOpening = on);
        Head("Apps where it need not ask");
        AppList(S.AllowedApps, "None yet. Choose \u201CAlways\u201D when Tasklark asks.");
        Head("Apps it must leave alone");
        AppList(S.BlockedApps, "None.");
        var row = Add(new StackPanel { Orientation = Orientation.Horizontal }, 10);
        var field = new TextBox { Name = "Block", Width = 240 };
        AutomationProperties.SetName(field, "Name of an app to leave alone");
        row.Children.Add(field);
        void Block()
        {
            var app = field.Text.Trim();
            if (app.Length == 0 || S.IsBlocked(app)) return;
            field.Clear();
            Keyboard.ClearFocus();
            Change(() => S.BlockedApps.Add(app));
        }
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) Block(); };
        Press("Add", Block, 0, row).Margin = new Thickness(8, 0, 0, 0);
    }

    private void AppList(List<string> apps, string none)
    {
        if (apps.Count == 0) { Note(none, 8); return; }
        foreach (var app in apps.ToList())
        {
            var row = Add(new DockPanel { LastChildFill = true }, 6);
            var remove = new Button { Content = "Remove" };
            AutomationProperties.SetName(remove, $"Remove {app}");
            remove.Click += (_, _) => Change(() => apps.Remove(app));
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            row.Children.Add(new TextBlock { Text = app, VerticalAlignment = VerticalAlignment.Center });
        }
    }

    private void VoicePage()
    {
        Title_("Voice", "What you say is turned into text on this PC and then forgotten: no recording is kept or sent.");
        Head("Speech to text");
        Download("voice", "Parakeet TDT 0.6B v3 and Silero. It knows 25 languages; plain commands work in nine of them, and English works best.");
        var has = _host.Store.HasGroup("voice");
        Toggle("VoiceOn", "Let me speak to Tasklark", S.VoiceOn, on => S.VoiceOn = on, has ? null : "Download the files first.", has);
        if (has)
        {
            Head("Hindi");
            Download("hindi", "A second, small speech model for Hindi, and for Hindi mixed with English: \u201C\u0915\u094D\u0930\u094B\u092E \u092E\u0947\u0902 \u0926\u0938 \u091F\u0948\u092C \u0916\u094B\u0932\u094B\u201D. It takes about 0.2 GB of memory while it listens.");
            var hindi = _host.Store.HasGroup("hindi");
            Toggle("Hindi", "I also speak Hindi", S.Hindi, on => S.Hindi = on, hindi ? "English goes on working as before." : "Download the file first.", hindi);
        }
        if (has)
        {
            Head("More languages");
            Download("whisper", "Whisper large-v3-turbo, a slower and more patient listener. It hears again what the fast ones did not understand, in one more language of yours. It is loaded only when you choose a language below, and then takes about 0.8 GB of memory.");
            if (_host.Store.HasGroup("whisper"))
            {
                Note("I also speak", 10);
                var more = Add(new ComboBox { Name = "Language", Width = 320, HorizontalAlignment = HorizontalAlignment.Left }, 4);
                AutomationProperties.SetName(more, "I also speak");
                more.Items.Add("No other language");
                foreach (var (_, name) in Foreign.Languages) more.Items.Add(name);
                more.SelectedIndex = Foreign.Languages.Select(l => l.Code).ToList().IndexOf(S.Language) + 1;
                more.SelectionChanged += (_, _) => Change(() => S.Language = more.SelectedIndex < 1 ? "" : Foreign.Languages[more.SelectedIndex - 1].Code);
                Note($"Or say \u201C{S.WakeName}, I speak Tamil\u201D. English goes on working. A sentence in the other language takes a few seconds, and it may be misheard: Arabic, Turkish and Urdu go best, Bengali and Tamil least. Say the name first, wait for \u201CI'm listening\u201D, and then speak.", 8);
            }
        }
        if (S.VoiceOn && has)
        {
            Head("What you call it");
            NameField();
            Head("When it listens");
            Choice("Held", "listen", $"While I hold {KeyCombo.Parse(S.TalkHotKey)?.Display}, or after the microphone button", S.Listening == ListeningMode.WhileHeld, () => S.Listening = ListeningMode.WhileHeld);
            Choice("Wake", "listen", $"When I say \u201CHey {S.WakeName}\u201D", S.Listening == ListeningMode.WakePhrase, () => S.Listening = ListeningMode.WakePhrase, "Say the name once, then just go on: for half a minute after each request it needs no name. \u201CGo to sleep\u201D ends that. The microphone stays on, and everything else you say is dropped at once.");
            Choice("Always", "listen", "Always: every sentence is a request", S.Listening == ListeningMode.Always, () => S.Listening = ListeningMode.Always, "For working without hands. Other people in the room will be heard as well.");
            if (S.Listening == ListeningMode.Always) Toggle("OwnSound", "Ignore what this PC plays", S.IgnoreOwnSound, on => S.IgnoreOwnSound = on, $"While a video or music plays, only sentences that start with \u201CHey {S.WakeName}\u201D count.");
            Toggle("TurnDown", "Turn music down while I speak to it", S.TurnDownSound, on => S.TurnDownSound = on, "Once it hears its name, other sound plays softer until you are done. It comes back by itself.");
            Head("Microphone");
            var box = Add(new ComboBox { Name = "Microphone", Width = 320, HorizontalAlignment = HorizontalAlignment.Left }, 10);
            AutomationProperties.SetName(box, "Microphone");
            box.Items.Add("The one Windows uses");
            foreach (var name in VoiceInput.Microphones()) box.Items.Add(name);
            box.SelectedIndex = S.Microphone + 1 < box.Items.Count ? S.Microphone + 1 : 0;
            box.SelectionChanged += (_, _) => Change(() => S.Microphone = box.SelectedIndex - 1);
        }
        Head("Replies");
        Toggle("Speak", "Read replies aloud", S.SpeakReplies, on => S.SpeakReplies = on, "With a voice of Windows, on this PC. For work that is simply done you hear two short notes.");
    }

    /// <summary>The name is saved with Enter, the button, or by leaving the field.</summary>
    private void NameField()
    {
        Note("Start with it when you speak. Choose what is easy for you to say, and write it the way it sounds.");
        var row = Add(new StackPanel { Orientation = Orientation.Horizontal }, 10);
        var field = new TextBox { Name = "CallName", Text = S.WakeName, Width = 240, MaxLength = 40 };
        AutomationProperties.SetName(field, "What you call it");
        row.Children.Add(field);
        var says = Note($"Say \u201CHey {S.WakeName}, open Notepad\u201D, or only \u201C{S.WakeName}, open Notepad\u201D.", 8);
        AutomationProperties.SetLiveSetting(says, AutomationLiveSetting.Polite);
        var save = Press("Save", Save, 0, row);
        save.Margin = new Thickness(8, 0, 0, 0);
        AutomationProperties.SetName(save, "Save the name");
        field.KeyDown += (_, e) => { if (e.Key == Key.Enter) Save(); };
        field.LostKeyboardFocus += (_, _) => Save();

        void Save()
        {
            var name = Voice.WakeName.Clean(field.Text);
            // Emptied: back to the first one.
            if (name.Length == 0) name = Voice.WakeName.Default;
            if (name == S.WakeName) { field.Text = name; return; }
            if (Voice.WakeName.Problem(name) is { } problem)
            {
                says.Text = problem;
                says.SetResourceReference(TextBlock.ForegroundProperty, "Bad");
                return;
            }
            field.Text = name;
            Change(() => S.WakeName = name);
            Draw();
        }
    }

    private void Models()
    {
        Title_("Models", $"Each file comes from one fixed address and is used only when its fingerprint is right. They are kept in {_host.Store.Root}.");
        Head("Understanding");
        Download("model", "Gemma 4 E2B and llama.cpp. It picks what to click and answers questions.");
        if (_host.Model.IsInstalled) Note(_host.Model.IsLoaded ? _host.Model.IsOnGpu ? "Loaded, on the graphics chip." : "Loaded, on the processor." : "Not loaded. It loads with your next request.", 8);
        Toggle("Gpu", "Use the graphics chip", S.UseGpu, on => { S.UseGpu = on; _host.Model.Unload(); }, "Faster on most PCs. When it fails, the processor takes over.");
        Toggle("Keep", "Keep it loaded", S.KeepModelLoaded, on => S.KeepModelLoaded = on, "Takes about 3 GB of memory. When off, it is unloaded five minutes after your last request and needs some seconds to come back.");
        Head("Speech");
        Download("voice", "Parakeet TDT 0.6B v3 and Silero.");
    }

    private void Download(string group, string about)
    {
        Note(about, 8);
        var store = _host.Store;
        var size = $"{store.BytesOf(group) / 1e9:0.0#} GB";
        if (_downloads.TryGetValue(group, out var now))
        {
            var bar = Add(new ProgressBar { Value = now.Share * 100, Height = 6, Name = "Bar_" + group }, 12);
            AutomationProperties.SetName(bar, "Download");
            Note(now.Text, 6).Name = "Text_" + group;
            Press("Stop", now.Stop.Cancel, 8);
            return;
        }
        if (_problems.TryGetValue(group, out var problem)) Note(problem, 8, bad: true);
        if (store.HasGroup(group))
        {
            var row = Add(new StackPanel { Orientation = Orientation.Horizontal }, 10);
            var here = new TextBlock { Text = $"\u2713  On this PC, {size}", VerticalAlignment = VerticalAlignment.Center };
            here.SetResourceReference(TextBlock.ForegroundProperty, "Good");
            row.Children.Add(here);
            Press("Remove", () => RemoveFiles(group, size), 0, row).Margin = new Thickness(16, 0, 0, 0);
            return;
        }
        Press($"Download, {store.MissingBytes(group) / 1e9:0.0#} GB", () => _ = GetAsync(group), 12, main: true);
    }

    private void RemoveFiles(string group, string size)
    {
        if (MessageBox.Show(this, $"Remove these files, {size}? You can download them again.", "Tasklark", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        if (group == "model") _host.Model.Unload();
        else if (group == "hindi") Change(() => S.Hindi = false);
        else if (group == "whisper") Change(() => S.Language = "");
        else Change(() => S.VoiceOn = false);
        try { _host.Store.Remove(group); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _problems[group] = "Some files are still in use. Quit Tasklark, start it again and try once more."; }
        if (group == "whisper") _host.Voice.Apply();
        Draw();
    }

    private async Task GetAsync(string group)
    {
        using var stop = new CancellationTokenSource();
        _problems.Remove(group);
        _downloads[group] = (stop, "Starting\u2026", 0);
        Draw();
        var progress = new Progress<DownloadProgress>(p =>
        {
            if (!_downloads.ContainsKey(group)) return;
            var text = $"{p.Name}: {p.Done / 1e9:0.00} of {p.Total / 1e9:0.00} GB";
            _downloads[group] = (stop, text, (double)p.Done / Math.Max(1, p.Total));
            // Only the bar moves: drawing all of it anew would take the focus away.
            if (Find(_page, "Bar_" + group) is ProgressBar bar && Find(_page, "Text_" + group) is TextBlock line) (bar.Value, line.Text) = (100.0 * p.Done / Math.Max(1, p.Total), text);
        });
        try { await Task.Run(() => _host.Store.DownloadAsync(group, progress, stop.Token)); }
        catch (OperationCanceledException) { _problems[group] = "Stopped. It goes on where it was when you start it again."; }
        catch (Exception e)
        {
            Win.Log.Write("download", e.GetType().Name + ": " + e.Message);
            _problems[group] = e is IOException or InvalidDataException ? e.Message : "The download failed. Check the connection and try again; it goes on where it was.";
        }
        _downloads.Remove(group);
        // Whoever downloads it wants to use it.
        if (group == "voice" && _host.Store.HasGroup(group)) Change(() => S.VoiceOn = true);
        if (group == "hindi" && _host.Store.HasGroup(group)) Change(() => S.Hindi = true);
        if (group == "whisper") _host.Voice.Apply();
        _host.Bar.ShowModel();
        Draw();
    }

    private void AgentsPage()
    {
        Title_("Agents (MCP)", "This is the other way round: an AI app that you use already, such as Claude Code or Cursor, can work the apps of this PC through Tasklark. MCP is the plug between the two.");
        Note("You let each of them into each app, and every risky step waits for your own yes. They never get into password managers, terminals or Windows Settings.", 8);
        Toggle("AgentsOn", "Let AI apps use Tasklark", S.AgentsOn, on => S.AgentsOn = on);
        Head("Your AI apps");
        var clients = AgentClients.Here();
        var all = clients.Everyone();
        if (!all.Any(c => c.IsHere)) Note("I found none that I know on this PC.", 8);
        foreach (var client in all.Where(c => c.IsHere)) AgentApp(clients, client);
        if (all.Where(c => !c.IsHere).Select(c => c.Name).ToList() is { Count: > 0 } others) Note($"These show up here too, once they are on this PC: {string.Join(", ", others)}.", 14);
        Head("Any other app");
        Note("1. Open the settings of that app and look for \u201CMCP servers\u201D.\n2. Add this text to its list and save.\n3. Close the app and open it again.", 8);
        Command(clients.Entry);
        Note("If it asks for single fields instead: the name is tasklark, the argument is --mcp, and the command is", 12);
        Command(Install.ForAgents);

        Head("Working here now");
        var agents = _host.Agents.Connected;
        if (agents.Count == 0) Note("None. An agent shows up here with its first look or step.", 8);
        foreach (var agent in agents.Union(S.AgentLimits.Keys).Order())
        {
            var limits = S.AgentLimits.GetValueOrDefault(agent) ?? new AgentLimits();
            void Limit(Action<AgentLimits> set)
            {
                set(limits);
                if (limits is { OnlyRead: false, OnlyApps.Count: 0, Until: null }) S.AgentLimits.Remove(agent);
                else S.AgentLimits[agent] = limits;
            }
            Add(new TextBlock { Text = agent + (agents.Contains(agent) ? "" : " (not connected)"), FontWeight = FontWeights.SemiBold }, 12);
            var id = Math.Abs(agent.GetHashCode());
            Toggle("Read" + id, "May only read", limits.OnlyRead, on => Limit(l => l.OnlyRead = on));
            var apps = Add(new DockPanel(), 10);
            var label = new TextBlock { Text = "Only in these apps", Width = 170, VerticalAlignment = VerticalAlignment.Center };
            var names = new TextBox { Name = "Apps" + id, Text = string.Join(", ", limits.OnlyApps) };
            AutomationProperties.SetName(names, $"Apps for {agent}, with commas between them. Empty: every app you allow");
            names.LostKeyboardFocus += (_, _) =>
            {
                List<string> now = [.. names.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
                if (!now.SequenceEqual(limits.OnlyApps)) Change(() => Limit(l => l.OnlyApps = now));
            };
            apps.Children.Add(label);
            apps.Children.Add(names);
            var time = Add(new DockPanel(), 10);
            time.Children.Add(new TextBlock { Text = "Until", Width = 170, VerticalAlignment = VerticalAlignment.Center });
            var until = new ComboBox { Name = "Until" + id, Width = 220, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(until, $"How long {agent} may work");
            foreach (var choice in (string[])["I change it", "One hour from now", "Midnight"]) until.Items.Add(choice);
            if (limits.Until is { } end) until.Items.Add(limits.IsOver ? "Its time is over" : end.ToString("g"));
            until.SelectedIndex = limits.Until is null ? 0 : 3;
            until.SelectionChanged += (_, _) =>
            {
                if (until.SelectedIndex < 3) Change(() => Limit(l => l.Until = until.SelectedIndex switch { 1 => DateTime.Now.AddHours(1), 2 => DateTime.Today.AddDays(1), _ => null }));
            };
            time.Children.Add(until);
        }

        Head("More");
        Toggle("AskRead", "Ask before an agent reads an app", S.AgentsAskToRead, on => S.AgentsAskToRead = on, "What it reads goes to the company that runs the agent.");
        Toggle("Second", "Have the local model look at each step too", S.SecondOpinion, on => S.SecondOpinion = on, "When it doubts a step that the rules let through, you are asked.");
        Toggle("Pictures", "Let agents take pictures of windows", S.AgentPictures, on => S.AgentPictures = on, "A picture goes to the agent, and from there to the company that runs it. Without it, they get names and text only, which go there too.");
        Toggle("MyApps", "Don't ask again for apps I always allow", S.AgentsUseMyApps, on => S.AgentsUseMyApps = on);
    }

    /// <summary>One app, and the button that puts Tasklark on its list or takes it off.</summary>
    private void AgentApp(AgentClients clients, AgentClients.Client client)
    {
        var row = Add(new DockPanel(), 10);
        var button = new Button { Name = "Agent_" + client.Name.Replace(" ", ""), Content = client.IsConnected ? "Disconnect" : "Connect", MinWidth = 104 };
        AutomationProperties.SetName(button, $"{button.Content} {client.Name}");
        DockPanel.SetDock(button, Dock.Right);
        button.Click += async (_, _) =>
        {
            (button.IsEnabled, button.Content) = (false, "One moment\u2026");
            var why = client.IsConnected ? await clients.DisconnectAsync(client.Name) : await clients.ConnectAsync(client.Name);
            _problems.Remove(client.Name);
            _news.Remove(client.Name);
            if (why is not null) _problems[client.Name] = why;
            else _news[client.Name] = client.IsConnected ? $"Disconnected. {client.Name} forgets it when you open it anew." : $"Close {client.Name} and open it again. Then ask it, for example: \u201CUse Tasklark to open Calculator\u201D.";
            if (!client.IsConnected && !S.AgentsOn && why is null) Change(() => S.AgentsOn = true);
            Draw();
        };
        row.Children.Add(button);
        row.Children.Add(new TextBlock { Text = client.Name, Width = 170, VerticalAlignment = VerticalAlignment.Center });
        var state = new TextBlock { Text = client.IsConnected ? "\u2713  Connected" : "Not connected", VerticalAlignment = VerticalAlignment.Center };
        state.SetResourceReference(TextBlock.ForegroundProperty, client.IsConnected ? "Good" : "InkSoft");
        row.Children.Add(state);
        if (_problems.TryGetValue(client.Name, out var problem)) Note(problem, 4, bad: true);
        else if (_news.TryGetValue(client.Name, out var news)) Note(news, 4);
    }

    private readonly Dictionary<string, string> _news = [];

    private void Command(string text)
    {
        var row = Add(new DockPanel(), 6);
        var copy = new Button { Content = "Copy" };
        copy.Click += (_, _) => { try { Clipboard.SetText(text); copy.Content = "Copied"; } catch (System.Runtime.InteropServices.COMException) { copy.Content = "Try again"; } };
        copy.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(copy, Dock.Right);
        row.Children.Add(copy);
        var field = new TextBox { Text = text, IsReadOnly = true, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(field, "Command");
        row.Children.Add(field);
    }

    /// <summary>What was typed into the search of the history. Drawing the page anew keeps it.</summary>
    private string _search = "";
    /// <summary>More rows than anybody reads, and each letter of a search draws them anew.</summary>
    private const int Rows = 150;

    private void HistoryPage()
    {
        Title_("History", "What Tasklark did, kept on this PC only. Text it typed is not kept.");
        Toggle("KeepHistory", "Keep a history", S.KeepHistory, on => S.KeepHistory = on, $"For {S.HistoryDays} days.");
        Toggle("KeepRequests", "Keep what I asked for too", S.KeepRequests, on => S.KeepRequests = on, "In your own words, with what came of it. Then you can search for them here and run them again.");
        var all = _host.History.Read();
        if (all.Count == 0) { Note("Nothing yet.", 20); return; }
        Press("Clear the history", () => { _host.History.Clear(); Draw(); });

        // Holds the page at its full width, however little a search finds.
        Add(new Border { Width = 600 });
        var field = Add(new Grid(), 22);
        var box = new TextBox { Name = "SearchHistory", Text = _search };
        AutomationProperties.SetName(box, "Search the history");
        var hint = new TextBlock { Text = "Search, for example \u201CChrome\u201D or \u201Cundone\u201D", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 4) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "InkSoft");
        field.Children.Add(box);
        field.Children.Add(hint);
        var list = Add(new StackPanel());
        void Fill()
        {
            hint.Visibility = _search.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            list.Children.Clear();
            var found = all.Where(e => e.Has(_search)).ToList();
            if (found.Count == 0) Note("Nothing like that here.", 16, to: list);
            foreach (var day in found.Take(Rows).GroupBy(e => e.Time.Date))
            {
                Head(day.Key == DateTime.Today ? "Today" : day.Key == DateTime.Today.AddDays(-1) ? "Yesterday" : day.Key.ToString("D"), list);
                foreach (var entry in day) Row(entry, list);
            }
            if (found.Count > Rows) Note($"These are the newest {Rows} of {found.Count}. Search for the others.", 16, to: list);
        }
        box.TextChanged += (_, _) => { _search = box.Text; Fill(); };
        Fill();
    }

    /// <summary>One line of the history: when, what, and what became of it.</summary>
    private void Row(HistoryEntry entry, Panel list)
    {
        var row = Add(new DockPanel(), entry.Said is null ? 6 : 12, list);
        TextBlock Cell(string text, double width, string ink, Dock side = Dock.Left)
        {
            var cell = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            if (width > 0) cell.Width = width;
            cell.SetResourceReference(TextBlock.ForegroundProperty, ink);
            DockPanel.SetDock(cell, side);
            row.Children.Add(cell);
            return cell;
        }
        Cell(entry.Time.ToString("t"), 76, "InkSoft");
        Cell(entry.Result, 88, entry.Fate == Fate.Worked ? "InkSoft" : entry.Fate == Fate.Failed ? "Bad" : "Ink", Dock.Right).Margin = new Thickness(12, 0, 0, 0);
        if (entry.Said is not { } said)
        {
            Cell(entry.App, 130, "InkSoft").Margin = new Thickness(0, 0, 12, 0);
            Cell(entry.Step + (entry.Agent is null ? "" : $", for {entry.Agent}") + (entry.Ok || entry.Note is not { } note ? "" : $" ({note})"), 0, "Ink");
            return;
        }
        var again = new Button { Content = "Run again", FontSize = 12.5, Padding = new Thickness(10, 3, 10, 4), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, -4, 0, 0) };
        AutomationProperties.SetName(again, $"Run again: {said}");
        again.Click += (_, _) => _host.RunAgain(said, entry.Agent is not null);
        DockPanel.SetDock(again, Dock.Right);
        row.Children.Add(again);
        var asked = Cell("", 0, "Ink");
        asked.Inlines.Add(new System.Windows.Documents.Run($"\u201C{said}\u201D") { FontWeight = FontWeights.SemiBold });
        if (entry.Agent is { } who) asked.Inlines.Add($", by {who}");
        // The mark says as much.
        if (entry.Note is { } came and not ("Done." or "Stopped.")) asked.Inlines.Add($" {came}");
    }
}
