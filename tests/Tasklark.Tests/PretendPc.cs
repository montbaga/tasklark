using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark.Tests;

/// <summary>
/// A PC that exists only in memory, with apps in which a click or a key has the effect it has in a real one: a mail that
/// is sent is sent, a file that is deleted is gone. So a whole job can be checked by what is different when it is over.
/// </summary>
public sealed class PretendPc : IDesktop
{
    private readonly List<PretendApp> _open = [];

    /// <summary>What can be started, by name.</summary>
    public static readonly AppIndex Apps = new(
    [
        new("Notepad", "notepad"), new("Calculator", "calc"), new("Google Chrome", "chrome"), new("Microsoft Edge", "edge"), new("Outlook (new)", "olk"), new("Settings", "settings"),
        new("File Explorer", "explorer"), new("Spotify", "spotify"), new("Paint", "paint"), new("Microsoft To Do", "todo"), new("Microsoft Teams", "teams"), new("Word", "word"),
    ], new AppRef("Google Chrome", "chrome"));

    /// <summary>What there is to know about the PC itself: "dark mode" is "off".</summary>
    public Dictionary<string, string> Own { get; } = new() { ["dark mode"] = "off", ["brightness"] = "80", ["Bluetooth"] = "on", ["Wi-Fi"] = "on", ["night light"] = "off", ["do not disturb"] = "off", ["sound"] = "on" };
    /// <summary>Files with what is in them, and folders with nothing.</summary>
    public SortedDictionary<string, (long Size, string Text)> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<Step> Steps { get; } = [];

    public PretendPc(params PretendApp[] apps) { foreach (var app in apps.Reverse()) Start(app); }

    public PretendPc With(params string[] files)
    {
        foreach (var file in files)
        {
            var parts = file.Split('|');
            Files[parts[0]] = (parts.Length > 1 ? long.Parse(parts[1], CultureInfo.InvariantCulture) : 0, "");
        }
        return this;
    }

    public T Start<T>(T app) where T : PretendApp
    {
        app.Pc = this;
        _open.Remove(app);
        _open.Insert(0, app);
        return app;
    }

    public void Close(PretendApp app) => _open.Remove(app);
    private PretendApp? Of(nint window) => _open.FirstOrDefault(a => a.Info.Handle == window);

    /// <summary>All that a person would find changed, by name.</summary>
    public Dictionary<string, string> Facts()
    {
        var all = new Dictionary<string, string>(Own);
        foreach (var (path, file) in Files) all[$"file {path}"] = file.Text;
        foreach (var app in Enumerable.Reverse(_open)) app.Tell(all);
        return all;
    }

    // What Tasklark sees ------------------------------------------------------------------

    public WindowInfo? FrontWindow() => _open.FirstOrDefault()?.Info;
    public WindowInfo? WindowOf(string app) => _open.FirstOrDefault(a => a.Info.AppName.Equals(app, StringComparison.OrdinalIgnoreCase))?.Info;
    public IReadOnlyList<WindowInfo> Windows() => [.. _open.Select(a => a.Info)];
    public ScreenState Read(WindowInfo window) => Of(window.Handle)?.Read() ?? new(window, []);
    public bool IsStill(Element element) => _open.FirstOrDefault()?.Read().Items.Any(i => i.RuntimeId == element.RuntimeId) == true;
    public IReadOnlyList<MenuCommand> Menus(WindowInfo window) => [];
    public Task<IReadOnlyList<TextLine>> ReadPictureAsync(WindowInfo window) => Task.FromResult<IReadOnlyList<TextLine>>([]);
    public byte[]? Picture(WindowInfo window, int maxWidth, IReadOnlyList<Mark>? marks = null) => null;
    public (int X, int Y) Pointer() => (0, 0);
    public bool IsSystemPromptShowing() => false;
    public bool CanSwitch(string radio) => radio is "Bluetooth" or "Wi-Fi";
    public bool HasPlayer => _open.OfType<Player>().Any();
    public bool IsPlaying => _open.OfType<Player>().Any(p => p.Plays);
    public string? LastBrowser() => _open.OfType<Browser>().FirstOrDefault()?.Info.AppName;
    public Task<WindowInfo?> SettleAsync(WindowInfo before, Step step, CancellationToken ct) => Task.FromResult(FrontWindow());

