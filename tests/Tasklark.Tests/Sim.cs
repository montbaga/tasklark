using Tasklark;

namespace Tasklark.Tests;

/// <summary>A window that exists only in the test, and what its controls do.</summary>
public sealed class SimWindow(string app, string exe, string title)
{
    public WindowInfo Info { get; set; } = new(app.GetHashCode() | 1, 100, title, exe, app) { Bounds = new Box(0, 0, 1200, 900) };
    public List<Element> Items { get; } = [];
    public string? Dialog { get; set; }
    public bool Partial { get; set; }
    public Dictionary<string, Action<SimWindow>> OnClick { get; } = [];
    public Action<SimWindow, KeyCombo>? OnKey { get; set; }
    public Action<SimWindow, Step.Scroll>? OnScroll { get; set; }

    public SimWindow Add(string role, string label, Action<SimWindow>? click = null, Func<Element, Element>? with = null, int? row = null, int x = 10)
    {
        var y = (row ?? Items.Count) * 30;
        var element = new Element(role, label) { Bounds = new Box(x, y, 200, 24), RuntimeId = $"{Info.Handle}.{Items.Count}.{label}" };
        Items.Add(with?.Invoke(element) ?? element);
        if (click is not null) OnClick[label] = click;
        return this;
    }

    public void Set(string label, Func<Element, Element> change)
    {
        var index = Items.FindIndex(i => i.Label == label);
        Items[index] = change(Items[index]);
    }

    public string? ValueOf(string label) => Items.First(i => i.Label == label).Value;

    // A browser whose tabs come and go ------------------------------------------------------

    /// <summary>The addresses of its tabs, in their order; null for a window that stays as it was made.</summary>
    public List<string>? Pages { get; private set; }
    public int At { get; private set; }
    /// <summary>What was closed, the last one on top.</summary>
    public Stack<string> Lost { get; } = [];

    public static SimWindow Browser(string app, string exe, params string[] pages)
    {
        var window = new SimWindow(app, exe, "") { Pages = [.. pages] };
        window.Show(pages.Length - 1);
        return window;
    }

    /// <summary>"YouTube", or "cats - YouTube" for a search there.</summary>
    public static string NameOf(string page)
    {
        if (!Uri.TryCreate(page, UriKind.Absolute, out var at)) return page;
        var site = Urls.NameFor(page) switch { "youtube" => "YouTube", var other => char.ToUpperInvariant(other[0]) + other[1..] };
        var words = System.Text.RegularExpressions.Regex.Match(at.Query, "(?:q|query)=([^&]+)");
        return words.Success ? $"{Uri.UnescapeDataString(words.Groups[1].Value)} - {site}" : site;
    }

    public void Show(int at)
    {
        At = Math.Clamp(at, 0, Pages!.Count - 1);
        Items.Clear();
        foreach (var (n, page) in Pages.Index()) Items.Add(new Element("tab", NameOf(page)) { Bounds = new Box(n * 200, 0, 190, 30), RuntimeId = $"{Info.Handle}.tab.{n}.{page}", Selected = n == At });
        Items.Add(new Element("button", "New Tab") { Bounds = new Box(Pages.Count * 200, 0, 30, 30), RuntimeId = $"{Info.Handle}.new" });
        Items.Add(new Element("edit", "Address and search bar") { Bounds = new Box(100, 40, 900, 30), RuntimeId = $"{Info.Handle}.address", Value = Pages[At].Contains("://", StringComparison.Ordinal) ? Pages[At] : "" });
        Info = Info with { Title = $"{NameOf(Pages[At])} - {Info.AppName}" };
    }

    public void Go(string page, int? at = null)
    {
        if (at is { } there) Pages![there] = page;
        else Pages!.Insert(At + 1, page);
        Show(at ?? At + 1);
    }

