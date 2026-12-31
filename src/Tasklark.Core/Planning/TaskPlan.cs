using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>What comes next in a request.</summary>
public abstract record Move
{
    public sealed record Do(Step Step) : Move
    {
        /// <summary>The model's share for its pick; null when words settled it.</summary>
        public double? P { get; init; }
        /// <summary>Asked before it is done, whatever the settings: likely, but not certain.</summary>
        public string? Question { get; init; }
        /// <summary>The clause it belongs to.</summary>
        public string Clause { get; init; } = "";
    }
    /// <summary>Read the window and answer.</summary>
    public sealed record Answer(string Question) : Move
    {
        /// <summary>Only the part that asks, when the request had more to it.</summary>
        public string? Clause { get; init; }
    }
    /// <summary>An answer that needs no reading.</summary>
    public sealed record Known(string Text) : Move;
    public sealed record Finished(string? Note = null) : Move;
    /// <summary>Something is missing in the request, and guessing would be wrong.</summary>
    public sealed record Ask(string Question) : Move;
    public sealed record Stuck(string Reason) : Move
    {
        /// <summary>That is how it is, and nobody else could do more: "There are only two tabs."</summary>
        public bool IsPlain { get; init; }
    }
}

/// <summary>What the requests of one sitting pass on to the next: "more", "give it a star".</summary>
public sealed class Recall(Settings? settings = null)
{
    public Command.Scroll? Scroll { get; set; }
    /// <summary>The app in which the last chat was opened. The next one is likely there too.</summary>
    public string? ChatApp
    {
        get => settings?.ChatApp;
        set
        {
            if (settings is null || settings.ChatApp == value) return;
            settings.ChatApp = value;
            settings.Save();
        }
    }
    /// <summary>The row, file or mail that was opened last.</summary>
    public string? Thing { get; set; }
    /// <summary>What was typed last, and into which field of which app, as long as nothing else was done since.</summary>
    public (string Text, string? Field, string App)? Typed { get; set; }
    /// <summary>The last step moved or sized a window: "undo that" means it, and no Ctrl+Z.</summary>
    public bool HasPlaced { get; set; }
    /// <summary>The folder or file that was made last: "open it", "write bread in it".</summary>
    public string? Made { get => _made; set => (_made, _madeAt) = (value, DateTime.Now); }
    private string? _made;
    private DateTime _madeAt;
    /// <summary>The same, as long as "call it Bills" can only be about that.</summary>
    public string? JustMade => DateTime.Now - _madeAt < TimeSpan.FromMinutes(5) ? _made : null;
    /// <summary>The folder that was made last: "a file in it" goes there, also when other files were made since.</summary>
    public string? MadeFolder { get; set; }
    /// <summary>The page that was opened last, and in which browser: "in Chrome", "in the second tab" may still be about it, for a minute.</summary>
    public (string Url, string? Browser)? Page
    {
        get => _page is { } page && DateTime.Now - page.At < TimeSpan.FromMinutes(1) ? (page.Url, page.Browser) : null;
        set => _page = value is { } page ? (page.Url, page.Browser, DateTime.Now) : null;
    }
    private (string Url, string? Browser, DateTime At)? _page;
    /// <summary>The names of the two pages that were opened last: "close both" is about them, for some minutes.</summary>
    public (string First, string Second)? Pair => _went.Where(w => DateTime.Now - w.At < TimeSpan.FromMinutes(5)).Select(w => Urls.NameFor(w.Url)).Distinct().Take(2).ToList() is [var last, var before] ? (before, last) : null;
    private readonly List<(string Url, DateTime At)> _went = [];
    /// <summary>Whether a page of this site was opened in the last half hour.</summary>
    public bool WasAt(string start) => _went.Any(w => w.Url.StartsWith(start, StringComparison.OrdinalIgnoreCase) && DateTime.Now - w.At < TimeSpan.FromMinutes(30));
    public void Went(string url)
    {
        _went.Insert(0, (url, DateTime.Now));
        if (_went.Count > 8) _went.RemoveAt(8);
    }
    /// <summary>So many tabs were just opened: "close them" means these, for a minute.</summary>
    public int Tabs => HasNewTabs ? _tabs : 0;
    /// <summary>So many of them still wait for a page: "YouTube in the first and Gmail in the second" is about these.</summary>
    public int EmptyTabs => HasNewTabs ? _emptyTabs : 0;
    private bool HasNewTabs => DateTime.Now - _tabsAt < TimeSpan.FromMinutes(1);
    private int _tabs, _emptyTabs;
    private DateTime _tabsAt;

    public void Opened(int tabs, int empty) => (_tabs, _emptyTabs, _tabsAt) = (tabs, empty, DateTime.Now);
}

/// <summary>
/// A request on its way, clause by clause. What the words settle is done without the model; for the rest it
/// picks one control of the present window. After each step the window is read again.
/// </summary>
public sealed partial class TaskPlan
{
    /// <summary>From here on a pick is acted on; from `Likely` on the person is asked "Did you mean ...?".</summary>
    public const double Sure = 0.6, Likely = 0.3;
    private const int StepsPerJob = 7, Scrolls = 5, Groups = 3;

    private readonly string _goal;
    private readonly AppIndex _apps;
    private readonly Keymap _keymap;
    private readonly IModel _model;
    private readonly IDesktop _desktop;
    private readonly Recall _recall;
    private readonly List<Job> _jobs;
    /// <summary>What the clauses before this one ask for, while a request is read.</summary>
    private List<Job> _before = [];
    private readonly HashSet<string> _refused = [];
    private Job? _now;
    private bool _changed = true;
    private string? _note;
    private string _window = "";
    private bool _isBrowser;
    /// <summary>The app that was opened last had no window before.</summary>
    private bool _startsApp;
    /// <summary>Somebody who thinks better takes over what this plan can't do: no searching about, and no guessing.</summary>
    private readonly bool _hasHelp;
    /// <summary>The person wants no questions: of several things with one name the first will do, as long as nothing is lost by it.</summary>
    private readonly bool _neverAsks;
    /// <summary>What the window doesn't have may be looked up in the web. What was only overheard may not.</summary>
    private readonly bool _looksUp;

    /// <summary>True when words alone decide every step, so that nothing has to be loaded.</summary>
    public bool IsInstant => _jobs.All(j => j.Kind is JobKind.Command or JobKind.Sum && j.Command is not Command.Point);

    public TaskPlan(string request, AppIndex apps, Keymap keymap, IModel model, IDesktop desktop, Recall recall, bool hasHelp = false, bool neverAsks = false, bool looksUp = true)
    {
        (_hasHelp, _neverAsks, _looksUp) = (hasHelp, neverAsks, looksUp);
        (_apps, _keymap, _model, _desktop, _recall) = (apps.WithBrowser(() => BrowserInUse(desktop, desktop.FrontWindow())), keymap, model, desktop, recall);
        _goal = FileWords.PlaceFirst(Everyday.InShort(Sayings.AsMeant(Corrections.Apply(Phrasing.WithoutOpening(request)).Trim())));
        _jobs = Read();
    }

    private List<Job> Read()
    {
        if (_recall.EmptyTabs > 0 && TabWords.Parse(_goal) is null && PageWords.Parse(_goal, tabsWait: true) is { } pages) return [.. pages.Select(c => Job.Of(c, _goal))];
        if (Grammar.Parse(_goal)?.Select(Parted).ToList() is { } all && all.All(IsClear)) return Joined([.. Ready(all).SelectMany(Spread).Select(c => JobOf(c, _goal))]);
        if (Job.IsQuestion(_goal)) return [Job.Read(_goal)];
        var jobs = _before = [];
        foreach (var clause in Sayings.WithoutRemarks(Clauses.Split(_goal)))
        {
            var made = jobs.LastOrDefault(j => j.Command is Command.MakeFile or Command.WriteFile);
            if (FileWords.Naming(clause) is { } its && (made?.Command is Command.MakeFile || made is null && _recall.JustMade is not null))
            {
                // Said in one go, it has that name from the start.
                if (made?.Command is Command.MakeFile { IsUnnamed: true } bare) jobs[jobs.IndexOf(made)] = Job.Of(bare with { Name = bare.IsFolder || Path.HasExtension(its) ? its : its + ".txt", IsUnnamed = false }, $"{made.Clause} {clause}");
                else jobs.Add(Job.Of(new Command.MoveFile("", made?.Command is Command.MakeFile { IsFolder: true } || made is null && !Path.HasExtension(_recall.JustMade), its) { Renames = true }, clause));
            }
            else if (FileWords.IsIt(clause) && (made is not null || jobs.LastOrDefault()?.Command is Command.MoveFile || _recall.Made is not null)) jobs.Add(Job.Of(new Command.OpenFile("", false), clause));
            else if (FileWords.Writing(clause) is { } words && (made is { Command: Command.WriteFile or Command.MakeFile { IsFolder: false } } || made is null && _recall.Made is { } last && Path.HasExtension(last)))
            {
                // Said in one go, it is in the file from the start.
                if (made?.Command is Command.MakeFile { Text: "" } file && ReferenceEquals(made, jobs[^1])) jobs[^1] = Job.Of(file with { Text = words }, $"{made.Clause} {clause}");
                else jobs.Add(Job.Of(new Command.WriteFile(words), clause));
            }
            else if (Grammar.Clause(clause)?.Select(Parted).ToList() is { } own && own.All(IsClear)) jobs.AddRange((jobs.Count == 0 ? Ready(own) : own).SelectMany(Spread).Select(c => JobOf(c, clause)));
            else if (FileWords.Moving(clause) is { } moving && IsClear(moving)) jobs.Add(Job.Of(moving, clause));
            // "Show me Chrome", "bring up WhatsApp"
            else if (Shows.Match(clause) is { Success: true } shown && shown.Groups["name"].Value is var name && (_apps.Named(name) is not null || Urls.HomeOf(name) is not null || WindowsPlaces.Find(name)?.Id.StartsWith("shell:", StringComparison.Ordinal) == true))
                jobs.AddRange(Spread((Command?)Urls.ParseOpen("go to " + name) ?? new Command.Open([name])).Select(c => Job.Of(c, clause)));
            else jobs.Add(Job.Read(clause));
        }
        return Joined(jobs);
    }