    public const string Home = @"C:\Sam\";
    public string? FolderOf(string? name, WindowInfo? front) => name?.ToLowerInvariant() switch
    {
        null => front is { } f && Of(f.Handle) is Explorer at ? at.Folder : Home + "Desktop",
        "desktop" or "documents" or "downloads" or "pictures" => Home + char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant(),
        _ => FileWords.Drive(name),
    };
    public string? FindFile(string name, bool isFolder, string? near) => Named(name, isFolder).OrderByDescending(f => near is not null && f.StartsWith(near, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
    /// <summary>In that folder, or, as Windows does it here, next to the one that was made last, in it, and in the usual ones.</summary>
    public string? Exactly(string name, bool isFolder, string? folder, string? near) => folder is null ? FindFile(name, isFolder, near is null ? null : Path.GetDirectoryName(near)) : Named(name, isFolder).FirstOrDefault(f => Path.GetDirectoryName(f)!.Equals(folder, StringComparison.OrdinalIgnoreCase));
    private IEnumerable<string> Named(string name, bool isFolder) => Files.Keys.Where(f => Path.HasExtension(f) != isFolder && (Text.Normalized(Path.GetFileNameWithoutExtension(f)) == Text.Normalized(name) || Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)));

    // What it does -------------------------------------------------------------------------

    public Task<StepResult> PerformAsync(Step step, ScreenState screen, CancellationToken ct)
    {
        Steps.Add(step);
        return Task.FromResult(Do(step));
    }

    private StepResult Do(Step step)
    {
        var front = _open.FirstOrDefault();
        switch (step)
        {
            case Step.Pc { Act: PcAct.Dark or PcAct.Light } look: Own["dark mode"] = look.Act == PcAct.Dark ? "on" : "off"; return StepResult.Done;
            case Step.Pc light:
                Own["brightness"] = Math.Clamp(light.Act == PcAct.Brightness ? light.Amount : int.Parse(Own["brightness"], CultureInfo.InvariantCulture) + light.Amount, 0, 100).ToString(CultureInfo.InvariantCulture);
                return StepResult.Told($"Brightness {Own["brightness"]} %");
            case Step.Radio radio: Own[radio.Kind] = radio.On ? "on" : "off"; return StepResult.Done;
            case Step.Media media:
                if (media.Act is MediaAct.Mute or MediaAct.Unmute) { Own["sound"] = media.Act == MediaAct.Mute ? "off" : "on"; return StepResult.Done; }
                if (_open.OfType<Player>().FirstOrDefault() is not { } player) return StepResult.Failed("Nothing plays.");
                if (media.Act is MediaAct.Play or MediaAct.Pause) player.Plays = media.Act == MediaAct.Play;
                return StepResult.Done;
            case Step.SetAlarm alarm: Own["alarm"] = $"{alarm.Due - DateTime.Now:hh\\:mm} {alarm.Text}".Trim(); return StepResult.Done;
            case Step.MakeFile make: Files.TryAdd(make.At, (make.Text.Length, make.Text)); return StepResult.Done;
            case Step.WriteFile write: Files[write.At] = (0, (Files[write.At].Text + "\n" + write.Text).Trim()); return StepResult.Done;
            case Step.DeleteFile gone: Remove(gone.At); return StepResult.Done;
            case Step.MoveFile move:
                foreach (var (path, file) in Files.Where(f => IsIn(f.Key, move.At)).ToList())
                {
                    Files[move.To + path[move.At.Length..]] = file;
                    if (!move.Copies) Files.Remove(path);
                }
                return StepResult.Done;
            case Step.OpenFile file: Open(file.At); return StepResult.Done;
            case Step.OpenApp app: Launch(app.App); return StepResult.Done;
            case Step.OpenUrl { Url: { } url } mail when url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase): (_open.OfType<Mail>().FirstOrDefault() is { } known ? Start(known) : Start(new Mail())).Write(mail.Url); return StepResult.Done;
            case Step.OpenUrl page:
                var browser = page.In is { } at && Of(at.Handle) is Browser there ? there
                    : _open.OfType<Browser>().FirstOrDefault(b => page.Browser is null || b.Info.AppName.Contains(page.Browser, StringComparison.OrdinalIgnoreCase) || page.Browser.Contains(b.Info.AppName, StringComparison.OrdinalIgnoreCase));
                if (browser is null) Start(new Browser(page.Browser?.Contains("edge", StringComparison.OrdinalIgnoreCase) == true, page.Url));
                else Start(browser).Go(page.Url, page.At?.RuntimeId);
                return StepResult.Done;
            case Step.CloseWindow close when WindowOf(close.App) is { } one: _open.Remove(Of(one.Handle)!); return StepResult.Done;
            case Step.CloseWindows many: foreach (var w in many.All) if (Of(w.Handle) is { } app) _open.Remove(app); return StepResult.Done;
            case Step.CloseTabs tabs when Of(tabs.Of.Handle) is Browser of: return of.CloseTabs(tabs);
            case Step.Arrange arrange when front is Explorer files: return files.Arrange(arrange);
            case Step.Place or Step.Look or Step.Point or Step.Scroll: return StepResult.Done;
        }
        return front?.Do(step) ?? StepResult.Failed("No window is open.");
    }

    private static bool IsIn(string path, string folder) => path.Equals(folder, StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    public void Remove(string path) { foreach (var one in Files.Keys.Where(f => IsIn(f, path)).ToList()) Files.Remove(one); }

    public void Open(string path)
    {
        if (!Path.HasExtension(path)) { (_open.OfType<Explorer>().FirstOrDefault() is { } known ? Start(known) : Start(new Explorer())).Folder = path; return; }
        if (path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) Start(new Notepad(Path.GetFileNameWithoutExtension(path), Files.GetValueOrDefault(path).Text));
        else Start(new Viewer(path));
    }

    private void Launch(AppRef app)
    {
        if (app.Id.StartsWith("ms-settings:", StringComparison.Ordinal)) { (_open.OfType<SettingsApp>().FirstOrDefault() is { } known ? Start(known) : Start(new SettingsApp())).Page = app.Id["ms-settings:".Length..]; return; }
        if (app.Id.StartsWith("shell:", StringComparison.Ordinal)) { Open(Home + app.Name); return; }
        if (_open.FirstOrDefault(a => a.Info.AppName == app.Name) is { } open && open is not Notepad) { Start(open); return; }
        Start<PretendApp>(app.Id switch
        {
            "notepad" => new Notepad(null, ""), "calc" => new Calculator(), "chrome" => new Browser(false, "New Tab"), "edge" => new Browser(true, "New Tab"), "olk" => new Mail(), "settings" => new SettingsApp(),
            "explorer" => new Explorer(), "spotify" => new Player(), "todo" => new Tasks(), "teams" => new Chat(), _ => new Viewer(app.Name),
        });
    }
}

/// <summary>One window. `Draw` says what it shows now; what a control does stands beside it.</summary>
public abstract class PretendApp(string name, string exe)
{
    private static int _handles = 100;
    private readonly List<(Element Item, Action? Click, Action? Open)> _items = [];
    private readonly nint _handle = Interlocked.Increment(ref _handles);
    private int _y;

