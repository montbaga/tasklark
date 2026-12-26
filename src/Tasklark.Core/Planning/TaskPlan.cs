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
    public sealed record Stuck(string Reason) : Move;
}

/// <summary>What the requests of one sitting pass on to the next: "more", "give it a star".</summary>
public sealed class Recall
{
    public Command.Scroll? Scroll { get; set; }
    /// <summary>The row, file or mail that was opened last.</summary>
    public string? Thing { get; set; }
    /// <summary>What was typed last, and into which field of which app, as long as nothing else was done since.</summary>
    public (string Text, string? Field, string App)? Typed { get; set; }
    /// <summary>The last step moved or sized a window: "undo that" means it, and no Ctrl+Z.</summary>
    public bool HasPlaced { get; set; }
    /// <summary>The folder or file that was made last: "open it", "write bread in it".</summary>
    public string? Made { get; set; }
    /// <summary>The folder that was made last: "a file in it" goes there, also when other files were made since.</summary>
    public string? MadeFolder { get; set; }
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
public sealed class TaskPlan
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
    private readonly HashSet<string> _refused = [];
    private Job? _now;
    private bool _changed = true;
    private string? _note;
    private string _window = "";
    /// <summary>The app that was opened last had no window before.</summary>
    private bool _startsApp;
    /// <summary>Somebody who thinks better takes over what this plan can't do: no searching about, and no guessing.</summary>
    private readonly bool _hasHelp;

    /// <summary>True when words alone decide every step, so that nothing has to be loaded.</summary>
    public bool IsInstant => _jobs.All(j => j.Kind is JobKind.Command or JobKind.Sum && j.Command is not Command.Point);

    public TaskPlan(string request, AppIndex apps, Keymap keymap, IModel model, IDesktop desktop, Recall recall, bool hasHelp = false)
    {
        _hasHelp = hasHelp;
        (_apps, _keymap, _model, _desktop, _recall) = (apps, keymap, model, desktop, recall);
        _goal = FileWords.PlaceFirst(Corrections.Apply(Phrasing.WithoutOpening(request)).Trim());
        _jobs = Read();
    }

    private List<Job> Read()
    {
        if (_recall.EmptyTabs > 0 && PageWords.Parse(_goal, tabsWait: true) is { } pages) return [.. pages.Select(c => Job.Of(c, _goal))];
        if (Grammar.Parse(_goal) is { } all && all.All(IsClear)) return Joined([.. Ready(all).SelectMany(Spread).Select(c => Job.Of(c, _goal))]);
        if (Job.IsQuestion(_goal)) return [Job.Read(_goal)];
        var jobs = new List<Job>();
        foreach (var clause in Sayings.WithoutRemarks(Clauses.Split(_goal)))
        {
            var made = jobs.LastOrDefault(j => j.Command is Command.MakeFile or Command.WriteFile);
            if (FileWords.IsIt(clause) && (made is not null || _recall.Made is not null)) jobs.Add(Job.Of(new Command.OpenFile("", false), clause));
            else if (FileWords.Writing(clause) is { } words && (made is { Command: Command.WriteFile or Command.MakeFile { IsFolder: false } } || made is null && _recall.Made is { } last && Path.HasExtension(last)))
            {
                // Said in one go, it is in the file from the start.
                if (made?.Command is Command.MakeFile { Text: "" } file && ReferenceEquals(made, jobs[^1])) jobs[^1] = Job.Of(file with { Text = words }, $"{made.Clause} {clause}");
                else jobs.Add(Job.Of(new Command.WriteFile(words), clause));
            }
            else if (Grammar.Clause(clause) is { } own && own.All(IsClear)) jobs.AddRange((jobs.Count == 0 ? Ready(own) : own).SelectMany(Spread).Select(c => Job.Of(c, clause)));
            else jobs.Add(Job.Read(clause));
        }
        return Joined(jobs);
    }

    /// <summary>
    /// "Open Spotify" is the app where there is one, and the site where there is none. "Open Notepad, Facebook and
    /// Pinterest in Chrome" is one of each.
    /// </summary>
    private IEnumerable<Command> Spread(Command command)
    {
        if (command is Command.OpenUrl { Site: { } site } && IsHere(site)) return [new Command.Open([site])];
        if (command is not Command.Open { Names.Count: > 1 } open || open.Names.All(IsHere)) return [command];
        var all = open.Names.Select(n => IsHere(n) ? new Command.Open([n]) : (Command?)Urls.ParseOpen("open " + n)).ToList();
        var browser = all.OfType<Command.OpenUrl>().LastOrDefault()?.Browser;
        return all.Select(c => c is Command.OpenUrl { Browser: null } page ? page with { Browser = browser } : c!);
    }

    /// <summary>"Open ten tabs" while an app without tabs is in front: the browser goes first.</summary>
    private IEnumerable<Command> Ready(IReadOnlyList<Command> all) =>
        (all is [Command.Shortcut { Name: "new_tab", Times: > 1 }, ..] or [Command.Shortcut { Name: "new_tab" }, _, ..] or [Command.ToTab, ..]) && _desktop.FrontWindow() is { } front && !HasTabs(front) ? all.Prepend(new Command.Open([BrowserInUse(_desktop, front) ?? "browser"]))
        // "Reload the page" with an editor in front, that has no pages
        : all is [Command.Shortcut { Name: var key }, ..] && _desktop.FrontWindow() is { } other && _keymap.Find(other.Exe, key) is null && _desktop.Windows().FirstOrDefault(w => _keymap.IsBrowser(w.Exe)) is { } browser && _keymap.Find(browser.Exe, key) is not null
            ? all.Prepend(new Command.Open([Urls.BrowserOf(browser.Exe) ?? browser.AppName])) : all;