    /// <summary>False once no tab is left.</summary>
    public bool Close(Func<int, bool> which)
    {
        var (front, kept) = (Pages![At], Pages.Where((_, n) => !which(n)).ToList());
        var at = which(At) ? Math.Max(0, At - 1) : kept.IndexOf(front);
        foreach (var (n, page) in Pages.Index()) if (which(n)) Lost.Push(page);
        Pages = kept;
        if (kept.Count > 0) Show(at);
        return kept.Count > 0;
    }
}

public sealed class SimDesktop : IDesktop
{
    public List<SimWindow> Windows { get; } = [];
    public SimWindow? Front { get; set; }
    public List<Step> Steps { get; } = [];
    public List<TextLine> Picture { get; } = [];
    public bool SystemPrompt { get; set; }
    public bool IsAtTheEnd { get; set; }
    public HashSet<string> Programs { get; } = [];
    public bool StartsProgram(WindowInfo window, string entry) => Programs.Contains(entry);
    /// <summary>Runs before each reading: the world changes on its own.</summary>
    public Action? BeforeRead { get; set; }

    public SimDesktop(params SimWindow[] windows) { Windows.AddRange(windows); Front = windows.FirstOrDefault(); }

    public WindowInfo? FrontWindow() => Front?.Info;
    public WindowInfo? WindowOf(string app) => Windows.FirstOrDefault(w => w.Info.AppName.Equals(app, StringComparison.OrdinalIgnoreCase))?.Info;
    public bool IsSystemPromptShowing() => SystemPrompt;
    byte[]? IDesktop.Picture(WindowInfo window, int maxWidth, IReadOnlyList<Mark>? marks) => [1, 2, 3];
    public (int X, int Y) Mouse { get; set; }
    public (int X, int Y) Pointer() => Mouse;
    public List<MenuCommand> MenuBar { get; } = [];
    public IReadOnlyList<MenuCommand> Menus(WindowInfo window) => MenuBar;
    IReadOnlyList<WindowInfo> IDesktop.Windows() => [.. Windows.Select(w => w.Info)];
    public Task<IReadOnlyList<TextLine>> ReadPictureAsync(WindowInfo window) => Task.FromResult<IReadOnlyList<TextLine>>(Picture);
    /// <summary>The steps after which somebody waited for the window to come to rest.</summary>
    public List<Step> Waited { get; } = [];
    public Task<WindowInfo?> SettleAsync(WindowInfo before, Step step, CancellationToken ct)
    {
        Waited.Add(step);
        return Task.FromResult(Front?.Info);
    }

    public bool IsStill(Element element)
    {
        BeforeRead?.Invoke();
        return Front?.Items.Any(i => i.RuntimeId == element.RuntimeId && i.Label == element.Label) == true;
    }