    public PretendPc Pc { get; set; } = null!;
    protected string App => name;
    protected virtual string Title => name;
    public WindowInfo Info => new(_handle, (int)_handle, Title, exe, name) { Bounds = new Box(0, 0, 1200, 900) };
    protected Dictionary<string, string> Fields { get; } = [];
    protected string? Focus { get; set; }
    /// <summary>What a dialog that is open says: nothing else can be clicked then.</summary>
    protected string? Dialog { get; set; }

    /// <summary>All that is in the field is marked, so typing takes its place: as in a name that is about to be changed.</summary>
    protected bool IsMarked { get; set; }

    protected abstract void Draw();
    /// <summary>Adds what a person would find changed.</summary>
    public virtual void Tell(Dictionary<string, string> all) { }
    protected virtual void Enter() { }
    protected virtual bool Key(KeyCombo keys) => false;

    public ScreenState Read()
    {
        _items.Clear();
        _y = 0;
        Draw();
        return new(Info, [.. _items.Select(i => i.Item with { Dialog = Dialog })]) { Dialog = Dialog };
    }

    protected Element Add(string role, string label, Action? click = null, Action? open = null, string? value = null, bool? on = null, bool selected = false, string? row = null, bool page = false, bool beside = false)
    {
        if (!beside) _y += 30;
        var isField = role is "edit" or "document" or "combo box";
        var item = new Element(role, label)
        {
            Bounds = new Box(beside ? 700 : 20, _y, beside ? 120 : 600, 24), RuntimeId = $"{_handle}|{role}|{label}|{row}|{_items.Count(i => i.Item.Role == role && i.Item.Label == label)}",
            Value = value ?? (isField ? Fields.GetValueOrDefault(label, "") : null), On = on, Selected = selected, Row = row, InPage = page, Focused = isField && Focus == label,
        };
        _items.Add((item, click, open));
        return item;
    }

    protected void Buttons(params (string Label, Action? Click)[] all) { foreach (var (label, click) in all) Add("button", label, click); }
    protected void Say(string text, bool page = false) => Add("text", text, page: page);

    public StepResult Do(Step step)
    {
        Read();
        (Element Item, Action? Click, Action? Open)? Find(Element e) => _items.Any(i => i.Item.RuntimeId == e.RuntimeId) ? _items.First(i => i.Item.RuntimeId == e.RuntimeId) : null;
        switch (step)
        {
            case Step.Click click:
                if (Find(click.Element) is not { } found) return StepResult.Failed($"{click.Element.Label} is not there any more.");
                if (found.Item.IsField) Focus = found.Item.Label;
                (click.Opens ? found.Open ?? found.Click : found.Click)?.Invoke();
                return StepResult.Done;
            case Step.Type type:
                if (type.Into is { } into)
                {
                    if (Find(into) is null) return StepResult.Failed($"{into.Label} is not there any more.");
                    Focus = into.Label;
                }
                if (Focus is not { } field) return Typed(type.Text) ? StepResult.Done : StepResult.Failed("Nothing has the keyboard.");
                Fields[field] = (type.Replaces || IsMarked ? "" : Fields.GetValueOrDefault(field, "")) + type.Text;
                IsMarked = false;
                return StepResult.Done;
            case Step.Edit edit:
                var before = Fields.GetValueOrDefault(edit.In.Label, "");
                Fields[edit.In.Label] = edit.Old.Length == 0 ? edit.AtStart ? edit.New + before : before + edit.New
                    : edit.Last == true ? before[..before.LastIndexOf(edit.Old, StringComparison.Ordinal)] + edit.New + before[(before.LastIndexOf(edit.Old, StringComparison.Ordinal) + edit.Old.Length)..]
                    : Regex.Replace(before, $@"(?<!\w){Regex.Escape(edit.Old)}(?!\w)", edit.New.Replace("$", "$$", StringComparison.Ordinal));
                Focus = edit.In.Label;
                return StepResult.Done;
            case Step.Choose { Elements: [var one] }: Find(one)?.Click?.Invoke(); return StepResult.Done;
            case Step.Press press:
                for (var i = 0; i < press.Times; i++)
                {
                    if (Key(press.Keys)) continue;
                    if (press.Keys is { Key: "enter", HasModifiers: false }) Enter();
                    else if (press.Keys is { Key: "enter" } && Focus is { } lines) Fields[lines] = Fields.GetValueOrDefault(lines, "") + "\n";
                    else if (press.Keys is { Key: "tab", HasModifiers: false }) Next();
                }
                return StepResult.Done;
            default: return StepResult.Failed($"{Info.AppName} knows no {step.GetType().Name}.");
        }
    }

    /// <summary>Text that goes to no field.</summary>
    protected virtual bool Typed(string text) => false;

    private void Next()
    {
        var fields = _items.Where(i => i.Item.IsField).Select(i => i.Item.Label).ToList();
        if (fields.Count > 0) Focus = fields[(fields.IndexOf(Focus ?? "") + 1) % fields.Count];
    }

    protected string Take(string field) { var said = Fields.GetValueOrDefault(field, ""); Fields.Remove(field); return said; }
}

/// <summary>A document or program of which nothing matters but that it is open.</summary>
public sealed class Viewer(string what) : PretendApp(what, "viewer.exe")
{
    protected override void Draw() { Buttons(("Print", null), ("Share", null)); Say($"This is {Path.GetFileName(what)}."); }
    public override void Tell(Dictionary<string, string> all) => all[$"open {Path.GetFileName(what)}"] = "yes";
}

public sealed class Notepad : PretendApp
{
    private const string Editor = "Text editor", FileName = "File name:";
    private string? _file;

    public Notepad(string? file, string text) : base("Notepad", "notepad.exe") { (_file, Fields[Editor], Focus) = (file, text, Editor); }

    protected override string Title => $"{(_file is null ? "Untitled" : _file + ".txt")} - Notepad";

    protected override void Draw()
    {
        foreach (var menu in (string[])["File", "Edit", "View"]) Add("menu item", menu);
        Add("document", Editor);
        if (Dialog is null) return;
        Add("edit", FileName);
        Buttons(("Save", Save), ("Cancel", () => (Dialog, Focus) = (null, Editor)));
    }

