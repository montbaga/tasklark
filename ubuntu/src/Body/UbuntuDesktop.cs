using System.Diagnostics;
using System.Text.RegularExpressions;
using Tasklark.Win;

namespace Tasklark.Body;

/// <summary>
/// Does the steps. A control is pressed by asking its app where that can be done, which moves no mouse; the mouse and
/// the keyboard are for the rest, and only while the right window is in front.
/// </summary>
public sealed class UbuntuDesktop : IDesktop, IDisposable
{
    private static GnomeShell Shell => GnomeShell.Here;
    private readonly Reader _reader = new();
    private nint _lastFront;

    public event Action? FrontChanged;
    /// <summary>Lets clicks through Tasklark's own bar until disposed.</summary>
    public Func<IDisposable>? StepAside { get; set; }

    public UbuntuDesktop() => _reader.Follow();
    public void Dispose() { }

    // Windows -----------------------------------------------------------------------------------

    /// <summary>A dialog belongs to the window under it.</summary>
    private static ShellWindow? RootOf(ShellView view, ShellWindow? window)
    {
        for (var hops = 0; hops < 8 && window is { Parent: > 0 } && view.Of((nint)window.Parent) is { } parent; hops++) window = parent;
        return window;
    }

    private ShellWindow? Front(ShellView view)
    {
        var now = RootOf(view, view.Windows.FirstOrDefault(w => w.Front && !AppCatalog.IsOwn(w)));
        if (now is not null && AppCatalog.IsApp(now)) { if (_lastFront != (nint)now.Id) { _lastFront = (nint)now.Id; FrontChanged?.Invoke(); } return now; }
        return view.Of(_lastFront) is { Min: false } last && AppCatalog.IsApp(last) ? last : view.Windows.FirstOrDefault(w => !w.Min && AppCatalog.IsApp(w));
    }

    public WindowInfo? FrontWindow() => Front(Shell.Look()) is { } front ? AppCatalog.Describe(front) : null;
    public WindowInfo? WindowOf(string app) => AppCatalog.WindowOf(app, Shell.Look());
    public IReadOnlyList<WindowInfo> Windows() => Shell.Look() is var view ? [.. view.Windows.Where(w => !w.Min && AppCatalog.IsApp(w)).Select(AppCatalog.Describe)] : [];

    /// <summary>Set by the app while its bar takes the mouse.</summary>
    public (int X, int Y)? LastPointer { get; set; }

    public (int X, int Y) Pointer()
    {
        var view = Shell.Look();
        return view.IsOwn(view.Mouse[0], view.Mouse[1]) && LastPointer is { } before ? before : (view.Mouse[0], view.Mouse[1]);
    }

    private readonly Dictionary<uint, Element> _menu = [];

    public IReadOnlyList<MenuCommand> Menus(WindowInfo window)
    {
        if (window.Handle == 0 || Shell.Look().Of(window.Handle) is not { } its || Urls.BrowserOf(window.Exe) is not null) return [];
        var all = _reader.Menus(its);
        lock (_menu)
        {
            _menu.Clear();
            return [.. all.Select((m, i) => { _menu[(uint)i + 1] = m.Item; return new MenuCommand(m.Path, (uint)i + 1, m.Item.Enabled); })];
        }
    }

    private StepResult Choose(Step.Menu step, WindowInfo window)
    {
        Element? item;
        lock (_menu) _menu.TryGetValue(step.Id, out item);
        if (item is null || item.Label != step.Path[^1]) return StepResult.Failed($"{step.Path[^1]} is no longer in the menu.");
        Activate(window.Handle);
        return _reader.Press(item) ? StepResult.Done : StepResult.Failed($"{window.AppName} did not take that.");
    }

    public ScreenState Read(WindowInfo window)
    {
        var view = Shell.Look();
        return _reader.Read(view.Of(window.Handle) is { } now ? AppCatalog.Describe(now) : window, view);
    }

    public bool StartsProgram(WindowInfo window, string entry)
    {
        var isKnown = false;
        foreach (var folder in Files.FoldersIn(Shell.Look().Of(window.Handle)))
        {
            if (!Directory.Exists(folder)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFileSystemEntries(folder))
                {
                    if (!Path.GetFileName(file).Equals(entry, StringComparison.CurrentCultureIgnoreCase) && !Path.GetFileNameWithoutExtension(file).Equals(entry, StringComparison.CurrentCultureIgnoreCase)) continue;
                    if (Safety.IsProgram(file) && !Directory.Exists(file)) return true;
                    isKnown = true;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
        }
        return !isKnown;
    }

    private string? ShownInFront() => Files.Shown(Front(Shell.Look()));
    /// <summary>"In the trips folder" is also one that the window in front has in its list.</summary>
    public string? FolderOf(string? name, WindowInfo? front)
    {
        if (name is not null && (front is null || Files.Of(name) is not null)) return Files.Of(name);
        var shown = front is null ? null : Files.Shown(Shell.Look().Of(front.Handle));
        return name is null ? shown ?? Files.Desktop : shown is null ? null : Files.Exactly(name, true, shown, null, null);
    }
    public string? FindFile(string name, bool isFolder, string? near) => Files.Find(name, isFolder, near, ShownInFront());
    public string? Exactly(string name, bool isFolder, string? folder, string? near) => Files.Exactly(name, isFolder, folder, near, ShownInFront());

    private static readonly HashSet<string> Asks = ["gcr-prompter", "pinentry", "pinentry-gnome3", "pinentry-gtk-2", "ssh-askpass", "polkit-gnome-authentication-agent-1", "gnome-ssh-askpass3"];

    public bool IsSystemPromptShowing() => IsPrompting(Shell.Look());
    private static bool IsPrompting(ShellView view) => view.Asks || view.Locked || view.Windows.Any(w => !w.Min && w.Pid > 0 && Asks.Contains(Path.GetFileName(Native.ExeOf((uint)w.Pid))));

    // Bringing a window to the front ----------------------------------------------------------------

    public static bool Activate(nint window)
    {
        var view = Shell.Look();
        if (IsInFront(view, window) && !view.Overview && !view.Menu) return true;
        // More than once, as the person may touch another window in between.
        for (var i = 0; i < 40; i++)
        {
            if (i % 14 == 0 && !Shell.Activate(window)) return false;
            Thread.Sleep(i < 4 ? 15 : 35);
            view = Shell.Look();
            if (IsInFront(view, window) && !view.Overview) return true;
        }
        return false;
    }

    /// <summary>The window itself, or a menu or dialog of it.</summary>
    private static bool IsInFront(ShellView view, nint window)
    {
        if (view.Windows.FirstOrDefault(w => w.Front) is not { } front) return false;
        if (front.Id == window || RootOf(view, front)?.Id == window) return true;
        return front.Kind == "other" && view.Of(window)?.Pid == front.Pid;
    }

    private static bool IsInFront(nint window) => IsInFront(Shell.Look(), window);

    // Steps ------------------------------------------------------------------------------------

    public bool IsStill(Element element) => _reader.IsStill(element);
    public string? TextOf(Element field) => field.IsPassword ? field.Value : _reader.TextOf(field) is { Length: > 0 and < 100_000 } text ? text : field.Value;

    private (string? Name, long At) _browser;

    /// <summary>Looked up at most every few seconds.</summary>
    public string? LastBrowser()
    {
        if (_browser.At == 0 || Environment.TickCount64 - _browser.At > 5000) _browser = (Win.LastBrowser.Find(BrowserPlaces()), Environment.TickCount64);
        return _browser.Name;
    }

    private static IEnumerable<(string, string, string)> BrowserPlaces()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new (string Name, string Folder, string File)[]
        {
            ("chrome", ".config/google-chrome", "History"), ("chrome", ".config/chromium", "History"), ("chrome", "snap/chromium/common/chromium", "History"), ("edge", ".config/microsoft-edge", "History"),
            ("brave", ".config/BraveSoftware/Brave-Browser", "History"), ("brave", "snap/brave/current/.config/BraveSoftware/Brave-Browser", "History"), ("vivaldi", ".config/vivaldi", "History"), ("opera", ".config/opera", "History"),
            ("firefox", ".mozilla/firefox", "places.sqlite"), ("firefox", ".config/mozilla/firefox", "places.sqlite"), ("firefox", "snap/firefox/common/.mozilla/firefox", "places.sqlite"),
        }.Select(p => (p.Name, Path.Combine(home, p.Folder), p.File));
    }