    private static readonly Regex Shows = new("^(?:(?:show|give|get|see|view|watch)(?: me)?(?: back)?|bring(?: me)?(?: up| back| to)?|pull up|take me(?: back)? to|i (?:want|need)(?: to see)?) (?:the |my )?(?<name>.+?)(?: (?:window|app|program|site|website))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static Job JobOf(Command command, string clause) => command is Command.Search { Text: { Length: > 0 } words } ? Job.Seek(words) : Job.Of(command, clause);

    /// <summary>"Open Facebook Instagram and Twitter": names that were said without a pause between them.</summary>
    private Command Parted(Command command)
    {
        if (command is not Command.Open open || !open.Names.Any(n => n.Contains(' ') && !IsName(n))) return command;
        var names = open.Names.SelectMany(n => IsName(n) ? [n] : Parts(n.Split(' '), 0) ?? [n]).ToList();
        return names.Count == open.Names.Count ? command : new Command.Open(names);

        bool IsName(string name) => IsHere(name) || Urls.HomeOf(name) is not null || name is "google";
        List<string>? Parts(string[] words, int from)
        {
            if (from == words.Length) return [];
            for (var to = words.Length; to > from; to--)
                if (string.Join(' ', words[from..to]) is var name && name.Length > 2 && (_apps.Named(name) is not null || Urls.HomeOf(name) is not null || name is "google") && Parts(words, to) is { } rest) return [name, .. rest];
            return null;
        }
    }

    /// <summary>
    /// "Open Spotify" is the app where there is one, and the site where there is none. "Open Notepad, Facebook and
    /// Pinterest in Chrome" is one of each.
    /// </summary>
    private IEnumerable<Command> Spread(Command command)
    {
        if (command is Command.OpenUrl { Site: { } site } && IsHere(site)) return [new Command.Open([site])];
        // "New file" in an editor is one of its own. A page has none, and an unseen one on the desktop is of no use to anybody.
        if (command is Command.MakeFile { In: null, IsFolder: false, IsUnnamed: true } && _desktop.FrontWindow() is { } editor && !IsApp(editor, "explorer")) return [new Command.Shortcut("new_file")];
        if (command is Command.FolderTabs folders) return InTabs(folders);
        if (command is Command.Note note)
        {
            Command[] written = [new Command.Shortcut("new_file"), new Command.Type(note.Text)];
            return _desktop.FrontWindow() is { } inFront && IsApp(inFront, "notepad") ? written : written.Prepend(new Command.Open(["notepad"]));
        }
        // No address that Windows could open, so it is typed.
        if (command is Command.OwnPage own)
        {
            var front = _desktop.FrontWindow();
            var its = own.Browser is null or "browser" ? BrowserInUse(_desktop, front) ?? "chrome" : own.Browser;
            var address = its == "firefox" ? own.Page is "extensions" ? "about:addons" : "about:preferences" : $"{(its == "edge" ? "edge" : "chrome")}://{(own.Page is "update" ? "settings/help" : own.Page)}";
            Command[] typed = [new Command.Shortcut("new_tab"), new Command.Type(address), new Command.Press(Enter)];
            return front is not null && Urls.BrowserOf(front.Exe) == its ? typed : typed.Prepend(new Command.Open([its]));
        }
        // The browser has it in its address bar, whatever the page offers.
        if (command is Command.Shortcut { Name: "copy_link" } && _desktop.FrontWindow() is { } browserInFront && _keymap.IsBrowser(browserInFront.Exe))
            return [new Command.Press(new KeyCombo(true, false, false, false, "l")), new Command.Press(new KeyCombo(true, false, false, false, "c")), new Command.Press(new KeyCombo(false, false, false, false, "escape")) { Times = 2 }];
        if (command is not Command.Open { Names.Count: > 1 } open || open.Names.All(IsHere)) return [command];
        var all = open.Names.Select(n => IsHere(n) ? new Command.Open([n]) : (Command?)Urls.ParseOpen("open " + n)).ToList();
        var browser = all.OfType<Command.OpenUrl>().LastOrDefault()?.Browser;
        return all.Select(c => c is Command.OpenUrl { Browser: null } page ? page with { Browser = browser } : c!);
    }

    /// <summary>What nobody means but in a browser, so that one is opened for it.</summary>
    private static readonly HashSet<string> OfBrowsers = ["new_tab", "reopen_tab", "private_window", "history", "bookmarks"];

    /// <summary>"Open ten tabs" while an app without tabs is in front, or nothing at all: the browser goes first.</summary>
    private IEnumerable<Command> Ready(IReadOnlyList<Command> all)
    {
        var front = _desktop.FrontWindow();
        var key = (all[0] as Command.Shortcut)?.Name;
        if (front is null) return key is "new_window" || key is not null && OfBrowsers.Contains(key) ? WithBrowser() : all;
        if ((all is [Command.Shortcut { Name: "new_tab", Times: > 1 }, ..] or [Command.Shortcut { Name: "new_tab" }, _, ..] or [Command.ToTab { Number: > 0 }, ..]) && !HasTabs(front)) return WithBrowser();
        if (key is null || _keymap.Find(front.Exe, key) is not null) return all;
        // "Reload the page" with an editor in front, that has no pages
        if (_desktop.Windows().FirstOrDefault(w => _keymap.IsBrowser(w.Exe)) is { } browser && _keymap.Find(browser.Exe, key) is not null) return all.Prepend(new Command.Open([Urls.BrowserOf(browser.Exe) ?? browser.AppName]));
        return OfBrowsers.Contains(key) ? WithBrowser() : all;

        IEnumerable<Command> WithBrowser() => all.Prepend(new Command.Open([BrowserInUse(_desktop, front) ?? "browser"]));
    }

    /// <summary>In a mail or a cloud drive a new folder is one of theirs.</summary>
    private static readonly Regex HasFolders = new(@"\b(?:drive|gmail|e?mail|outlook|dropbox|onedrive|sharepoint|box|notion|photos|bookmarks)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private string? Folder(string name) => name == "it" ? _recall.MadeFolder
        // The one that was said, and not another of that name elsewhere.
        : name.LastIndexOf('\\') is > 0 and var cut ? Folder(name[..cut]) is { } outer ? _desktop.Exactly(name[(cut + 1)..], true, outer, null) : null
        : _desktop.FolderOf(name, null) ?? _desktop.FindFile(name, true, _recall.MadeFolder) ?? _desktop.Exactly(name, true, null, _recall.MadeFolder);
    /// <summary>"Make a folder called Letters and move the old letter into it": it isn't there yet, but it will be.</summary>
    private bool IsToCome(string folder) => _before.Any(j => j.Command is Command.MakeFile { IsFolder: true, Name: var name } && (folder == "it" || Text.Normalized(name) == Text.Normalized(FileWords.LastOf(folder))));
    private string? Found(Command.OpenFile file) => file.In is null ? _desktop.FindFile(file.Name, file.IsFolder, _recall.MadeFolder) : Folder(file.In) is { } folder ? _desktop.Exactly(file.Name, file.IsFolder, folder, null) : null;
    private string? Exactly(string name, bool isFolder, string? place) => place is null ? _desktop.Exactly(name, isFolder, null, _recall.MadeFolder) : Folder(place) is { } folder ? _desktop.Exactly(name, isFolder, folder, null) : null;

    /// <summary>"New folder", or "New folder (2)" next to one of that name, as Windows does it.</summary>
    private string FreeName(Command.MakeFile make, string folder)
    {
        var (name, ending) = (Path.GetFileNameWithoutExtension(make.Name), Path.GetExtension(make.Name));
        for (var n = 1; n < 100; n++)
            if ((n == 1 ? name : $"{name} ({n})") is var free && _desktop.Exactly(free, make.IsFolder, folder, null) is null) return free + ending;
        return make.Name;
    }

    private bool IsHere(string name) => _apps.Resolve(name) is AppMatch.Found || WindowsPlaces.Find(name) is not null;

    /// <summary>"Open Chrome and go to Pinterest", "open Pinterest and search for wall art", "a new tab and then Pinterest": one page, opened at once.</summary>
    private List<Job> Joined(List<Job> jobs)
    {
        for (var i = 0; i + 1 < jobs.Count; i++)
        {
            var (first, next) = (jobs[i], jobs[i + 1]);
            // An app that starts with it has no sheets yet that one more could join.
            if (first.Command is Command.Open { Names: [var starts] } && next.Command is Command.Shortcut { Name: "new_sheet" or "new_slide" or "new_page", Times: 1 } && _desktop.WindowOf(starts) is null && _apps.Named(starts) is { } office && _desktop.WindowOf(office.Name) is null)
                jobs[i + 1] = next = Job.Of(new Command.Shortcut("new_file"), next.Clause);
            // "Open Documents and create a folder": there, however long its window takes.
            if (first.Command is Command.Open { Names: [var opened] } && next.Command is Command.MakeFile { In: null } make && Regex.Replace(opened, "^(?:the|my) | folder$", "") is var place && _desktop.FolderOf(place, null) is not null)
                jobs[i + 1] = next = Job.Of(make with { In = place }, next.Clause);
            var words = next is { Kind: JobKind.Search, Site: null, About: null, Words: { } said } && next.Verb != "find" ? said : null;
            // "Open YouTube and play lofi music"
            if (first.Command is Command.OpenUrl { Url: YouTube } && next.Command is Command.Play tune) words = tune.What;
            if (first.Command is Command.OpenUrl { Url: "https://chatgpt.com" or "https://claude.ai" or "https://www.perplexity.ai" } && AsksIt.Match(next.Clause) is { Success: true } asks) words = asks.Groups["what"].Value;
            var browser = first.Command is Command.Open { Names: [var name] } ? Urls.BrowserNamed(name) : null;
            Command? one = (first.Command, next.Command) switch
            {
                (Command.Open, Command.OpenUrl { Browser: null } page) when browser is not null => page with { Browser = browser },
                (Command.Shortcut { Name: "new_tab", Times: 1 }, Command.OpenUrl { IsNew: false } page) => page with { Name = null },
                (Command.ToTab { Number: > 0 and < 9 } tab, Command.OpenUrl { IsNew: false } page) => page with { Tab = tab.Number, IsAlone = true, Site = null, Searches = null, Name = null },
                (Command.ToTab { Number: 0 }, Command.OpenUrl { IsNew: false } page) => page with { Here = true, Site = null, Searches = null, Name = null },
                (Command.Shortcut { Name: "new_tab", Times: 1 }, _) when words is not null && _desktop.FrontWindow() is var front && (front is null || _keymap.IsBrowser(front.Exe) || !HasTabs(front)) => new Command.OpenUrl(Urls.WebSearch(words), null),
                (Command.OpenUrl { Words: null } site, Command.OpenUrl { Words: { } seek } web) when Urls.SearchAt(site.Url, seek) is { } found => site with { Url = found, Browser = site.Browser ?? web.Browser },
                (Command.OpenUrl site, _) when words is not null && Urls.SearchAt(site.Url, words) is { } results => site with { Url = results, IsFound = true },
                // "Open Google and go to YouTube": nobody wants the first of these for itself.
                (Command.OpenUrl { Url: Google, IsNew: false }, Command.OpenUrl { IsNew: false } page) when ThenGoes.IsMatch(_goal) => page,
                // "Search for lofi and play it"
                (null, _) when first is { Kind: JobKind.Search, Words: { } sung, Site: null, About: null } && first.Verb != "find" && PlaysThat.IsMatch(next.Clause) => new Command.Play(sung) { IsSought = true },
                (Command.OpenUrl { Url: var list } sought, _) when list.StartsWith(YouTube + "/results", StringComparison.Ordinal) && PlaysThat.IsMatch(next.Clause) => sought,
                (Command.Open, _) when words is not null && browser is not null => new Command.OpenUrl(Urls.WebSearch(words), browser),
                _ => null,
            };
            if (one is null) continue;
            jobs[i] = Job.Of(one, $"{first.Clause} {next.Clause}");
            jobs.RemoveAt(i + 1);
            i--;
        }
        // Whoever says "play" wants to hear it, and not only to see what there is.
        for (var i = jobs.Count - 1; i >= 0; i--)
            if (jobs[i].Command is Command.OpenUrl page && page.Url.StartsWith(YouTube + "/results", StringComparison.Ordinal) && Regex.IsMatch(jobs[i].Clause, @"\b(?:play|watch|listen to) ", RegexOptions.IgnoreCase))
            {
                jobs.Insert(i + 1, Job.Read("click the first video"));
                // Not two of them at once.
                if (_desktop.IsPlaying) jobs.Insert(i, Job.Of(new Command.Media(MediaAct.Pause), "pause"));
            }
        return jobs;
    }

    private const string YouTube = "https://www.youtube.com", Google = "https://www.google.com";
    private static readonly Regex AsksIt = new("^(?:ask|tell|type|write|search|say)(?: (?:it|him|her|chat ?gpt|claude|perplexity|there))?(?: (?:to|about|for|in|that))? (?<what>.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex ThenGoes = new(@"\bgoogle\b[\s,]+(?:(?:and|then)\s+)+(?:go to|open|visit|search|look|find)\b", RegexOptions.IgnoreCase);
    private static readonly Regex PlaysThat = new("^(?:play|watch|start|open|click)(?: (?:it|that|this|one|(?:the )?(?:first|top) (?:one|video|song|result|track|clip)))?$", RegexOptions.IgnoreCase);

    private bool HasOpenedPage => _jobs.Any(j => j.IsOver && j.Steps.Any(s => s is Step.OpenUrl));

    /// <summary>A page that this request has just opened takes a moment: the window as it is once `isThere`, or as it is in the end.</summary>
    private async Task<ScreenState> LoadedAsync(ScreenState screen, Func<Matcher, bool> isThere, CancellationToken ct, int most = 16, int pause = 500)
    {
        for (var i = 0; i < most && !(isThere(new Matcher(screen.Controls, screen.Items)) && (HasCome(screen) || i * pause >= 3000)); i++)
        {
            await Task.Delay(pause, ct);
            if (_desktop.FrontWindow() is { } window) screen = _desktop.Read(window);
        }
        return screen;
    }

    /// <summary>Whether a page has stopped to grow; asked at each look at it. The frame around videos comes long before them, and their filters come with them.</summary>
    private static Func<Matcher, bool> Grown()
    {
        var (seen, still) = (0, 0);
        return page =>
        {
            (seen, still) = (page.InPage, page.InPage > 0 && page.InPage == seen ? still + 1 : 0);
            return still >= (page.Called("search filters").Count > 0 ? 2 : page.Links > 25 ? 6 : 12);
        };
    }

    /// <summary>What was searched for stands in the title of the page. Without it that is still the page from before.</summary>
    private bool HasCome(ScreenState screen) =>
        _jobs.SelectMany(j => j.Steps).OfType<Step.OpenUrl>().LastOrDefault() is not { } last || Regex.Match(last.Url, @"^https://www\.youtube\.com/results\?search_query=(?<words>[^&]+)$") is not { Success: true } sought
        || Text.Normalized(screen.Window.Title).Contains(Text.Normalized(Uri.UnescapeDataString(sought.Groups["words"].Value.Replace('+', ' '))), StringComparison.Ordinal);

    /// <summary>Where a page opens when no browser was named: in the one that the person has open, and not in one they never use.</summary>
    private Move.Do Page(string address, string? browser, ScreenState screen, bool here = false)
    {
        var (front, name) = (screen.Window, browser ?? BrowserInUse(_desktop, screen.Window));
        // An empty tab in front waits for just this, and a search on the site in front stays there.
        var tab = Urls.BrowserOf(front.Exe) is { } own && own == name ? TabsOf(screen).FirstOrDefault(t => t.Selected) : null;
        return tab is not null && (here || Urls.IsEmptyTab(tab.Label) || StaysOn(address, screen)) ? Do(new Step.OpenUrl(address, name) { At = tab, In = front, OrNew = true }) : Do(new Step.OpenUrl(address, name));
    }

    private static bool StaysOn(string address, ScreenState screen) =>
        Uri.TryCreate(address, UriKind.Absolute, out var to) && to.PathAndQuery.Length > 1 && !address.StartsWith(Google, StringComparison.Ordinal) && AddressOf(screen) is { } at && Bare(at.Host) == Bare(to.Host);

    private static string Bare(string host) => host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;

    /// <summary>The address of the page in front, as its browser shows it.</summary>
    private static Uri? AddressOf(ScreenState screen) =>
        screen.Items.FirstOrDefault(c => c is { InPage: false, IsField: true } && Safety.IsSearchOrAddress(c))?.Value is { Length: > 3 } said && Urls.Validate(said) is { } address ? new Uri(address) : null;

    private static List<Element> TabsOf(ScreenState screen) => [.. screen.Items.Where(i => i is { Role: "tab", InPage: false })];

    /// <summary>The tab that shows this, of the window in front or of a browser that can be seen; the one in front goes first.</summary>
    private (WindowInfo Window, Element Tab)? TabCalled(string name, ScreenState screen, string? browser = null)
    {
        var names = Urls.NamesOf(name);
        var others = _desktop.Windows().Where(w => w.Handle != screen.Window.Handle && _keymap.IsBrowser(w.Exe)).Take(3);
        foreach (var window in (HasTabs(screen.Window) ? [screen.Window] : Array.Empty<WindowInfo>()).Concat(others).Where(w => browser is null || Urls.BrowserOf(w.Exe) == browser))
        {
            var tabs = TabsOf(window.Handle == screen.Window.Handle ? screen : _desktop.Read(window));
            if (tabs.Where(t => names.Any(n => TabWords.Says(t.Label, n))).OrderByDescending(t => t.Selected).FirstOrDefault() is { } tab) return (window, tab);
        }
        return null;
    }

    private List<string> IsOpen(Command.Tell asked, ScreenState screen)
    {
        var windows = _desktop.Windows().Where(w => asked.Browser is null || (_keymap.IsBrowser(w.Exe) && (asked.Browser == "browser" || Urls.BrowserOf(w.Exe) == asked.Browser))).ToList();
        if (asked.What == OpenThing.Windows) return [.. windows.Select(w => w.AppName)];
        if (asked.What == OpenThing.Programs) return [.. windows.Select(w => w.AppName).Distinct()];
        // Those of the folders or notes in front, else those of every browser window.
        return [.. (HasTabs(screen.Window) && !_isBrowser && asked.Browser is null ? [screen.Window] : windows.Where(w => _keymap.IsBrowser(w.Exe)))
            .SelectMany(w => TabsOf(w.Handle == screen.Window.Handle ? screen : _desktop.Read(w))).Select(t => TabWords.PageOf(t.Label))];
    }

    /// <summary>To a window that is there, before something is done in it.</summary>
    private static Move.Do ToWindow(WindowInfo window) => Do(new Step.OpenApp(new AppRef(window.AppName, WindowsPlaces.WindowPrefix + window.Handle)));

    private static Move.Stuck Plainly(string reason) => new(reason) { IsPlain = true };

    /// <summary>
    /// "Close Instagram": an app that is open, else a tab that shows it. Null when that is over, since it is not open
    /// at all, or when it is something else, such as a button of the window.
    /// </summary>
    private Move? CloseNamed(string name, bool isTab, Job job, ScreenState screen)
    {
        var app = isTab ? null : (_apps.Resolve(name) as AppMatch.Found)?.App;
        if (app is not null && (IsAbout(screen.Window, app.Name) || _desktop.WindowOf(app.Name) is not null)) return Do(new Step.CloseWindow(app.Name));
        if (TabCalled(name, screen) is { } there)
            return there.Tab.Selected && there.Window.Handle == screen.Window.Handle && _keymap.Find(there.Window.Exe, "close_tab") is { } keys ? Do(new Step.Press(keys)) : Do(new Step.CloseTabs(there.Window) { About = name, Only = there.Tab });
        if (app is null && new Matcher(screen.Controls, screen.Items).Called(job.Clause) is { Count: > 0 }) return null;
        if (_desktop.Windows().FirstOrDefault(w => IsAbout(w, name)) is { } window) return Do(new Step.CloseWindows([window]));
        if (app is null && !isTab && Urls.HomeOf(name) is null) return null;
        // As it should be, and whatever comes next can go on.
        job.IsOver = true;
        _note = $"{app?.Name ?? char.ToUpperInvariant(name[0]) + name[1..]} is not open.";
        return null;
    }

    /// <summary>Of several with one name: which one, unless the person wants no questions and the first does no harm.</summary>
    private Move OneOf(IReadOnlyList<Element> twins, Job job, ScreenState screen)
    {
        var first = twins.OrderByDescending(t => t.InPage).ThenBy(t => t.Bounds.Y).ThenBy(t => t.Bounds.X).First();
        // "Close" stands on every tab and on the window itself.
        return _neverAsks && Text.Normalized(first.Label) != "close" && Safety.Of(job.Clause, new Step.Click(first), screen) == Harm.None ? Click(first, job) : new Move.Ask(TooMany(twins));
    }

    /// <summary>The one in front, else one that is open, else the one that was used last. Null leaves it to Windows.</summary>
    internal static string? BrowserInUse(IDesktop desktop, WindowInfo? front) => new[] { front }.Concat(desktop.Windows()).Select(w => w is null ? null : Urls.BrowserOf(w.Exe)).FirstOrDefault(b => b is not null)
        ?? new[] { "Google Chrome", "Microsoft Edge", "Firefox", "Brave", "Opera", "Vivaldi" }.Where(b => desktop.WindowOf(b) is not null).Select(Urls.BrowserNamed).FirstOrDefault()
        ?? desktop.LastBrowser();

    private static readonly Regex PartOfWindow = new(@"\b(?:menu|dialog|pop-?up|banner|ad|ads|advert\w*|panel|pane|chat|side ?bar|keyboard|message|mail|email|draft|notification|box|file(?! explorer)|document|it|this|that)\b", RegexOptions.IgnoreCase);

    /// <summary>"Open calculator" is clear; "open the budget" has to be looked for in the window.</summary>
    private bool IsClear(Command command) => command switch
    {
        Command.Open open => open.Names.All(n => IsHere(n) || (open.Names.Count > 1 && Urls.ParseOpen("open " + n) is not null)),
        Command.OpenUrl { Searches: { } site } => _apps.Named(site) is null,
        // A page, a tab or an app; what is none of these is looked for in the window after all.
        Command.Quit { Name.Length: > 0 } quit => !PartOfWindow.IsMatch(quit.Name),
        // An app for notes has its own way.
        Command.Note => _desktop.FrontWindow() is not { } notes || !Regex.IsMatch(notes.AppName + " " + notes.Title, @"\b(?:sticky notes|onenote|keep|evernote|notion|obsidian|simplenote)\b", RegexOptions.IgnoreCase),
        Command.FolderTabs folders => folders.Folders.All(f => _desktop.FolderOf(f, null) is not null),
        Command.OwnPage { Browser: null } => _desktop.FrontWindow() is { } window && _keymap.IsBrowser(window.Exe),
        Command.MakeFile { In: null, IsFolder: true } or Command.MakeFile { In: null, IsUnnamed: true } => _desktop.FrontWindow() is not { } front || !HasFolders.IsMatch(front.AppName + " " + front.Title),
        Command.OpenFile { Name.Length: > 0 } file => Found(file) is not null,
        Command.DeleteFile file => Exactly(file.Name, file.IsFolder, file.In) is not null,
        // Mails are moved to folders too.
        Command.MoveFile { IsLoose: true } thing => _desktop.FrontWindow() is { } files && IsApp(files, "explorer") && (Exactly(thing.Name, false, null) ?? Exactly(thing.Name, true, null)) is not null && (thing.Renames || Folder(thing.To) is not null || IsToCome(thing.To)),
        Command.MoveFile file => Exactly(file.Name, file.IsFolder, file.In) is not null && (file.Renames || Folder(file.To) is not null || IsToCome(file.To)),
        _ => true,
    };

    /// <summary>True when nothing comes after this step: then nobody has to wait until the window has come to rest. False leaves all as it is, but for `Took`, which is done.</summary>
    public bool EndsWith(Step step)
    {
        Took(step, true);
        return _jobs.All(j => j.IsOver);
    }

    /// <summary>What became of the last step.</summary>
    public void Took(Step step, bool changed)
    {
        _changed = changed;
        _recall.HasPlaced = step is Step.Place { Where: not WindowPlace.Restore };
        var (tabs, empty) = (step, _now?.Command) switch
        {
            (Step.Press, Command.Shortcut { Name: "new_tab", Times: var n }) => (n, n),
            (Step.OpenUrl { At: null }, Command.OpenUrl { IsNew: true }) => (_recall.Tabs + 1, _recall.EmptyTabs),
            (Step.OpenUrl, Command.OpenUrl { IsNew: true }) => (_recall.Tabs, Math.Max(0, _recall.EmptyTabs - 1)),
            _ => (0, 0),
        };
        _recall.Opened(tabs, empty);
        if (step is Step.OpenUrl { Url: var gone, Browser: var where }) { _recall.Page = (gone, where); _recall.Went(gone); }
        else if (step is not (Step.Scroll or Step.Place)) _recall.Page = null;
        if (step is Step.MakeFile made) (_recall.Made, _recall.MadeFolder) = (made.At, made.IsFolder ? made.At : _recall.MadeFolder);
        // Once it is open, "write" is about the window.
        else if (step is Step.MoveFile { To: var to }) (_recall.Made, _recall.MadeFolder) = (to, Path.HasExtension(to) ? _recall.MadeFolder : to);
        else if (step is Step.DeleteFile { At: var lost }) (_recall.Made, _recall.MadeFolder) = (_recall.Made == lost ? null : _recall.Made, _recall.MadeFolder == lost ? null : _recall.MadeFolder);
        else if (step is Step.OpenFile { At: var at }) (_recall.Made, _recall.MadeFolder) = (null, Path.HasExtension(at) ? _recall.MadeFolder : at);
        if (step is Step.Click { Element: { Role: "list item" or "data item" or "tree item" } row }) _recall.Thing = row.Label;
        _recall.Typed = step is Step.Type { Empties: false } typed ? (typed.Text, typed.Into?.Label, _window) : step is Step.Place or Step.Scroll ? _recall.Typed : null;
        if (_now is not { } job) return;
        job.Steps.Add(step);
        if (step is Step.Scroll scroll && job.Command is Command.Scroll or Command.Repeat) _recall.Scroll = new(scroll.Direction, scroll.Amount) { At = (job.Command as Command.Scroll)?.At };
        job.IsOver = job.Command switch
        {
            null => job.IsOver,
            Command.Open open => job.Steps.Count >= open.Names.Count,
            Command.Find find => find.Text.Length == 0 || step is Step.Type,
            // The window came first, or the quiet.
            Command.ToTabCalled or Command.OpenUrl { Name: not null } or Command.ClosePage when step is Step.OpenApp => false,
            Command.Play when step is Step.Media or Step.Type or Step.Click { Opens: true } => false,
            Command.SaveAs => false,
            // The keys, the number, Enter and, for a page, Escape.
            Command.ToPage { Number: > 1 } => step is Step.Click || job.Steps.Count == 4,
            Command.ToLine => job.Steps.Count == 3,
            Command.Media { Act: MediaAct.Speed } speed => speed.Amount <= 0.25 || job.Steps.Count == 2,
            _ => true,
        };
    }

    /// <summary>The person said no to a step: it is not offered again.</summary>
    public void Refused(Step step) => _refused.Add(step.Done);

    public async Task<Move> NextAsync(ScreenState screen, CancellationToken ct)
    {
        (_window, _isBrowser) = (screen.Window.AppName, _keymap.IsBrowser(screen.Window.Exe));
        if (AsOne(screen) is { } whole) return whole;
        // A job may add others after itself, or make way for one.
        for (var n = 0; n < _jobs.Count; n++)
        {
            var job = _jobs[n];
            if (job.IsOver) continue;
            _now = job;
            if (job.Steps.Count >= StepsPerJob + job.Looks) return new Move.Stuck($"\u201C{Text.OneLine(job.Clause, 80)}\u201D takes more steps than I expected.");
            // A browser tells Windows what is on its page only once somebody has asked.
            var seen = -1;
            if (job.Steps.Count == 0 && (job.Named is not null || job.Clears is not null) && _keymap.IsBrowser(screen.Window.Exe))
                screen = await LoadedAsync(screen, m => m.InPage > 2 || (m.InPage > 0 && m.InPage == seen) || (seen = m.InPage) < 0, ct, 5);
            if (job is { Steps.Count: 0, Command: null } && new Matcher(screen.Controls, screen.Items).InItsWords(job.Clause) is { } worded) _jobs[n] = _now = job = Job.Read(worded);
            if (job is { Steps.Count: 0, Command: null } && new Matcher(screen.Controls, screen.Items).Priced(job.Clause) is { } priced)
            {
                _jobs[n] = _now = job = Job.Read(priced.Clause);
                _note = $"{(screen.Partial ? "Of those I can see" : "Of these")} it is {Text.OneLine(priced.Name, 60)}, {priced.Price}.";
            }
            var move = IsCalculator(screen) && Arithmetic.Next(job.Clause) is { } more ? GoOn(job, more, screen) : (PastesInto(job, screen) ?? InChat(job, screen) ?? InMail(job, screen) ?? await NewMailAsync(job, screen, ct)) is { } mail ? mail : OfField(job, screen) is { } own ? own : job.IsOver ? null : job.Kind switch
            {
                JobKind.Command => await AtOnceAsync(job, screen, ct),
                JobKind.Question => await AnswerAsync(job, screen, ct),
                JobKind.Sum => Calculate(job, screen),
                JobKind.Switch => await SwitchAsync(job, screen, ct),
                JobKind.Fill => Fill(job, screen),
                JobKind.Edit => await EditAsync(job, screen, ct),
                JobKind.Search when job.Steps.LastOrDefault() is Step.Press && await IsStillInChatAsync(screen, ct) => new Move.Stuck("The search did not come up."),
                JobKind.Search => Search(job, screen),
                JobKind.Write => await WriteAsync(job, screen, ct),
                _ => await ActAsync(job, screen, ct),
            };
            if (move is Move.Do step)
            {
                // The job after this one looks itself for what it needs of that page.
                var isAwaited = _jobs.Skip(n + 1).FirstOrDefault(j => !j.IsOver) is { } next && Matcher.IsAboutVideos(next.Clause);
                return step with { Clause = job.Clause, Step = isAwaited && step.Step is Step.OpenUrl page ? page with { IsAwaited = true } : step.Step };
            }
            if (move is not null) return move;
            job.IsOver = _now.IsOver = true;
        }
        return new Move.Finished(_note);
    }

    private static Move.Do Do(Step step) => new(step);

    // A new mail --------------------------------------------------------------------------

    private static readonly HashSet<string> Composes = ["compose", "new mail", "new email", "new e mail", "new message", "write", "write mail", "compose mail", "compose email"];

    /// <summary>
    /// "Compose a message": where the mail is in front, its button; else straight to an empty mail in Gmail for somebody who was there
    /// lately or says so, and in the mail app of this PC for others. A chat app has messages too, but nobody composes one there.
    /// </summary>
    private async Task<Move?> NewMailAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        if (job.NewMail is not { } mail || job.Command is not null || job.Clicks > 0 || job.Steps.Any(s => s is Step.OpenUrl)) return null;
        var isAtGmail = IsAtGmail(screen);
        var isPlace = mail.Place switch { "gmail" => isAtGmail, "outlook" => Text.HasPhrase($"{screen.Window.AppName} {screen.Window.Title}", "outlook"), _ => isAtGmail || Lexicon.All.SelectMany(l => l.Topics).Any(t => t.Name == "mail" && IsInFront(t, screen)) };
        if (isPlace && mail.To is null)
        {
            // An app that was just started shows its window before its buttons.
            if (!_isBrowser && _startsApp && job.Steps.Count > 0) screen = await LoadedAsync(screen, m => m.Count > 12, ct, 12, 250);
            if (screen.Controls.Where(c => c.Enabled && (c.InPage || !_isBrowser) && c.Role is "button" or "link" or "menu item" or "split button" && Composes.Contains(Text.Normalized(c.Label))).MinBy(c => (c.Bounds.Y, c.Bounds.X)) is { } button) return Last(Click(button, job));
            // Gmail that is still loading: its page for a new mail comes sooner than the button.
            if (isAtGmail) return Last(Page(mail.AtGmail, null, screen, _recall.Page is { } last && last.Url.StartsWith(GmailHome, StringComparison.OrdinalIgnoreCase)));
            return _keymap.Find(screen.Window.Exe, "new_message") is { } keys ? Last(Do(new Step.Press(keys))) : null;
        }
        // With a mail in front, its own fields take the address.
        if (isPlace || mail.Place is null && !mail.IsSure && IsChatApp(screen.Window)) return null;
        if (mail.Place == "gmail" || mail.Place is null && UsesGmail) return Last(Page(mail.AtGmail, null, screen));
        if (!mail.IsSure || mail.Place is null && IsChatApp(screen.Window)) return null;
        var topic = Lexicon.All.SelectMany(l => l.Topics).First(t => t.Name == "mail");
        if (mail.To is null && job.Steps.Count == 0 && topic.Apps.Where(a => a[0] != '*').Select(_apps.Named).FirstOrDefault(a => a is not null) is { } app)
        {
            _startsApp = _desktop.WindowOf(app.Name) is null;
            return Do(new Step.OpenApp(app));
        }
        return job.Steps.Count == 0 ? Last(Page(mail.AtGmail, null, screen)) : null;

        // With the empty mail there, all is done that was asked for.
        Move Last(Move move) { job.IsOver = true; return move; }
    }

    // Commands ----------------------------------------------------------------------------

    private async Task<Move?> AtOnceAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        var window = screen.Window;
        // There is no window at all that it could be done to.
        if (window.Handle == 0 && job.Command is Command.Scroll or Command.Repeat or Command.Place or Command.CloseWindow { AppName: null } or Command.Quit { Name.Length: 0 } or Command.ClosePage or Command.Find or Command.Search or Command.Type or Command.ToTab { Number: 0 }
            or Command.SaveAs or Command.Shortcut { Name: not ("lock" or "new_file" or "new_note" or "new_sheet" or "new_slide") } or Command.Media { Act: MediaAct.FullScreen or MediaAct.LeaveFullScreen }) return Plainly("Nothing is open.");
        switch (job.Command)
        {
            case Command.Scroll scroll: return Do(new Step.Scroll(scroll.Direction, scroll.Amount, scroll.At is { } side ? AtSide(side, screen) : null));
            case Command.ToPage page: return ToPage(job, page, screen);
            case Command.ToLine line: return ToLine(job, line.Number, screen);
            case Command.Media { Act: MediaAct.Faster or MediaAct.Speed } speed: return AtSpeed(job, speed, screen);
            case Command.Repeat: return _recall.Scroll is { } last ? Do(new Step.Scroll(last.Direction, last.Amount, last.At is { } where ? AtSide(where, screen) : null)) : new Move.Ask("More of what?");
            case Command.Press press: return Do(new Step.Press(press.Keys) { Times = press.Times });
            case Command.Place place: return Do(new Step.Place(place.Where));
            case Command.Media { Act: MediaAct.FullScreen or MediaAct.LeaveFullScreen } full: return FullScreen(full.Act == MediaAct.FullScreen, screen);
            case Command.Media { Act: MediaAct.Next or MediaAct.Previous } turn when Turn(turn.Act == MediaAct.Next, job, screen) is { } other: return other;
            // Nothing plays yet: then "play the video" is about a button in the window, or about the first video there is.
            case Command.Media { Act: not (MediaAct.Mute or MediaAct.Unmute or MediaAct.Volume or MediaAct.Louder) } media when !_desktop.HasPlayer && !_jobs.Any(j => j.IsOver && j.Command is not Command.Media):
                return media.Act switch
                {
                    MediaAct.Play => Start(job, screen),
                    MediaAct.Pause when new Matcher(screen.Controls, screen.Items).Called("pause") is [var pause, ..] => Click(pause, job),
                    _ => Plainly("Nothing is playing."),
                };
            case Command.Play play: return Listen(job, play, screen);
            case Command.Tell asked: return new Move.Known(OpenWords.Told(asked, IsOpen(asked, screen)));
            // On a page of a hotel site "find a hotel in Riga" is for its own search field.
            case Command.LookUp when _isBrowser && Job.Read(job.Clause) is { Kind: JobKind.Search } seek:
                _jobs[_jobs.IndexOf(job)] = _now = seek;
                return Search(seek, screen);
            case Command.LookUp look:
                if (look.About.Length > 0 && Text.HasPhrase($"{window.Title} {window.AppName}", look.About))
                    return Job.IsQuestion(job.Clause) ? await AnswerAsync(job, screen, ct) : await ActAsync(job, screen, ct);
                return new Matcher(screen.Controls.Where(c => c.InPage || !_isBrowser), screen.Items).Called(job.Clause) is [{ IsField: false } itself] ? Click(itself, job) : Page(look.Url, null, screen);
            case Command.SkipAd: return await SkipAdAsync(job, screen, ct);
            // In a call "mute" is about its microphone. While something plays, and for "turn the sound off", it is about the PC.
            case Command.Media { Act: MediaAct.Mute or MediaAct.Unmute } when !_desktop.IsPlaying && Text.Words(job.Clause) is [var mute, ..] and { Count: <= 2 }
                && new Matcher(screen.Controls, screen.Items).Called(mute) is [{ Role: "button" or "check box" or "menu item" } own, ..]: return Do(new Step.Click(own));
            case Command.Media media: return Do(new Step.Media(media.Act, media.Amount));
            // The window has a switch of its own for it.
            case Command.Pc { Act: PcAct.Dark or PcAct.Light } mode when Job.Read($"turn on {(mode.Act == PcAct.Dark ? "dark" : "light")} mode") is { Switch: { } wanted } flips
                && (wanted.Find(screen.Controls) is not null || wanted.Choice is not null && SwitchTo.ListOfModes(screen.Controls) is not null):
                _jobs[_jobs.IndexOf(job)] = _now = flips;
                return await SwitchAsync(flips, screen, ct);
            case Command.Pc pc: return Do(new Step.Pc(pc.Act, pc.Amount));
            case Command.Power power: return Do(new Step.Power(power.Act));
            case Command.Alarm alarm:
            {
                var now = DateTime.Now;
                var due = alarm.After is { } after ? now + after : SystemWords.Next(alarm.At!.Value, alarm.IsClear, now, alarm.Tomorrow);
                return Do(new Step.SetAlarm(due, alarm.Text, alarm.After is not null && alarm.Text.Length == 0));
            }
            case Command.CancelAlarms: return Do(new Step.CancelAlarms());
            case Command.EmptyBin: return Do(new Step.EmptyBin());
            case Command.SettingsPage page: return Do(new Step.OpenApp(new AppRef("Settings", "ms-settings:" + page.Page)));
            case Command.OtherWindow: return _desktop.Windows().FirstOrDefault(w => w.Handle != window.Handle) is { } before ? ToWindow(before) : Plainly("No other window is open.");
            case Command.TranslatePage translate:
                return _isBrowser && AddressOf(screen) is { } shownNow ? Page($"https://translate.google.com/translate?sl=auto&tl={translate.To}&u={Uri.EscapeDataString(shownNow.AbsoluteUri)}", null, screen) : await ActAsync(job, screen, ct);
            case Command.Type type:
                // On a page that has only a search field it is that one: YouTube takes single letters for commands.
                var into = ForAddress(type.Text, screen) ?? (screen.Focused is { IsField: true } ? null : MainField(screen, job) ?? (_isBrowser ? SearchField(screen) : null));
                // What is meant for a form is no address and no search.
                if (into is { InPage: false } && _isBrowser && screen.Controls.Any(c => c is { InPage: true, IsField: true, Enabled: true }) && !Urls.IsEmptyTab(screen.Window.Title)) return new Move.Ask($"Which field is \u201C{Text.OneLine(type.Text, 60)}\u201D for? Say \u201Cput it in\u201D and the name of the field.");
                var text = Spoken.For(into ?? screen.Focused, type.Text);
                return Do(new Step.Type(text, into) { Replaces = !string.IsNullOrEmpty(into?.Value) && text.Contains('@') && TakesOneAddress(into) });
            case Command.OpenUrl { Tab: { } nth } url: return InTab(url, nth, screen) ?? Page(url.Url, url.Browser, screen);
            // "Go to YouTube" with YouTube in a tab: that one, and no second.
            case Command.OpenUrl { Name: { } name, Here: false } url when TabCalled(name, screen, url.Browser) is { } known:
                if (url.IsFound) return Do(new Step.OpenUrl(url.Url, Urls.BrowserOf(known.Window.Exe)) { At = known.Tab, In = known.Window, OrNew = true });
                if (known.Window.Handle != window.Handle) return ToWindow(known.Window);
                if (!known.Tab.Selected) return Do(new Step.Click(known.Tab));
                if (!url.IsBack && job.Steps.Count == 0) return Page(url.Url, url.Browser, screen, true);
                _note = "That tab is in front.";
                return null;
            case Command.OpenUrl url: return Page(url.Url, url.Browser, screen, url.Here);
            case Command.ToTabCalled called:
                if (TabCalled(called.Name, screen) is { } its)
                {
                    if (its.Window.Handle != window.Handle) return ToWindow(its.Window);
                    if (!its.Tab.Selected) return Do(new Step.Click(its.Tab));
                    _note = "That tab is in front.";
                    return null;
                }
                // The page may have tabs of its own, such as "Videos" of a channel; and other windows have only such.
                if (!HasTabs(window)) return await ActAsync(job, screen, ct);
                if (BySaying(job, new Matcher(screen.Controls.Where(c => c.InPage), screen.Items), screen) is Move.Do inPage) return inPage;
                if (Urls.ParseOpen("open " + called.Name) is not { Words: null } unopened) return Plainly($"I see no tab called \u201C{called.Name}\u201D.");
                _note = $"There was no such tab, so I opened one.";
                return Page(unopened.Url, unopened.Browser, screen);
            case Command.InBrowser wanted:
                // "Open Instagram" went to another browser, and this puts it right.
                if (_recall.Page is { } wrong && wrong.Browser != wanted.Browser) return Do(new Step.OpenUrl(wrong.Url, wanted.Browser));
                return Open(wanted.Browser) ?? Plainly($"I don't find {char.ToUpperInvariant(wanted.Browser[0]) + wanted.Browser[1..]} on this PC.");
            case Command.ToTab { Number: 0 }: _note = "That tab is in front."; return null;
            case Command.ToTab { Amends: true } nthTab when _recall.Page is { } shown && TabsOf(screen) is var row && row.ElementAtOrDefault(nthTab.Number < 9 ? nthTab.Number - 1 : row.Count - 1) is { Selected: true } && AddressOf(screen) is { } on && Bare(on.Host) == Bare(new Uri(shown.Url).Host):
                _note = "It is in that tab.";
                return null;
            case Command.ToTab { Amends: true } amends when _recall.Page is { } page && InTab(new Command.OpenUrl(page.Url, page.Browser) { Tab = amends.Number, IsAlone = true }, amends.Number, screen) is { } moved: return moved;
            // In a window without such tabs it is something to click.
            case Command.ToTab when !HasTabs(window): return await ActAsync(job, screen, ct);
            case Command.ToTab tab:
                // The keys do nothing for a tab that isn't there, and what comes next would be done to another one.
                var tabs = TabsOf(screen).Count;
                if (tabs > 0 && tab.Number < 9 && tab.Number > tabs)
                {
                    // "Search in the second tab for cats": then it gets one.
                    if (_jobs.SkipWhile(j => j != job).ElementAtOrDefault(1) is { Kind: JobKind.Search, Words: { } words } seek) { seek.IsOver = true; return Do(new Step.OpenUrl(Urls.WebSearch(words), BrowserInUse(_desktop, window))); }
                    return Plainly(tabs == 1 ? "There is only one tab." : $"There are only {tabs} tabs.");
                }
                return Do(new Step.Press(new KeyCombo(true, false, false, false, $"{tab.Number}")));
            case Command.Search: return SearchField(screen) is { } empty ? Do(new Step.Click(empty)) : Plainly("I see no search field here. Say \u201Csearch for\u201D and what you want.");
            case Command.Open { Names.Count: 1 } room when job.Steps.Count == 0 && InSight.Room(screen.Controls, room.Names[0]) is { } entry: return Click(entry, job);
            case Command.Open open:
                _startsApp = _apps.Resolve(open.Names[job.Steps.Count]) is AppMatch.Found { App: var started } && _desktop.WindowOf(started.Name) is null;
                return Open(open.Names[job.Steps.Count]);
            case Command.Quit { Name.Length: 0 }: return Do(new Step.CloseWindow(window.AppName));
            case Command.Quit quit: return CloseNamed(quit.Name, false, job, screen) ?? (job.IsOver ? null : await ActAsync(job, screen, ct));
            case Command.CloseCalled page: return CloseNamed(page.Name, true, job, screen);
            case Command.ClosePage { IsFolder: true }:
                if (IsApp(window, "explorer")) return Do(new Step.Press(_keymap.Find(window.Exe, "close_tab")!));
                return _desktop.Windows().FirstOrDefault(w => IsApp(w, "explorer")) is { } folderWindow ? Do(new Step.CloseWindows([folderWindow])) : Plainly("No folder is open.");
            case Command.ClosePage:
                if (_keymap.IsBrowser(window.Exe)) return Do(new Step.Press(_keymap.Find(window.Exe, "close_tab")!));
                return _desktop.Windows().FirstOrDefault(w => _keymap.IsBrowser(w.Exe)) is { } inBrowser ? ToWindow(inBrowser) : Do(new Step.CloseWindow(window.AppName));
            case Command.CloseWindow close:
                // "Close this" with ten tabs open is about the one that can be seen.
                if (close.IsThis && _keymap.IsBrowser(window.Exe) && TabsOf(screen).Count > 1) return Do(new Step.Press(_keymap.Find(window.Exe, "close_tab")!));
                if (close.AppName is not { } named || IsAbout(window, named)) return Do(new Step.CloseWindow(window.AppName));
                return _desktop.Windows().FirstOrDefault(w => IsAbout(w, named)) is { } another ? Do(new Step.CloseWindow(another.AppName)) : Plainly($"I see no {named} window.");
            case Command.CloseAll { IsThem: true } when _recall.Tabs > 0 && _keymap.Find(window.Exe, "close_tab") is { } closes: return Do(new Step.Press(closes) { Times = _recall.Tabs });
            case Command.CloseAll { AreTwo: true, Tabs: false }:
                return _desktop.Windows() is { Count: 2 } both ? Do(new Step.CloseWindows(both)) : Plainly("I don't know which two you mean. Say their names.");
            case Command.CloseAll { AreTwo: true }:
                if (TabsOf(screen).Count == 2) return Do(new Step.CloseTabs(window));
                if (_recall.Tabs == 2 && _keymap.Find(window.Exe, "close_tab") is { } twice) return Do(new Step.Press(twice) { Times = 2 });
                if (_recall.Pair is { } pages && TabCalled(pages.First, screen) is { } former && TabCalled(pages.Second, screen) is { } latter && former.Tab.RuntimeId != latter.Tab.RuntimeId)
                {
                    _jobs.Insert(_jobs.IndexOf(job) + 1, Job.Of(new Command.CloseCalled(pages.Second), job.Clause));
                    return Do(new Step.CloseTabs(former.Window) { About = pages.First, Only = former.Tab });
                }
                if (!HasTabs(window) && _desktop.Windows() is { Count: 2 } pair) return Do(new Step.CloseWindows(pair));
                return Plainly(HasTabs(window) ? $"There are {TabsOf(screen).Count} tabs. Say which ones, such as \u201Cclose the second tab\u201D." : "I don't know which two you mean. Say their names.");
            case Command.CloseAll all: return CloseAll(all, window);
            case Command.MakeFile make:
                var folder = make.In is "it" or "here" && _recall.MadeFolder is { } newest ? newest
                    : make.In is null or "it" or "here" ? _desktop.FolderOf(null, window) : Folder(make.In);
                return folder is null ? new Move.Stuck($"I found no folder called \u201C{FileWords.LastOf(make.In ?? "")}\u201D{(make.In?.Contains('\\') == true ? " there" : "")}.") : Do(new Step.MakeFile(Path.Combine(folder, make.IsUnnamed ? FreeName(make, folder) : make.Name), make.IsFolder, make.Text) { Quiet = _jobs.SkipWhile(j => j != job).ElementAtOrDefault(1)?.Command is Command.MakeFile or Command.OpenFile { Name.Length: 0 } });
            case Command.DeleteFile gone: return Exactly(gone.Name, gone.IsFolder, gone.In) is { } old ? Do(new Step.DeleteFile(old)) : new Move.Stuck($"I found nothing called \u201C{gone.Name}\u201D.");
            case Command.MoveFile move:
                if ((move.Name.Length == 0 ? _recall.Made : Exactly(move.Name, move.IsFolder, move.In) ?? (move.IsLoose ? Exactly(move.Name, true, null) : null)) is not { } from) return new Move.Stuck($"I found nothing called \u201C{move.Name}\u201D.");
                if (move.Renames) return Do(new Step.MoveFile(from, Path.Combine(Path.GetDirectoryName(from)!, move.IsFolder || Path.HasExtension(move.To) ? move.To : move.To + Path.GetExtension(from)), false));
                return Folder(move.To) is { } aim ? Do(new Step.MoveFile(from, Path.Combine(aim, Path.GetFileName(from)), move.Copies)) : new Move.Stuck($"I found no folder called \u201C{FileWords.LastOf(move.To)}\u201D.");
            case Command.FolderTabs { Folders: [var listed, ..] }: return Do(new Step.OpenFile(_desktop.FolderOf(listed, null)!) { InTab = true });
            case Command.OpenFile open: return (open.Name.Length == 0 ? _recall.Made : Found(open)) is { } there ? Do(new Step.OpenFile(there)) : new Move.Stuck("I don't see what to open.");
            case Command.WriteFile write: return _recall.Made is { } target ? Do(new Step.WriteFile(target, write.Text)) : new Move.Stuck("I don't know which file you mean.");
            case Command.Shortcut { Name: "undo" } when _recall.HasPlaced: return Do(new Step.Place(WindowPlace.Restore));
            // A form has a button for it, and the keys would do nothing there, or save the page as a file.
            case Command.Shortcut { Name: "save" } when screen.Focused is not { Role: "document" } && new Matcher(screen.Controls.Where(c => c.InPage || !_isBrowser), screen.Items).Called("save").Where(c => c.Role == "button").ToList() is [var saves]: return Click(saves, job);
            // Up one folder where there are folders, and up the page everywhere else.
            case Command.Shortcut { Name: "up" } when _keymap.Find(window.Exe, "up") is null: return Do(new Step.Scroll(Direction.Up, 1));
            // A document on a page of the browser is that page, and an app that shows one file closes with it.
            case Command.Shortcut { Name: "close_file" } when _keymap.Find(window.Exe, "close_file") is null: return Do(_keymap.IsBrowser(window.Exe) ? new Step.Press(_keymap.Find(window.Exe, "close_tab")!) : new Step.CloseWindow(window.AppName));
            // Only once: when its window doesn't come to the front, another try won't bring it there either.
            case Command.Shortcut { Name: "new_file" or "new_note" or "new_sheet" or "new_slide" } fresh when _keymap.Find(window.Exe, fresh.Name) is null && !_jobs.TakeWhile(j => j != job).Any(j => j.Steps.Any(s => s is Step.OpenApp))
                && DocumentApp(job.Clause) is { } writer && !MakesOne(job.Clause, screen):
                _jobs.Insert(_jobs.IndexOf(job) + 1, Job.Of(new Command.Shortcut("new_file"), job.Clause));
                return Do(new Step.OpenApp(writer));
            // An app without a terminal of its own: the one of Windows.
            case Command.Shortcut { Name: "terminal" } when _keymap.Find(window.Exe, "terminal") is null && Open("terminal") is { } terminal: return terminal;
            // Without keys for it the window may have a button. But nobody who closes a tab wants a button called "Close".
            case Command.Shortcut { Name: not ("close_tab" or "next_tab" or "prev_tab" or "new_tab" or "reopen_tab" or "private_window") } act when _keymap.Find(window.Exe, act.Name) is null:
                if (act.Name.StartsWith("view_", StringComparison.Ordinal)) return ToFolder(job);
                // Where there is neither a key nor a button for it, nobody else could do more.
                var found = await ActAsync(job, screen, ct);
                if (act.Name.StartsWith("next_", StringComparison.Ordinal) || act.Name.StartsWith("prev_", StringComparison.Ordinal)) return found;
                return found is Move.Stuck || (_hasHelp && found is Move.Do { Question: not null, P: < Sure }) ? Plainly($"There is no \u201C{Text.OneLine(job.Clause, 40)}\u201D in {window.AppName}.") : found;
            case Command.SaveAs save: return await SaveAsync(job, save, screen, ct);
            case Command.Shortcut { Name: "copy" or "cut" or "delete" } when IsApp(window, "explorer") && OfAFile.IsMatch(job.Clause) && !screen.Items.Any(i => i is { Selected: true, Role: "list item" }):
                return Plainly("No file is picked. Say \u201Cselect\u201D and its name first.");
            case Command.Shortcut shortcut:
                // A browser that was just started brings the first tab along.
                var times = shortcut.Times - (_startsApp && shortcut.Name is "new_tab" or "new_window" ? 1 : 0);
                if (times == 0) return null;
                return _keymap.Find(window.Exe, shortcut.Name) is { } keys ? Do(new Step.Press(keys) { Times = times }) : new Move.Stuck($"{window.AppName} has no \u201C{shortcut.Verb}\u201D that I know of.");
            case Command.Find find:
                if (job.Steps.Count > 0 && find.Text.Length > 0 && await IsStillInChatAsync(screen, ct)) return new Move.Stuck("The search did not come up.");
                if (job.Steps.Count > 0) return find.Text.Length > 0 ? Do(new Step.Type(find.Text)) : null;
                return _keymap.Find(window.Exe, "find") is { } bar ? Do(new Step.Press(bar)) : new Move.Stuck($"{window.AppName} has no search that I know of.");
            case Command.Point point when WindowsPlaces.PageWithSwitch(point.Target) is { } page && new Matcher(screen.Items, screen.Items).Called(point.Target).Count == 0:
                _note = $"This is the page for {point.Target}. Say \u201Cturn it on\u201D or \u201Cturn it off\u201D.";
                return Do(new Step.OpenApp(page));
            case Command.Point point: return await PointAsync(point.Target, screen, ct);
            case Command.UnderMouse under:
                if (UnderMouse(screen) is not { } thing) return new Move.Ask("Put the mouse on the thing you mean, and ask again.");
                return under.Click ? Do(new Step.Click(thing) { Opens = true }) : new Move.Answer($"What is \u201C{Text.OneLine(thing.Label, 100)}\u201D (a {thing.Role}) in {window.AppName}, and what does it do? One or two sentences.");
            default: return null;
        }
    }

    /// <summary>"New document" on a page, "Add note" in an app.</summary>
    private bool MakesOne(string clause, ScreenState screen)
    {
        var telling = Text.Words(clause).Where(w => !Lexicon.IsSmall(w) && !Lexicon.IsMaker(w) && !Lexicon.IsVerb(w)).ToList();
        return screen.Controls.Any(c => c.Enabled && (c.InPage || !_isBrowser) && Text.Words(c.Label) is { Count: > 1 and < 5 } label && Lexicon.IsMaker(label[0]) && label.Skip(1).Any(telling.Contains));
    }

    /// <summary>What "a new document" is made with, when nothing in front makes any.</summary>
    private AppRef? DocumentApp(string clause)
    {
        string[] names = Regex.IsMatch(clause, @"\b(?:spread ?sheet|workbook|(?:work)?sheet)\b", RegexOptions.IgnoreCase) ? ["excel", "wps spreadsheets"] : Regex.IsMatch(clause, @"\b(?:presentation|slide)\b", RegexOptions.IgnoreCase) ? ["powerpoint", "wps presentation"]
            : Regex.IsMatch(clause, @"\bdoc(?:ument)?\b", RegexOptions.IgnoreCase) ? ["word", "wps writer", "wps office", "notepad"] : ["notepad"];
        return names.Select(_apps.Named).FirstOrDefault(a => a is not null);
    }

    /// <summary>
    /// "That is not on the screen", for a question about the world: the web is asked, and no page is needed in between.
    /// False when it is about this PC or this person.
    /// </summary>
    public bool LooksUp(Move.Answer answer)
    {
        var asked = answer.Clause ?? answer.Question;
        if (!_looksUp || _now is not { Kind: JobKind.Question } job || !WebWords.IsOfTheWorld(asked)) return false;
        job.IsOver = true;
        _jobs.Insert(_jobs.IndexOf(job) + 1, Job.Of(new Command.OpenUrl(Urls.WebSearch(asked.Trim().TrimEnd('?')), null), asked));
        _note = "Here is what the web says.";
        return true;
    }

    /// <summary>First the window that asks for a name, then the name, then Enter.</summary>
    private async Task<Move?> SaveAsync(Job job, Command.SaveAs save, ScreenState screen, CancellationToken ct)
    {
        const string Field = "file name";
        if (job.Steps.Count > 2) return null;
        if (job.Steps.Count == 2) return Do(new Step.Press(Enter));
        if (job.Steps.Count == 0) return _keymap.Find(screen.Window.Exe, "save_as") is { } keys ? Do(new Step.Press(keys)) : await ActAsync(job, screen, ct);
        screen = await LoadedAsync(screen, m => m.Called(Field).Count > 0, ct, 10);
        if (FieldEntry.FieldCalled(Field, screen.Controls) is not { } field) return new Move.Stuck("No window came up that asks for a name.");
        // With its folder in front the name says where, whatever folder that window shows.
        return Do(new Step.Type(save.In is { } place && (place is "it" or "here" ? _recall.MadeFolder : Folder(place)) is { } folder ? Path.Combine(folder, save.Name) : save.Name, field) { Replaces = true });
    }

    // Videos and music -----------------------------------------------------------------------

    /// <summary>The page of one video, which has keys for the next one.</summary>
    private static bool IsVideoSite(ScreenState screen) => AddressOf(screen) is { } at && at.Host.EndsWith("youtube.com", StringComparison.Ordinal);
    private static bool IsVideoPage(ScreenState screen) => IsVideoSite(screen) && AddressOf(screen)!.AbsolutePath is "/watch";

    /// <summary>"Next video", "another song". Null leaves it to the keys that every player knows.</summary>
    private Move? Turn(bool next, Job job, ScreenState screen)
    {
        var matcher = new Matcher(screen.Controls.Where(c => c.InPage || !_isBrowser), screen.Items);
        // Where videos are listed, "the last video" is the one at their end.
        if (!next && !IsVideoPage(screen) && Regex.IsMatch(job.Clause, @"\blast\b", RegexOptions.IgnoreCase) && matcher.Videos() is { Count: > 1 } listed) return Click(listed.OrderBy(v => v.Bounds.Y).ThenBy(v => v.Bounds.X).Last(), job);
        if (matcher.Called(next ? "next" : "previous") is [var button, ..]) return Click(button, job);
        if (IsVideoPage(screen) && screen.Focused is not { IsField: true }) return Do(new Step.Press(new KeyCombo(false, false, true, false, next ? "n" : "p")));
        if (_desktop.HasPlayer) return null;
        return next && matcher.Videos() is [var video, ..] ? Click(video, job) : Plainly("Nothing is playing.");
    }

    /// <summary>"Play", "play the video" while nothing plays: its button, or the first video there is.</summary>
    private Move? Start(Job job, ScreenState screen)
    {
        var matcher = new Matcher(screen.Controls.Where(c => c.InPage || !_isBrowser), screen.Items);
        if (matcher.Called("play") is [var button, ..]) return Click(button, job);
        if (matcher.Called("pause") is [_, ..]) { _note = "It is playing already."; return null; }
        if (UnderMouse(screen) is { InPage: true, Role: "link" } pointed && matcher.Videos().Contains(pointed)) return Click(pointed, job);
        if (matcher.Videos() is [var video, ..]) return Click(video, job);
        if (!_isBrowser && BySaying(job, matcher, screen) is Move.Do named) return named;
        // On the site of a player its own music is meant.
        var isPlayer = Lexicon.All.SelectMany(l => l.Topics).Any(t => t.Name == "music" && IsHere(t, screen));
        return !isPlayer && Regex.IsMatch(job.Clause, @"\b(?:music|song|songs)\b", RegexOptions.IgnoreCase) ? OnYouTube(job, "music", screen) : Plainly("Nothing is playing. Say \u201Cplay\u201D and a name.");
    }

    /// <summary>"Play Last Christmas": what is in sight, else the first one YouTube finds.</summary>
    private Move? Listen(Job job, Command.Play play, ScreenState screen)
    {
        var matcher = new Matcher(screen.Controls.Where(c => c.InPage || !_isBrowser), screen.Items);
        // The playlist is open, or the player has looked for the song: now it only has to play.
        if (job.Steps.LastOrDefault() is Step.Click or Step.Type && !_isBrowser)
        {
            if (job.Steps[^1] is Step.Click && _desktop.IsPlaying) return null;
            var called = OfAKind.Replace(play.What, "");
            if (matcher.Called($"play {called}").Where(c => c.Role == "button").ToList() is [var plays, ..]) return Click(plays, job);
            if (job.Steps[^1] is Step.Click) return matcher.Called("play").Where(c => c.Role == "button").ToList() is [var start] ? Click(start, job) : null;
            if ((matcher.Titled(called) ?? matcher.OnlyOne(called)) is { IsField: false } song) return Click(song, job, opens: true);
            _note = $"I searched for \u201C{Text.OneLine(play.What, 60)}\u201D. Say \u201Cplay the first one\u201D.";
            return null;
        }
        if (!play.IsSought && matcher.Titled(job.Clause) is { } own) return Click(own, job);
        if (play.IsAnything)
        {
            // What was paused goes on.
            if (_desktop.HasPlayer && !_desktop.IsPlaying) { job.IsOver = true; return Do(new Step.Media(MediaAct.Play, 0)); }
            if (play.What == "video" && matcher.Videos() is [var some, ..]) return Click(some, job);
        }
        // "The Rainy Sunday playlist" is called "Rainy Sunday" in the list of a music app. On the web an album is another thing than its song.
        var title = _isBrowser ? play.What : OfAKind.Replace(play.What, "");
        var words = Text.Words(title).Where(w => !Lexicon.IsSmall(w)).ToList();
        // "Last Christmas song": the title hardly says that it is one.
        if (words.Where(w => w is not ("song" or "songs" or "video" or "videos" or "music" or "movie" or "film")).ToList() is { Count: > 0 } telling) words = telling;
        bool Says(string label) => Text.Words(label) is var said && words.All(w => said.Any(l => Matcher.Closeness(w, l) >= 0.95));
        if (!play.IsAnything && words.Count > 0)
        {
            // It is that very video.
            if (!play.IsSought && IsVideoPage(screen) && Says(screen.Window.Title))
            {
                job.IsOver = true;
                if (_desktop.HasPlayer && !_desktop.IsPlaying) return Do(new Step.Media(MediaAct.Play, 0));
                if (_desktop.IsPlaying || matcher.Called("pause").Count > 0) { _note = "It is playing already."; return null; }
            }
            if (matcher.Videos().FirstOrDefault(v => Says(v.Label)) is { } seen) return Click(seen, job);
            // An album in Spotify, a film in a folder.
            if (!_isBrowser && (matcher.Titled(title) ?? (matcher.OnlyOne(title) is { } only && Says(only.Label) ? only : null)) is { } here) return Click(here, job, opens: true);
        }
        if (!_isBrowser && Players.Contains(Path.GetFileNameWithoutExtension(screen.Window.Exe).ToLowerInvariant()) && SearchField(screen) is { } field && !job.HasWritten) return Write(job, play.What, field, true);
        // Not two of them at once.
        if (_desktop.IsPlaying && job.Steps.Count == 0 && !StaysOn(YouTube + "/results", screen)) return Do(new Step.Media(MediaAct.Pause, 0));
        return OnYouTube(job, play.What, screen);
    }

    private static readonly Regex OfAKind = new("^(?:playlist|album|podcast|station) (?:called |named )?|(?<=\\S) (?:playlist|album|podcast|station)$", RegexOptions.IgnoreCase);
    private static readonly HashSet<string> Players = ["spotify", "applemusic", "music.ui", "itunes", "deezer", "tidal", "amazon music"];

    private Move.Do OnYouTube(Job job, string what, ScreenState screen)
    {
        _jobs.Insert(_jobs.IndexOf(job) + 1, Job.Read("click the first video"));
        job.IsOver = true;
        return Page(Urls.SearchAt(YouTube, what)!, null, screen);
    }

    /// <summary>The button comes up some seconds after the advertisement began.</summary>
    private async Task<Move> SkipAdAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        static Element? Button(ScreenState on) => on.Controls.FirstOrDefault(c => c is { InPage: true, Enabled: true, Role: "button" or "link" } && Text.Words(c.Label) is ["skip"] or ["skip", "ad" or "ads" or "advert" or "advertisement" or "in", ..]);
        for (var i = 0; i < 16 && Button(screen) is null && IsVideoPage(screen); i++)
        {
            await Task.Delay(500, ct);
            if (_desktop.FrontWindow() is { } window) screen = _desktop.Read(window);
        }
        // Such a button takes only a click of the mouse itself.
        return Button(screen) is { } skip ? Do(new Step.Click(skip) { ByMouse = true }) : Plainly("I see nothing to skip.");
    }