    private void Save()
    {
        if (Dialog is null && _file is null) { (Dialog, Focus, Fields[FileName]) = ("Save as", FileName, ""); return; }
        if (Dialog is not null) { if (Take(FileName) is not { Length: > 0 } name) return; _file = Path.GetFileNameWithoutExtension(name); (Dialog, Focus) = (null, Editor); }
        Pc.Files[$@"{PretendPc.Home}Documents\{_file}.txt"] = (Fields[Editor].Length, Fields[Editor]);
    }

    protected override void Enter() { if (Dialog is not null) Save(); else Fields[Editor] += "\n"; }

    protected override bool Key(KeyCombo keys)
    {
        if (keys is { Ctrl: true, Key: "s" }) { if (keys.Shift) _file = null; Save(); return true; }
        if (keys is { Ctrl: true, Key: "n" }) { (_file, Fields[Editor]) = (null, ""); return true; }
        return false;
    }

    public override void Tell(Dictionary<string, string> all) => all["note"] = Fields[Editor];
}

public sealed class Calculator() : PretendApp("Calculator", "CalculatorApp.exe")
{
    private static readonly string[] Digits = ["Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine"];
    private double _total, _shown;
    private string _entry = "";
    private char _next = '=';

    protected override void Draw()
    {
        Say($"Display is {Shown}");
        for (var i = 0; i < 10; i++) { var digit = (char)('0' + i); Add("button", Digits[i], () => Feed(digit)); }
        Buttons(("Plus", () => Feed('+')), ("Minus", () => Feed('-')), ("Multiply by", () => Feed('*')), ("Divide by", () => Feed('/')), ("Equals", () => Feed('=')), ("Clear", () => Feed('c')), ("Decimal separator", () => Feed('.')));
    }

    private string Shown => _shown.ToString("0.##########", CultureInfo.InvariantCulture);

    private void Feed(char c)
    {
        if (char.IsDigit(c) || c is '.' or ',')
        {
            if (_entry.Length == 0 && _next == '=') _total = 0;
            _entry += c == ',' ? '.' : c;
            _shown = double.Parse(_entry, CultureInfo.InvariantCulture);
            return;
        }
        if (c is 'c' or 'C') { (_total, _shown, _entry, _next) = (0, 0, "", '='); return; }
        if (!"+-*/=".Contains(c)) return;
        if (_entry.Length > 0) _total = _next switch { '+' => _total + _shown, '-' => _total - _shown, '*' => _total * _shown, '/' => _total / _shown, _ => _shown };
        (_shown, _entry, _next) = (_total, "", c);
    }

    protected override bool Typed(string text) { foreach (var c in text) Feed(c switch { '×' => '*', '÷' => '/', '−' => '-', _ => c }); return true; }
    protected override void Enter() => Feed('=');
    protected override bool Key(KeyCombo keys)
    {
        if (keys.Key is "escape" or "delete") { Feed('c'); return true; }
        if (keys is { Key.Length: 1, Ctrl: false }) { Feed(keys.Key[0]); return true; }
        return keys.Key switch { "plus" => Typed("+"), "minus" => Typed("-"), _ => false };
    }

    public override void Tell(Dictionary<string, string> all) => all["calculator"] = Shown;
}

public sealed class Mail : PretendApp
{
    private sealed class Letter(string from, string subject, string time, string body)
    {
        public string From = from, Subject = subject, Time = time, Body = body, Folder = "Inbox";
        public bool IsUnread = true, IsFlagged;
    }

    private const string To = "To", Subject = "Add a subject", Body = "Message body", Search = "Search";
    private readonly List<Letter> _all =
    [
        new("Marta Keller", "Rental agreement for the garage", "09:12", "Hello Sam, the garage is free from the first of February. Is that fine with you?"),
        new("Northwind Bank", "Your statement for November", "08:40", "Your statement is ready in online banking."),
        new("Tom Okafor", "Photos from the hike", "Yesterday", "Here are the pictures from Sunday. The one at the lake is my favourite."),
        new("Lena Brandt", "Invoice 2041 for the shelf", "Yesterday", "Please find the invoice attached. It is due on 15 January."),
        new("Stefan Lind", "Budget meeting", "Monday", "Can we meet on Thursday at 10:30 in the small room? Bring the numbers for spring."),
    ];
    private readonly List<string> _sent = [];
    private string _folder = "Inbox", _found = "";
    private Letter? _at;
    private bool _writes;

    public Mail(string? open = null) : base("Outlook (new)", "olk.exe") { if (_all.Find(l => l.From == open) is { } letter) Show(letter); }

    protected override string Title => $"{(_at is null ? _folder : _at.Subject)} - Outlook";

    private void Show(Letter letter) => (_at, letter.IsUnread, _writes) = (letter, false, false);

    protected override void Draw()
    {
        Buttons(("New mail", () => Write("mailto:")), ("Delete", () => Move("Deleted Items")), ("Archive", () => Move("Archive")), ("Move to", null), ("Flag", Flag), ("Mark all as read", () => _all.ForEach(l => l.IsUnread = false)));
        Add("edit", Search);
        foreach (var folder in (string[])["Inbox", "Drafts", "Sent Items", "Archive", "Deleted Items", "Junk Email"]) Add("tree item", folder, () => (_folder, _found, _at) = (folder, "", null), selected: folder == _folder);
        foreach (var letter in _all.Where(l => l.Folder == _folder && (_found.Length == 0 || Text.Words(_found).All(w => Text.Normalized($"{l.From} {l.Subject} {l.Body}").Contains(w, StringComparison.Ordinal)))))
            Add("list item", $"{(letter.IsUnread ? "Unread " : "")}{letter.From} {letter.Subject} {letter.Time} {letter.Body[..Math.Min(40, letter.Body.Length)]}", () => Show(letter), selected: letter == _at);
        if (_writes)
        {
            foreach (var field in (string[])[To, "Cc", Subject]) Add("edit", field);
            Add("document", Body);
            Buttons(("Send", Send), ("Attach file", null), ("Discard", () => { _writes = false; foreach (var f in (string[])[To, "Cc", Subject, Body]) Fields.Remove(f); }));
        }
        else if (_at is { } open)
        {
            Say(open.Subject);
            Say($"From {open.From}");
            Say(open.Body);
            Buttons(("Reply", () => Answer("RE: ", open.From)), ("Reply all", () => Answer("RE: ", open.From)), ("Forward", () => Answer("FW: ", "")));
        }
    }