    public bool HasPlayer => Player.IsThere;
    public bool IsPlaying => Player.IsPlaying;
    public bool CanSwitch(string radio) => Switches.Has(radio);

    public async Task<StepResult> PerformAsync(Step step, ScreenState screen, CancellationToken ct)
    {
        try
        {
            if (!Shell.IsThere && step.ActsInApp) return StepResult.Failed("My part in the desktop is not there yet. Sign out and in once, please.");
            return await Task.Run(() => Perform(step, screen, ct), ct);
        }
        catch (BusException e)
        {
            Log.Write("step", $"{step.GetType().Name} {e.Message}");
            return StepResult.Failed("The app did not answer.");
        }
    }

    private StepResult Perform(Step step, ScreenState screen, CancellationToken ct)
    {
        var window = screen.Window;
        return step switch
        {
            Step.Click click => Click(click, window),
            Step.ClickPoint point => ClickAt(point.X, point.Y, window),
            Step.Menu menu => Choose(menu, window),
            Step.Type type => Type(type, window, ct),
            Step.Press press => Press(press.Keys, press.Times, window, ct),
            Step.Scroll scroll => Scroll(scroll, window, ct),
            Step.OpenApp open => Open(open.App),
            Step.OpenUrl { At: { } tab, In: { } browser } url => InTab(url, tab, browser, ct) is var into && (into.Ok || !url.OrNew) ? into : OpenUrl(url),
            Step.OpenUrl url => OpenUrl(url),
            Step.CloseWindow close => Close(close.App, window),
            Step.OpenFile { InTab: true } tab when Directory.Exists(tab.At) && OpenTab(window, tab.At, ct) => StepResult.Done,
            Step.MakeFile or Step.OpenFile or Step.WriteFile or Step.DeleteFile or Step.MoveFile => Files.Do(step, window),
            Step.Arrange arrange => Arrange(arrange, window),
            Step.CloseTabs tabs => CloseTabs(tabs, ct),
            Step.CloseWindows many => CloseWindows(many.All, ct),
            Step.Place place => Place(place.Where, window),
            Step.Drag drag => Drag(drag, window, ct),
            Step.Choose choose => Choose(choose, window),
            Step.Edit edit => Edit(edit, window, ct),
            Step.Media media => Player.Do(media.Act, media.Amount, ct),
            Step.Pc pc => PcState.Do(pc.Act, pc.Amount),
            Step.Power power => PcState.Power(power.Act),
            Step.SetAlarm alarm => Alarms.Add(alarm.Due, alarm.Text, alarm.IsTimer),
            Step.CancelAlarms => Alarms.CancelAll(),
            Step.EmptyBin => Files.EmptyTrash(),
            Step.Radio radio => Switches.Set(radio.Kind, radio.On),
            Step.Point => StepResult.Done,
            _ => StepResult.Failed("I can't do that yet."),
        };
    }

    private StepResult Click(Step.Click click, WindowInfo window)
    {
        var target = click.Element;
        if (target.Handle is not Node) return StepResult.Failed($"\u201C{target.Label}\u201D is no longer there.");
        // The tools of a drawing app: choosing one there only lights it up, and it may call itself chosen while another one is in use.
        if (click.ByMouse || target is { Role: "radio button", InPage: false }) return ClickAt(target.Bounds.CenterX, target.Bounds.CenterY, window);
        // Files open on a double click, which picking is not.
        if (target.Role is "list item" or "data item" && IsFileList(window)) return ClickAt(target.Bounds.CenterX, target.Bounds.CenterY, window, click.Opens ? 2 : 1);
        // Web pages and apps built on one listen to the mouse; asking there may only move a highlight.
        if (!target.InPage && target.Role is not ("list item" or "data item" or "tree item" or "text" or "edit" or "document") || target.InPage && target.Role is "button" or "link" or "check box")
            if (_reader.Press(target)) return StepResult.Done;
        if (target.IsField && !target.InPage && _reader.Focus(target)) return Activate(window.Handle) ? StepResult.Done : StepResult.Failed($"I could not bring {window.AppName} to the front.");
        return ClickAt(target.Bounds.CenterX, target.Bounds.CenterY, window);
    }