    /// <summary>
    /// "Open YouTube in the first tab and Instagram in the second" after "open two tabs": into the empty ones that
    /// wait for it. A tab with a page in it is used only when that one tab was asked for.
    /// </summary>
    private Move? InTab(Command.OpenUrl url, int nth, ScreenState screen)
    {
        var name = url.Browser ?? BrowserInUse(_desktop, screen.Window);
        bool Fits(WindowInfo w) => Urls.BrowserOf(w.Exe) is { } own && (name is null || own == name);
        if ((Fits(screen.Window) ? screen.Window : _desktop.Windows().FirstOrDefault(Fits)) is not { } window) return null;
        var tabs = (window.Handle == screen.Window.Handle ? screen : _desktop.Read(window)).Items.Where(i => i is { Role: "tab", InPage: false }).ToList();
        var there = tabs.ElementAtOrDefault(nth - 1);
        var tab = there is not null && Urls.IsEmptyTab(there.Label) ? there : tabs.FirstOrDefault(t => Urls.IsEmptyTab(t.Label)) ?? (url.IsAlone ? there : null);
        return tab is null ? null : Do(new Step.OpenUrl(url.Url, name) { At = tab, In = window });
    }

    /// <summary>Which window or windows "close all …" is about. Tabs are the browser's, also when something else is in front.</summary>
    private Move CloseAll(Command.CloseAll all, WindowInfo front)
    {
        var windows = _desktop.Windows();
        if (front.Handle != 0 && windows.All(w => w.Handle != front.Handle)) windows = [front, .. windows];
        var tabs = all.Tabs;
        // "Close them all" in an app without tabs is about the app.
        if (all.IsThem && !HasTabs(front)) return Do(new Step.CloseWindow(front.AppName));
        // "Close all YouTube tabs" is about pages, "close all Chrome tabs" about a browser.
        var (app, about) = (all.App, all.About);
        if (about is not null && windows.Any(w => IsApp(w, about))) (app, about) = (about, null);
        if (tabs)
        {
            var one = app is null ? HasTabs(front) ? front : windows.FirstOrDefault(w => _keymap.IsBrowser(w.Exe)) : IsApp(front, app) ? front : windows.FirstOrDefault(w => IsApp(w, app));
            // One that was put away has tabs all the same.
            one ??= BrowserInUse(_desktop, front) is { } used && (app is null || Text.HasPhrase(used, app) || Text.HasPhrase(app, used)) ? _desktop.WindowOf(used) : null;
            if (one is null) return Plainly(app is null ? "No tabs are open." : $"I see no {app} window.");
            return Do(new Step.CloseTabs(one) { About = about, ButThis = all.ButThis, Except = all.Except });
        }
        var those = windows.Where(w => (app is null || IsApp(w, app)) && (about is null || IsAbout(w, about)) && !(all.ButThis && w.Handle == front.Handle) && !(all.Except is { } kept && IsAbout(w, kept))).ToList();
        if (those.Count == 0) return Plainly((about ?? app) is { } named ? $"I see no {named} window." : windows.Count == 0 ? "Nothing is open." : "No other window is open.");
        return Do(new Step.CloseWindows(those));
    }