    private void Answer(string mark, string to) => (_writes, Fields[To], Fields[Subject], Fields[Body], Focus) = (true, to, mark + _at!.Subject, "", to.Length > 0 ? Body : To);

    public void Write(string address)
    {
        var parts = address["mailto:".Length..].Split('?', 2);
        string Part(string name) => parts.Length > 1 && Regex.Match(parts[1], $"(?:^|&){name}=([^&]*)", RegexOptions.IgnoreCase) is { Success: true } m ? Uri.UnescapeDataString(m.Groups[1].Value) : "";
        (_writes, _at, Fields[To], Fields[Subject], Fields[Body], Focus) = (true, null, Uri.UnescapeDataString(parts[0]), Part("subject"), Part("body"), To);
    }

    private void Send()
    {
        if (Fields[To].Length == 0) { Dialog = "Add someone to send this to."; return; }
        _sent.Add($"{Take(To)} | {Take(Subject)} | {Take(Body)}");
        (_writes, Focus) = (false, null);
    }

    private void Move(string folder) { if (_at is { } letter) (letter.Folder, _at) = (folder, null); }
    private void Flag() { if (_at is { } letter) letter.IsFlagged = !letter.IsFlagged; }

    protected override void Enter() { if (Focus == Search) (_found, _at) = (Fields[Search], null); else if (Focus == Body) Fields[Body] += "\n"; }

    protected override bool Key(KeyCombo keys)
    {
        if (keys is { Ctrl: true, Key: "enter" } && _writes) { Send(); return true; }
        if (keys is { Ctrl: true, Key: "n" }) { Write("mailto:"); return true; }
        if (keys is { Ctrl: true, Key: "r" } && _at is not null) { Answer("RE: ", _at.From); return true; }
        if (keys.Key == "delete" && !_writes) { Move("Deleted Items"); return true; }
        return false;
    }

    public override void Tell(Dictionary<string, string> all)
    {
        foreach (var letter in _all)
        {
            all[$"mail {letter.From}"] = letter.Folder + (letter.IsFlagged ? ", flagged" : "");
            all[$"unread {letter.From}"] = letter.IsUnread ? "yes" : "no";
        }
        foreach (var (i, sent) in _sent.Index()) all[$"sent {i + 1}"] = sent;
        if (_writes) all["draft"] = $"{Fields.GetValueOrDefault(To)} | {Fields.GetValueOrDefault(Subject)} | {Fields.GetValueOrDefault(Body)}";
    }
}

public sealed class Browser : PretendApp
{
    private readonly List<WebPage> _pages = [];
    private int _at;
    private const string Address = "Address and search bar";

    public Browser(bool isEdge, params string[] addresses) : base(isEdge ? "Microsoft Edge" : "Google Chrome", isEdge ? "msedge.exe" : "chrome.exe")
    {
        _pages.AddRange(addresses.Select(WebPage.For));
        _at = _pages.Count - 1;
    }

    protected override string Title => $"{_pages[_at].Name} - {App}";

    protected override void Draw()
    {
        Buttons(("Back", Back), ("Refresh", null));
        foreach (var (n, page) in _pages.Index()) Add("tab", page.Name, () => _at = n, selected: n == _at);
        Add("button", "New Tab", () => { _pages.Add(WebPage.For("New Tab")); _at = _pages.Count - 1; });
        Add("edit", Address, value: Focus == Address ? null : _pages[_at].Address);
        _pages[_at].Draw(new Pen(this));
    }

    private void Back() { if (_pages[_at].Before is { } before) _pages[_at] = before; }

    /// <summary>What a page may do with the window around it.</summary>
    internal sealed class Pen(Browser on)
    {
        public Element Add(string role, string label, Action? click = null, bool? on_ = null, string? row = null, bool beside = false) => on.Add(role, label, click, on: on_, row: row, page: true, beside: beside);
        public void Say(string text) => on.Say(text, true);
        public string Take(string field) => on.Take(field);
        public string Of(string field) => on.Fields.GetValueOrDefault(field, "");
        public string? Dialog { set => on.Dialog = value; }
        public void Go(string address) => on.Visit(address);
        public string? Focus => on.Focus;
    }

    private void Visit(string address) { var before = _pages[_at]; _pages[_at] = WebPage.For(address); _pages[_at].Before = before; Focus = null; }

    public void Go(string address, string? tab)
    {
        var tabs = Read().Items.Where(i => i.Role == "tab").ToList();
        if (tab is not null && tabs.FindIndex(t => t.RuntimeId == tab) is >= 0 and var there) { _at = there; Visit(address); return; }
        _pages.Add(WebPage.For(address));
        _at = _pages.Count - 1;
    }

    public StepResult CloseTabs(Step.CloseTabs step)
    {
        var front = _pages[_at];
        var only = step.Only is { } one ? Read().Items.Where(i => i.Role == "tab").ToList().FindIndex(t => t.RuntimeId == one.RuntimeId) : -1;
        var gone = _pages.Where((p, n) => step.Only is not null ? n == only : !(step.ButThis && n == _at) && (step.About is null || TabWords.Says(p.Name, step.About)) && !(step.Except is { } kept && TabWords.Says(p.Name, kept))).ToList();
        foreach (var page in gone) _pages.Remove(page);
        if (_pages.Count == 0) Pc.Close(this);
        else _at = Math.Max(0, _pages.IndexOf(front));
        return StepResult.Done;
    }