    /// <summary>While the person moves the mouse it is theirs; a second of rest is not asked for, only a moment.</summary>
    private static void WaitForHand()
    {
        var last = Shell.Look().Mouse;
        for (var i = 0; i < 40; i++)
        {
            Thread.Sleep(i == 0 ? 20 : 50);
            var now = Shell.Look().Mouse;
            if (now[0] == last[0] && now[1] == last[1] && now[2] == 0) return;
            last = now;
        }
    }

    private IDisposable? Clear(ShellView view, int x, int y) => view.IsOwn(x, y) ? StepAside?.Invoke() : null;
    private static bool IsFileList(WindowInfo window) => window.Exe == "explorer";

    /// <summary>Whether a click there would reach this window, or something that belongs to it.</summary>
    private static bool IsFree(ShellView view, int x, int y, nint window) =>
        view.Windows.FirstOrDefault(w => !w.Min && w.Here && w.Kind != "desktop" && w.Box.Contains(x, y)) is { } under && (under.Id == window || RootOf(view, under)?.Id == window || under.Pid == view.Of(window)?.Pid);

    private StepResult ClickAt(int x, int y, WindowInfo window, int times = 1)
    {
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        WaitForHand();
        var view = Shell.Look();
        using var aside = Clear(view, x, y);
        if (!IsFree(view, x, y, window.Handle)) return StepResult.Failed("Another window covers that place.");
        var clicked = Shell.Mouse("move", x, y);
        Thread.Sleep(15);
        for (var i = 0; i < times && clicked; i++)
        {
            clicked = Shell.Mouse("down");
            Thread.Sleep(12);
            clicked &= Shell.Mouse("up");
            Thread.Sleep(i + 1 < times ? 60 : 40);
        }
        MouseBack(view);
        return clicked ? StepResult.Done : StepResult.Failed("Ubuntu did not take the click.");
    }

    /// <summary>Where the person had it. Not into the very corner: that opens the overview.</summary>
    private static void MouseBack(ShellView view)
    {
        var isCorner = view.Mouse[0] < 3 && view.Mouse[1] < 3;
        Shell.Mouse("move", isCorner ? 12 : view.Mouse[0], isCorner ? 60 : view.Mouse[1]);
    }

    // Typing ------------------------------------------------------------------------------------

    private static bool Send(KeyCombo keys) => Keyboard.For(Shell.Look().Layout).Keys(keys) is { } codes && Shell.Keys(codes);
    private static bool Send(string key, bool ctrl = false) => Send(new KeyCombo(ctrl, false, false, false, key));

    /// <summary>One line: as the keyboard on the screen would, key by key, or by way of the clipboard, whichever the field takes.</summary>
    private static bool Write(string text)
    {
        if (text.Length == 0) return true;
        var view = Shell.Look();
        if (view.TakesText && Shell.Say(text)) return true;
        if (Keyboard.For(view.Layout).Keys(text) is { } keys)
        {
            foreach (var piece in keys.Chunk(80)) if (!Shell.Write(piece)) return false;
            return true;
        }
        var before = Shell.Copied();
        if (!Shell.Copy(text)) return false;
        Thread.Sleep(30);
        var isDone = Send("v", ctrl: true);
        // The app takes it a moment later; then the person's own comes back.
        Thread.Sleep(200);
        Shell.Copy(before);
        return isDone;
    }

    private StepResult Type(Step.Type type, WindowInfo window, CancellationToken ct)
    {
        if (Safety.IsForbiddenText(type.Text)) return StepResult.Failed("That is a command I never type.");
        var field = type.Into;
        if (field is { IsPassword: true } && !type.Empties) return StepResult.Failed("That is a password field. Please type it yourself.");
        var single = !type.Text.AsSpan().ContainsAny('\n', '\t');
        var clears = type.Replaces || string.IsNullOrEmpty(field?.Value);
        var refilled = false;
        if (field?.Handle is Node)
        {
            // An empty plain field takes its text without the keyboard. The focus comes first: some fields, like
            // the address bar of a new tab, put their own text back when they get it.
            if (!field.InPage && field.Role == "edit" && single && clears && Urls.BrowserOf(window.Exe) is null)
            {
                _reader.Focus(field);
                if (_reader.SetText(field, type.Text) && _reader.TextOf(field) == type.Text)
                {
                    if (!field.Focused) Thread.Sleep(60);
                    if (_reader.TextOf(field) == type.Text) return StepResult.Done;
                }
                refilled = !string.IsNullOrEmpty(_reader.TextOf(field));
            }
            if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
            // Newer apps take no focus from outside: then it is a click, unless the keyboard is there already.
            if (!_reader.HasKeyboard(field) && (!_reader.Focus(field) || !Until(() => Focused(window) is { } now && (now.RuntimeId == field.RuntimeId || !field.InPage && now.IsField), 300, ct)))
                if (ClickAt(field.Bounds.CenterX, field.Bounds.CenterY, window) is { Ok: false } failed) return failed;
            Thread.Sleep(40);
        }
        else if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");

        if (Focused(window) is { IsPassword: true } && !type.Empties) return StepResult.Failed("That is a password field. Please type it yourself.");
        if (type.Empties)
        {
            if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
            Send("a", ctrl: true);
            Thread.Sleep(40);
            Send("delete");
            Thread.Sleep(60);
            return field is { IsPassword: true } || string.IsNullOrWhiteSpace(FocusedText(window)) ? StepResult.Done : StepResult.Failed("The text did not go away there.");
        }
        if (refilled || (type.Replaces && !string.IsNullOrEmpty(field?.Value)))
        {
            Send("a", ctrl: true);
            Thread.Sleep(60);
        }
        if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped typing.");
        // The calculator here takes "=" as a letter of the sum; Enter works it out.
        if (window.Exe.Contains("calculator", StringComparison.OrdinalIgnoreCase) && type.Text.Length > 1 && type.Text.EndsWith('=')) return Write(type.Text[..^1]) && Send("enter") ? StepResult.Done : StepResult.Failed("Ubuntu did not take the text.");
        var before = FocusedText(window);
        // A plain text area takes many lines at once; elsewhere Enter may send something, and has to be a key.
        if (!single && Focused(window) is { Role: "document", InPage: false } && !Safety.IsTerminal(window) && Shell.Look().TakesText && Shell.Say(type.Text.Replace("\r", ""))) { }
        else
            // In pieces, so that nothing more is typed once another window comes to the front.
            foreach (var piece in Pieces(type.Text))
            {
                ct.ThrowIfCancellationRequested();
                if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped typing.");
                var isKey = piece is "\n" or "\t";
                if (!(isKey ? Send(piece == "\n" ? "enter" : "tab") : Write(piece))) return StepResult.Failed("Ubuntu did not take the text.");
                Thread.Sleep(isKey ? 25 : 12);
            }
        return before is null || !IsGarbled(window, type.Text, type.Replaces || refilled ? "" : before) ? StepResult.Done : StepResult.Failed("The text came out wrong there. Undo it with Ctrl+Z, please.");
    }