    private bool HasTabs(WindowInfo window) => _keymap.IsBrowser(window.Exe) || Path.GetFileNameWithoutExtension(window.Exe).ToLowerInvariant() is "explorer" or "notepad" or "windowsterminal";
    private static bool IsApp(WindowInfo window, string name) =>
        Text.HasPhrase(window.AppName, name) || Text.HasPhrase(name, window.AppName) || Text.Normalized(Path.GetFileNameWithoutExtension(window.Exe)) == Text.Normalized(name);

    private static readonly Regex ToFull = new(@"^(?:full ?screen|vollbild|plein écran|pantalla completa|schermo intero|volledig scherm|pełny ekran|tela inteira|pilnekrāna|全画面|全屏|전체 ?화면)", RegexOptions.IgnoreCase);

    /// <summary>The video fills the screen where the page has a button for that, and the window everywhere else.</summary>
    private static Move FullScreen(bool on, ScreenState screen)
    {
        // Browsers let a page fill the screen only after a click of the mouse itself.
        if (on) return Do(screen.Controls.FirstOrDefault(c => c is { InPage: true, Enabled: true, Role: "button" } && ToFull.IsMatch(c.Label)) is { } button ? new Step.Click(button) { ByMouse = true } : new Step.Place(WindowPlace.Maximize));
        return Do(new Step.Press(new KeyCombo(false, false, false, false, "escape")));
    }

    /// <summary>A place of Windows goes before an app that is only called something like it: "my computer" is no "Computer Management".</summary>
    private Move? Open(string name) =>
        _apps.Named(name) is null && WindowsPlaces.Find(name) is { } place ? Do(new Step.OpenApp(place)) : _apps.Resolve(name) is AppMatch.Found found ? Do(new Step.OpenApp(found.App)) : null;

    private static bool IsAbout(WindowInfo window, string name) =>
        Text.HasPhrase(window.AppName, name) || Text.HasPhrase(window.Title, name) || Text.HasPhrase(name, window.AppName);

    private Element? UnderMouse(ScreenState screen)
    {
        var (x, y) = _desktop.Pointer();
        return screen.Controls.Where(c => c.Enabled && c.Label.Length > 0 && c.Bounds.Contains(x, y)).MinBy(c => (long)c.Bounds.Width * c.Bounds.Height);
    }