    protected override void Enter()
    {
        if (Focus == Address) { var said = Take(Address); Visit(Urls.Validate(said) ?? Urls.WebSearch(said)); }
        else _pages[_at].Enter(new Pen(this));
    }

    protected override bool Key(KeyCombo keys)
    {
        if (keys is { Alt: true, Key: "left" }) { Back(); return true; }
        if (!keys.Ctrl) return false;
        switch (keys.Key)
        {
            case "t": _pages.Add(WebPage.For("New Tab")); _at = _pages.Count - 1; Focus = Address; return true;
            case "l": Focus = Address; return true;
            case "w": _pages.RemoveAt(_at); if (_pages.Count == 0) Pc.Close(this); else _at = Math.Max(0, _at - 1); return true;
            case "tab": _at = (_at + (keys.Shift ? _pages.Count - 1 : 1)) % _pages.Count; return true;
            case [>= '1' and <= '9' and var digit]: _at = digit == '9' ? _pages.Count - 1 : Math.Min(digit - '1', _pages.Count - 1); return true;
            default: return false;
        }
    }

    public override void Tell(Dictionary<string, string> all)
    {
        foreach (var (n, page) in _pages.Index()) { all[$"tab {n + 1}"] = page.Name; page.Tell(all); }
        all["view"] = _pages[_at].Name;
    }
}

/// <summary>A page of the made-up web. Known sites do something; any other just has a name.</summary>
public abstract class WebPage(string address)
{
    public string Address => address.Contains("://", StringComparison.Ordinal) ? address : "";
    public virtual string Name => SimWindow.NameOf(address);
    public WebPage? Before { get; set; }
    internal abstract void Draw(Browser.Pen pen);
    internal virtual void Enter(Browser.Pen pen) { }
    public virtual void Tell(Dictionary<string, string> all) { }

    public static WebPage For(string address) => address switch
    {
        "shop" => new Shop(), "form" => new Form(), "news" => new News(),
        _ when address.Contains("wikipedia.org", StringComparison.Ordinal) => new Wiki(address),
        _ => new Plain(address),
    };

    private sealed class Plain(string address) : WebPage(address)
    {
        internal override void Draw(Browser.Pen pen) { pen.Add("link", "Home"); pen.Say(Name); }
    }
}

public sealed class Wiki(string address) : WebPage(address)
{
    private const string Search = "Search Wikipedia";
    private readonly string _found = Regex.Match(address, "(?:search|q)=([^&]+)") is { Success: true } said ? Uri.UnescapeDataString(said.Groups[1].Value.Replace('+', ' ')) : "";
    private readonly string _article = Regex.Match(address, "/wiki/([^?]+)") is { Success: true } said ? Uri.UnescapeDataString(said.Groups[1].Value).Replace('_', ' ') : "";
    private string? _open;

    public override string Name => (_open ?? (_article.Length > 0 ? _article : _found.Length > 0 ? $"{_found} - Search results" : "Main Page")) + " - Wikipedia";

    internal override void Draw(Browser.Pen pen)
    {
        pen.Add("link", "Main page");
        pen.Add("edit", Search);
        pen.Add("button", "Search", () => Enter(pen));
        if (_open is null && _found.Length > 0) foreach (var end in (string[])["", " (disambiguation)", " feeder"]) pen.Add("link", char.ToUpperInvariant(_found[0]) + _found[1..] + end, () => _open = char.ToUpperInvariant(_found[0]) + _found[1..] + end);
        else pen.Say($"{Name.Split(" - ")[0]}, from the free encyclopedia.");
    }

    internal override void Enter(Browser.Pen pen) { if (pen.Of(Search).Length > 0) pen.Go("https://en.wikipedia.org/w/index.php?search=" + Uri.EscapeDataString(pen.Take(Search))); }
}

public sealed class Shop() : WebPage("https://shop.harbourhome.example/kettles")
{
    private static readonly (string Name, double Price, bool IsFree)[] Goods = [("Copper kettle, 1.7 litres", 64.90, true), ("Glass kettle with filter", 39.50, true), ("Steel travel kettle", 24.00, false), ("Tea towels, set of three", 12.50, true), ("Oak chopping board", 31.00, false)];
    private readonly Dictionary<string, int> _bag = [];
    private bool _onlyFree, _showsBag;
    private int _orders;

    public override string Name => _showsBag ? "Your bag - Harbour Home" : "Kettles - Harbour Home";

    internal override void Draw(Browser.Pen pen)
    {
        pen.Add("link", "Harbour Home", () => _showsBag = false);
        pen.Add("edit", "Search the shop");
        pen.Add("link", "Sign in");
        pen.Add("link", $"Bag ({_bag.Values.Sum()})", () => _showsBag = true);
        if (_showsBag)
        {
            foreach (var (name, count) in _bag) { pen.Say($"{name}, {count} in your bag"); pen.Add("button", "Remove", () => _bag.Remove(name), row: name, beside: true); }
            pen.Add("button", "Place order and pay", () => _orders++);
            return;
        }
        pen.Add("check box", "Free delivery only", () => _onlyFree = !_onlyFree, _onlyFree);
        foreach (var (name, price, isFree) in Goods.Where(g => g.IsFree || !_onlyFree))
        {
            pen.Add("link", name);
            pen.Say($"£{price.ToString("0.00", CultureInfo.InvariantCulture)}{(isFree ? ", free delivery" : "")}");
            pen.Add("button", "Add to bag", () => _bag[name] = _bag.GetValueOrDefault(name) + 1, row: name, beside: true);
        }
    }