    internal static IEnumerable<string> Pieces(string text)
    {
        foreach (var part in Regex.Split(text.Replace("\r", ""), "([\n\t])"))
            for (var i = 0; i < part.Length;)
            {
                // Two halves of one letter stay together.
                var length = Math.Min(200, part.Length - i);
                if (i + length < part.Length && char.IsHighSurrogate(part[i + length - 1])) length--;
                yield return part.Substring(i, length);
                i += length;
            }
    }

    private Element? Focused(WindowInfo window) => _reader.Focused(window, Shell.Look());
    private string? FocusedText(WindowInfo window) => _reader.FocusedText(window, Shell.Look());

    /// <summary>Some fields mix up what is typed fast. What cannot be read gets the benefit of the doubt.</summary>
    private bool IsGarbled(WindowInfo window, string typed, string before)
    {
        for (var wait = 0; ; wait++)
        {
            var isWrong = FocusedText(window) is { } now && Typing.IsGarbled(typed, before, now);
            if (!isWrong || wait == 8) return isWrong;
            Thread.Sleep(60);
        }
    }

    /// <summary>Shortcuts of Windows that people say, and what does the same here.</summary>
    private static readonly Dictionary<string, Action> SameHere = new()
    {
        ["Win+L"] = () => Bus.Session.Tell("org.gnome.ScreenSaver", "/org/gnome/ScreenSaver", "org.gnome.ScreenSaver", "Lock"),
        ["Win+E"] = () => Shell.Open("", [Files.Uri(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))]),
        ["Win+I"] = () => SettingsPages.Open(""),
        ["Win+A"] = () => Send(new KeyCombo(false, false, false, true, "s")),
        ["Win+N"] = () => Send(new KeyCombo(false, false, false, true, "v")),
        ["Win+M"] = HideAll,
        ["Win+D"] = HideAll,
        ["Shift+Win+S"] = () => Send("printscreen"),
        ["Win+Printscreen"] = () => Send(new KeyCombo(false, false, true, false, "printscreen")),
        ["Win+R"] = () => Send(new KeyCombo(false, true, false, false, "f2")),
        ["Ctrl+Shift+Escape"] = () => { if (AppCatalog.Load().Named("Task Manager") is { } app) Open(app); },
    };

    private static void HideAll()
    {
        foreach (var window in AppCatalog.Windows(Shell.Look())) Shell.Place(window.Handle, "minimize");
    }

    private static StepResult Press(KeyCombo keys, int times, WindowInfo window, CancellationToken ct)
    {
        if (SameHere.TryGetValue(keys.Display, out var same)) { same(); return StepResult.Done; }
        // The file manager only takes back what was done in it.
        if (keys.Display == "Ctrl+Z" && window.Exe.StartsWith("explorer", StringComparison.Ordinal) && Files.TakeBack() is { } back) return back;
        if (!Activate(window.Handle) && window.Handle != 0) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        for (var i = 0; i < times; i++)
        {
            if (i > 0)
            {
                Thread.Sleep(50);
                ct.ThrowIfCancellationRequested();
                // A new window of the same app is fine: "open three windows".
                if (Shell.Look().Windows.FirstOrDefault(w => w.Front) is { } front && front.Pid != window.ProcessId) return StepResult.Failed($"Another window came to the front, so I stopped after {i} of {times}.");
            }
            if (!Send(keys)) return StepResult.Failed($"There is no key for {keys.Display} on this keyboard.");
        }
        return StepResult.Done;
    }

    private StepResult Scroll(Step.Scroll scroll, WindowInfo window, CancellationToken ct)
    {
        var down = scroll.Direction == Direction.Down;
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        var view = Shell.Look();
        var place = scroll.At?.Bounds ?? _reader.Read(window, view).Items.Where(i => i is { Role: "document" } || i.InPage).Select(i => i.Bounds.Intersect(window.Bounds)).OrderByDescending(b => (long)b.Width * b.Height).FirstOrDefault(window.Bounds);
        if (place.IsEmpty) place = window.Bounds;
        using var aside = Clear(view, place.CenterX, place.CenterY);
        if (!IsFree(view, place.CenterX, place.CenterY, window.Handle)) return StepResult.Failed("Another window covers the place to scroll.");
        var before = Picture.LooksOf(window.Handle);
        Shell.Mouse("move", place.CenterX, place.CenterY);
        Thread.Sleep(20);
        // All the way: until it moves no more.
        for (var round = 0; round < (scroll.Amount >= 20 ? 60 : 1) && !ct.IsCancellationRequested; round++)
        {
            for (var i = 0; i < Math.Min(20, scroll.Amount) * 3; i++) { Shell.Mouse("wheel", 0, down ? 1 : -1); Thread.Sleep(scroll.Amount >= 20 ? 2 : 12); }
            Thread.Sleep(round == 0 ? 120 : 90);
            var now = Picture.LooksOf(window.Handle);
            if (round == 0 && now.Length > 0 && now.SequenceEqual(before)) { MouseBack(view); return StepResult.Failed(down ? "This is the end already." : "This is the top already."); }
            if (round > 0 && now.SequenceEqual(before)) break;
            before = now;
        }
        MouseBack(view);
        return StepResult.Done;
    }

    // Opening and closing -------------------------------------------------------------------------

    private static StepResult Open(AppRef app)
    {
        if (app.Id.StartsWith(WindowsPlaces.WindowPrefix, StringComparison.Ordinal))
            return Activate(nint.Parse(app.Id[WindowsPlaces.WindowPrefix.Length..], System.Globalization.CultureInfo.InvariantCulture)) ? StepResult.Done : StepResult.Failed($"Ubuntu did not bring {app.Name} to the front.");
        if (app.Id.StartsWith("ms-settings:", StringComparison.Ordinal)) return SettingsPages.Open(app.Id[12..]) ? StepResult.Done : StepResult.Failed("Ubuntu did not open that page of its settings.");
        if (app.Id.StartsWith("shell:", StringComparison.Ordinal)) return Files.OfShell(app.Id[6..]) is { } folder && Shell.Open("", [Files.Uri(folder)]) ? StepResult.Done : StepResult.Failed($"Ubuntu could not open {app.Name}.");
        if (app.Id.StartsWith('/')) return Shell.Open("", [Files.Uri(app.Id)]) ? StepResult.Done : StepResult.Failed($"Ubuntu could not open {app.Name}.");
        if (Shell.Look() is var view && view.Windows.FirstOrDefault(w => w.App == app.Id && AppCatalog.IsApp(w)) is { } open)
            return Activate((nint)open.Id) ? StepResult.Done : StepResult.Failed($"{app.Name} is open, but Ubuntu did not bring it to the front.");
        return Shell.Open(app.Id, []) ? StepResult.Done : StepResult.Failed($"Ubuntu could not start {app.Name}.");
    }

    private static StepResult OpenUrl(Step.OpenUrl step)
    {
        if (Urls.Validate(step.Url) is not { } url) return StepResult.Failed("That is no web address.");
        if (step.Browser is { } name)
            // The browser that was named, or none: a page of work in the wrong one may be signed in as somebody else.
            return AppCatalog.Browser(name) is { } app && Shell.Open(app.Id, [url]) ? StepResult.Done : StepResult.Failed($"I don't find {char.ToUpperInvariant(name[0]) + name[1..]} on this PC, so I opened nothing.");
        return Shell.Open("", [url]) ? StepResult.Done : StepResult.Failed("Ubuntu could not open the address.");
    }

    /// <summary>Into a tab that is there: to the tab, to its address bar, and only then the address.</summary>
    private StepResult InTab(Step.OpenUrl step, Element tab, WindowInfo window, CancellationToken ct)
    {
        if (Urls.Validate(step.Url) is not { } url) return StepResult.Failed("That is no web address.");
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        bool IsUp() => Read(window).Items.Any(i => i.RuntimeId == tab.RuntimeId && i.Selected);
        if (!IsUp() && (!Click(new Step.Click(tab), window).Ok || !Until(IsUp, 1500, ct))) return StepResult.Failed($"The tab \u201C{tab.Label}\u201D did not come to the front.");
        if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
        Send("l", ctrl: true);
        if (!Until(() => Focused(window) is { IsField: true, InPage: false }, 1500, ct) || !IsInFront(window.Handle)) return StepResult.Failed($"I could not get to the address bar of {window.AppName}.");
        if (!Write(url)) return StepResult.Failed("Ubuntu did not take the text.");
        Thread.Sleep(60);
        // What a browser adds by itself to an address it knows is not wanted.
        Send("delete");
        Send("enter");
        return StepResult.Done;
    }

    /// <summary>A new tab beside the others, and the folder in it.</summary>
    private static bool OpenTab(WindowInfo window, string at, CancellationToken ct)
    {
        var before = Files.FoldersIn(Shell.Look().Of(window.Handle));
        if (window.Exe != "explorer" || before.Count == 0 || !Activate(window.Handle) || !Send("t", ctrl: true)) return false;
        if (!Until(() => Files.FoldersIn(Shell.Look().Of(window.Handle)).Count > before.Count, 1500, ct)) return false;
        Send("l", ctrl: true);
        Thread.Sleep(80);
        Send("a", ctrl: true);
        if (!Write(at)) return false;
        Thread.Sleep(60);
        Send("enter");
        return Until(() => Files.FoldersIn(Shell.Look().Of(window.Handle)).Contains(at), 1500, ct);
    }

    private static StepResult Arrange(Step.Arrange arrange, WindowInfo window)
    {
        var done = Files.Arrange(arrange, Shell.Look().Of(window.Handle));
        // It looks at the order when it opens a folder.
        if (done.Ok && Activate(window.Handle)) Send("f5");
        return done;
    }

    private static StepResult Close(string app, WindowInfo window)
    {
        var target = Text.Normalized(window.AppName) == Text.Normalized(app) ? window : AppCatalog.WindowOf(app, Shell.Look());
        if (target is null) return StepResult.Failed($"{app} is not open.");
        // As a click on its X would: the app may still ask to save.
        return Shell.Close(target.Handle) ? StepResult.Done : StepResult.Failed($"{app} did not take that.");
    }

    private static bool IsGone(nint window) => Shell.Look().Of(window) is null;

    private static bool Until(Func<bool> isSo, int ms, CancellationToken ct)
    {
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms;)
        {
            if (isSo()) return true;
            ct.ThrowIfCancellationRequested();
            Thread.Sleep(30);
        }
        return isSo();
    }

    /// <summary>The browser's own "Close all tabs?": the person has said so already.</summary>
    private static readonly Regex Agrees = new(@"^(?:close (?:all|tabs|all tabs|window)|(?:alle )?tabs schließen|alle schließen|fermer (?:tout|les onglets)|cerrar (?:todo|pestañas)|सभी बंद करें)$", RegexOptions.IgnoreCase);

    private StepResult CloseWindows(IReadOnlyList<WindowInfo> all, CancellationToken ct)
    {
        foreach (var one in all) Shell.Close(one.Handle);
        if (Until(() => all.All(w => IsGone(w.Handle)), 700, ct)) return StepResult.Done;
        foreach (var one in all.Where(w => !IsGone(w.Handle)))
            if (Read(one).Controls.FirstOrDefault(c => c is { Role: "button", InPage: false } && Agrees.IsMatch(c.Label.Replace("_", "").Trim())) is { } agree) Click(new Step.Click(agree), one);
        if (Until(() => all.All(w => IsGone(w.Handle)), 2500, ct)) return StepResult.Done;
        var asks = all.Where(w => !IsGone(w.Handle)).Select(w => w.AppName).Distinct().ToList();
        return StepResult.Failed($"{string.Join(" and ", asks)} asks something first, most likely about work that is not saved.");
    }

    private StepResult CloseTabs(Step.CloseTabs step, CancellationToken ct)
    {
        var window = step.Of;
        var isBrowser = Keymap.Default.IsBrowser(window.Exe);
        if (step.IsAll && isBrowser) return CloseWindows([window], ct);
        if (Keymap.Default.Find(window.Exe, "close_tab") is not { } keys) return StepResult.Failed($"{window.AppName} has no tabs that I know of.");
        List<Element> Tabs() => [.. Read(window).Items.Where(i => i is { Role: "tab", InPage: false })];
        static bool Says(Element tab, string words) => Urls.NamesOf(words).Any(n => TabWords.Says(tab.Label, n));

        var tabs = Tabs();
        var (stays, front) = (step.ButThis ? tabs.FirstOrDefault(t => t.Selected) : null, tabs.FirstOrDefault(t => t.Selected));
        if (tabs.Count == 0 || (step.ButThis && stays is null)) return StepResult.Failed($"I see no tabs in {window.AppName}.");
        var those = step.Only is { } only ? tabs.Where(t => t.RuntimeId == only.RuntimeId).ToList() : tabs.Where(t => t.RuntimeId != stays?.RuntimeId && (step.About is null || Says(t, step.About)) && (step.Except is null || !Says(t, step.Except))).ToList();
        if (step.Except is { } kept && those.Count == tabs.Count) return StepResult.Failed($"I see no tab called \u201C{kept}\u201D, so I closed none.");
        if (those.Count == 0) return step.About is { } about ? StepResult.Failed($"I see no tab called \u201C{about}\u201D.") : StepResult.Done;
        if (those.Count == tabs.Count && isBrowser) return CloseWindows([window], ct);
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        foreach (var tab in those)
        {
            ct.ThrowIfCancellationRequested();
            if (Tabs().FirstOrDefault(t => t.RuntimeId == tab.RuntimeId) is not { } now) continue;
            bool HasGone() => IsGone(window.Handle) || Tabs().All(t => t.RuntimeId != tab.RuntimeId);
            // By its own X, so that what the person looks at stays in front.
            if (!now.Selected && _reader.PressInside(now) && Until(HasGone, 1200, ct)) continue;
            if (!now.Selected && (!Click(new Step.Click(now), window).Ok || !Until(() => Tabs().Any(t => t.RuntimeId == tab.RuntimeId && t.Selected), 1200, ct))) return StepResult.Failed($"The tab \u201C{tab.Label}\u201D did not come to the front, so I stopped there.");
            // Never into another window: a person may have clicked there meanwhile.
            if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
            Send(keys);
            if (!Until(HasGone, 2000, ct)) return StepResult.Failed($"{window.AppName} asks something about \u201C{tab.Label}\u201D first.");
        }
        if (front is not null && Tabs().FirstOrDefault(t => t.RuntimeId == front.RuntimeId) is { Selected: false } back) Click(new Step.Click(back), window);
        return StepResult.Done;
    }

    // Moving windows ----------------------------------------------------------------------------------

    /// <summary>How a window was before Tasklark moved it.</summary>
    private readonly Dictionary<nint, (Box Box, bool Maximized)> _placed = [];

    private StepResult Place(WindowPlace where, WindowInfo window)
    {
        var view = Shell.Look();
        if (view.Of(window.Handle) is not { } now || view.Screens.Count == 0) return StepResult.Failed("The window can't be moved.");
        if (where == WindowPlace.Restore)
        {
            if (!_placed.Remove(window.Handle, out var before)) return Told(Shell.Place(window.Handle, "restore"));
            return Told(before.Maximized ? Shell.Place(window.Handle, "maximize") : Shell.Place(window.Handle, "move", before.Box));
        }
        _placed.TryAdd(window.Handle, (now.Box, now.Max));
        if (where is WindowPlace.Maximize or WindowPlace.Minimize) return Told(Shell.Place(window.Handle, where == WindowPlace.Maximize ? "maximize" : "minimize"));
        var at = view.Screens.Select((s, i) => (i, Shared: s.All.Intersect(now.Box))).OrderByDescending(p => (long)p.Shared.Width * p.Shared.Height).First().i;
        if (where == WindowPlace.OtherScreen)
        {
            if (view.Screens.Count < 2) return StepResult.Failed("There is only one screen.");
            var next = view.Screens[(at + 1) % view.Screens.Count].Free;
            if (!Shell.Place(window.Handle, "move", Centered(new Box(0, 0, Math.Min(now.Box.Width, next.Width), Math.Min(now.Box.Height, next.Height)), next))) return StepResult.Failed("The window can't be moved.");
            if (now.Max) Shell.Place(window.Handle, "maximize");
            return StepResult.Done;
        }
        return Told(Shell.Place(window.Handle, "move", BoxFor(where, now.Box, view.Screens[at].Free)));

        static StepResult Told(bool ok) => ok ? StepResult.Done : StepResult.Failed("The window can't be moved.");
    }

    /// <summary>Halves and quarters of the screen, or the window's own size a fifth smaller or larger.</summary>
    internal static Box BoxFor(WindowPlace where, Box size, Box area)
    {
        var name = where.ToString();
        if (where is WindowPlace.HalfWidth or WindowPlace.Narrower or WindowPlace.Wider or WindowPlace.Shorter or WindowPlace.Taller or WindowPlace.Smaller or WindowPlace.Bigger)
        {
            var width = where switch { WindowPlace.HalfWidth => size.Width / 2, WindowPlace.Narrower or WindowPlace.Smaller => size.Width * 4 / 5, WindowPlace.Wider or WindowPlace.Bigger => size.Width * 5 / 4, _ => size.Width };
            var height = where switch { WindowPlace.Shorter or WindowPlace.Smaller => size.Height * 4 / 5, WindowPlace.Taller or WindowPlace.Bigger => size.Height * 5 / 4, _ => size.Height };
            (width, height) = (Math.Clamp(width, Math.Min(200, area.Width), area.Width), Math.Clamp(height, Math.Min(150, area.Height), area.Height));
            return new Box(Math.Clamp(size.X, area.X, area.Right - width), Math.Clamp(size.Y, area.Y, area.Bottom - height), width, height);
        }
        if (where == WindowPlace.Center) return Centered(size, area);
        bool left = name.Contains("Left"), right = name.Contains("Right"), top = name.Contains("Top"), bottom = name.Contains("Bottom");
        int w = left || right ? area.Width / 2 : area.Width, h = top || bottom ? area.Height / 2 : area.Height;
        return new Box(right ? area.Right - w : area.X, bottom ? area.Bottom - h : area.Y, w, h);
    }

    private static Box Centered(Box size, Box area) => new(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);

    // In a text -------------------------------------------------------------------------------------

    /// <summary>The words are marked by asking the app, then typed over, so that it can take it back.</summary>
    private StepResult Edit(Step.Edit edit, WindowInfo window, CancellationToken ct)
    {
        if (edit.In.IsPassword || edit.In.Handle is not Node) return StepResult.Failed("I can't change the text there.");
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        _reader.Focus(edit.In);
        Thread.Sleep(40);
        if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
        if (edit.Old.Length == 0)
        {
            Send(edit.AtStart ? "home" : "end", ctrl: true);
            Thread.Sleep(40);
            foreach (var piece in Pieces(edit.New)) if (!(piece is "\n" or "\t" ? Send(piece == "\n" ? "enter" : "tab") : Write(piece))) return StepResult.Failed("Ubuntu did not take the text.");
            return StepResult.Done;
        }
        if (_reader.TextOf(edit.In) is not { Length: > 0 } text) return StepResult.Failed("That app doesn't let me mark words in its text.");
        var places = Places(text, edit.Old, edit.Last is not null);
        if (places.Count == 0) return StepResult.Failed($"I don't find \u201C{Text.OneLine(edit.Old, 60)}\u201D in the text.");
        if (edit.Last is { } last) places = [last ? places[^1] : places[0]];
        // From the end, so that the places before stay where they are.
        for (var i = places.Count - 1; i >= 0; i--)
        {
            ct.ThrowIfCancellationRequested();
            if (!_reader.Mark(edit.In, places[i].Start, places[i].End)) return StepResult.Failed("That app doesn't let me mark words in its text.");
            Thread.Sleep(40);
            if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
            if (!(edit.Keys is { } keys ? Send(keys) : edit.New.Length == 0 ? Send("delete") : Write(edit.New))) return StepResult.Failed("Ubuntu did not take the text.");
            Thread.Sleep(40);
        }
        return StepResult.Done;
    }

    /// <summary>Where words stand, in letters as the desktop counts them: one for an emoji, which is two here.</summary>
    internal static List<(int Start, int End)> Places(string text, string words, bool anywhere)
    {
        var all = new List<(int, int)>();
        for (var at = 0; all.Count < 100 && (at = text.IndexOf(words, at, StringComparison.CurrentCultureIgnoreCase)) >= 0; at += words.Length)
        {
            var (from, to) = (Math.Max(0, at - 1), Math.Min(text.Length, at + words.Length + 1));
            if (anywhere || EditWords.Has(text[from..to], words)) all.Add((Letters(text.AsSpan(0, at)), Letters(text.AsSpan(0, at + words.Length))));
        }
        return all;

        static int Letters(ReadOnlySpan<char> part) { var count = 0; foreach (var c in part) if (!char.IsLowSurrogate(c)) count++; return count; }
    }

    private StepResult Choose(Step.Choose choose, WindowInfo window)
    {
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        for (var i = 0; i < choose.Elements.Count; i++)
        {
            var one = choose.Elements[i];
            if (i == 0 && _reader.Select(one, true)) continue;
            if (i > 0 && _reader.Select(one, false)) continue;
            // By hand: a click, and the next ones with Ctrl held.
            if (i == 0) { if (ClickAt(one.Bounds.CenterX, one.Bounds.CenterY, window) is { Ok: false } failed) return failed; continue; }
            if (!WithCtrl(() => ClickAt(one.Bounds.CenterX, one.Bounds.CenterY, window).Ok)) return StepResult.Failed("Only one can be picked at a time here.");
        }
        return StepResult.Done;
    }

    private static bool WithCtrl(Func<bool> act)
    {
        Shell.Hold(Keyboard.Ctrl, true);
        try { return act(); }
        finally { Shell.Hold(Keyboard.Ctrl, false); }
    }

    private StepResult Drag(Step.Drag drag, WindowInfo window, CancellationToken ct)
    {
        var box = drag.On.Bounds.Intersect(window.Bounds);
        if (box.IsEmpty) return StepResult.Failed("That area is not in view.");
        if (!Activate(window.Handle)) return StepResult.Failed($"I could not bring {window.AppName} to the front.");
        using var aside = StepAside?.Invoke();
        var before = Shell.Look().Mouse;
        try
        {
            foreach (var line in drag.Lines)
            {
                ct.ThrowIfCancellationRequested();
                if (!IsInFront(window.Handle)) return StepResult.Failed("Another window came to the front, so I stopped.");
                (int X, int Y) At((double X, double Y) p) => (box.X + (int)(p.X * (box.Width - 1)), box.Y + (int)(p.Y * (box.Height - 1)));
                var at = At(line[0]);
                Shell.Mouse("move", at.X, at.Y);
                Thread.Sleep(12);
                Shell.Mouse("down");
                try
                {
                    Thread.Sleep(8);
                    foreach (var point in line.Skip(1))
                    {
                        var (x, y) = At(point);
                        // On the way too: an app that smooths what it gets would cut the corners of a long jump.
                        var parts = Math.Clamp((int)Math.Ceiling(Math.Max(Math.Abs(x - at.X), Math.Abs(y - at.Y)) / 40.0), 1, 12);
                        for (var i = 1; i <= parts; i++)
                        {
                            Shell.Mouse("move", at.X + (x - at.X) * i / (double)parts, at.Y + (y - at.Y) * i / (double)parts);
                            Thread.Sleep(4);
                        }
                        at = (x, y);
                    }
                    Thread.Sleep(8);
                }
                finally { Shell.Mouse("up"); }
                Thread.Sleep(12);
            }
        }
        finally { Shell.Mouse("move", before[0], before[1]); }
        return StepResult.Done;
    }

    // Afterwards ---------------------------------------------------------------------------------------

    public async Task<WindowInfo?> SettleAsync(WindowInfo before, Step step, CancellationToken ct)
    {
        // No window has to come to rest for that.
        if (step is Step.Media or Step.Pc) return FrontWindow();
        // Time for the app to take the key, and for a game to move its pieces.
        if (step is Step.Press { Flows: true }) { await Task.Delay(140, ct); return FrontWindow(); }
        if (step is Step.Type { Empties: false } or Step.Click { Flows: true })
        {
            var shows = await ShowsAsync(step, before, ct);
            if (shows && step is Step.Type { Flows: true } or Step.Click && FrontWindow() is { } there && there.Handle == before.Handle) return there;
        }
        // The tab is there when that step ends, and its files can come while the next one opens.
        if (step is Step.OpenFile { InTab: true }) { await Task.Delay(140, ct); return FrontWindow(); }
        var opens = step is Step.OpenApp or Step.OpenUrl or Step.OpenFile or Step.MakeFile or Step.MoveFile;
        var clock = Stopwatch.StartNew();
        await Task.Delay(step is Step.Scroll or Step.Press ? 90 : 160, ct);
        if (step is Step.OpenApp { App: { } app })
        {
            // Until its window is there; big apps take their time.
            while (clock.ElapsedMilliseconds < 12000)
            {
                var view = Shell.Look();
                var front = RootOf(view, view.Windows.FirstOrDefault(w => w.Front && !AppCatalog.IsOwn(w)));
                if (front is not null && !view.Overview && ((nint)front.Id != before.Handle || front.App == app.Id || Text.HasPhrase(AppCatalog.Describe(front).AppName, app.Name))) break;
                // A folder has no window of its own name: it may be the one that was in front already.
                if (front is not null && app.Id.StartsWith("shell:", StringComparison.Ordinal) && (clock.ElapsedMilliseconds > 1500 || Files.Shown(front) is { } shown && shown == Files.OfShell(app.Id[6..]))) break;
                if (clock.ElapsedMilliseconds > 900 && (view.Windows.FirstOrDefault(w => w.App == app.Id && AppCatalog.IsApp(w)) is { } its ? (nint)its.Id : AppCatalog.WindowOf(app.Name, view)?.Handle) is { } window) { Activate(window); break; }
                await Task.Delay(80, ct);
            }
        }
        // A page may open in a browser that stays behind the window in front.
        while (step is Step.OpenUrl && clock.ElapsedMilliseconds < 5000 && !(FrontWindow() is { } front && Urls.BrowserOf(front.Exe) is not null))
        {
            if (clock.ElapsedMilliseconds > 900 && AppCatalog.Windows(Shell.Look()).FirstOrDefault(w => Urls.BrowserOf(w.Exe) is { } name && name == (((Step.OpenUrl)step).Browser ?? name)) is { } browser && Activate(browser.Handle)) break;
            await Task.Delay(120, ct);
        }
        // The page from before stays until the new one answers, and an empty tab keeps its name for as long.
        while (step is Step.OpenUrl && FrontWindow() is { } front && (clock.ElapsedMilliseconds < 1500 && front.Handle == before.Handle && front.Title == before.Title || clock.ElapsedMilliseconds < 2500 && Urls.IsEmptyTab(front.Title))) await Task.Delay(60, ct);
        if (step is Step.OpenUrl { IsAwaited: true }) return FrontWindow();
        await StandStillAsync(before, step, opens, ct);
        return FrontWindow();
    }

    /// <summary>
    /// The desktop knows when a window was last drawn on. One that keeps moving a little, as with a blinking cursor or a
    /// small picture, is looked at: only what a person would notice counts.
    /// </summary>
    private async Task StandStillAsync(WindowInfo before, Step step, bool opens, CancellationToken ct)
    {
        var (limit, quiet) = (opens ? 6000 : 2200, opens ? 280 : 130);
        (nint Window, int[] Cells) last = default;
        var (same, size, still) = (0, -1, 0);
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < limit && same < 2;)
        {
            var view = Shell.Look();
            var front = Front(view);
            if (front is not null && front.Rest >= quiet && step is not Step.OpenUrl) return;
            if (step is Step.OpenUrl && front is not null)
            {
                // A page that is still empty stands still too, and one with a video on it never does: that is there once it has stopped to grow.
                var page = _reader.Read(AppCatalog.Describe(front), view).Items.Count(i => i.InPage);
                still = page >= 12 && Math.Abs(page - size) <= 2 ? still + 1 : 0;
                size = page;
                if (still >= 3 || page >= 3 && front.Rest >= quiet) return;
            }
            else if (clock.ElapsedMilliseconds > 350)
            {
                (nint Window, int[] Cells) now = front is null ? default : ((nint)front.Id, Picture.LooksOf((nint)front.Id));
                same = front is not null && now.Window == last.Window && Picture.IsAlike(now.Cells, last.Cells) ? same + 1 : 0;
                last = now;
                // A video never stands still, and nobody waits for that.
                if (!opens && clock.ElapsedMilliseconds > 900 && same == 0 && (nint?)front?.Id == before.Handle && front.Title == before.Title && IsPlaying) return;
            }
            await Task.Delay(opens ? 90 : 45, ct);
        }
    }

    /// <summary>
    /// Whether what a step did can be read in its field or box by now. Before that the next step must not begin: letters
    /// still on their way would land in the next field. False for one that shows something else, such as a number it writes in its own way.
    /// </summary>
    private async Task<bool> ShowsAsync(Step step, WindowInfo window, CancellationToken ct)
    {
        // Nobody can tell whether it is the old text or the new one.
        if (step is Step.Type { Into: var into } same && Has(into?.Value, same.Text)) return false;
        string? last = null;
        // A slow page takes its letters one by one: as long as more come in, they are waited for.
        for (var (i, still) = (0, 0); i < 150 && still < 10; i++)
        {
            if (i > 0) await Task.Delay(25, ct);
            if (step is Step.Type type)
            {
                if (FocusedText(window) is not { } now) return false;
                if (Has(now, type.Text)) return true;
                still = now == last ? still + 1 : 0;
                last = now;
            }
            else
            {
                if (step is Step.Click { Element: { On: { } on } box } && _reader.Is(box, !on)) return true;
                still++;
            }
        }
        return false;

        static bool Has(string? text, string typed) => Text.OneLine(text, 20_000).Contains(Text.OneLine(typed, 20_000), StringComparison.Ordinal);
    }

    byte[]? IDesktop.Picture(WindowInfo window, int maxWidth, IReadOnlyList<Mark>? marks) => Shell.Look().Of(window.Handle) is { } now ? Picture.Of(window.Handle, now.Box, maxWidth, marks) : null;

    /// <summary>The text on the picture of the window, read on this PC.</summary>
    public async Task<IReadOnlyList<TextLine>> ReadPictureAsync(WindowInfo window) => Shell.Look().Of(window.Handle) is { } now && Shell.Shot(window.Handle) is { } shot ? await Task.Run(() => Picture.Lines(shot, now.Box)) : [];
}