    /// <summary>"Where is Save", "circle Copy and Paste": shown, never touched.</summary>
    private async Task<Move> PointAsync(string target, ScreenState screen, CancellationToken ct)
    {
        var found = new List<Element>();
        var matcher = new Matcher(screen.Items, screen.Items);
        var names = matcher.Called(target).Count > 0 ? [target] : Listed(target);
        foreach (var name in names.Where(n => n.Trim().Length > 0))
        {
            var called = matcher.Called(name);
            if (called.Count > 0) found.AddRange(called.Take(4));
            else if ((matcher.Nth(name) ?? matcher.OnlyOne(name)) is { } one) found.Add(one);
            else if (await PickAsync(new Matcher(screen.Controls, screen.Items), name, _ => true, ct) is { P: >= Likely } pick) found.Add(pick.Element);
            else if (InSight.Find(await _desktop.ReadPictureAsync(screen.Window), name, !_isBrowser) is { Count: > 0 } lines) found.AddRange(lines.Take(4).Select(Written));
        }
        return found.Count == 0 ? new Move.Stuck($"I don't see \u201C{target}\u201D in {screen.Window.AppName}.") : Do(new Step.Point(found[0]) { Others = [.. found.Skip(1)] });
    }

    private static string[] Listed(string names) => Regex.Split(names, @"\s*,\s*(?:and )?|\s+and\s+", RegexOptions.IgnoreCase);

    private static Element Written(TextLine line) => new("text", line.Text) { Bounds = line.Bounds };

    private static Move ClickOn(Box place, string name) => Do(new Step.ClickPoint(place.CenterX, place.CenterY, name));

    private static readonly HashSet<string> ChatApps = ["discord", "slack", "ms-teams", "teams", "whatsapp", "whatsapp.root", "telegram", "signal"];
    private static bool IsChatApp(WindowInfo window) => ChatApps.Contains(Path.GetFileNameWithoutExtension(window.Exe).ToLowerInvariant());
    private readonly HashSet<nint> _chats = [];

    /// <summary>To where the people are: the direct messages of this app, or a chat app that is open behind the one in front.</summary>
    private Move? ToChats(Job job, string who, List<Element> usable, ScreenState screen)
    {
        if (IsChatApp(screen.Window) && !job.HasOpenedAbout && ChatsEntry(usable) is { } entry)
        {
            job.HasOpenedAbout = true;
            job.Aside++;
            return Do(new Step.Click(entry));
        }
        // From one chat app to the next only when the first was not the one in front to begin with.
        if (IsChatApp(screen.Window) && !_chats.Contains(screen.Window.Handle)) return null;
        // The one that shows them already, then the one of the last chat, then what is open, then what is minimised.
        var open = _desktop.Windows().Concat(new[] { "Discord", "Slack", "WhatsApp", "Microsoft Teams", "Telegram", "Signal" }.Select(_desktop.WindowOf).OfType<WindowInfo>())
            .Where(w => IsChatApp(w) && w.Handle != screen.Window.Handle && !_chats.Contains(w.Handle)).ToList();
        var name = Text.Words(who);
        var next = open.FirstOrDefault(w => name.Count > 0 && Text.Words(w.Title) is var title && name.All(title.Contains))
            ?? open.FirstOrDefault(w => w.AppName == _recall.ChatApp) ?? open.FirstOrDefault();
        if (next is null) return null;
        _chats.Add(next.Handle);
        job.HasOpenedAbout = false;
        return ToWindow(next);
    }

    /// <summary>The icon that leads to the direct messages. A wide one of that name is the heading over them, which folds them away.</summary>
    private static Element? ChatsEntry(List<Element> usable) => usable.Where(e => e is { Enabled: true, InPage: true, Selected: false }
        && e.Bounds.Width <= e.Bounds.Height * 1.6 && Text.Normalized(e.Label) is "direct messages" or "dms").MinBy(e => e.Bounds.X);

    /// <summary>"Message Alex": opens the chat and writes nothing. When several people may be meant, they are shown.</summary>
    private async Task<Move> ChatAsync(Job job, string who, List<Element> usable, ScreenState screen)
    {
        // Somebody's name in an editor is no chat, when there is an app for those.
        if (!IsChatApp(screen.Window) && !_isBrowser && ToChats(job, who, usable, screen) is { } there) return there;
        var people = InSight.People(usable.Where(e => e.Enabled && (e.InPage || !_isBrowser) && e.Role is not ("edit" or "document" or "text" or "menu item")), who);
        // On a server the names are those of its members, one's own too. The chats are a click away.
        if (!people.Any(InSight.IsChat) && usable.Any(e => e.InPage && InSight.IsChannel(e)) && ToChats(job, who, usable, screen) is { } back) return back;
        var isRead = people.Count > 0;
        // In an app that was only looked into on the way, a name in the picture is as likely the writer of some message.
        if (!isRead && !_chats.Contains(screen.Window.Handle)) people = InSight.People(InSight.Names(await _desktop.ReadPictureAsync(screen.Window)).Select(Written), who);
        if (people.Count == 0 && ToChats(job, who, usable, screen) is { } way) return way;
        job.IsOver = true;
        if (people.Count == 1 && IsChatApp(screen.Window)) _recall.ChatApp = screen.Window.AppName;
        return people switch
        {
            [] => new Move.Stuck($"I don't see a chat with \u201C{Text.OneLine(who, 60)}\u201D in {screen.Window.AppName}."),
            [var one] => isRead ? Click(one, job) : ClickOn(one.Bounds, one.Label),
            _ => Do(new Step.Point(people[0]) { Others = [.. people.Skip(1).Take(5)] }),
        };
    }

    // Questions and sums ------------------------------------------------------------------