    /// <summary>In a mail or a cloud drive a new folder is one of theirs.</summary>
    private static readonly Regex HasFolders = new(@"\b(?:drive|gmail|e?mail|outlook|dropbox|onedrive|sharepoint|box|notion|photos|bookmarks)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private string? Folder(string name) => name == "it" ? _recall.MadeFolder : _desktop.FolderOf(name, null) ?? _desktop.FindFile(name, true, _recall.MadeFolder) ?? _desktop.Exactly(name, true, null, _recall.MadeFolder);
    private string? Found(Command.OpenFile file) => file.In is null ? _desktop.FindFile(file.Name, file.IsFolder, _recall.MadeFolder) : Folder(file.In) is { } folder ? _desktop.Exactly(file.Name, file.IsFolder, folder, null) : null;
    private string? Exactly(string name, bool isFolder, string? place) => place is null ? _desktop.Exactly(name, isFolder, null, _recall.MadeFolder) : Folder(place) is { } folder ? _desktop.Exactly(name, isFolder, folder, null) : null;

    private bool IsHere(string name) => _apps.Resolve(name) is AppMatch.Found || WindowsPlaces.Find(name) is not null;

    /// <summary>"Open Chrome and go to Pinterest", "open Pinterest and search for wall art", "a new tab and then Pinterest": one page, opened at once.</summary>
    private List<Job> Joined(List<Job> jobs)
    {
        for (var i = 0; i + 1 < jobs.Count; i++)
        {
            var (first, next) = (jobs[i], jobs[i + 1]);
            // "Open Documents and create a folder": there, however long its window takes.
            if (first.Command is Command.Open { Names: [var opened] } && next.Command is Command.MakeFile { In: null } make && Regex.Replace(opened, "^(?:the|my) | folder$", "") is var place && _desktop.FolderOf(place, null) is not null)
                jobs[i + 1] = next = Job.Of(make with { In = place }, next.Clause);
            var words = next is { Kind: JobKind.Search, Site: null, About: null, Words: { } said } && next.Verb != "find" ? said : null;
            // "Open YouTube and play lofi music"
            if (first.Command is Command.OpenUrl { Url: YouTube } && Plays.Match(next.Clause) is { Success: true } play && !Matcher.IsAboutVideos(next.Clause)) words = play.Groups["text"].Value;
            var browser = first.Command is Command.Open { Names: [var name] } ? Urls.BrowserNamed(name) : null;
            Command? one = (first.Command, next.Command) switch
            {
                (Command.Open, Command.OpenUrl { Browser: null } page) when browser is not null => page with { Browser = browser },
                (Command.Shortcut { Name: "new_tab", Times: 1 }, Command.OpenUrl { IsNew: false } page) => page,
                (Command.ToTab { Number: < 9 } tab, Command.OpenUrl { IsNew: false } page) => page with { Tab = tab.Number, IsAlone = true, Site = null, Searches = null },
                (Command.Shortcut { Name: "new_tab", Times: 1 }, _) when words is not null && _desktop.FrontWindow() is var front && (front is null || _keymap.IsBrowser(front.Exe) || !HasTabs(front)) => new Command.OpenUrl(Urls.WebSearch(words), null),
                (Command.OpenUrl { Words: null } site, Command.OpenUrl { Words: { } seek } web) when Urls.SearchAt(site.Url, seek) is { } found => site with { Url = found, Browser = site.Browser ?? web.Browser },
                (Command.OpenUrl site, _) when words is not null && Urls.SearchAt(site.Url, words) is { } results => site with { Url = results },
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

    private const string YouTube = "https://www.youtube.com";
    private static readonly Regex Plays = new("^(?:play|watch|listen to|put on) (?:me |some )?(?<text>.+)$", RegexOptions.IgnoreCase);

    /// <summary>A page that this request has just opened takes a moment: the window as it is once `isThere`, or as it is in the end.</summary>
    private async Task<ScreenState> LoadedAsync(ScreenState screen, Func<Matcher, bool> isThere, CancellationToken ct, int most = 16)
    {
        for (var i = 0; i < most && !isThere(new Matcher(screen.Controls, screen.Items)); i++)
        {
            await Task.Delay(500, ct);
            if (_desktop.FrontWindow() is { } window) screen = _desktop.Read(window);
        }
        return screen;
    }

    /// <summary>Where a page opens when no browser was named: in the one that the person has open, and not in one they never use.</summary>
    private Move.Do Page(string address, string? browser, WindowInfo front) => Do(new Step.OpenUrl(address, browser ?? BrowserInUse(_desktop, front)));

    internal static string? BrowserInUse(IDesktop desktop, WindowInfo front) => new[] { front }.Concat(desktop.Windows()).Select(w => Urls.BrowserOf(w.Exe)).FirstOrDefault(b => b is not null)
        ?? new[] { "Google Chrome", "Microsoft Edge", "Firefox", "Brave", "Opera", "Vivaldi" }.Where(b => desktop.WindowOf(b) is not null).Select(Urls.BrowserNamed).FirstOrDefault();

    /// <summary>"Open calculator" is clear; "open the budget" has to be looked for in the window.</summary>
    private bool IsClear(Command command) => command switch
    {
        Command.Open open => open.Names.All(n => IsHere(n) || (open.Names.Count > 1 && Urls.ParseOpen("open " + n) is not null)),
        Command.OpenUrl { Searches: { } site } => _apps.Named(site) is null,
        Command.Quit { Name.Length: > 0 } quit => _apps.Resolve(quit.Name) is AppMatch.Found,
        Command.MakeFile { In: null, IsFolder: true } => _desktop.FrontWindow() is not { } front || !HasFolders.IsMatch(front.AppName + " " + front.Title),
        Command.OpenFile { Name.Length: > 0 } file => Found(file) is not null,
        Command.DeleteFile file => Exactly(file.Name, file.IsFolder, file.In) is not null,
        Command.MoveFile file => Exactly(file.Name, file.IsFolder, file.In) is not null && (file.Renames || Folder(file.To) is not null),
        _ => true,
    };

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
        if (step is Step.MakeFile made) (_recall.Made, _recall.MadeFolder) = (made.At, made.IsFolder ? made.At : _recall.MadeFolder);
        // Once it is open, "write" is about the window.
        else if (step is Step.MoveFile { To: var to }) (_recall.Made, _recall.MadeFolder) = (to, Path.HasExtension(to) ? _recall.MadeFolder : to);
        else if (step is Step.DeleteFile { At: var lost }) (_recall.Made, _recall.MadeFolder) = (_recall.Made == lost ? null : _recall.Made, _recall.MadeFolder == lost ? null : _recall.MadeFolder);
        else if (step is Step.OpenFile { At: var at }) (_recall.Made, _recall.MadeFolder) = (null, Path.HasExtension(at) ? _recall.MadeFolder : at);
        if (step is Step.Click { Element: { Role: "list item" or "data item" or "tree item" } row }) _recall.Thing = row.Label;
        _recall.Typed = step is Step.Type { Empties: false } typed ? (typed.Text, typed.Into?.Label, _window) : step is Step.Place or Step.Scroll ? _recall.Typed : null;
        if (_now is not { } job) return;
        job.Steps.Add(step);
        if (step is Step.Scroll scroll && job.Command is Command.Scroll or Command.Repeat) _recall.Scroll = new(scroll.Direction, scroll.Amount);
        job.IsOver = job.Command switch
        {
            null => job.IsOver,
            Command.Open open => job.Steps.Count >= open.Names.Count,
            Command.Find find => find.Text.Length == 0 || step is Step.Type,
            _ => true,
        };
    }

    /// <summary>The person said no to a step: it is not offered again.</summary>
    public void Refused(Step step) => _refused.Add(step.Done);

    public async Task<Move> NextAsync(ScreenState screen, CancellationToken ct)
    {
        _window = screen.Window.AppName;
        foreach (var job in _jobs)
        {
            if (job.IsOver) continue;
            _now = job;
            if (job.Steps.Count >= StepsPerJob + job.Looks) return new Move.Stuck($"\u201C{Text.OneLine(job.Clause, 80)}\u201D takes more steps than I expected.");
            // A browser tells Windows what is on its page only once somebody has asked.
            var seen = -1;
            if (job.Steps.Count == 0 && (job.Named is not null || job.Clears is not null) && _keymap.IsBrowser(screen.Window.Exe))
                screen = await LoadedAsync(screen, m => m.InPage > 2 || (m.InPage > 0 && m.InPage == seen) || (seen = m.InPage) < 0, ct, 5);
            var move = IsCalculator(screen) && Arithmetic.Next(job.Clause) is { } more ? GoOn(job, more, screen) : OfField(job, screen) is { } own ? own : job.IsOver ? null : job.Kind switch
            {
                JobKind.Command => await AtOnceAsync(job, screen, ct),
                JobKind.Question => await AnswerAsync(job, screen, ct),
                JobKind.Sum => Calculate(job, screen),
                JobKind.Switch => await SwitchAsync(job, screen, ct),
                JobKind.Fill => Fill(job, screen),
                JobKind.Edit => await EditAsync(job, screen, ct),
                JobKind.Search => Search(job, screen),
                JobKind.Write => await WriteAsync(job, screen, ct),
                _ => await ActAsync(job, screen, ct),
            };
            if (move is Move.Do step) return step with { Clause = job.Clause };
            if (move is not null) return move;
            job.IsOver = true;
        }
        return new Move.Finished(_note);
    }

    private static Move.Do Do(Step step) => new(step);

    // Commands ----------------------------------------------------------------------------

    private async Task<Move?> AtOnceAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        var window = screen.Window;
        switch (job.Command)
        {
            case Command.Scroll scroll: return Do(new Step.Scroll(scroll.Direction, scroll.Amount));
            case Command.Repeat: return _recall.Scroll is { } last ? Do(new Step.Scroll(last.Direction, last.Amount)) : new Move.Ask("More of what?");
            case Command.Press press: return Do(new Step.Press(press.Keys) { Times = press.Times });
            case Command.Place place: return Do(new Step.Place(place.Where));
            case Command.Media { Act: MediaAct.FullScreen or MediaAct.LeaveFullScreen } full: return FullScreen(full.Act == MediaAct.FullScreen, screen);
            // Nothing plays yet: then "play the video" is about a button in the window.
            case Command.Media { Act: not (MediaAct.Mute or MediaAct.Unmute or MediaAct.Volume or MediaAct.Louder) } media when !_desktop.HasPlayer && !_jobs.Any(j => j.IsOver && j.Command is not Command.Media):
                return media.Act is MediaAct.Play or MediaAct.Pause or MediaAct.Next or MediaAct.Previous ? await ActAsync(job, screen, ct) : new Move.Stuck("Nothing is playing.");
            // In a call "mute" is about its microphone. While something plays, and for "turn the sound off", it is about the PC.
            case Command.Media { Act: MediaAct.Mute or MediaAct.Unmute } when !_desktop.IsPlaying && Text.Words(job.Clause) is [var mute, ..] and { Count: <= 2 }
                && new Matcher(screen.Controls, screen.Items).Called(mute) is [{ Role: "button" or "check box" or "menu item" } own, ..]: return Do(new Step.Click(own));
            case Command.Media { Act: MediaAct.Next } when new Matcher(screen.Controls, screen.Items).Called("next") is [{ InPage: true } next, ..]: return Do(new Step.Click(next));
            case Command.Media media: return Do(new Step.Media(media.Act, media.Amount));
            case Command.Type type:
                var into = ForAddress(type.Text, screen) ?? (screen.Focused is { IsField: true } ? null : MainField(screen, job));
                var text = Spoken.For(into ?? screen.Focused, type.Text);
                return Do(new Step.Type(text, into) { Replaces = !string.IsNullOrEmpty(into?.Value) && text.Contains('@') && TakesOneAddress(into) });
            case Command.OpenUrl { Tab: { } nth } url: return InTab(url, nth, screen) ?? Page(url.Url, url.Browser, window);
            case Command.OpenUrl url: return Page(url.Url, url.Browser, window);
            // In a window without such tabs it is something to click.
            case Command.ToTab when !HasTabs(window): return await ActAsync(job, screen, ct);
            case Command.ToTab tab:
                // The keys do nothing for a tab that isn't there, and what comes next would be done to another one.
                var tabs = screen.Items.Count(i => i is { Role: "tab", InPage: false });
                if (tabs > 0 && tab.Number < 9 && tab.Number > tabs) return new Move.Stuck(tabs == 1 ? "There is only one tab." : $"There are only {tabs} tabs.");
                return Do(new Step.Press(new KeyCombo(true, false, false, false, $"{tab.Number}")));
            case Command.Open open:
                _startsApp = _apps.Resolve(open.Names[job.Steps.Count]) is AppMatch.Found { App: var started } && _desktop.WindowOf(started.Name) is null;
                return Open(open.Names[job.Steps.Count]);
            case Command.Quit { Name.Length: 0 }: return Do(new Step.CloseWindow(window.AppName));
            case Command.Quit quit: return _apps.Resolve(quit.Name) is AppMatch.Found app ? Do(new Step.CloseWindow(app.App.Name)) : null;
            case Command.CloseWindow close:
                if (close.AppName is not { } named || IsAbout(window, named)) return Do(new Step.CloseWindow(window.AppName));
                return _desktop.Windows().FirstOrDefault(w => IsAbout(w, named)) is { } other ? Do(new Step.CloseWindow(other.AppName)) : new Move.Stuck($"I see no {named} window.");
            case Command.CloseAll { IsThem: true } when _recall.Tabs > 0 && _keymap.Find(window.Exe, "close_tab") is { } closes: return Do(new Step.Press(closes) { Times = _recall.Tabs });
            case Command.CloseAll all: return CloseAll(all, window);
            case Command.MakeFile make:
                var folder = make.In is "it" or "here" && _recall.MadeFolder is { } newest ? newest
                    : make.In is null or "it" or "here" ? _desktop.FolderOf(null, window) : _desktop.FolderOf(make.In, window) ?? _desktop.FindFile(make.In, true, _recall.MadeFolder);
                return folder is null ? new Move.Stuck($"I found no folder called \u201C{make.In}\u201D.") : Do(new Step.MakeFile(Path.Combine(folder, make.Name), make.IsFolder, make.Text) { Quiet = _jobs.SkipWhile(j => j != job).ElementAtOrDefault(1)?.Command is Command.MakeFile or Command.OpenFile { Name.Length: 0 } });
            case Command.DeleteFile gone: return Exactly(gone.Name, gone.IsFolder, gone.In) is { } old ? Do(new Step.DeleteFile(old)) : new Move.Stuck($"I found nothing called \u201C{gone.Name}\u201D.");
            case Command.MoveFile move:
                if (Exactly(move.Name, move.IsFolder, move.In) is not { } from) return new Move.Stuck($"I found nothing called \u201C{move.Name}\u201D.");
                if (move.Renames) return Do(new Step.MoveFile(from, Path.Combine(Path.GetDirectoryName(from)!, move.IsFolder || Path.HasExtension(move.To) ? move.To : move.To + Path.GetExtension(from)), false));
                return Folder(move.To) is { } aim ? Do(new Step.MoveFile(from, Path.Combine(aim, Path.GetFileName(from)), move.Copies)) : new Move.Stuck($"I found no folder called \u201C{move.To}\u201D.");
            case Command.OpenFile open: return (open.Name.Length == 0 ? _recall.Made : Found(open)) is { } there ? Do(new Step.OpenFile(there)) : new Move.Stuck("I don't see what to open.");
            case Command.WriteFile write: return _recall.Made is { } target ? Do(new Step.WriteFile(target, write.Text)) : new Move.Stuck("I don't know which file you mean.");
            case Command.Shortcut { Name: "undo" } when _recall.HasPlaced: return Do(new Step.Place(WindowPlace.Restore));
            case Command.Shortcut shortcut:
                // A browser that was just started brings the first tab along.
                var times = shortcut.Times - (_startsApp && shortcut.Name is "new_tab" or "new_window" ? 1 : 0);
                if (times == 0) return null;
                return _keymap.Find(window.Exe, shortcut.Name) is { } keys ? Do(new Step.Press(keys) { Times = times }) : new Move.Stuck($"{window.AppName} has no \u201C{shortcut.Verb}\u201D that I know of.");
            case Command.Find find:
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
        var tab = there is not null && EmptyTab.IsMatch(there.Label) ? there : tabs.FirstOrDefault(t => EmptyTab.IsMatch(t.Label)) ?? (url.IsAlone ? there : null);
        return tab is null ? null : Do(new Step.OpenUrl(url.Url, name) { At = tab, In = window });
    }

    private static readonly Regex EmptyTab = new(@"^(?:new (?:incognito |inprivate )?tab|jauna cilne|neuer tab|nouvel onglet|nueva pesta\u00F1a|nuova scheda|nieuw tabblad|nowa karta|nova guia|yeni sekme|\u041D\u043E\u0432\u0430\u044F \u0432\u043A\u043B\u0430\u0434\u043A\u0430|\u65B0\u3057\u3044\u30BF\u30D6|\u65B0\u6807\u7B7E\u9875|\u0928\u092F\u093E \u091F\u0948\u092C)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Which window or windows "close all …" is about. Tabs are the browser's, also when something else is in front.</summary>
    private Move CloseAll(Command.CloseAll all, WindowInfo front)
    {
        var windows = _desktop.Windows();
        if (windows.All(w => w.Handle != front.Handle)) windows = [front, .. windows];
        var tabs = all.Tabs;
        // "Close them all" in an app without tabs is about the app.
        if (all.IsThem && !HasTabs(front)) return Do(new Step.CloseWindow(front.AppName));
        // "Close all YouTube tabs" is about pages, "close all Chrome tabs" about a browser.
        var (app, about) = (all.App, all.About);
        if (about is not null && windows.Any(w => IsApp(w, about))) (app, about) = (about, null);
        if (tabs)
        {
            var one = app is null ? HasTabs(front) ? front : windows.FirstOrDefault(w => _keymap.IsBrowser(w.Exe)) : IsApp(front, app) ? front : windows.FirstOrDefault(w => IsApp(w, app));
            if (one is null) return new Move.Stuck(app is null ? "I see no tabs that are open." : $"I see no {app} window.");
            return Do(new Step.CloseTabs(one) { About = about, ButThis = all.ButThis, Except = all.Except });
        }
        var those = windows.Where(w => (app is null || IsApp(w, app)) && (about is null || IsAbout(w, about)) && !(all.ButThis && w.Handle == front.Handle) && !(all.Except is { } kept && IsAbout(w, kept))).ToList();
        if (those.Count == 0) return new Move.Stuck((about ?? app) is { } named ? $"I see no {named} window." : "No other window is open.");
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

    private Move? Open(string name) =>
        _apps.Resolve(name) is AppMatch.Found found ? Do(new Step.OpenApp(found.App)) : WindowsPlaces.Find(name) is { } place ? Do(new Step.OpenApp(place)) : null;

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
            else if ((await _desktop.ReadPictureAsync(screen.Window)).FirstOrDefault(l => IsWritten(l.Text, name)) is { } line) found.Add(new Element("text", line.Text) { Bounds = line.Bounds });
        }
        return found.Count == 0 ? new Move.Stuck($"I don't see \u201C{target}\u201D in {screen.Window.AppName}.") : Do(new Step.Point(found[0]) { Others = [.. found.Skip(1)] });
    }

    private static string[] Listed(string names) => Regex.Split(names, @"\s*,\s*(?:and )?|\s+and\s+", RegexOptions.IgnoreCase);

    private static bool IsWritten(string line, string name)
    {
        var (seen, wanted) = (Text.Normalized(line), Wanted.Of(name).Name);
        return wanted.Length > 0 && (seen == wanted || (wanted.Length >= 6 && Text.Distance(seen, wanted) == 1 && Text.SameDigits(seen, wanted)));
    }

    // Questions and sums ------------------------------------------------------------------

    private async Task<Move> AnswerAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        // About a page that this request opened: not before it is filled.
        var seen = -1;
        if (_jobs.Any(j => j.IsOver && j.Command is Command.OpenUrl)) await LoadedAsync(screen, m => m.Count > 25 && m.Count == seen || (seen = m.Count) < 0, ct, 10);
        return Answer(job, screen);
    }

    private Move Answer(Job job, ScreenState screen) => Implied(job, screen) is { } app ? Do(new Step.OpenApp(app)) : new Move.Answer(_jobs.Count == 1 ? job.Clause : $"{job.Clause} (said after: {_goal})") { Clause = job.Clause };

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
        var clicked = job.Steps.Any(s => s is Step.Click { Element.IsSwitch: true });
        if ((wanted.Find(screen.Controls) ?? OnThisPage(job, wanted, screen)) is { } found)
        {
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
        if (old is null) return new Move.Stuck("There is no text yet.");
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
        var text = Spoken.For(field, words);
        return Do(new Step.Type(text, field) { Replaces = !string.IsNullOrEmpty(field?.Value) && (anew || (text.Contains('@') && TakesOneAddress(field))) });
    }

    private static readonly KeyCombo Enter = new(false, false, false, false, "enter");

    // Searching ------------------------------------------------------------------------------

    private Move? Search(Job job, ScreenState screen)
    {
        if (job.HasWritten) return job.Steps[^1] is Step.Type ? Do(new Step.Press(Enter)) : null;
        // "Search Spotify for jazz"
        if (job.Steps.Count == 0 && (job.About ?? job.Site) is { } place && _apps.Named(place) is { } own && !IsAbout(screen.Window, own.Name)) return Do(new Step.OpenApp(own));
        // "Look up the flight confirmation email" means a mail there is; "search for email tips" does not.
        if ((job.About is not null || Text.Words(job.Words!) is ["the" or "my" or "our", ..]) && Implied(job, screen) is { } app) return Do(new Step.OpenApp(app));
        if (job.Site is { } site && _apps.Named(site) is null && job.Steps.Count == 0 && !Text.HasPhrase(screen.Window.AppName, site))
        {
            job.HasWritten = job.IsOver = true;
            return Page(Urls.WebSearch($"{job.Words} {site}"), null, screen.Window);
        }
        // "Find the wifi password" with that very row in the window.
        if (job.Verb == "find")
        {
            if (job.Clicks > 0 && screen.Focused is not { IsField: true }) return null;
            if (job.Clicks == 0 && new Matcher(screen.Controls.Where(c => !c.IsField), screen.Items).OnlyOne(job.Clause) is { } there) return Click(there, job);
        }
        var fields = screen.Controls.Where(c => c is { Enabled: true, IsField: true }).ToList();
        var field = FieldEntry.FieldCalled("search", fields) ?? fields.FirstOrDefault(f => f.Focused && Safety.IsSearchOrAddress(f)) ?? fields.FirstOrDefault(Safety.IsSearchOrAddress);
        if (field is not null) return Write(job, job.Words!, field, true);
        if (job.Steps.Count > 0) return Write(job, job.Words!, screen.Focused is { IsField: true } focused ? focused : null);
        // A magnifying glass that opens the field.
        if (screen.Controls.FirstOrDefault(c => c is { Enabled: true, Role: "button" or "menu item" or "tab" } && Safety.IsSearch(c) && Text.Words(c.Label).Count <= 3) is { } opener) return Click(opener, job);
        if (job.Verb is "google" or "look" || _keymap.IsBrowser(screen.Window.Exe) || (job.IsOver = (job.Verb == "search" && NoSearch.Contains(Path.GetFileNameWithoutExtension(screen.Window.Exe).ToLowerInvariant()) && Regex.IsMatch(job.Clause, @"\bsearch for\b", RegexOptions.IgnoreCase)))) return Page(Urls.WebSearch(job.Words!), null, screen.Window);
        return _keymap.Find(screen.Window.Exe, "find") is { } keys ? Do(new Step.Press(keys)) : new Move.Ask($"I see no search field in {screen.Window.AppName}. Where should I search?");
    }

    /// <summary>Editors and terminals: "search for" is about the web there, and "find" about the text.</summary>
    private static readonly HashSet<string> NoSearch = ["code", "cursor", "windsurf", "devenv", "notepad", "notepad++", "windowsterminal", "cmd", "powershell", "pwsh", "calculatorapp", "applicationframehost"];

    // Writing ---------------------------------------------------------------------------------

    private async Task<Move?> WriteAsync(Job job, ScreenState screen, CancellationToken ct)
    {
        if (job.Steps.Count == 0 && Implied(job, screen) is { } app) return Do(new Step.OpenApp(app));
        // "Put the glass kettle in my bag" is a button in a shop and nothing to type.
        if (job.WordsUnclear && job.Steps.Count == 0 && new Matcher(screen.Controls, screen.Items).Inside(job.Clause) is { } inside) { job.IsOver = true; return Click(inside, job); }
        if (job.WordsUnclear) job.Say(await WordsOfAsync(job.Clause, ct));
        var controls = screen.Controls.Where(c => c.Enabled).ToList();

        // The mail that is replied to, or the file that gets a new name.
        if (job.About is { } about && !job.HasOpenedAbout)
        {
            job.HasOpenedAbout = true;
            var rows = controls.Where(c => c.Role is "list item" or "data item" or "tree item" or "tab");
            if (new Matcher(rows, screen.Items).OnlyOne(about) is { Selected: false } row) return Click(row, job, opens: job.Verb != "rename");
        }
        if (job.Maker is { } maker && !job.HasMade)
        {
            job.HasMade = true;
            if (MakerIn(controls, job, maker) is { } button) return Click(button, job);
            if (job.NewThing is { } thing && ByMenuOrKeys($"new {thing}", screen.Window) is { } made) return Do(made);
            if (maker == "rename" && ByMenuOrKeys("rename", screen.Window) is { } renaming) return Do(renaming);
            if (maker == "forward") return new Move.Stuck($"I see no \u201CForward\u201D in {screen.Window.AppName}.");
            if (maker == "rename") return Do(new Step.Press(new KeyCombo(false, false, false, false, "f2")));
        }

        var used = job.Steps.OfType<Step.Type>().ToList();
        List<FieldEntry> entries = [.. job.Entries];
        if (job.Title is { } title) entries.AddRange([new(title, "title"), new(title, "name"), new(title, "subject")]);
        foreach (var entry in entries)
        {
            var field = FieldEntry.FieldCalled(entry.Field, controls);
            if (used.Any(t => t.Text == entry.Text || t.Text == Spoken.For(t.Into, entry.Text))) continue;
            if (field is not null) return Do(new Step.Type(Spoken.For(field, entry.Text), field));
        }
        // Without a field of its own the title is the first line.
        var words = job.Words;
        if (job.Title is { } first && !used.Any(t => t.Text == first)) words = words is null ? first : $"{first}\n{words}";
        if (words is null) return job.Steps.Count > 0 ? null : await ActAsync(job, screen, ct);
        if (job.HasWritten) return job.EndsWithEnter && job.Steps[^1] is Step.Type ? Do(new Step.Press(Enter)) : null;

        // The field that got the subject is not the one for the message.
        var target = ForAddress(words, screen) ?? controls.FirstOrDefault(c => c is { Focused: true, IsField: true } && !used.Any(t => t.Into?.Label == c.Label)) ?? MainField(screen, job);
        if (target is null && controls.Where(c => c is { IsField: true, IsPassword: false }).ToList() is { Count: > 0 } fields
            && await PickAsync(new Matcher(fields, screen.Items), job.Clause, _ => true, ct) is { P: >= Sure } pick) target = pick.Element;
        return target is null && job.Steps.Count == 0 ? new Move.Ask($"Where should I type \u201C{Text.OneLine(words, 60)}\u201D?") : Write(job, words, target);
    }

    /// <summary>The words to type, when the request has them but not in a way the rules know.</summary>
    private async Task<string?> WordsOfAsync(string clause, CancellationToken ct)
    {
        var reply = await _model.GenerateAsync(Prompts.WordsToType, $"Request: {Text.OneLine(clause, 300)}\nTyped:", 40, null, ct);
        var said = Text.Unquoted(reply.Split('\n')[0]).TrimEnd('.');
        // It may only point: words that the person did not say are never typed.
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
        if (job.Steps.LastOrDefault() is Step.OpenApp && LeftOver(job, screen).Count == 0) return null;
        if (Matcher.IsAboutVideos(job.Clause) && _jobs.Any(j => j.IsOver && j.Command is Command.OpenUrl))
        {
            var links = 0;
            // There already, or the page is and has none in view.
            screen = await LoadedAsync(screen, m => m.Videos().Count > 0 || (m.Links is var now && now > 25 && now == links) || (links = now) < 0, ct, job.Looks == 0 ? 9 : 2);
            // An advertisement can fill the first screen.
            if (job.Looks < Scrolls && _keymap.IsBrowser(screen.Window.Exe) && new Matcher(screen.Controls, screen.Items).Videos().Count == 0)
            {
                job.Looks++;
                return Do(new Step.Scroll(Direction.Down, 1) { Seeks = true });
            }
        }

        var usable = screen.Controls.Where(c => !_refused.Contains(new Step.Click(c).Done)).ToList();
        var matcher = new Matcher(usable, screen.Items);
        // "The email about the invoice" is no file that happens to be called invoice.
        var elsewhere = job.Steps.Count == 0 && !matcher.Called(job.Clause).Any(e => Text.Normalized(e.Label) == Text.Normalized(Wanted.NameIn(job.Clause))) ? Named(job.Clause, screen) ?? Implied(job, screen) : null;
        if (elsewhere is not null) return Do(new Step.OpenApp(elsewhere));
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
        if (BySaying(job, matcher, screen) is { } said) return said;
        if (ThatOne(job, matcher) is { } first) return first;
        // "Taski, Pinterest": the name and no more.
        if (job.Steps.Count == 0 && _apps.Named(job.Clause) is { } called) return Do(new Step.OpenApp(called));
        if (job.Steps.Count == 0 && Urls.HomeOf(job.Clause) is { } home) { job.IsOver = true; return Page(home, null, screen.Window); }
        // "Open Khan Academy" in a browser, and nothing on the page is called that: the web knows it.
        var name = Urls.NameIn(job.Clause);
        if (name is not null && Text.Words(name).Where(w => !Lexicon.IsSmall(w)).ToList() is var parts && !screen.Items.Any(i => i.InPage && Text.Words(i.Label).Any(parts.Contains)) && _keymap.IsBrowser(screen.Window.Exe) && !job.Steps.Any(s => s is Step.OpenUrl) && _keymap.Find(screen.Window.Exe, Text.Normalized(name).Replace(' ', '_')) is null)
        {
            job.IsOver = true;
            _note = $"I searched for \u201C{Text.OneLine(name, 60)}\u201D. Say \u201Copen the first result\u201D.";
            return Page(Urls.WebSearch(name), null, screen.Window);
        }

        // A menu of the classic kind tells Windows all its commands, open or not.
        if (Menu(job, screen.Window) is { } menu) return Do(menu);

        Move? maybe = null;
        var isNear = false;
        if (await PickAsync(matcher, job.Clause, e => Fits(e, job), ct) is { P: >= Likely } pick)
        {
            var twins = usable.Where(u => u.Enabled && u.Role == pick.Element.Role && u.Label == pick.Element.Label).ToList();
            if (Which(twins, matcher, job.Clause, screen) is not { } one) return new Move.Ask(TooMany(twins));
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
            var isGuess = !isNear && (name is not null || JustClick.Contains(job.Verb));
            maybe = Click(one, job, isOther || isGuess ? Math.Min(pick.P, Sure - 0.01) : pick.P);
            // A pick that has nothing in common with the words waits until the rest of the list was seen.
            if (pick.P >= Sure && !isOther && !isGuess && (isNear || pick.P >= 0.9 || !(screen.Partial || screen.HasAbove) || job.Looks >= Scrolls)) return maybe;
        }

        if (maybe is null && matcher.Heard(job.Clause) is { } heard) maybe = Click(heard, job, Likely);

        // Some apps leave out buttons in what they tell Windows, but the words are in plain sight.
        var lines = (await _desktop.ReadPictureAsync(screen.Window)).Where(l => IsWritten(l.Text, job.Clause)).ToList();
        if (lines.Count == 1) return Do(new Step.ClickPoint(lines[0].Bounds.CenterX, lines[0].Bounds.CenterY, lines[0].Text));
        if (maybe is not null && isNear) return maybe;
        if (LookOn(job, screen) is { } way) return Do(new Step.Scroll(way, 2) { Seeks = true });
        if (maybe is not null) return maybe;
        if (job.Aside < 3 && usable.FirstOrDefault(c => c.Enabled && c.Role is "button" or "link" && Lexicon.All.Any(l => l.More.Contains(Text.Normalized(c.Label)))) is { } more)
        {
            job.Aside++;
            return Do(new Step.Click(more));
        }
        return Elsewhere(job, screen) ?? new Move.Stuck($"I don't see \u201C{Text.OneLine(Wanted.NameIn(job.Clause), 60)}\u201D in {screen.Window.AppName}.");
    }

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

    /// <summary>What the words alone settle.</summary>
    private static readonly Regex Mails = new(@"^(?:(?:go\s+to|open|show(?:\s+me)?|read)\s+)?(?:the\s+)?(?<way>next|previous)\s+(?:e-?mail|mail|message|conversation|one)$", RegexOptions.IgnoreCase);

    private Move? BySaying(Job job, Matcher matcher, ScreenState screen)
    {
        // The next mail is an older one.
        if (Mails.Match(job.Clause) is { Success: true } turn && matcher.Called(turn.Groups["way"].Value).Count == 0
            && matcher.Called(turn.Groups["way"].Value.Equals("next", StringComparison.OrdinalIgnoreCase) ? "older" : "newer") is [{ Enabled: true } page, ..]) return Click(page, job);
        if (matcher.Called(job.Clause) is { Count: > 0 } called)
        {
            if (Which(called, matcher, job.Clause, screen) is { } one) return Click(one, job);
            // The same command in a menu and on a button does the same.
            if (called.Where(c => c.Role == "button").ToList() is [var button] && called.All(c => c.Role is "button" or "menu item" or "link" or "text")) return Click(button, job);
            return new Move.Ask(TooMany(called));
        }
        var (twins, inRow) = matcher.ByRow(job.Clause, _goal);
        if (inRow is not null) return Click(inRow, job);
        if (matcher.Inside(job.Clause) is { } inside) return Click(inside, job);
        if (WithThing(job, matcher, screen) is { } step) return step;
        if (matcher.Nth(job.Clause) is { } nth) return Click(nth, job);
        if (matcher.OnlyOne(job.Clause) is { } only) return Click(only, job);
        // "The pull request that adds dark mode": what comes after "that" is its name.
        if (Regex.Match(job.Clause, @"\b(?:called|named|titled|about|with|that|which|saying) (?<name>\S+ .+)$", RegexOptions.IgnoreCase) is { Success: true } named
            && matcher.OnlyOne(named.Groups["name"].Value) is { Role: not ("button" or "menu item") } about) return Click(about, job);
        return twins.Count > 1 ? new Move.Ask(TooMany(twins)) : null;
    }

    /// <summary>
    /// "Archive the mail from Dana": the mail first, then what archives it. A button may stand in the row
    /// itself, or come up only once the row is chosen; some apps have a menu or a key for it instead.
    /// </summary>
    private Move? WithThing(Job job, Matcher matcher, ScreenState screen)
    {
        if (Lexicon.IsReaching(job.Verb) || Deed(job) is not { } deed) return null;
        var buttons = matcher.Called(deed.Verb).Where(b => b.Role is "button" or "split button" or "menu item").ToList();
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
        if (matcher.InRow(twins, _goal) is { } named) return named;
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
        if (element.Role is not ("button" or "menu item" or "split button" or "link")) return true;
        var label = Text.Words(element.Label);
        // A menu with the name of the app is on every page of it.
        if (label.Count == 0 || Text.Normalized(element.Label) == Text.Normalized(_window)) return false;
        var said = Text.Words(_goal);
        // "Export this page" is not done by opening an article with "export" in its title.
        if (element.Role == "link" && label.Count > 3 && !Lexicon.IsReaching(job.Verb) && !label[0].StartsWith(job.Verb, StringComparison.Ordinal)
            && !Wanted.Of(job.Clause).Words.Any(w => w != job.Verb && label.Any(l => Matcher.Closeness(w, l) >= 0.6))) return false;
        if (Lexicon.IsSaidOnly(label[0]) && !said.Any(w => Matcher.Closeness(w, label[0]) >= 0.6)) return false;
        return label.Count == 1 || !Lexicon.IsMaker(label[0]) || said.Any(Lexicon.IsMaker) || job.Kind == JobKind.Write;
    }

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
        for (var i = 1; i < words.Count; i++)
        {
            // "Pause Spotify" names the app right after the verb, and nothing else.
            if (i == 1 && _apps.Named(string.Join(' ', words.Skip(1))) is { } whole && !IsAbout(window, whole.Name) && !IsThing(string.Join(' ', words.Skip(1)), words[0], screen)) return whole;
            if (words[i - 1] is not ("open" or "launch" or "start" or "in" or "to" or "on" or "from")) continue;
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
        if (topic.Name is "messages" or "mail" && Safety.SendsMessages(window)) return true;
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