    /// <summary>Folders and documents that are there, by their paths.</summary>
    public HashSet<string> Files { get; } = [];
    public string? FolderOf(string? name, WindowInfo? front) => name?.ToLowerInvariant() switch
    {
        null => front?.Exe.StartsWith("explorer", StringComparison.OrdinalIgnoreCase) == true ? @"C:\Sam\" + front.Title : @"C:\Sam\Desktop",
        "desktop" or "documents" or "downloads" => @"C:\Sam\" + char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant(),
        _ => name is null ? null : FileWords.Drive(name),
    };
    public string? FindFile(string name, bool isFolder, string? near) => Files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase) && Path.HasExtension(f) != isFolder);

    public string? Exactly(string name, bool isFolder, string? folder, string? near) =>
        Files.FirstOrDefault(f => (folder is null || Path.GetDirectoryName(f) == folder) && Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase) && Path.HasExtension(f) != isFolder);

    /// <summary>The browser that was used last, though none is open now.</summary>
    public string? UsedLast { get; set; }
    public string? LastBrowser() => UsedLast;
    public bool HasPlayer { get; set; }
    public bool IsPlaying { get; set; }
    /// <summary>Bluetooth and Wi-Fi that Windows lets be switched without the Settings window.</summary>
    public HashSet<string> Radios { get; } = [];
    public bool CanSwitch(string radio) => Radios.Contains(radio);

    /// <summary>Browsers come up when a page is opened, and windows go when they are closed.</summary>
    public bool Lives { get; set; }

    /// <summary>What a step does to the tabs of a browser made by `SimWindow.Browser`, and to windows that are closed.</summary>
    private void Live(Step step)
    {
        if (!Lives) return;
        SimWindow? Of(WindowInfo? info) => Windows.FirstOrDefault(w => w.Info.Handle == info?.Handle);
        int Nth(SimWindow w, Element tab) => w.Items.FindIndex(i => i.RuntimeId == tab.RuntimeId);
        void Gone(SimWindow w) { Windows.Remove(w); if (Front == w) Front = Windows.FirstOrDefault(); }
        switch (step)
        {
            case Step.OpenUrl { At: { } tab, In: { } there } page when Of(there) is { Pages: not null } w: w.Go(page.Url, Nth(w, tab)); Front = w; break;
            case Step.OpenUrl page:
                var (app, exe) = page.Browser?.Contains("edge", StringComparison.OrdinalIgnoreCase) == true ? ("Microsoft Edge", "msedge.exe") : ("Google Chrome", "chrome.exe");
                if (Windows.FirstOrDefault(w => w.Info.AppName == app) is { Pages: not null } open) { open.Go(page.Url); Front = open; }
                else Windows.Insert(0, Front = SimWindow.Browser(app, exe, page.Url));
                break;
            case Step.Click { Element: { Role: "tab" } tab } when Front?.Pages is not null: Front.Show(Nth(Front, tab)); break;
            case Step.Click { Element.Label: "New Tab" } when Front?.Pages is not null: Front.Go("New Tab", null); break;
            case Step.OpenApp when Front is { Pages: null } made && Keymap.Default.IsBrowser(made.Info.Exe): Windows[Windows.IndexOf(made)] = Front = SimWindow.Browser(made.Info.AppName, made.Info.Exe, "New Tab"); break;
            case Step.Press { Keys: { Key: "enter", Ctrl: false } } when Front is { Pages: not null } w && w.Items[^1] is { Focused: true, Value: { Length: > 0 } typed }: w.Go(Urls.Validate(typed) ?? Urls.WebSearch(typed), w.At); break;
            case Step.Press { Keys: { Ctrl: true, Win: false } keys } press when Front is { Pages: not null } w:
                for (var i = 0; i < press.Times && Windows.Contains(w); i++)
                    if (keys is { Key: "t", Shift: true }) w.Go(w.Lost.Count > 0 ? w.Lost.Pop() : "New Tab");
                    else if (keys.Key == "t") { w.Show(w.Pages.Count - 1); w.Go("New Tab"); }
                    else if (keys.Key == "w") { var at = w.At; if (!w.Close(n => n == at)) Gone(w); }
                    else if (keys.Key == "tab") w.Show((w.At + (keys.Shift ? w.Pages.Count - 1 : 1)) % w.Pages.Count);
                    else if (keys.Key.Length == 1 && char.IsDigit(keys.Key[0])) w.Show(keys.Key == "9" ? w.Pages.Count - 1 : keys.Key[0] - '1');
                break;
            case Step.CloseTabs tabs when Of(tabs.Of) is { Pages: { } pages } w:
                bool Goes(int n) => tabs.Only is { } only ? n == Nth(w, only) : !(tabs.ButThis && n == w.At) && (tabs.About is null || TabWords.Says(SimWindow.NameOf(pages[n]), tabs.About)) && !(tabs.Except is { } kept && TabWords.Says(SimWindow.NameOf(pages[n]), kept));
                if (!w.Close(Goes)) Gone(w);
                break;
            case Step.CloseWindow one when Windows.FirstOrDefault(w => w.Info.AppName == one.App) is { } closed: Gone(closed); break;
            case Step.CloseWindows many: foreach (var w in many.All.Select(Of).OfType<SimWindow>()) Gone(w); break;
        }
    }

    public int Readings { get; private set; }

    public ScreenState Read(WindowInfo window)
    {
        Readings++;
        BeforeRead?.Invoke();
        if (Windows.FirstOrDefault(w => w.Info.Handle == window.Handle) is not { } w) return new ScreenState(window, []);
        return new ScreenState(w.Info, [.. w.Items.Select(i => i with { Dialog = w.Dialog })]) { Dialog = w.Dialog, Partial = w.Partial };
    }

    public Task<StepResult> PerformAsync(Step step, ScreenState screen, CancellationToken ct)
    {
        Steps.Add(step);
        var w = Front!;
        switch (step)
        {
            case Step.Click click:
                if (click.Element.IsSwitch) w.Set(click.Element.Label, e => e with { On = !e.On });
                if (click.Element.IsField) Focus(w, click.Element.Label);
                if (w.OnClick.TryGetValue(click.Element.Label, out var act)) act(w);
                break;
            case Step.Type type:
                var field = type.Into?.Label ?? w.Items.FirstOrDefault(i => i.Focused)?.Label;
                if (field is null) return Task.FromResult(StepResult.Failed("Nothing has the keyboard."));
                Focus(w, field);
                w.Set(field, e => e with { Value = (type.Replaces ? "" : e.Value) + type.Text });
                break;
            case Step.Edit edit:
                w.Set(edit.In.Label, e => e with
                {
                    Value = edit.Old.Length == 0 ? edit.AtStart ? edit.New + e.Value : e.Value + edit.New
                        : edit.Last == true ? e.Value![..e.Value!.LastIndexOf(edit.Old, StringComparison.Ordinal)] + edit.New
                        : System.Text.RegularExpressions.Regex.Replace(e.Value!, $@"\b{System.Text.RegularExpressions.Regex.Escape(edit.Old)}\b", edit.New),
                });
                break;
            case Step.Choose choose:
                foreach (var one in w.Items.ToList()) w.Set(one.Label, e => e with { Selected = choose.Elements.Any(c => c.Label == e.Label) });
                Focus(w, choose.Elements[0].Label);
                break;
            case Step.Press press: w.OnKey?.Invoke(w, press.Keys); break;
            case Step.OpenUrl { At: { } tab, In: var its } page when Windows.All(x => x.Pages is null || x.Info.Handle != its?.Handle):
                var tabs = Windows.First(x => x.Items.Any(i => i.RuntimeId == tab.RuntimeId)).Items;
                tabs[tabs.FindIndex(i => i.RuntimeId == tab.RuntimeId)] = tab with { Label = new Uri(page.Url).Host };
                break;
            case Step.MakeFile make: Files.Add(make.At); break;
            case Step.DeleteFile gone: Files.Remove(gone.At); break;
            case Step.MoveFile move: if (!move.Copies) Files.Remove(move.At); Files.Add(move.To); break;
            case Step.Scroll when IsAtTheEnd: return Task.FromResult(StepResult.Failed("This is the end already."));
            case Step.Scroll scroll: w.OnScroll?.Invoke(w, scroll); break;
            case Step.OpenApp open:
                if (Windows.FirstOrDefault(x => x.Info.AppName == open.App.Name) is { } known) Front = known;
                else if (open.App.Id.StartsWith("ms-settings:", StringComparison.Ordinal)) Windows.Add(Front = new SimWindow("Settings", "SystemSettings.exe", "Settings"));
                else Windows.Add(Front = new SimWindow(open.App.Name, open.App.Id + ".exe", open.App.Name));
                break;
        }
        Live(step);
        return Task.FromResult(StepResult.Done);
    }

    private static void Focus(SimWindow w, string label)
    {
        for (var i = 0; i < w.Items.Count; i++) w.Items[i] = w.Items[i] with { Focused = w.Items[i].Label == label };
    }
}