    private async Task<Move> AnswerAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        // About a page that this request opened: not before it is filled.
        var seen = -1;
        if (HasOpenedPage) await LoadedAsync(screen, m => m.Count > 25 && m.Count == seen || (seen = m.Count) < 0, ct, 10);
        return Answer(job, screen);
    }

    private Move Answer(Job job, ScreenState screen) => SiteOf(job, screen) is { } site ? Page(site, null, screen) : Implied(job, screen) is { } app ? Do(new Step.OpenApp(app)) : new Move.Answer(_jobs.Count == 1 ? job.Clause : $"{job.Clause} (said after: {_goal})") { Clause = job.Clause };

    private Move? Calculate(Job job, ScreenState screen)
    {
        var keys = job.Words!;
        if (!IsCalculator(screen) || Arithmetic.FromLeftToRight(keys) is not { } typed) return Arithmetic.Solve(keys) is { } result ? new Move.Known(result) : null;
        // What stands in the display from before is no part of this sum.
        if (job.Steps.Count == 0) return Do(new Step.Press(new KeyCombo(false, false, false, false, "escape")));
        if (!job.HasWritten) return Write(job, typed, null);
        if (Shown(screen) is { } shown) _note = $"{keys.TrimEnd('=')} = {shown}";
        return null;
    }

    private Move? GoOn(Job job, string keys, ScreenState screen)
    {
        if (!job.HasWritten) return Write(job, keys, null);
        if (Shown(screen) is { } shown) _note = $"That makes {shown}.";
        return null;
    }

    private static bool IsCalculator(ScreenState screen) => screen.Window.AppName.Contains("Calculator", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Display is 84" is what the calculator tells a screen reader.</summary>
    private static string? Shown(ScreenState screen) =>
        screen.Items.Select(i => Regex.Match(i.Label, "^Display is (.+)$")).FirstOrDefault(m => m.Success)?.Groups[1].Value;

    // Switches and fields -----------------------------------------------------------------

    private async Task<Move?> SwitchAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        var wanted = job.Switch!;
        // Bluetooth and Wi-Fi Windows switches by itself, with no window to open and read.
        if (job.Steps.Any(s => s is Step.Radio)) return null;
        if (job.Steps.Count == 0 && WindowsPlaces.RadioOf(wanted.Name) is { } radio && _desktop.CanSwitch(radio) && wanted.Find(screen.Controls) is null) return Do(new Step.Radio(radio, wanted.On));
        var clicked = job.Steps.Any(s => s is Step.Click { Element.IsSwitch: true });
        // "Open the settings for Bluetooth and turn it off": the only one of that page.
        if (wanted.Name is "it" or "that" or "this" && (job.Steps.OfType<Step.Click>().LastOrDefault()?.Element.Label ?? (screen.Controls.Where(c => c is { IsSwitch: true, Enabled: true }).Take(2).ToList() is [var single] ? single.Label : null)) is { } itsName) wanted = wanted with { Name = itsName };
        if ((wanted.Find(screen.Controls) ?? OnThisPage(job, wanted, screen)) is { } found)
        {
            if (Text.Words(found.Label).Contains("unavailable")) return Plainly($"\u201C{wanted.Name}\u201D is not available here.");
            var on = wanted.Means(found);
            if (found.On == on)
            {
                if (!clicked) _note = $"{found.Label} is already {(on ? "on" : "off")}.";
                return null;
            }
            // A second click would be a guess.
            return clicked ? new Move.Stuck($"I clicked {found.Label}, but it did not switch.") : Do(new Step.Click(found));
        }
        if (wanted.Choice is { } choice && SwitchTo.ListOfModes(screen.Controls) is { } modes) return ChooseMode(job, choice, modes, screen);
        if (clicked || job.Clicks > 2) return clicked ? null : new Move.Stuck($"I see no switch for \u201C{wanted.Name}\u201D.");
        // Bluetooth, night light and the like are in the settings of Windows, wherever the person is now.
        if (job.Steps.Count == 0 && new Matcher(screen.Controls, screen.Items).Called(wanted.Name).Count == 0 && WindowsPlaces.PageWithSwitch(wanted.Name) is { } page) return Do(new Step.OpenApp(page));
        // The page that has the switch often has its name.
        if (job.Clicks == 0 && new Matcher(screen.Controls.Where(c => !c.IsField), screen.Items).Called(wanted.Name) is [var way]) return Click(way, job);
        return await ActAsync(job, screen, ct);
    }

    /// <summary>Open the list and click the mode. A closed list shows only the mode that is on.</summary>
    private Move? ChooseMode(Job job, string choice, Element modes, ScreenState screen)
    {
        bool IsChoice(Element e) => e.Role == "list item" && Text.Normalized(e.Label) == choice;
        var clicks = job.Steps.OfType<Step.Click>().Select(c => c.Element).ToList();
        if (clicks.Any(IsChoice)) return null;
        var there = screen.Items.Where(IsChoice).ToList();
        if (clicks.Any(c => c.Role == "combo box")) return there is [var item, ..] ? Do(new Step.Click(item)) : new Move.Stuck($"\u201C{modes.Label}\u201D has no \u201C{choice}\u201D.");
        if (Text.Normalized(modes.Value ?? "") != choice && !there.Any(i => modes.Bounds.Contains(i.Bounds.CenterX, i.Bounds.CenterY))) return Do(new Step.Click(modes));
        _note = $"{char.ToUpperInvariant(choice[0])}{choice[1..]} mode is already on.";
        return null;
    }

    /// <summary>"Notifications for Messages", on the page of Messages, is the switch for notifications.</summary>
    private static Element? OnThisPage(Job job, SwitchTo wanted, ScreenState screen)
    {
        foreach (var step in job.Steps.OfType<Step.Click>().Reverse())
        {
            var been = Text.Words(step.Element.Label);
            var rest = Text.Words(wanted.Name).Where(w => !Lexicon.IsSmall(w) && !been.Contains(w)).ToList();
            if (rest.Count > 0 && (wanted with { Name = string.Join(' ', rest) }).Find(screen.Controls) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// "My email is …", "delete the email": about a field of this window, if it has one that fits. Otherwise null,
    /// and the words mean something else.
    /// </summary>
    private Move? OfField(Job job, ScreenState screen)
    {
        if (job.Steps.Count > 0) return null;
        if (job.Named is { } entry)
        {
            var field = FieldEntry.FieldCalled(entry.Field, screen.Controls);
            // A password would stand there for all to read, and it is nothing to say aloud or to pass on.
            if (FieldWords.IsSecret(entry.Field) && (field is not null || job.Kind == JobKind.Write || entry.Text.Any(char.IsDigit) || Regex.IsMatch(job.Clause, @"\bis\b", RegexOptions.IgnoreCase)))
                return new Move.Known("Please type the password yourself. I never do that.");
            if (field is null && entry.IsTold) return new Move.Known($"I see no field for the {entry.Field} here.");
            if (field is null || Safety.IsSearchOrAddress(field) || screen.Controls.Any(c => !c.IsField && Text.Normalized(c.Label) == Text.Normalized(job.Clause))) return null;
            job.IsOver = true;
            return Write(job, entry.Text, field, FieldWords.IsShort(entry.Field));
        }
        return job.Clears is { } what ? Clear(job, what, screen) : null;
    }

    private Move? Clear(Job job, Clearing what, ScreenState screen)
    {
        // "Delete email" with a button of that name, or a mail in front, is about that.
        if (!what.IsField && screen.Controls.Any(c => c is { Enabled: true, IsField: false } && Text.Normalized(c.Label) is var label && (label == Text.Normalized(job.Clause) || label == $"{job.Verb} {Text.Normalized(what.Name)}"))) return null;
        var isMailHere = Lexicon.All.SelectMany(l => l.Topics).Any(t => t.Name == "mail" && IsHere(t, screen));
        if (!what.IsField && isMailHere && (FieldWords.IsMail(what.Name) || (!what.IsSure && _recall.Typed is null))) return null;
        // What a browser gives as the text of an empty field is not always empty; its value is.
        bool HasText(Element field) => field.IsPassword || !string.IsNullOrWhiteSpace(field.Value ?? _desktop.TextOf(field));

        if (what.Name.Length == 0)
        {
            var typed = _recall.Typed is { } last && last.App == screen.Window.AppName ? last : default((string Text, string? Field, string App)?);
            var here = typed?.Field is { } name ? screen.Controls.FirstOrDefault(c => c.IsField && c.Enabled && c.Label == name) : null;
            here ??= screen.Focused is { IsField: true, Enabled: true } focused ? focused : null;
            if (here is null && what.IsSure) here = MainField(screen, job);
            // Nothing is there to delete, and no button for it either.
            if (here is not null && !HasText(here) && !Safety.IsSearchOrAddress(here) && (what.IsSure || what.IsAll || IsPointing(job.Clause)) && !screen.Controls.Any(c => c is { Enabled: true, IsField: false } && Text.Words(c.Label) is [var own, ..] && Text.SameWord(own, job.Verb)))
            {
                job.IsOver = true;
                _note = "There is no text here.";
                return null;
            }
            // "Delete it" is about the row that is marked, unless something was typed just now.
            if (here is null || !HasText(here) || (typed is null && !what.IsSure && (!here.InPage || screen.Items.Any(i => i.Selected && i.Role is "list item" or "data item" or "tree item")))) return null;
            if (!what.IsAll && typed is { } just && _desktop.TextOf(here) is { } all && all.Trim() != just.Text.Trim())
            {
                job.IsOver = true;
                return EditWords.Has(all, just.Text.Trim()) ? Do(new Step.Edit(here, just.Text.Trim(), "") { Last = true }) : Do(new Step.Press(new KeyCombo(true, false, false, false, "z")));
            }
            // A whole text goes only when it is asked for in so many words.
            return !IsLine(here) && !what.IsAll && typed is null && !what.IsField ? null : Emptied(job, here);
        }

        if (!what.IsField && !what.IsSure && !FieldWords.IsName(what.Name)) return null;
        // "Clear the history" is not about the field "Search history".
        var fields = screen.Controls.Where(c => c is { Enabled: true, IsField: true } && (what.IsField || FieldWords.IsName(what.Name) || Text.Normalized(c.Label) == Text.Normalized(what.Name))).ToList();
        if (FieldEntry.FieldCalled(what.Name, fields.Where(HasText)) is { } full) return Emptied(job, full);
        if (FieldEntry.FieldCalled(what.Name, fields) is not { } bare || !(what.IsField || what.IsSure || (bare.InPage && FieldWords.IsShort(what.Name)))) return null;
        job.IsOver = true;
        _note = $"\u201C{Text.OneLine(bare.Label, 60)}\u201D is empty already.";
        return null;
    }

    private static Move.Do Emptied(Job job, Element field)
    {
        job.IsOver = true;
        return Do(new Step.Type("", field) { Replaces = true });
    }

    /// <summary>One line, and not a text of its own.</summary>
    private static bool IsLine(Element field) => field.Role != "document" && field.Bounds.Height <= 90 && field.Value?.Contains('\n') != true;

    private Move? Fill(Job job, ScreenState screen)
    {
        if (job.HasWritten) return null;
        var entry = job.Entries[0];
        if (FieldEntry.FieldCalled(entry.Field, screen.Controls) is { } field) return Write(job, entry.Text, field, FieldWords.IsShort(entry.Field) || job.Verb is "set" or "change" or "fill" || Safety.IsSearchOrAddress(field));
        // "Change Friday to Monday": no field, but a word of the text.
        if (TextField(screen, job) is { } main && EditWords.Has(_desktop.TextOf(main) ?? "", entry.Field)) return Edit(job, new Step.Edit(main, entry.Field, entry.Text));
        var problem = $"I don't see one field called \u201C{entry.Field}\u201D.";
        return _hasHelp ? new Move.Stuck(problem) : new Move.Ask(problem + " Which one is it?");
    }

    /// <summary>The field somebody writes in: the one with the keyboard, or the big one.</summary>
    private static Element? TextField(ScreenState screen, Job job) =>
        screen.Focused is { IsField: true, IsPassword: false } focused && !Safety.IsSearchOrAddress(focused) ? focused : MainField(screen, job);

    private static Move.Do Edit(Job job, Step.Edit step)
    {
        job.HasWritten = true;
        return Do(step);
    }

    private async Task<Move?> EditAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        if (job.HasWritten) return null;
        var edit = job.Edit!;
        if (TextField(screen, job) is not { } field) return await ActAsync(job, screen, ct);
        var text = _desktop.TextOf(field) ?? "";
        if (edit.Act is EditAct.Append or EditAct.Prepend)
        {
            // A field of one line has no second one.
            var space = field.Role == "document" || field.Bounds.Height > 60 ? "\n" : " ";
            var start = edit.Act == EditAct.Prepend;
            var words = text.Trim().Length == 0 ? edit.New : start ? edit.New + space : text.EndsWith('\n') || text.EndsWith('\r') ? edit.New : space + edit.New;
            return Edit(job, new Step.Edit(field, "", words) { AtStart = start });
        }
        var old = edit.IsPart ? EditWords.PartOf(text, edit.Old) : edit.Old;
        if (old is null) return Plainly("There is no text yet.");
        if (!edit.IsPart && !EditWords.Has(text, old))
            return edit.Act == EditAct.Swap && FieldEntry.FieldCalled(old, screen.Controls) is { } named ? Write(job, edit.New, named) : new Move.Stuck($"I don't see \u201C{Text.OneLine(old, 60)}\u201D in the text.");
        var step = new Step.Edit(field, old, edit.Act == EditAct.Swap ? edit.New : "") { Last = edit.IsPart ? edit.Old.StartsWith("last", StringComparison.Ordinal) : null };
        if (edit.Act == EditAct.Style) step = step with { Keys = new KeyCombo(true, false, false, false, edit.New[..1]) };
        return Edit(job, step);
    }

    /// <param name="anew">What was there before goes: nobody wants a second address behind the first.</param>
    private static Move.Do Write(Job job, string words, Element? field, bool anew = false)
    {
        job.HasWritten = true;
        // A field of one line has no room for a list.
        var text = Spoken.For(field, field is not null && IsLine(field) ? words.Replace("\n", ", ") : words);
        return Do(new Step.Type(text, field) { Replaces = !string.IsNullOrEmpty(field?.Value) && (anew || (text.Contains('@') && TakesOneAddress(field))) });
    }

    private static readonly KeyCombo Enter = new(false, false, false, false, "enter");

    // Searching ------------------------------------------------------------------------------

    private Move? Search(Job job, ScreenState screen)
    {
        if (job.HasWritten) return job.Steps[^1] is Step.Type ? Do(new Step.Press(Enter)) : null;
        // An editor, or nothing at all: whoever says "search" there means the web. "Find" is about the text.
        if (job.Steps.Count == 0 && job.About is null && job.Site is null && (screen.Window.Handle == 0 || job.Verb is "search" or "google" or "look" && NoSearch.Contains(Path.GetFileNameWithoutExtension(screen.Window.Exe).ToLowerInvariant())) && !(Text.Words(job.Words!) is ["the" or "my" or "our", ..] && Implied(job, screen) is not null))
        {
            job.IsOver = true;
            return Page(Urls.WebSearch(job.Words!), null, screen);
        }
        // "Search Spotify for jazz"
        if (job.Steps.Count == 0 && (job.About ?? job.Site) is { } place && !Lexicon.All.SelectMany(l => l.Topics).Any(t => t.Words.Matches(place) && (IsHere(t, screen) || t.Name == "mail" && UsesGmail)) && _apps.Named(place) is { } own && !IsAbout(screen.Window, own.Name)) return Do(new Step.OpenApp(own));
        // "Look up the flight confirmation email" means a mail there is; "search for email tips" does not.
        if ((job.About is not null || Text.Words(job.Words!) is ["the" or "my" or "our", ..]) && ToItsPlace(job, screen) is { } its) return its;
        if (job.Site is { } site && _apps.Named(site) is null && job.Steps.Count == 0 && !Text.HasPhrase(screen.Window.AppName, site))
        {
            job.HasWritten = job.IsOver = true;
            return Page(Urls.WebSearch($"{job.Words} {site}"), null, screen);
        }
        // "Find the wifi password" with that very row in the window.
        if (job.Verb == "find")
        {
            if (job.Clicks > 0 && screen.Focused is not { IsField: true }) return null;
            if (job.Clicks == 0 && new Matcher(screen.Controls.Where(c => !c.IsField), screen.Items).OnlyOne(job.Clause) is { } there) return Click(there, job);
        }
        if (SearchField(screen) is { } field) return Write(job, job.Words!, field, true);
        if (job.Steps.Count > 0) return Write(job, job.Words!, screen.Focused is { IsField: true } focused ? focused : null);
        // A magnifying glass that opens the field.
        if (screen.Controls.FirstOrDefault(c => c is { Enabled: true, Role: "button" or "menu item" or "tab" } && Safety.IsSearch(c) && Text.Words(c.Label).Count <= 3) is { } opener) return Click(opener, job);
        if (job.Verb is "google" or "look" || _keymap.IsBrowser(screen.Window.Exe))
        {
            job.IsOver = true;
            return Page(Urls.WebSearch(job.Words!), null, screen);
        }
        return _keymap.Find(screen.Window.Exe, "find") is { } keys ? Do(new Step.Press(keys)) : new Move.Ask($"I see no search field in {screen.Window.AppName}. Where should I search?");
    }

    private static Element? SearchField(ScreenState screen)
    {
        var fields = screen.Controls.Where(c => c is { Enabled: true, IsField: true }).ToList();
        return FieldEntry.FieldCalled("search", fields) ?? fields.FirstOrDefault(f => f.Focused && Safety.IsSearchOrAddress(f)) ?? fields.FirstOrDefault(Safety.IsSearchOrAddress);
    }

    /// <summary>Editors and terminals: "search for" is about the web there, and "find" about the text.</summary>
    private static readonly HashSet<string> NoSearch = ["code", "cursor", "windsurf", "devenv", "notepad", "notepad++", "windowsterminal", "cmd", "powershell", "pwsh", "calculatorapp", "applicationframehost", "winword", "excel", "powerpnt", "wps", "et", "wpp", "mspaint", "photos"];

    // Writing ---------------------------------------------------------------------------------

    private async Task<Move?> WriteAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        if (SiteOf(job, screen) is { } site) return Page(site, null, screen);
        if (job.Steps.Count == 0 && ToItsPlace(job, screen) is { } its) return its;
        // The page for a new mail that was just opened.
        if (job.Steps is [Step.OpenUrl] && job.HasMade)
        {
            bool HasCome(ScreenState now) => _keymap.IsBrowser(now.Window.Exe) && FieldEntry.FieldCalled("subject", now.Controls) is not null;
            for (var i = 0; i < 50 && !HasCome(screen); i++)
            {
                await Task.Delay(200, ct);
                if (_desktop.FrontWindow() is { } window) screen = _desktop.Read(window);
            }
            // Whatever is in front instead gets none of its words.
            if (!HasCome(screen)) return new Move.Stuck("The page for a new mail has not come up, so I wrote nothing.");
        }
        // "Put the glass kettle in my bag" is a button in a shop and nothing to type.
        if (job.WordsUnclear && job.Steps.Count == 0 && new Matcher(screen.Controls, screen.Items).Inside(job.Clause) is { } inside) { job.IsOver = true; return Click(inside, job); }
        if (job.WordsUnclear) job.Say(await WordsOfAsync(job.Clause, ct));
        var controls = screen.Controls.Where(c => c.Enabled).ToList();
        if (job is { IsForOne: true, Steps.Count: 0 } && Lexicon.All.SelectMany(l => l.Topics).Any(t => t.Name == "mail" && IsInFront(t, screen))) _jobs[_jobs.IndexOf(job)] = _now = job = job.AsMail();

        // The mail that is replied to, or the file that gets a new name.
        if (job.About is { } about && !job.HasOpenedAbout)
        {
            job.HasOpenedAbout = true;
            var rows = controls.Where(c => c.Role is "list item" or "data item" or "tree item" or "tab");
            if (new Matcher(rows, screen.Items).OnlyOne(about) is { Selected: false } row) return Click(row, job, opens: job.Verb != "rename");
            if (job.IsForOne && HasChat(screen) && InSight.People(controls.Where(c => (c.InPage || !_isBrowser) && c.Role is "link" or "list item" or "tree item"), about) is [{ Selected: false } them] && InSight.IsChat(them)) return Click(them, job);
        }
        // What is meant for Nadia goes to nobody else.
        if (job.IsForOne && !job.HasWritten && Text.Words(job.About).Where(w => !Lexicon.IsSmall(w)).ToList() is { Count: > 0 } person
            && !screen.Items.Where(i => i.Selected).Select(i => i.Label).Append(screen.Window.Title).Any(l => Text.Words(l) is var label && person.All(label.Contains))
            && job.Steps.OfType<Step.Click>().All(c => !Text.Words(c.Element.Label).Any(person.Contains))) return new Move.Stuck($"I don't see {job.About} in {screen.Window.AppName}, so I wrote nothing.");
        if (job.Maker is { } maker && !job.HasMade)
        {
            job.HasMade = true;
            if (MakerIn(controls, job, maker) is { } button) return Click(button, job);
            if (job.NewThing is { } thing && ByMenuOrKeys($"new {thing}", screen.Window) is { } made) return Do(made);
            if (maker == "rename" && ByMenuOrKeys("rename", screen.Window) is { } renaming) return Do(renaming);
            // Without a new mail its words would go into whatever has the keyboard.
            if (maker == "new" && FieldEntry.FieldCalled("subject", controls) is null && FieldEntry.FieldCalled("to", controls) is null && Lexicon.All.SelectMany(l => l.Topics).Any(t => t.Name == "mail" && t.Words.Matches(job.Clause)))
                return _keymap.Find(screen.Window.Exe, "new_message") is { } keys ? Do(new Step.Press(keys)) : new Move.Stuck($"I see no way to begin a mail in {screen.Window.AppName}.");
            if (maker == "forward") return new Move.Stuck($"I see no \u201CForward\u201D in {screen.Window.AppName}.");
            if (maker == "rename") return Do(new Step.Press(new KeyCombo(false, false, false, false, "f2")));
        }

        var used = job.Steps.OfType<Step.Type>().ToList();
        List<FieldEntry> entries = [.. job.Entries];
        // A day that has no field of its own stays in the title.
        var isDated = job.When.Count > 0 && job.When.All(w => w.Field == "end" || WhenWords.FieldFor(w, controls) is not null);
        if ((isDated ? job.Title : job.WholeTitle ?? job.Title) is { } title) entries.AddRange([new(title, "title"), new(title, "name"), new(title, "subject")]);
        foreach (var entry in entries)
        {
            var field = FieldEntry.FieldCalled(entry.Field, controls);
            if (used.Any(t => t.Text == entry.Text || t.Text == Spoken.For(t.Into, entry.Text))) continue;
            if (field is not null) return Do(new Step.Type(Spoken.For(field, entry.Text), field));
        }
        foreach (var when in job.When)
        {
            if (WhenWords.FieldFor(when, controls) is not { } field || used.Any(t => t.Into?.Label == field.Label)) continue;
            return Do(new Step.Type(WhenWords.Written(when, field, DateTime.Now), field) { Replaces = !string.IsNullOrEmpty(field.Value) });
        }
        // A calendar without a form that can be read: better nothing than "Done".
        if (job.When.Count > 0 && used.Count == 0) return job.Steps.Count > 0 ? new Move.Stuck("I see no fields for the title and the day.") : await ActAsync(job, screen, ct);
        if (isDated) return null;
        // Without a field of its own the title is the first line.
        var words = job.Words;
        if ((job.WholeTitle ?? job.Title) is { } first && !used.Any(t => t.Text == first)) words = words is null ? first : $"{first}\n{words}";
        if (words is null) return job.Steps.Count > 0 ? null : await ActAsync(job, screen, ct);
        if (job.HasWritten)
        {
            if (job.Sends && job.Steps[^1] is Step.Type) return new Matcher(controls, screen.Items).Called("send").Where(c => c.Role is "button" or "split button").ToList() is [var send] ? Click(send, job) : Do(new Step.Press(Enter));
            return job.EndsWithEnter && job.Steps[^1] is Step.Type ? Do(new Step.Press(Enter)) : null;
        }

        // The field that got the subject is not the one for the message.
        var target = ForAddress(words, screen) ?? controls.FirstOrDefault(c => c is { Focused: true, IsField: true } && !used.Any(t => t.Into?.Label == c.Label)) ?? MainField(screen, job);
        if (target is null && controls.Where(c => c is { IsField: true, IsPassword: false }).ToList() is { Count: > 0 } fields
            && await PickAsync(new Matcher(fields, screen.Items), job.Clause, _ => true, ct) is { P: >= Sure } pick) target = pick.Element;
        if (target is null && job.Verb is "reply" or "answer" or "respond") return new Move.Stuck("I see nothing here to reply to.");
        return target is null && job.Steps.Count == 0 ? new Move.Ask($"Where should I type \u201C{Text.OneLine(words, 60)}\u201D?") : Write(job, words, target);
    }

    /// <summary>The words to type, when the request has them but not in a way the rules know.</summary>
    private async Task<string?> WordsOfAsync(string clause, CancellationToken ct)
    {
        var reply = await _model.GenerateAsync(Prompts.WordsToType, $"Request: {Text.OneLine(clause, 300)}\nTyped:", 40, null, ct);
        var said = Text.Unquoted(reply.Split('\n')[0]).TrimEnd('.');
        // It may only point: words that the person did not say are never typed.
        // "Write a mail" has none.
        if (Text.Normalized(said) == Text.Normalized(clause)) return null;
        var at = said.Length == 0 ? -1 : clause.IndexOf(said, StringComparison.OrdinalIgnoreCase);
        return at < 0 ? null : clause.Substring(at, said.Length);
    }

    /// <summary>The field that is there to be written in: the only one, or the big one.</summary>
    private static Element? MainField(ScreenState screen, Job job)
    {
        var used = job.Steps.OfType<Step.Type>().Select(t => t.Into?.Label).ToHashSet();
        var fields = screen.Controls.Where(c => c is { Enabled: true, IsField: true, IsPassword: false } && !Safety.IsSearchOrAddress(c) && !used.Contains(c.Label)).ToList();
        if (fields.Count == 1) return fields[0];
        return fields.Where(f => f.Role == "document" || f.Bounds.Height > 80).MaxBy(f => (long)f.Bounds.Width * f.Bounds.Height);
    }

    /// <summary>"Your email" holds one address; "To" may hold more.</summary>
    private static bool TakesOneAddress(Element field) => IsLine(field) && Spoken.IsForMail(field) && Text.Words(field.Label).Any(w => w is "email" or "mail");

    /// <summary>An address on its own belongs into the field for one, and not into the name that has the keyboard.</summary>
    private static Element? ForAddress(string words, ScreenState screen) =>
        screen.Focused is { Role: "document" } || Spoken.IsForMail(screen.Focused) || Spoken.Address(words, true) is null ? null
            : screen.Controls.Where(c => c is { Enabled: true, IsField: true } && Spoken.IsForMail(c) && !Safety.IsSearchOrAddress(c)).Take(2).ToList() is [var one] ? one : null;

    /// <summary>"New mail" for a mail, "Add a task" for a line on a list.</summary>
    private static Element? MakerIn(List<Element> controls, Job job, string maker)
    {
        if (maker is "reply" or "rename" or "forward") return new Matcher(controls, controls).Called(maker) is [var exact, ..] ? exact : null;
        var said = Text.Words(job.Clause);
        var makers = controls.Where(c => Text.Words(c.Label) is { Count: >= 1 and <= 5 } label && Lexicon.IsMaker(label[0]) && (!c.IsField || job.EndsWithEnter)).ToList();
        var fitting = makers.Where(m => Text.Words(m.Label).Skip(1).Where(w => !Lexicon.IsSmall(w)).ToList() is { Count: > 0 } rest
            && rest.All(r => said.Any(s => Matcher.Closeness(s, r) >= 0.6))).ToList();
        return fitting.FirstOrDefault() ?? (makers.Count == 1 ? makers[0] : null);
    }

    // Acting on something in the window -----------------------------------------------------------

    private static readonly HashSet<string> JustClick = ["click", "tap", "press", "hit", "push", "select", "choose", "pick"];

    private static Move.Do Click(Element element, Job job, double? p = null, bool? opens = null) =>
        Do(new Step.Click(element) { Opens = opens ?? (element.Role is "list item" or "data item" or "tree item" && !JustClick.Contains(job.Verb)) }) with
        {
            P = p, Question = p < Sure ? $"Did you mean \u201C{element.ShownName}\u201D?" : null,
        };

    private async Task<Move?> ActAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        if (job.Clicks > 0) return await FollowAsync(job, screen, ct);
        if (job.Steps.LastOrDefault() is Step.OpenApp && LeftOver(job, screen).All(w => w == "inbox")) return null;
        if (Matcher.IsAboutVideos(job.Clause) && (HasOpenedPage || IsVideoSite(screen)))
        {
            // There already, or the page is and has none in view.
            var (isFull, least) = (Grown(), Math.Max(1, Wanted.Of(job.Clause).Nth ?? 1));
            screen = await LoadedAsync(screen, m => m.Videos().Count >= least || isFull(m), ct, job.Looks > 0 ? 4 : HasOpenedPage ? 40 : 8, 200);
            // What lies on the desktop is no video, however late the browser is.
            if (HasOpenedPage && !_keymap.IsBrowser(screen.Window.Exe)) return new Move.Stuck("The page has not come up.");
            // An advertisement can fill the first screen.
            if (job.Looks < Scrolls && _keymap.IsBrowser(screen.Window.Exe) && new Matcher(screen.Controls, screen.Items).Videos().Count < least)
            {
                job.Looks++;
                return Do(new Step.Scroll(Direction.Down, job.Looks == 1 ? 1 : 2) { Seeks = true });
            }
        }

        else if (HasOpenedPage && _isBrowser && job is { Looks: 0, Steps.Count: 0 })
        {
            // What is called that may come a moment after the rest of the page.
            var isFull = Grown();
            screen = await LoadedAsync(screen, m => m.Called(job.Clause).Count > 0 || m.Nth(job.Clause) is not null || isFull(m), ct, 20, 200);
        }

        if (AsLines(job, screen) is { } added)
        {
            var from = _jobs.IndexOf(job);
            _jobs.RemoveAt(from);
            _jobs.InsertRange(from, added);
            return await NextAsync(screen, ct);
        }
        // "Add the meeting that Stefan wrote about": what that is stands in some mail, and has to be read first.
        if (!Lexicon.IsReaching(job.Verb) && ToldElsewhere.IsMatch(job.Clause)) return new Move.Stuck("For that somebody has to read what was written first, and I only do what you say.");
        // "Open my calendar", and it is open behind this window.
        if (job.Steps.Count == 0 && Lexicon.IsReaching(job.Verb) && !JustClick.Contains(job.Verb) && Wanted.Of(job.Clause) is { Nth: null, Words.Count: > 0 } app && new Matcher(screen.Controls, screen.Items).Called(job.Clause).Count == 0
            && !IsAbout(screen.Window, app.Name) && _desktop.Windows().FirstOrDefault(w => w.Handle != screen.Window.Handle && Text.HasPhrase(w.AppName, app.Name)) is { } behind) { job.IsOver = true; return ToWindow(behind); }

        // The tab of a site that was opened for this says its name too, and has nothing to do with the rest.
        var cameHere = job.Steps.Any(s => s is Step.OpenUrl);
        var usable = screen.Controls.Where(c => !_refused.Contains(new Step.Click(c).Done) && !IsMenuOfBrowser(c, job, screen.Window) && !(cameHere && c is { Role: "tab", InPage: false })).ToList();
        var matcher = new Matcher(usable, screen.Items);
        // "The email about the invoice" is no file that happens to be called invoice.
        if (job.Steps.Count == 0 && !matcher.Called(job.Clause).Any(e => Text.Normalized(e.Label) == Text.Normalized(Wanted.NameIn(job.Clause))))
        {
            if (Named(job.Clause, screen) is { } itsApp) return Do(new Step.OpenApp(itsApp));
            if (SiteOf(job, screen) is { } itsSite) return Page(itsSite, null, screen);
            if (ToItsPlace(job, screen) is { } implied) return implied;
        }
        // "Pause Spotify", now that Spotify is in front.
        if (job.Steps is [Step.OpenApp went] && _apps.Named(string.Join(' ', Text.Words(job.Clause).Skip(1))) == went.App && matcher.Called(job.Verb) is [var own, ..]) return Click(own, job);
        // "Show me the downloads" opens them, but nobody wants several things pressed by "show me seven and eight".
        if (Regex.Match(job.Clause, "^show me (?<names>.+)$", RegexOptions.IgnoreCase) is { Success: true } shown && Listed(shown.Groups["names"].Value) is { Length: > 1 } several
            && matcher.Called(shown.Groups["names"].Value).Count == 0 && several.All(n => matcher.Called(n).Count > 0)) return await PointAsync(shown.Groups["names"].Value, screen, ct);
        // The first result of a web search may lie below a map and a few pictures.
        if (Matcher.IsAboutResults(job.Clause) && screen.Partial && job.Looks < Scrolls && _keymap.IsBrowser(screen.Window.Exe) && Regex.Replace(screen.Window.Title, " - Google Chrome$", "").Contains("Google", StringComparison.Ordinal) && matcher.Results().Count == 0)
        {
            job.Looks++;
            return Do(new Step.Scroll(Direction.Down, 2) { Seeks = true });
        }
        if (job.Steps.Count == 0 && FileWords.Extreme(job.Clause) is { } most && (most.In is not null || IsApp(screen.Window, "explorer")))
        {
            _jobs[_jobs.IndexOf(job)] = _now = Job.Read($"{most.Verb} the first {(most.IsFolder ? "folder" : "file")}");
            var at = _jobs.IndexOf(_now);
            _jobs.Insert(at, Job.Read($"sort by {most.By}{(most.IsDown ? "" : " ascending")}"));
            if (most.In is { } place && !(IsApp(screen.Window, "explorer") && Text.HasPhrase(screen.Window.Title, place))) _jobs.Insert(at, Job.Of(new Command.Open([$"{place} folder"]), job.Clause));
            return await NextAsync(screen, ct);
        }
        // "Open it": the row that is picked.
        if (job.Steps.Count == 0 && FileWords.IsIt(job.Clause) && screen.Controls.Where(c => c is { Selected: true, Enabled: true, Role: "list item" or "data item" }).ToList() is [var picked]) return Click(picked, job, opens: true);
        if (OfFiles(job, screen) is { } ofFiles) return ofFiles;
        if (FileWords.Order(job.Clause) is not null && !HasOwnFolder.IsMatch(job.Clause) && !screen.Items.Any(i => OwnOrder.IsMatch(i.Label))) return ToFolder(job);
        if (OfASearch(job, screen) is { } found) return found;
        if (job.IsOver) return null;
        if (job.Clicks == 0 && Lexicon.IsReaching(job.Verb) && InSight.ChannelIn(usable, job.Clause) is { } channel) return Click(channel, job);
        if (job.Chat is { } who && job.Clicks == 0 && matcher.Called(job.Clause).Count == 0) return await ChatAsync(job, who, usable, screen);
        if (BySaying(job, matcher, screen) is { } said) return said;
        if (job.IsOver) return null;
        if (HomeOfSite(job, screen) is { } start) return start;
        if (job.Steps.Count == 0 && IsVideoPage(screen) && Comments.IsMatch(job.Clause)) { job.IsOver = true; return Do(new Step.Scroll(Direction.Down, 1)); }
        if (ThatOne(job, matcher) is { } first) return first;
        // "Taski, Pinterest": the name and no more.
        var alone = Phrasing.WithoutEnding(job.Clause);
        if (job.Steps.Count == 0 && _apps.Named(alone) is { } called) return Do(new Step.OpenApp(called));
        if (job.Steps.Count == 0 && (Urls.HomeOf(alone) ?? (Text.Normalized(alone) == "google" ? Google : null)) is { } home) { job.IsOver = true; return Page(home, null, screen); }
        // "Open Khan Academy" in a browser, and nothing on the page is called that: the web knows it.
        var name = Urls.NameIn(job.Clause);
        if (name is not null && Text.Words(name).Where(w => !Lexicon.IsSmall(w)).ToList() is var parts && !screen.Items.Any(i => i.InPage && Text.Words(i.Label).Any(parts.Contains)) && _keymap.IsBrowser(screen.Window.Exe) && !job.Steps.Any(s => s is Step.OpenUrl) && _keymap.Find(screen.Window.Exe, Text.Normalized(name).Replace(' ', '_')) is null)
        {
            job.IsOver = true;
            var isOnYouTube = StaysOn(YouTube + "/results", screen);
            _note = $"I searched for \u201C{Text.OneLine(name, 60)}\u201D. Say \u201Copen the first {(isOnYouTube ? "video" : "result")}\u201D.";
            return Page(isOnYouTube ? Urls.SearchAt(YouTube, name)! : Urls.WebSearch(name), null, screen);
        }

        // A menu of the classic kind tells Windows all its commands, open or not.
        if (Menu(job, screen.Window) is { } menu) return Do(menu);

        Move? maybe = null;
        var isNear = false;
        // Some apps leave out buttons in what they tell Windows, but the words are in plain sight.
        var isFree = !_isBrowser && Lexicon.IsReaching(job.Verb);
        IReadOnlyList<TextLine>? picture = null;
        async Task<TextLine?> SeenAsync(bool freely) => InSight.OneOf(InSight.Find(picture ??= await _desktop.ReadPictureAsync(screen.Window), job.Clause, freely) is var seen && seen.Select(l => Text.Normalized(l.Text)).Distinct().Count() == 1 ? seen : [], l => l.Bounds);
        ModelUnavailableException? noModel = null;
        async Task<(Element Element, double P)?> PickedAsync()
        {
            try { return await PickAsync(matcher, job.Clause, e => Fits(e, job), ct); }
            catch (ModelUnavailableException e) when (isFree) { noModel = e; return null; }
        }
        if (await PickedAsync() is { P: >= Likely } pick)
        {
            var twins = usable.Where(u => u.Enabled && u.Role == pick.Element.Role && u.Label == pick.Element.Label).ToList();
            if (Which(twins, matcher, job.Clause, screen) is not { } one) return OneOf(twins, job, screen);
            var isOther = IsOther(one, job);
            isNear = !isOther && Text.Words(one.Label).Any(l => Wanted.Of(job.Clause).Words.Any(w => Matcher.Closeness(w, l) >= 0.6));
            if (IsOnlyTheThing(one, job))
            {
                // It has to be done to this one, but a click on it does not do it yet.
                if (job.HasOpenedAbout) return new Move.Stuck($"I found \u201C{Text.OneLine(one.Label, 60)}\u201D, but not how to {job.Verb} it.");
                job.HasOpenedAbout = true;
                job.Aside++;
                return Do(new Step.Click(one)) with { P = pick.P };
            }
            // "Make it louder" may well be Sound. But "click the rocket" gives a name, and a control without a word of it is a guess.
            var isGuess = !isNear && (name is not null || JustClick.Contains(job.Verb) || InSight.NamesAChannel(job.Clause));
            // "Cricket score" says of nothing in the window what to do with it.
            if (!isNear && !isOther && !Lexicon.IsVerb(job.Verb) && WebWords.Sought(job.Clause) is not null) isGuess = true;
            maybe = Click(one, job, isOther || isGuess ? Math.Min(pick.P, Sure - 0.01) : pick.P);
            // The words themselves in plain sight are worth more than a guess without one of them.
            if (!isNear && isFree && await SeenAsync(false) is { } plain) return ClickOn(plain.Bounds, plain.Text);
            // A pick that has nothing in common with the words waits until the rest of the list was seen.
            if (pick.P >= Sure && !isOther && !isGuess && (isNear || pick.P >= 0.9 || !(screen.Partial || screen.HasAbove) || job.Looks >= Scrolls)) return maybe;
        }

        if (maybe is null && matcher.Heard(job.Clause) is { } heard) maybe = Click(heard, job, Likely);

        if (await SeenAsync(isFree && !(maybe is not null && isNear)) is { } inSight) return ClickOn(inSight.Bounds, inSight.Text);
        if (noModel is not null) throw noModel;
        if (maybe is not null && isNear) return maybe;
        if (LookOn(job, screen) is { } way) return Do(new Step.Scroll(way, 2) { Seeks = true });
        if (_looksUp && job.Clicks == 0 && WebWords.Sought(job.Clause) is { } sought)
        {
            job.IsOver = true;
            _note = $"I looked up \u201C{Text.OneLine(sought, 60)}\u201D.";
            return Page(Urls.WebSearch(sought), null, screen);
        }
        if (maybe is not null) return maybe;
        if (job.Aside < 3 && usable.FirstOrDefault(c => c.Enabled && c.Role is "button" or "link" && Lexicon.All.Any(l => l.More.Contains(Text.Normalized(c.Label)))) is { } more)
        {
            job.Aside++;
            return Do(new Step.Click(more));
        }
        if (_isBrowser && Matcher.IsAboutVideos(job.Clause)) return Plainly("I see no video here.");
        return Elsewhere(job, screen) ?? new Move.Stuck($"I don't see \u201C{Text.OneLine(Wanted.NameIn(job.Clause), 60)}\u201D in {screen.Window.AppName}.");
    }

    private static readonly Regex AddsLine = new(@"^add (?!(?:an? |the |another |one more |new )*(?:tasks?|to-?dos?|items?|reminders?|notes?|lists?|steps?|files?|attachments?|(?:due )?dates?|sub-?tasks?|groups?|entry|entries|tags?|labels?|comments?|sections?|projects?|columns?|boards?|people|person|members?)$)(?<what>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TakesLines = new(@"^(?:(?:add|new|create|enter|write)(?: an?| new| another| your)* (?:tasks?|to-?dos?|items?|reminders?|entry|line)\b|what (?:needs|do you (?:need|want)) to (?:be done|do)\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Add buy tomato food" in an app that keeps a list: a line for its "Add a task".</summary>
    private static List<Job>? AsLines(Job job, ScreenState screen) =>
        job.Steps.Count == 0 && AddsLine.Match(Phrasing.WithoutEnding(job.Clause)) is { Success: true } adds && screen.Controls.Count(c => c.Enabled && TakesLines.IsMatch(c.Label)) == 1
            && !screen.Controls.Any(c => Text.Normalized(c.Label) == Text.Normalized(job.Clause)) ? [.. Clauses.Split($"add {adds.Groups["what"].Value} to my tasks").Select(Job.Read)] : null;

    private static readonly Regex ToldElsewhere = new(@"\b(?:that|which|what|as) (?:\w+ ){1,3}?(?:wrote|said|mentioned|sent|asked|suggested|proposed|e-?mailed|texted|promised|told|talked)(?: (?:me|us|him|her|them))?(?: (?:about|for|to do))?(?: in (?:the|his|her|their|that) (?:\w+ )?\w+)?$", RegexOptions.IgnoreCase);
    private static readonly Regex Comments = new("^(?:(?:go|scroll|jump)(?: down)? to|open|show(?: me)?|see|view)(?: (?:the|all|all the))? comments?(?: section)?$", RegexOptions.IgnoreCase);
    private static readonly Regex GoesHome = new("^(?:(?:go|get|take me|come)(?: back)?(?: to)?|open|show(?: me)?|back to)? ?(?:the |my |its |this )?(?:home|home ?page|main page|start page|front page)(?: page)?(?: of (?:this|the) (?:site|website|page))?$", RegexOptions.IgnoreCase);

    private static readonly Regex Asked = new("[?&](?:search|q|query|k|search_query|searchterm)=(?<words>[^&#]+)", RegexOptions.IgnoreCase);

    /// <summary>
    /// "Open the first result" on a site that was searched just now: a link with those words on it, and not the first
    /// link of the page. Some sites go straight to the page that has that very name.
    /// </summary>
    private Move? OfASearch(Job job, ScreenState screen)
    {
        if (job.Steps.Count > 0 || !_isBrowser || !Matcher.IsAboutResults(job.Clause) || _jobs.TakeWhile(j => j != job).SelectMany(j => j.Steps).OfType<Step.OpenUrl>().LastOrDefault() is not { } last || Asked.Match(last.Url) is not { Success: true } asked) return null;
        var words = Text.Words(Uri.UnescapeDataString(asked.Groups["words"].Value.Replace('+', ' '))).Where(w => !Lexicon.IsSmall(w)).ToList();
        if (words.Count == 0 || new Matcher(screen.Controls, screen.Items).Results().Count > 0) return null;
        if (Wanted.Of(job.Clause).Nth == 1 && Text.Words(Regex.Split(screen.Window.Title, @"\s[-\u2013|]\s")[0]).Where(w => !Lexicon.IsSmall(w)).SequenceEqual(words) && AddressOf(screen) is { } at && !Asked.IsMatch(at.Query))
        {
            job.IsOver = true;
            _note = "It is open: the site went straight to that page.";
            return null;
        }
        var links = screen.Controls.Where(c => c is { InPage: true, Enabled: true, Role: "link" } && Text.Words(c.Label) is var label && words.All(w => label.Any(l => Matcher.Closeness(w, l) >= 0.8))).ToList();
        return links.Count > 0 && new Matcher(links, links).Nth(job.Clause) is { } one ? Click(one, job) : null;
    }

    /// <summary>"Go to home" on a page that has no button for it: the start of that site.</summary>
    private Move? HomeOfSite(Job job, ScreenState screen)
    {
        if (job.Steps.Count > 0 || !_isBrowser || !GoesHome.IsMatch(job.Clause)) return null;
        // "YouTube Home" is as good as "Home".
        if (screen.Controls.Where(c => c is { InPage: true, Enabled: true, Role: "link" or "button" or "tab" } && Text.Words(c.Label) is { Count: <= 3 } words && words.Contains("home")).ToList() is [var button, ..]) return Click(button, job);
        if (AddressOf(screen) is not { } at) return null;
        job.IsOver = true;
        return Page(at.GetLeftPart(UriPartial.Authority), null, screen, true);
    }

    /// <summary>The button with the three dots is called "Chrome", but whoever says "Chrome" means the browser.</summary>
    private bool IsMenuOfBrowser(Element element, Job job, WindowInfo window) =>
        element is { InPage: false, IsField: false } && element.Role != "tab" && _keymap.IsBrowser(window.Exe) && Urls.BrowserNamed(element.Label) is not null && !Regex.IsMatch(job.Clause, @"\b(?:menu|button|dots|settings|options)\b", RegexOptions.IgnoreCase);

    /// <summary>"Control Center" for "Game Center": one word is right and one is wrong, so it is another thing.</summary>
    private static bool IsOther(Element element, Job job)
    {
        if (!Lexicon.IsReaching(job.Verb)) return false;
        var label = Text.Words(element.Label).Where(w => !Lexicon.IsSmall(w) && !w.All(char.IsDigit)).ToList();
        var said = Wanted.Of(job.Clause).Words;
        return label.Any(l => said.Any(s => Matcher.Closeness(l, s) >= 0.95)) && label.Any(l => !said.Any(s => Matcher.Closeness(l, s) >= 0.6)) && said.Any(s => !label.Any(l => Matcher.Closeness(l, s) >= 0.6));
    }

    /// <summary>"Assign the oil change to Dana", and the pick is the row "Oil change".</summary>
    private static bool IsOnlyTheThing(Element element, Job job)
    {
        if (element.Role is not ("list item" or "data item" or "tree item" or "link") || job.Kind != JobKind.Act || Lexicon.IsReaching(job.Verb) || !Lexicon.IsVerb(job.Verb) && job.Verb.Length < 3) return false;
        var label = Text.Words(element.Label).Where(w => !Lexicon.IsSmall(w)).ToList();
        var said = Text.Words(job.Clause).Skip(1).ToList();
        return label.Count > 0 && label.All(l => said.Any(s => Matcher.Closeness(l, s) >= 0.95)) && !label.Any(l => Matcher.Closeness(l, job.Verb) >= 0.6);
    }

    /// <summary>Where the thing may still be: further down, and after that above where the list stood at first.</summary>
    private Direction? LookOn(Job job, ScreenState screen)
    {
        // "Click Dana" may be further down. "Order the books by price" is nothing to look for.
        if (_hasHelp && !JustClick.Contains(job.Verb)) return null;
        job.LooksGo ??= screen.Partial ? Direction.Down : Direction.Up;
        if (job.LooksGo == Direction.Down && (!screen.Partial || (job.Looks > 0 && !_changed))) job.LooksGo = Direction.Up;
        if (job.Looks >= Scrolls || (job.LooksGo == Direction.Up && (!screen.HasAbove || (job.Looks > 0 && !_changed && !screen.Partial)))) return null;
        job.Looks++;
        return job.LooksGo;
    }

    private static readonly Regex OfAFile = new(@"\b(?:files?|folders?|items?)\b", RegexOptions.IgnoreCase);

    /// <summary>What the file manager has for its files: an order of its own, and a folder is no file.</summary>
    private Move? OfFiles(Job job, ScreenState screen)
    {
        if (job.Steps.Any(s => s is not Step.OpenApp) || !IsApp(screen.Window, "explorer")) return null;
        if (FileWords.Order(job.Clause) is { } order) { job.IsOver = true; return Do(new Step.Arrange(order.By, order.IsDown)); }
        if (Text.Words(job.Clause).FirstOrDefault(w => w is "file" or "folder" or "document") is not { } kind || Wanted.Of(job.Clause) is not { Nth: not null } wanted || wanted.Words.Any(w => w != job.Verb)) return null;
        // Only some views have a column that says so; the disk knows it always.
        var hasTypes = screen.Items.Any(i => i.Label == "Type");
        var here = hasTypes ? null : _desktop.FolderOf(null, screen.Window);
        bool IsFolder(Element row) => hasTypes ? screen.Items.Any(i => i.Label == "Type" && row.Bounds.Contains(i.Bounds.CenterX, i.Bounds.CenterY) && i.Value?.Contains("folder", StringComparison.OrdinalIgnoreCase) == true)
            : here is not null && _desktop.Exactly(row.Label, true, here, null) is not null;
        var rows = screen.Controls.Where(c => c.Role == "list item" && IsFolder(c) == (kind == "folder")).ToList();
        if (rows.Count == 0 || new Matcher(rows, screen.Items).Nth(wanted.Words.Count == 0 ? job.Clause : job.Clause[(job.Clause.IndexOf(' ') + 1)..]) is not { } one) return null;
        if (Lexicon.IsReaching(job.Verb)) return Click(one, job);
        // "Delete the first file": it is picked, and what comes next is done to it.
        job.HasOpenedAbout = true;
        job.Aside++;
        return Do(new Step.Click(one));
    }

    /// <summary>A list, a table or a shop that can be sorted by itself.</summary>
    private static readonly Regex OwnOrder = new(@"\b(?:sort|sorted|order|arrange|filters?|newest|oldest|latest|recent)\b", RegexOptions.IgnoreCase);
    /// <summary>"Sort my photos by date" is about a folder of its own, and not about any that is open.</summary>
    private static readonly Regex HasOwnFolder = new(@"\b(?:documents?|pictures?|photos?)\b", RegexOptions.IgnoreCase);
    /// <summary>"Sort by size" and "large icons" are about a folder, also when another window is in front.</summary>
    private Move ToFolder(Job job)
    {
        // Only once: when the folder doesn't come to the front, another try won't bring it there either.
        if (_jobs.TakeWhile(j => j != job).Append(job).Any(j => j.Steps.Any(s => s is Step.OpenApp)) || _desktop.Windows().FirstOrDefault(w => IsApp(w, "explorer")) is not { } folder) return Plainly("No folder is open.");
        // A command is over with its first step, so it comes again after this one.
        if (job.Command is { } command) _jobs.Insert(_jobs.IndexOf(job) + 1, Job.Of(command, job.Clause));
        return ToWindow(folder);
    }

    /// <summary>What the words alone settle.</summary>
    private static readonly Regex Mails = new(@"^(?:(?:go\s+to|open|show(?:\s+me)?|read)\s+)?(?:the\s+)?(?<way>next|previous)\s+(?:e-?mail|mail|message|conversation|one)$", RegexOptions.IgnoreCase);

    private static readonly Regex Submits = new(@"^(?:(?:now|then) )?(?<act>submit|send|post|publish) (?:the|this|my) (?:form|page|answers?|details|request|application)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Ticks = new(@"^(?:tick|check|cross|mark)(?: off)? (?<what>.+?)(?: off| as (?:done|completed?|finished|ticked))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private Move? BySaying(Job job, Matcher matcher, ScreenState screen)
    {
        // The next mail is an older one.
        if (Mails.Match(job.Clause) is { Success: true } turn && matcher.Called(turn.Groups["way"].Value).Count == 0
            && matcher.Called(turn.Groups["way"].Value.Equals("next", StringComparison.OrdinalIgnoreCase) ? "older" : "newer") is [{ Enabled: true } page, ..]) return Click(page, job);
        if (matcher.Called(job.Clause) is { Count: > 0 } called)
        {
            // "Archive it" is what a button does, and "open the archive" is about the folder of that name.
            var goes = Lexicon.IsReaching(job.Verb) && !JustClick.Contains(job.Verb);
            if ((goes || Text.Words(called[0].Label).FirstOrDefault() == job.Verb) && called.Where(c => goes ? c.Role is "list item" or "tree item" or "tab" or "link" : c.Role is "button" or "split button").ToList() is [var own]) return Click(own, job);
            if (Which(called, matcher, job.Clause, screen) is { } one) return Click(one, job);
            // The same command in a menu and on a button does the same.
            if (called.Where(c => c.Role == "button").ToList() is [var button] && called.All(c => c.Role is "button" or "menu item" or "link" or "text")) return Click(button, job);
            return OneOf(called, job, screen);
        }
        var (twins, inRow) = matcher.ByRow(job.Clause, _goal);
        if (inRow is not null) return Click(inRow, job);
        if (matcher.Inside(job.Clause) is { } inside) return Click(inside, job);
        // "Submit the form", and "tick off the bike" in a list of things to do.
        if (Submits.Match(job.Clause) is { Success: true } submits && matcher.Called(submits.Groups["act"].Value).Where(c => c.Role is "button" or "split button").ToList() is [var sends]) return Click(sends, job);
        if (Ticks.Match(job.Clause) is { Success: true } ticks && new Matcher(screen.Controls.Where(c => c.Role == "check box"), screen.Items).OnlyOne(ticks.Groups["what"].Value, isPart: true) is { } box)
        {
            if (box.On is not true) return Click(box, job);
            job.IsOver = true;
            _note = $"\u201C{Text.OneLine(box.Label, 60)}\u201D is ticked already.";
            return null;
        }
        if (WithThing(job, matcher, screen) is { } step) return step;
        if (matcher.Nth(job.Clause) is { } nth) return Click(nth, job);
        if (matcher.OnlyOne(job.Clause) is { } only) return Click(only, job);
        if (matcher.Begins(job.Clause) is { } begun) return Click(begun, job);
        // "The pull request that adds dark mode": what comes after "that" is its name.
        if (Regex.Match(job.Clause, @"\b(?:called|named|titled|about|with|that|which|saying) (?<name>\S+ .+)$", RegexOptions.IgnoreCase) is { Success: true } named
            && matcher.OnlyOne(named.Groups["name"].Value) is { Role: not ("button" or "menu item") } about) return Click(about, job);
        return twins.Count > 1 ? OneOf(twins, job, screen) : null;
    }

    /// <summary>
    /// "Archive the mail from Dana": the mail first, then what archives it. A button may stand in the row
    /// itself, or come up only once the row is chosen; some apps have a menu or a key for it instead.
    /// </summary>
    private Move? WithThing(Job job, Matcher matcher, ScreenState screen)
    {
        if (Lexicon.IsReaching(job.Verb) || Deed(job) is not { } deed) return null;
        var buttons = matcher.Called(deed.Verb).Where(b => b.Role is "button" or "split button" or "menu item").ToList();
        // "Delete task", for the task that is picked.
        if (buttons.Count == 0 && Text.Words(deed.Thing) is var thing) buttons = [.. screen.Controls.Where(c => c is { Enabled: true, Role: "button" or "split button" } && Text.Words(c.Label) is [var does, _, ..] label && does == deed.Verb && label.Skip(1).All(w => Lexicon.IsSmall(w) || thing.Contains(w)))];
        if (job.HasOpenedAbout) return buttons.Count > 0 ? Click(buttons[0], job) : ByMenuOrKeys(deed.Verb, screen.Window) is { } other ? Do(other) : null;
        var rows = new Matcher(screen.Controls.Where(c => c.Role is "list item" or "data item" or "tree item"), screen.Items);
        if ((rows.Nth(deed.Thing) ?? rows.OnlyOne(deed.Thing)) is not { } row) return null;
        if (buttons.Count > 1 && matcher.InRow(buttons, row.Label) is { } own) return Click(own, job);
        job.HasOpenedAbout = true;
        if (row.Selected && buttons.Count > 0) return Click(buttons[0], job);
        job.Aside++;
        return Do(new Step.Click(row));
    }

    /// <summary>"Move the old plan to the recycle bin" is to delete the old plan.</summary>
    private static (string Verb, string Thing)? Deed(Job job)
    {
        if (Regex.Match(job.Clause, @"^(?:move|put|throw|drop|send) (?<thing>.+?) (?:away )?(?:in|into|to)(?: the)? (?:trash|bin|recycle bin|rubbish)(?: bin)?$", RegexOptions.IgnoreCase) is { Success: true } bin) return ("delete", bin.Groups["thing"].Value);
        if (Regex.Match(job.Clause, "^get rid of (?<thing>.+)$", RegexOptions.IgnoreCase) is { Success: true } rid) return ("delete", rid.Groups["thing"].Value);
        var space = job.Clause.IndexOf(' ');
        return space > 0 ? (job.Verb, job.Clause[(space + 1)..]) : null;
    }

    /// <summary>What does this in an app that has no button for it in sight.</summary>
    private Step? ByMenuOrKeys(string command, WindowInfo window)
    {
        var wanted = Text.Words(command);
        var hits = _desktop.Menus(window).Where(m => m.Enabled && Text.Words(m.Path[^1]).Where(w => !Lexicon.IsSmall(w)).ToList() is { Count: > 0 } own
            && wanted.All(w => own.Any(o => Matcher.Closeness(w, o) >= 0.6)) && own.Count <= wanted.Count + 1).ToList();
        if (hits.Count == 1) return new Step.Menu(hits[0].Path, hits[0].Id);
        return _keymap.Find(window.Exe, string.Join('_', wanted)) is { } keys ? new Step.Press(keys) : null;
    }

    /// <summary>"Mark that one as done": what was opened last has to be chosen before something can be done with it.</summary>
    private Move? ThatOne(Job job, Matcher matcher)
    {
        if (job.HasOpenedAbout || _recall.Thing is not { } thing || !IsPointing(job.Clause)) return null;
        if (matcher.Called(thing) is not [{ Selected: false, Role: "list item" or "data item" or "tree item" or "link" } one]) return null;
        job.HasOpenedAbout = true;
        job.Aside++;
        return Do(new Step.Click(one));
    }

    /// <summary>"This", "it", "that one"; but in "the note that says hello" the "that" points at nothing.</summary>
    private static bool IsPointing(string clause)
    {
        var words = Text.Words(clause);
        return words.Any(w => w is "this" or "these" or "it" or "here") || words.Index().Any(w => w.Item is "that" or "those" && (w.Index == words.Count - 1 || words[w.Index + 1] is "one" or "ones" || Lexicon.IsKind(words[w.Index + 1])
            || Lexicon.All.Any(l => l.Topics.Any(t => t.Words.Matches(words[w.Index + 1])))));
    }

    private static string TooMany(IReadOnlyList<Element> twins) => $"There are {twins.Count} called \u201C{twins[0].Label}\u201D. Which one? Name something next to it.";

    /// <summary>One of several with the same name: by the row the request names, or the one worked on last.</summary>
    private Element? Which(List<Element> twins, Matcher matcher, string clause, ScreenState screen)
    {
        if (twins.Count == 1) return twins[0];
        // With two of them in one request, each clause says its own.
        if ((matcher.InRow(twins, clause) ?? matcher.InRow(twins, _goal)) is { } named) return named;
        if (!IsPointing(clause)) return null;
        var row = screen.Items.FirstOrDefault(i => i.Selected && i.Role is "list item" or "data item" or "tree item")?.Label ?? _recall.Thing;
        return row is null ? null : matcher.InRow(twins, row);
    }

    /// <summary>
    /// After a click. "Click Save" is done with it. "Open the display settings" may lead on, but only to
    /// what the rest of the words name, or, from one page to the next, to what the model is sure of.
    /// </summary>
    private async Task<Move?> FollowAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        // The app asks once more: that is still the same deed.
        if (screen.Dialog is { } asks && !job.HasAgreed && !JustClick.Contains(job.Verb) && !Lexicon.IsReaching(job.Verb) && Deed(job) is { } deed && job.Steps[^1] is Step.Click { Element.Dialog: null } && Lexicon.HarmIn(deed.Verb) is not Harm.None and var done
            && ((Lexicon.HarmIn(asks) & done) != Harm.None || Text.Words(asks).Any(w => w.StartsWith(deed.Verb.TrimEnd('e'), StringComparison.Ordinal))))
        {
            job.HasAgreed = true;
            var buttons = screen.Controls.Where(c => c is { Enabled: true, Dialog: not null, Role: "button" }).ToList();
            if ((buttons.FirstOrDefault(b => Text.Words(b.Label).FirstOrDefault() == deed.Verb) ?? buttons.FirstOrDefault(b => Text.Normalized(b.Label) is "yes" or "ok" or "confirm")) is { } agrees) return Click(agrees, job);
        }
        var rest = LeftOver(job, screen);
        if (JustClick.Contains(job.Verb) || rest.Count == 0 || !_changed || job.Clicks >= 3) return null;
        var usable = screen.Controls.Where(c => !job.Steps.Any(s => s.Target is { } t && t.Label == c.Label && t.Role == c.Role)).ToList();
        var matcher = new Matcher(usable, screen.Items);
        if (matcher.OnlyOne(string.Join(' ', rest)) is { } named && Fits(named, job)) return Click(named, job);
        var wasPage = job.Steps[^1] is Step.Click { Element.Role: "list item" or "tree item" or "tab" or "link" or "menu item" };
        if (!wasPage || job.Clicks > 1) return null;
        return await PickAsync(matcher, job.Clause, e => Fits(e, job) && !e.IsField, ct, groups: 1) is { P: >= Sure } pick ? Click(pick.Element, job, pick.P) : null;
    }

    /// <summary>The words of the clause that no step has covered yet.</summary>
    private static List<string> LeftOver(Job job, ScreenState screen)
    {
        var covered = job.Steps.SelectMany(s => Text.Words(s.Done)).Concat(Text.Words(screen.Window.AppName)).Distinct().ToList();
        return [.. Wanted.Of(job.Clause).Words.Where(w => !Lexicon.IsKind(w) && !Lexicon.All.Any(l => l.Ordinals.ContainsKey(w)) && !covered.Any(c => Matcher.Closeness(c, w) >= 0.6))];
    }

    /// <summary>
    /// What the model may not pick on its own: "Archive" for "put this one away", or "New issue" for "the
    /// issue about login". A name that does something has to be said, or something like it.
    /// </summary>
    private bool Fits(Element element, Job job)
    {
        var label = Text.Words(element.Label);
        // Nor is "Search tabs" what somebody wants who says "scroll more", or the tab of the page "the first video".
        if (!element.InPage && _isBrowser && !label.Any(l => !Lexicon.IsSmall(l) && Wanted.Of(job.Clause).Words.Any(w => Matcher.Closeness(w, l) >= 0.6))) return false;
        // "Scroll a bit" and "paste it" say what to do and to nothing in the window: whatever has no word of it is none of theirs.
        if (Literal.Contains(job.Verb) && !label.Any(l => !Lexicon.IsSmall(l) && Wanted.Of(job.Clause).Words.Any(w => Matcher.Closeness(w, l) >= 0.6))) return false;
        if (job.Verb is "close" or "move" && label.Count > 0 && Lexicon.IsMaker(label[0])) return false;
        if (element.Role is not ("button" or "menu item" or "split button" or "link")) return true;
        // A menu with the name of the app is on every page of it.
        if (label.Count == 0 || Text.Normalized(element.Label) == Text.Normalized(_window)) return false;
        var said = Text.Words(_goal);
        // "Export this page" is not done by opening an article with "export" in its title.
        if (element.Role == "link" && label.Count > 3 && !Lexicon.IsReaching(job.Verb) && !label[0].StartsWith(job.Verb, StringComparison.Ordinal)
            && !Wanted.Of(job.Clause).Words.Any(w => w != job.Verb && label.Any(l => Matcher.Closeness(w, l) >= 0.6))) return false;
        if (Lexicon.IsSaidOnly(label[0]) && !said.Any(w => Matcher.Closeness(w, label[0]) >= 0.6)) return false;
        return label.Count == 1 || !Lexicon.IsMaker(label[0]) || said.Any(Lexicon.IsMaker) || job.Kind == JobKind.Write;
    }

    private static readonly HashSet<string> Literal = ["scroll", "zoom", "paste", "page", "type", "dictate", "write", "reply", "archive", "compose", "comment"];

    private Step.Menu? Menu(Job job, WindowInfo window)
    {
        var wanted = Wanted.Of(job.Clause);
        string[] names = [wanted.Name, string.Join(' ', wanted.Words), Text.Normalized(job.Clause)];
        var hits = _desktop.Menus(window).Where(m => m.Enabled && names.Contains(Text.Normalized(m.Path[^1]))).ToList();
        return hits.Count == 1 ? new Step.Menu(hits[0].Path, hits[0].Id) : null;
    }

    private async Task<(Element Element, double P)?> PickAsync(Matcher matcher, string clause, Func<Element, bool> fits, CancellationToken ct, int groups = Groups)
    {
        (Element Element, double P)? best = null;
        foreach (var offer in matcher.Offers(clause, Prompts.MaxElements).Take(groups))
        {
            var pick = await _model.DecideAsync(offer, clause, ct);
            if (pick.Index is not { } index || index >= offer.Count || !fits(offer[index])) continue;
            if (best is null || pick.P > best.Value.P) best = (offer[index], pick.P);
            if (pick.P >= Sure) break;
        }
        return best;
    }

    // Other places --------------------------------------------------------------------------------

    /// <summary>"Open the invoice in Outlook": an app that the clause names and that is not in front.</summary>
    private AppRef? Named(string clause, ScreenState screen)
    {
        var window = screen.Window;
        var words = Text.Words(clause);
        if (Lexicon.IsReaching(words.FirstOrDefault() ?? "") && InSight.Room(screen.Controls, string.Join(' ', Wanted.Of(clause).Words.Where(w => w != "channel"))) is not null) return null;
        for (var i = 1; i < words.Count; i++)
        {
            // "Pause Spotify" names the app right after the verb, and nothing else.
            if (i == 1 && _apps.Named(string.Join(' ', words.Skip(1))) is { } whole && !IsAbout(window, whole.Name) && !IsThing(string.Join(' ', words.Skip(1)), words[0], screen)) return whole;
            if (words[i - 1] is not ("open" or "launch" or "start" or "in" or "to" or "on" or "from")) continue;
            // "Click on Teams" is a thing here, and "Tasklark Test" is no Tasklark: as a name it goes on.
            if (i == 2 && words[1] == "on" && JustClick.Contains(words[0])) continue;
            if (Capitals.Match(clause) is { Success: true } titled && _apps.Named(titled.Value) is null && Text.Words(titled.Value) is { Count: > 1 } entire && entire.SequenceEqual(words.Skip(i))) continue;
            for (var length = Math.Min(4, words.Count - i); length > 0; length--)
            {
                // "The YouTube Music tab" is a part of a window, whatever apps there are.
                if (words.ElementAtOrDefault(i + length) is { } next && IsPartOfWindow(next)) continue;
                var name = string.Join(' ', words.Skip(i).Take(length));
                if (_apps.Named(name) is { } app && !IsThing(name, words[0], screen)) return IsAbout(window, app.Name) || IsAbout(window, name) ? null : app;
            }
        }
        return null;
    }

    /// <summary>"Tasklark Test" at the end of "go to Tasklark Test".</summary>
    private static readonly Regex Capitals = new(@"(?<=\s)\p{Lu}[\w'-]*(?:\s+\p{Lu}[\w'-]*)+(?=[.!]?$)", RegexOptions.CultureInvariant);

    /// <summary>
    /// "Email", "notes" and "code" are names for an app only for somebody who wants to get there. "Delete email"
    /// is about a mail, or about an address in a form, and not about Outlook.
    /// </summary>
    private bool IsThing(string name, string verb, ScreenState screen)
    {
        var topics = Lexicon.All.SelectMany(l => l.Topics).Where(t => t.Words.Matches(name)).ToList();
        if (topics.Count == 0) return Text.Normalized(name) is "code" or "the code" or "my code" or "files" or "my files" && (Changes.Contains(verb) || !Lexicon.IsReaching(verb));
        return Changes.Contains(verb) || !Lexicon.IsReaching(verb) || topics.Any(t => IsHere(t, screen));
    }

    private static bool IsPartOfWindow(string word) => word is "section" or "page" || Lexicon.All.Any(l => l.Kinds.Any(k => k.Word == word && k.Role is "tab" or "link" or "button"));

    /// <summary>
    /// "Check my email" means the mail app, wherever the person is; but "archive this email" means the one
    /// in front of them, and in a browser on a mail site the mail is there already.
    /// </summary>
    private AppRef? Implied(Job job, ScreenState screen)
    {
        // "The notes folder" is a folder, and "the music tab" a tab.
        if (job.Steps.Count > 0 || IsPointing(job.Clause) || Text.Words(job.Clause).Any(w => (w != "page" && IsPartOfWindow(w)) || w is "file" or "files" or "folder" or "folders" or "document" or "documents")) return null;
        var topics = Lexicon.All.SelectMany(l => l.Topics).Where(t => t.Words.Matches(job.Clause)).ToList();
        // "Show online friends" is about them, and not about the web.
        if (topics is [{ Name: "web" }] && Regex.IsMatch(job.Clause, @"\bonline (?!(?:please|now|today)\b)\w", RegexOptions.IgnoreCase)) return null;
        if (topics.Count == 0 || topics.Any(t => IsHere(t, screen))) return null;
        // "The email address", "the email field": what a form asks for, and no mail.
        if (topics.Any(t => t.Name == "mail") && AboutAnAddress.IsMatch(job.Clause)) return null;
        // "Delete the email", "print the note": the one in front, wherever that is. "The one from Sam" may be elsewhere.
        if (Changes.Contains(job.Verb) && job.Kind != JobKind.Question)
        {
            if (Text.Words(Regex.Replace(job.Clause, InView, "", RegexOptions.IgnoreCase)).Skip(1).All(w => Lexicon.IsSmall(w) || topics.Any(t => t.Words.Matches(w)))) return null;
            if (HasOne(screen, topics, _ => true)) return null;
        }
        // "Add an event", "change my email" with a button for just that on the page.
        if (HasOne(screen, topics, label => Text.SameWord(label[0], job.Verb) || (Lexicon.IsMaker(label[0]) && (Lexicon.IsMaker(job.Verb) || job.Maker is not null)))) return null;
        foreach (var name in topics.SelectMany(t => t.Apps))
            if ((name == "*browser" ? _apps.Named("browser") : _apps.Named(name)) is { } app) return app;
        return null;
    }

    /// <summary>"Send a WhatsApp message": without that app it is its site, and no other app that has messages too.</summary>
    private string? SiteOf(Job job, ScreenState screen)
    {
        if (job.Steps.Count > 0) return null;
        var words = Text.Words(job.Clause);
        foreach (var topic in Lexicon.All.SelectMany(l => l.Topics).Where(t => t.Words.Matches(job.Clause)))
            foreach (var name in words.Where(w => w.Length > 3 && (topic.Sites.Contains(w) || topic.Apps.Any(a => Text.Normalized(a) == w))))
                if (_apps.Named(name) is null && Urls.HomeOf(name) is { } home && !Text.HasPhrase(screen.Window.Title, name) && !(AddressOf(screen) is { } at && at.Host == new Uri(home).Host)) return home;
        return null;
    }

    /// <summary>What is done to a thing that is there already, and not to get to it.</summary>
    private static readonly HashSet<string> Changes =
    [
        "delete", "remove", "erase", "trash", "bin", "archive", "reply", "respond", "answer", "forward", "mark", "flag", "unflag", "star", "unstar", "pin", "unpin", "move", "print", "label", "tag", "snooze", "report", "block",
        "unsubscribe", "save", "download", "export", "share", "edit", "change", "update", "rename", "close", "cancel", "decline", "accept", "confirm", "verify", "resend", "copy", "cut", "clear", "empty", "complete", "finish", "tick",
        "duplicate", "like", "unlike", "love", "react", "hide", "unhide", "attach", "sign", "discard", "restore", "undelete", "junk", "spam", "translate", "summarize", "summarise", "highlight", "scroll", "zoom", "enlarge", "maximize",
    ];

    private const string InView = @"\b(?:open(?:ed)?|shown|visible|current(?:ly)?|front|screen|page|window|tab|here|now|please|for me|in view|i(?:'m| am) (?:reading|looking at|seeing|viewing)|i see|you see|completely|permanently)\b";
    private static readonly Regex AboutAnAddress = new(@"\be-?mails?\s+(?:address(?:es)?|id|field|box|account|password|settings?|preferences|notifications?|updates|alerts)\b", RegexOptions.IgnoreCase);

    /// <summary>A mail, a chat or a calendar is in front: in its own app, or on a page of the browser.</summary>
    private bool IsHere(Lexicon.Topic topic, ScreenState screen)
    {
        var window = screen.Window;
        // A mail is a message too.
        return topic.Name is "messages" or "mail" && Safety.SendsMessages(window) || IsInFront(topic, screen);
    }

    private bool IsInFront(Lexicon.Topic topic, ScreenState screen)
    {
        var window = screen.Window;
        if (topic.Words.Matches($"{window.AppName} {window.Title}") || topic.Apps.Any(a => Text.HasPhrase(window.AppName, a))) return true;
        if (!_keymap.IsBrowser(window.Exe)) return false;
        if (topic.Apps.Any(a => a[0] == '*')) return true;
        var place = $"{window.Title} {screen.Controls.FirstOrDefault(c => c is { InPage: false, IsField: true } && Safety.IsSearchOrAddress(c))?.Value}";
        if (topic.Sites.Any(s => Text.HasPhrase(place, s)) || (topic.Name == "mail" && Regex.IsMatch(window.Title, @"[-\u2013|] Outlook\b"))) return true;
        // A site of a company or a school, by what it has for a mail.
        return topic.Name == "mail" && new[] { "reply", "forward", "archive", "compose", "reply all", "new mail", "report spam" }.Count(b => screen.Controls.Any(c => c.InPage && Text.Normalized(c.Label) == b)) >= 2;
    }

    /// <summary>Whether the window has a button or a field that names the thing.</summary>
    private static bool HasOne(ScreenState screen, List<Lexicon.Topic> topics, Func<List<string>, bool> fits) =>
        screen.Controls.Any(c => c.Enabled && Text.Words(c.Label) is { Count: > 0 and <= 6 } label && topics.Any(t => t.Words.Matches(c.Label)) && fits(label));

    /// <summary>The thing is not here, but in plain sight in another window: ask to go there.</summary>
    private Move? Elsewhere(Job job, ScreenState screen)
    {
        foreach (var other in _desktop.Windows().Where(w => w.Handle != screen.Window.Handle && !w.IsElevated && !Safety.IsPasswordApp(w)).Take(3))
        {
            var there = _desktop.Read(other);
            var matcher = new Matcher(there.Controls, there.Items);
            if ((matcher.Called(job.Clause) is [var one] ? one : matcher.OnlyOne(job.Clause)) is not { } found) continue;
            return Do(new Step.OpenApp(new AppRef(other.AppName, WindowsPlaces.WindowPrefix + other.Handle))) with { Question = $"\u201C{found.Label}\u201D is in {other.AppName}. Go there?" };
        }
        return null;
    }
}