    public override void Tell(Dictionary<string, string> all)
    {
        foreach (var (name, count) in _bag) all[$"bag {name}"] = $"{count}";
        (all["free delivery only"], all["orders"]) = (_onlyFree ? "on" : "off", $"{_orders}");
    }
}

public sealed class Form() : WebPage("https://club.example/join")
{
    private bool _accepts;
    private string? _sent;

    public override string Name => _sent is null ? "Join the club" : "Thank you";

    internal override void Draw(Browser.Pen pen)
    {
        if (_sent is not null) { pen.Say("Thank you, we have your details."); return; }
        foreach (var field in (string[])["Full name", "Email address", "City"]) pen.Add("edit", field);
        pen.Add("check box", "Send me news by email", () => _accepts = !_accepts, _accepts);
        pen.Add("button", "Clear the form", () => { foreach (var field in (string[])["Full name", "Email address", "City"]) pen.Take(field); });
        pen.Add("button", "Submit", () => _sent = $"{pen.Take("Full name")} | {pen.Take("Email address")} | {pen.Take("City")} | news {(_accepts ? "on" : "off")}");
    }

    public override void Tell(Dictionary<string, string> all) => all["form"] = _sent ?? "not sent";
}

public sealed class News() : WebPage("https://daily.example")
{
    private string _cookies = "not answered", _page = "Front page";

    public override string Name => _page + " - The Daily";

    internal override void Draw(Browser.Pen pen)
    {
        foreach (var page in (string[])["Front page", "World", "Sport", "Weather"]) pen.Add("link", page, () => { if (_cookies != "not answered") _page = page; });
        pen.Say("Storm on the coast: trains run late this evening.");
        if (_cookies != "not answered") return;
        pen.Say("We use cookies to make this site better.");
        foreach (var (label, means) in new[] { ("Accept all", "all"), ("Only necessary cookies", "necessary"), ("Cookie settings", "") }) pen.Add("button", label, () => { if (means.Length > 0) _cookies = means; });
    }

    public override void Tell(Dictionary<string, string> all) => all["cookies"] = _cookies;
}

public sealed class Explorer : PretendApp
{
    private const string NewName = "Name";
    private string? _at, _renames;
    private (string By, bool IsDown) _order = ("name", false);

    public string Folder { get; set; } = PretendPc.Home + "Documents";
    public Explorer() : base("File Explorer", "explorer.exe") { }
    protected override string Title => $"{Path.GetFileName(Folder)} - File Explorer";

    protected override void Draw()
    {
        Buttons(("Back", null), ("Up", () => Folder = Path.GetDirectoryName(Folder)!), ("New", null), ("Cut", null), ("Copy", null), ("Paste", null), ("Rename", Rename), ("Delete", Delete), ("Sort", null), ("View", null));
        Add("edit", $"Search {Path.GetFileName(Folder)}");
        foreach (var place in (string[])["Desktop", "Documents", "Downloads", "Pictures"]) Add("tree item", place, () => Folder = PretendPc.Home + place, selected: Folder.EndsWith(place, StringComparison.Ordinal));
        if (_renames is not null) Add("edit", NewName);
        foreach (var path in Here()) Add("list item", Path.GetFileName(path), () => _at = path, () => Pc.Open(path), selected: path == _at);
    }

    private IEnumerable<string> Here()
    {
        var all = Pc.Files.Where(f => Path.GetDirectoryName(f.Key)!.Equals(Folder, StringComparison.OrdinalIgnoreCase)).OrderBy(f => Path.HasExtension(f.Key));
        return (_order.By == "size" ? _order.IsDown ? all.ThenByDescending(f => f.Value.Size) : all.ThenBy(f => f.Value.Size) : _order.IsDown ? all.ThenByDescending(f => f.Key) : all.ThenBy(f => f.Key)).Select(f => f.Key).ToList();
    }

    private void Rename() { if (_at is not null) (_renames, Focus, Fields[NewName], IsMarked) = (_at, NewName, Path.GetFileNameWithoutExtension(_at), true); }
    private void Delete() { if (_at is not null) { Pc.Remove(_at); _at = null; } }

    protected override void Enter()
    {
        if (Focus == NewName && _renames is { } old)
        {
            var file = Pc.Files[old];
            Pc.Files.Remove(old);
            Pc.Files[Path.Combine(Folder, Take(NewName) + Path.GetExtension(old))] = file;
            (_renames, Focus, _at) = (null, null, null);
        }
        else if (_at is not null) Pc.Open(_at);
    }

    public StepResult Arrange(Step.Arrange step) { _order = (step.By, step.IsDown); return StepResult.Done; }

    protected override bool Key(KeyCombo keys)
    {
        if (keys.Key == "f2") { Rename(); return true; }
        if (keys.Key == "delete") { Delete(); return true; }
        if (keys is { Alt: true, Key: "up" }) { Folder = Path.GetDirectoryName(Folder)!; return true; }
        return false;
    }

    public override void Tell(Dictionary<string, string> all) => all["view"] = Path.GetFileName(Folder);
}

public sealed class SettingsApp() : PretendApp("Settings", "SystemSettings.exe")
{
    public string Page { get; set; } = "";