/// <summary>Answers from a list. A question that is not on it fails the test: the rules should have settled it.</summary>
public sealed class FakeModel : IModel
{
    public Dictionary<string, (string? Label, double P)> Picks { get; } = [];
    public Dictionary<string, string> Replies { get; } = [];
    public double YesShare { get; set; }
    public bool IsMissing { get; set; }
    public List<string> Asked { get; } = [];

    public Task<Pick> DecideAsync(IReadOnlyList<Element> elements, string task, CancellationToken ct)
    {
        Asked.Add(task);
        if (IsMissing) throw new ModelUnavailableException("no model");
        if (!Picks.TryGetValue(task, out var pick)) throw new InvalidOperationException($"The model was asked about \"{task}\"");
        var index = elements.ToList().FindIndex(e => e.Label == pick.Label);
        return Task.FromResult(new Pick(index < 0 ? null : index, pick.P));
    }

    public Task<double[]> ScoreAsync(string instructions, string question, string[] answers, CancellationToken ct)
    {
        Asked.Add(question);
        if (IsMissing) throw new ModelUnavailableException("no model");
        return Task.FromResult(new[] { YesShare, 1 - YesShare });
    }

    public Task<string> GenerateAsync(string instructions, string request, int maxTokens, Action<string>? progress, CancellationToken ct)
    {
        Asked.Add(request);
        if (IsMissing) throw new ModelUnavailableException("no model");
        var hit = Replies.FirstOrDefault(r => request.Contains(r.Key, StringComparison.Ordinal));
        if (hit.Key is null) throw new InvalidOperationException($"The model was asked \"{request}\"");
        progress?.Invoke(hit.Value);
        return Task.FromResult(hit.Value);
    }
}