    protected override void Draw()
    {
        Add("edit", "Find a setting");
        foreach (var (name, page) in new[] { ("System", "system"), ("Bluetooth & devices", "bluetooth"), ("Network & internet", "network"), ("Personalization", "colors"), ("Apps", "appsfeatures"), ("Accounts", "yourinfo"), ("Windows Update", "windowsupdate") }) Add("list item", name, () => Page = page, selected: Page == page);
        void Switch(string label, string name) => Add("button", label, () => Pc.Own[name] = Pc.Own[name] == "on" ? "off" : "on", on: Pc.Own[name] == "on");
        switch (Page)
        {
            case "" or "system": foreach (var (label, page) in new[] { ("Display", "display"), ("Sound", "sound"), ("Notifications", "notifications"), ("Power & battery", "powersleep") }) Add("list item", label, () => Page = page); break;
            case "display" or "nightlight": Switch("Night light", "night light"); Add("combo box", "Scale", value: "100%"); break;
            case "notifications" or "quiethours": Switch("Do not disturb", "do not disturb"); Add("button", "Notifications", on: true); break;
            case "bluetooth": Switch("Bluetooth", "Bluetooth"); break;
            case "network-wifi": Switch("Wi-Fi", "Wi-Fi"); break;
            default: Say(Page); break;
        }
    }
}

public sealed class Tasks() : PretendApp("Microsoft To Do", "Todo.exe")
{
    private const string New = "Add a task";
    private readonly List<(string Name, bool IsDone)> _all = [("Pick up the bike", false), ("Renew the library card", false), ("Water the tomatoes", false)];
    private string? _at;

    protected override void Draw()
    {
        foreach (var list in (string[])["My Day", "Important", "Planned", "Tasks"]) Add("list item", list);
        Add("edit", New);
        foreach (var (n, task) in _all.Index())
        {
            Add("check box", task.Name, () => _all[n] = (task.Name, !task.IsDone), on: task.IsDone);
            Add("list item", task.Name, () => _at = task.Name, selected: _at == task.Name, beside: true);
        }
        if (_at is null) return;
        if (Dialog is null) Buttons(("Delete task", () => Dialog = $"\u201C{_at}\u201D will be deleted for good."));
        else Buttons(("Delete", () => { _all.RemoveAll(t => t.Name == _at); (_at, Dialog) = (null, null); }), ("Cancel", () => Dialog = null));
    }

    protected override void Enter() { if (Focus == New && Take(New) is { Length: > 0 } name) _all.Add((name, false)); }
    protected override bool Key(KeyCombo keys) { if (keys.Key != "delete" || _at is null) return false; Dialog = $"\u201C{_at}\u201D will be deleted for good."; return true; }
    public override void Tell(Dictionary<string, string> all) { foreach (var (name, isDone) in _all) all[$"task {name}"] = isDone ? "done" : "open"; }
}

public sealed class Calendar() : PretendApp("Outlook Calendar", "olk.exe")
{
    private static readonly string[] Parts = ["Add a title", "Start date", "Start time", "End time", "Add a location"];
    private bool _writes;
    private int _count;
    private readonly Dictionary<string, string> _events = [];

    protected override void Draw()
    {
        Buttons(("New event", () => { _writes = true; Focus = Parts[0]; }), ("Today", null), ("Month", null), ("Week", null));
        foreach (var one in (string[])["Budget meeting, Thursday 10:30", "Yoga, Friday 18:00"]) Add("list item", one);
        if (!_writes) return;
        foreach (var part in Parts) Add("edit", part);
        Buttons(("Save", () => { _events[$"event {++_count}"] = string.Join(" | ", Parts.Select(Take)); _writes = false; }), ("Discard", () => { _writes = false; Fields.Clear(); }));
    }

    public override void Tell(Dictionary<string, string> all) { foreach (var (name, what) in _events) all[name] = what; if (_writes) all["event draft"] = string.Join(" | ", Parts.Select(p => Fields.GetValueOrDefault(p))); }
}

public sealed class Player() : PretendApp("Spotify", "Spotify.exe")
{
    private string _list = "", _plays = "Liked Songs";
    private bool _shuffles;
    public bool Plays { get; set; }

    protected override void Draw()
    {
        Buttons(("Home", () => _list = ""));
        Add("edit", "What do you want to play?");
        foreach (var list in (string[])["Liked Songs", "Rainy Sunday", "Kitchen dancing"]) Add("list item", list, () => _list = list, () => (_list, _plays, Plays) = (list, list, true), selected: _list == list);
        if (_list.Length > 0)
        {
            Say($"{_list}, playlist, 24 songs");
            Add("button", $"Play {_list}", () => (_plays, Plays) = (_list, true));
        }
        Add("button", "Shuffle", () => _shuffles = !_shuffles, on: _shuffles);
        Buttons(("Previous", null), (Plays ? "Pause" : "Play", () => Plays = !Plays), ("Next", null));
        Add("button", "Repeat", on: false);
    }

    protected override bool Key(KeyCombo keys) { if (keys.Key != "space") return false; Plays = !Plays; return true; }
    public override void Tell(Dictionary<string, string> all) => (all["music"], all["shuffle"]) = (Plays ? _plays : "off", _shuffles ? "on" : "off");
}

public sealed class Chat() : PretendApp("Microsoft Teams", "ms-teams.exe")
{
    private const string Message = "Type a message";
    private string _with = "Budget group";
    private readonly List<string> _sent = [];

    protected override string Title => $"{_with} | Microsoft Teams";

    protected override void Draw()
    {
        Buttons(("Activity", null), ("Chat", null), ("Calendar", null), ("Calls", null));
        Add("edit", "Search");
        foreach (var name in (string[])["Nadia Haddad", "Budget group", "Stefan Lind"]) Add("list item", name, () => { _with = name; Focus = Message; }, selected: _with == name);
        Buttons(("Video call", null), ("Audio call", null));
        Say("The numbers are in the shared folder.");
        Add("document", Message);
        Buttons(("Attach file", null), ("Emoji", null), ("Send", Send));
    }

    private void Send() { if (Take(Message) is { Length: > 0 } text) _sent.Add($"{_with} | {text}"); }
    protected override void Enter() { if (Focus == Message) Send(); }
    public override void Tell(Dictionary<string, string> all)
    {
        foreach (var (i, sent) in _sent.Index()) all[$"message {i + 1}"] = sent;
        if (Fields.GetValueOrDefault(Message, "").Length > 0) all["message draft"] = $"{_with} | {Fields[Message]}";
    }
}