public sealed class FakePerson : IPerson
{
    public AppAnswer App { get; set; } = AppAnswer.Once;
    public bool Confirms { get; set; } = true;
    public List<string> Questions { get; } = [];
    public List<Harm> Harms { get; } = [];

    public Task<AppAnswer> AllowAppAsync(WindowInfo app, Step step, string? agent, CancellationToken ct)
    {
        Questions.Add($"allow {app.AppName}");
        return Task.FromResult(App);
    }

    public Task<bool> ConfirmAsync(string question, Step step, WindowInfo app, Harm harm, string? agent, CancellationToken ct)
    {
        Questions.Add(question);
        Harms.Add(harm);
        return Task.FromResult(Confirms);
    }
}

public sealed class Rig
{
    public SimDesktop Desktop { get; }
    public FakeModel Model { get; } = new();
    public FakePerson Person { get; } = new();
    public Settings Settings { get; }
    public Session Session { get; }
    public History History { get; }

    public static readonly AppIndex Apps = new(
    [
        new("Notepad", "notepad"), new("Calculator", "calc"), new("Google Chrome", "chrome"), new("Microsoft Edge", "edge"), new("Outlook (new)", "olk"),
        new("Settings", "settings"), new("File Explorer", "explorer"), new("Visual Studio Code", "code"), new("Visual Studio 2022", "devenv"),
        new("Spotify", "spotify"), new("Paint", "paint"), new("Microsoft To Do", "todo"),
    ], new AppRef("Google Chrome", "chrome"));

    public Rig(params SimWindow[] windows)
    {
        var folder = Path.Combine(Path.GetTempPath(), "tasklark-tests", Guid.NewGuid().ToString("n"));
        Desktop = new SimDesktop(windows);
        Settings = Settings.Load(Path.Combine(folder, "settings.json"));
        Settings.Policy = ActingPolicy.AskEachApp;
        History = new History(Settings, Path.Combine(folder, "history.jsonl"));
        Session = new Session(Desktop, Model, () => Apps, Keymap.Default, Settings, Person, History);
    }

    // Only there to end a test that hangs: on a busy PC the first request of a run takes seconds.
    public Task<Outcome> Run(string request) => Session.RunAsync(request, new CancellationTokenSource(20000).Token);
    public List<string> Did => [.. Desktop.Steps.Select(s => s.Done)];
}
