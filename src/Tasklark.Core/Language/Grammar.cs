using System.Text.RegularExpressions;

namespace Tasklark;

public enum Direction { Up, Down }

public enum WindowPlace
{
    Maximize, Minimize, Restore, LeftHalf, RightHalf, TopHalf, BottomHalf, TopLeft, TopRight, BottomLeft, BottomRight, Center,
    OtherScreen, HalfWidth, Narrower, Wider, Shorter, Taller, Smaller, Bigger,
}

/// <summary>A request the rules understand on their own, without the model.</summary>
public abstract record Command
{
    public sealed record Scroll(Direction Direction, int Amount) : Command
    {
        /// <summary>"The channel list", "on the left": a part of the window that scrolls by itself.</summary>
        public string? At { get; init; }
    }
    /// <summary>"Page 5" (`Number`; -1 is the last), or so many pages on or back (`By`).</summary>
    public sealed record ToPage(int? Number, int By) : Command;
    public sealed record ToLine(int Number) : Command;
    /// <summary>"Open Downloads and Documents in two tabs".</summary>
    public sealed record FolderTabs(IReadOnlyList<string> Folders) : Command;
    /// <summary>`Name` is looked up in keymap.json, for the app in front.</summary>
    public sealed record Shortcut(string Name) : Command
    {
        /// <summary>"next_tab" for a person: "next tab".</summary>
        public string Verb => Name.Replace('_', ' ').Replace("prev ", "previous ");
        public int Times { get; init; } = 1;
    }
    public sealed record Find(string Text) : Command;
    public sealed record Press(KeyCombo Keys) : Command { public int Times { get; init; } = 1; }
    public sealed record Type(string Text) : Command;
    /// <summary>No name: the app in front.</summary>
    public sealed record Quit(string Name) : Command;
    public sealed record CloseWindow(string? AppName) : Command
    {
        /// <summary>"Close this": what can be seen, and not "the window".</summary>
        public bool IsThis { get; init; }
    }
    /// <summary>Tabs or whole windows, as many as there are. `About`: only those of this app or page.</summary>
    public sealed record CloseAll(bool Tabs) : Command
    {
        public string? About { get; init; }
        public string? App { get; init; }
        /// <summary>All but the one in front.</summary>
        public bool ButThis { get; init; }
        public string? Except { get; init; }
        /// <summary>"Close them all": whatever is in front has to say what they are.</summary>
        public bool IsThem { get; init; }
        /// <summary>"Close both".</summary>
        public bool AreTwo { get; init; }
    }
    /// <summary>"Close Instagram", "close the YouTube tab": a page by its name.</summary>
    public sealed record CloseCalled(string Name) : Command;
    /// <summary>"Close the website": the page in front, or the folder.</summary>
    public sealed record ClosePage : Command { public bool IsFolder { get; init; } }
    public sealed record Open(IReadOnlyList<string> Names) : Command;
    public sealed record OpenUrl(string Url, string? Browser) : Command
    {
        /// <summary>The name it was called by, when nothing but the name was said: an app of that name goes first.</summary>
        public string? Site { get; init; }
        /// <summary>The site that is searched, when no browser was named: an app of that name searches better.</summary>
        public string? Searches { get; init; }
        /// <summary>What the whole web is searched for: on a site that was just opened it is searched there.</summary>
        public string? Words { get; init; }
        /// <summary>"In the second tab": an empty one that is there already is used for it.</summary>
        public int? Tab { get; init; }
        /// <summary>Only this one page was asked for: then that tab may hold another page so far.</summary>
        public bool IsAlone { get; init; }
        /// <summary>One of several, each in a tab of its own.</summary>
        public bool IsNew { get; init; }
        /// <summary>"Here", "in this tab": the page in front makes room for it.</summary>
        public bool Here { get; init; }
        /// <summary>What the page was called, when a tab that shows it already will do: "go to YouTube", "back to Gmail".</summary>
        public string? Name { get; init; }
        /// <summary>"Go to YouTube and search for cats": the results take the place of the page that shows it.</summary>
        public bool IsFound { get; init; }
        /// <summary>"Back to YouTube": it has to be there already, so nothing is loaded anew.</summary>
        public bool IsBack { get; init; }
    }
    /// <summary>To a tab that is there, counted from the left; 9 is the last one, and 0 the one in front.</summary>
    public sealed record ToTab(int Number) : Command
    {
        /// <summary>"In the second tab", said after a breath: where the page that was just opened belongs.</summary>
        public bool Amends { get; init; }
    }
    /// <summary>To the tab that shows this.</summary>
    public sealed record ToTabCalled(string Name) : Command;
    /// <summary>"In Chrome", "Chrome": there, with the page that was just opened in another browser.</summary>
    public sealed record InBrowser(string Browser) : Command;
    /// <summary>The browser's own settings or extensions. No name: of the one that is in use.</summary>
    public sealed record OwnPage(string Page, string? Browser) : Command;
    /// <summary>On the page in front, by its own field; without words the field gets the keyboard.</summary>
    public sealed record Search(string Text) : Command;
    public sealed record Point(string Target) : Command;
    /// <summary>"Click this", "what does this do?": whatever is under the mouse.</summary>
    public sealed record UnderMouse(bool Click) : Command;
    /// <summary>"More" goes on scrolling. `All`, "do that again", is the whole request before.</summary>
    public sealed record Repeat(bool All = false) : Command;
    public sealed record Stop : Command;
    public sealed record Place(WindowPlace Where) : Command;
    /// <summary>`Amount`: seconds for a place in what plays, percent for the volume.</summary>
    public sealed record Media(MediaAct Act, double Amount = 0) : Command;
    /// <summary>`Amount`: percent of the brightness, or how much more of it.</summary>
    public sealed record Pc(PcAct Act, double Amount = 0) : Command;
    /// <summary>"Switch window": to the one that was in front before.</summary>
    public sealed record OtherWindow : Command;
    /// <summary>The page in front in another language, by the short name of that.</summary>
    public sealed record TranslatePage(string To) : Command;
    /// <summary>The weather, the news, pictures of something: a page of the web that has it. `About`: a word for what it is.</summary>
    public sealed record LookUp(string Url, string About) : Command;
    /// <summary>A song or a video by its name.</summary>
    public sealed record Play(string What) : Command
    {
        /// <summary>"Play some music": whatever comes first.</summary>
        public bool IsAnything { get; init; }
        /// <summary>"Search for lofi and play it": not what is on the page now.</summary>
        public bool IsSought { get; init; }
    }
    public sealed record SkipAd : Command;
    /// <summary>What is open, and how many.</summary>
    public sealed record Tell(OpenThing What, bool Counts) : Command
    {
        /// <summary>"In Chrome", or "browser" for any of them.</summary>
        public string? Browser { get; init; }
    }
    /// <summary>`In`: a folder by its name, or "it" for the one made last; null for where the person is.</summary>
    public sealed record MakeFile(bool IsFolder, string Name, string? In) : Command
    {
        public string Text { get; init; } = "";
        /// <summary>"New folder" and no more: any name that is free will do.</summary>
        public bool IsUnnamed { get; init; }
    }
    /// <summary>No name: what was made last.</summary>
    public sealed record OpenFile(string Name, bool IsFolder) : Command { public string? In { get; init; } }
    /// <summary>To the recycle bin, never for good.</summary>
    public sealed record DeleteFile(string Name, bool IsFolder, string? In) : Command;
    /// <summary>To a folder, or to a new name where it is. No name: what was made last.</summary>
    public sealed record MoveFile(string Name, bool IsFolder, string To) : Command
    {
        public bool Renames { get; init; }
        public bool Copies { get; init; }
        /// <summary>Nothing in the words says that it is a file: "move the passport scan to the insurance folder".</summary>
        public bool IsLoose { get; init; }
        public string? In { get; init; }
    }
    /// <summary>What is in front, under a new name. `In` as with `MakeFile`.</summary>
    public sealed record SaveAs(string Name, string? In) : Command;
    /// <summary>"Make a note: buy milk".</summary>
    public sealed record Note(string Text) : Command;
    /// <summary>"Shut down the computer", "turn off the screen".</summary>
    public sealed record Power(PowerAct Act) : Command;
    /// <summary>A timer (`After`), an alarm (`At`) or a reminder of `Text`, rung by Tasklark itself.</summary>
    public sealed record Alarm(TimeSpan? After, TimeOnly? At, string Text) : Command
    {
        /// <summary>"7 pm", and not just "7".</summary>
        public bool IsClear { get; init; }
        public bool Tomorrow { get; init; }
    }
    public sealed record CancelAlarms : Command;
    public sealed record EmptyBin : Command;
    /// <summary>A page of the Windows settings by its address, such as "display".</summary>
    public sealed record SettingsPage(string Page, string Name) : Command;
    /// <summary>More words for the file that was made last.</summary>
    public sealed record WriteFile(string Text) : Command;
}

public static class Grammar
{
    /// <summary>The commands a request is made of; null as soon as one clause is not a plain command.</summary>
    public static IReadOnlyList<Command>? Parse(string request)
    {
        var said = Phrasing.WithoutOpening(request);
        if (said.Length == 0) return null;
        if (Clause(said) is { } whole) return whole;
        var clauses = Clauses.Split(said);
        if (clauses.Count < 2) return null;
        var all = new List<Command>();
        foreach (var clause in clauses)
        {
            if (Clause(clause) is not { } commands) return null;
            all.AddRange(commands);
        }
        return all;
    }

    /// <summary>One clause. "Press 7, 8 and 9" is one, and three keys.</summary>
    public static IReadOnlyList<Command>? Clause(string clause)
    {
        clause = Everyday.InShort(clause);
        if (Everyday.Parse(Phrasing.WithoutEnding(clause)) is { } everyday) return everyday;
        if (TabWords.Parse(Phrasing.WithoutEnding(clause)) is { } tab) return tab;
        if (PageWords.Parse(Phrasing.WithoutEnding(clause)) is { } pages) return pages;
        if (Urls.ParseOpen(clause) is { } url) return [url];
        // With its polite ending first off, then as it stands: "type thanks" types that word.
        var bare = Phrasing.WithoutEnding(clause);
        if (CloseWords.Parse(bare) is { } all) return [all];
        if (FileWords.Making(bare) is { } made) return [made];
        if (FileWords.MakingSeveral(bare) is { } several) return several;
        if (FileWords.Changing(bare) is { } change) return [change];
        if (FileWords.Opening(bare) is { } file) return [file];
        if (FileWords.Saving(bare) is { } saved) return [saved];
        if (Notes.Match(clause) is { Success: true } note && !ThenWrites.IsMatch(clause) && !ThenSaves.IsMatch(clause)) return [new Command.Note(note.Groups["text"].Value)];
        if (Whole.Match(bare) is { Success: true } whole) return [new Command.Shortcut("select_all"), new Command.Shortcut(whole.Groups["act"].Value.ToLowerInvariant())];
        if (SystemWords.Parse(bare) is { } system) return system;
        if (WindowWords.Parse(bare) is { } windows) return windows;
        if (Counted(bare) is { } counted) return counted;
        if (MediaWords.Parse(bare) is { } media) return [media];
        if (PcWords.Parse(bare) is { } pc) return [pc];
        if (OpenWords.Parse(bare) is { } asked) return [asked];
        if (PlayWords.Parse(bare) is { } play) return [play];
        if (OwnPage(bare) is { } own) return [own];
        if (NewDocument(bare) is { } document) return document;
        if (WebWords.Translating(bare) is { } language) return [new Command.TranslatePage(language)];
        if (WebWords.Parse(bare) is { } look) return [look];
        return FromIntent(bare, clause) ?? (bare.Length == clause.Length ? null : FromIntent(clause, clause));
    }

    private static readonly Regex Notes = new(
        @"^(?:(?:make|write|take|create|add|start|save|jot)(?: me)?(?: down)? (?:a|an|another|one) (?:(?:new|quick|short|little) )?note(?:[:,]| (?:that says|that|saying|which says|to|of))?|note(?: down)?(?:[:,]| that)?|jot down[:,]?) (?!(?:in|on|to|from|for|about|with|called|named|titled|down|and|then|this|it|here)\b)(?<text>\S.*)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Start a new note, write …", "a note that says … and save it as …": the note ends where the next command begins.</summary>
    private static readonly Regex ThenWrites = new(@"^(?:start|create|open|make|add) (?:a|an|another|one) (?:(?:new|quick|short|little|empty|blank) )*note, (?:(?:and|then) )*(?:write|type|put|say|enter)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex ThenSaves = new(@"(?:,\s*|\s+(?:and|then)\s+)(?:(?:and|then)\s+)*save (?:it|this|that|the (?:note|file))(?: (?:as|in|to|under|on) \S.*)?[.!]?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex OwnPages = new(
        @"^(?:(?:open|show|go to|take me to)(?: me)? )?(?:the |my )?(?:(?<name>chrome|google chrome|edge|microsoft edge|firefox|brave|browser)(?:'s|s)? (?<page>settings|options|extensions|add-?ons)|(?<page>settings|options|extensions|add-?ons) (?:of|in|for|from) (?:the |my )?(?<name>chrome|google chrome|edge|microsoft edge|firefox|brave|browser)|(?<page>extensions))$"
        + @"|^(?<page>update) (?:the |my )?(?<name>chrome|google chrome|edge|microsoft edge|firefox|brave|browser)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Open Chrome settings": those of Windows are something else.</summary>
    private static Command.OwnPage? OwnPage(string clause)
    {
        if (OwnPages.Match(clause) is not { Success: true } match) return null;
        var page = match.Groups["page"].Value.ToLowerInvariant();
        return new(page.StartsWith("add", StringComparison.Ordinal) ? "extensions" : page is "options" ? "settings" : page, match.Groups["name"].Value.ToLowerInvariant() is var name && name is "browser" ? "browser" : name.Length == 0 ? null : Urls.BrowserNamed(name));
    }

    private static readonly Regex Documents = new(
        @"^(?:open|make|start|create|give me|i need|i want)(?: up)?(?: me)? (?:(?:an?|another|one more|the) )?(?:(?:new|blank|empty|fresh) )*(?<app>(?:ms |microsoft )?(?:word|excel|powerpoint|power point)|notepad|paint)(?: (?<thing>documents?|docs?|files?|sheets?|spreadsheets?|workbooks?|presentations?|slides?|slide ?show|notes?|drawings?|pictures?))$"
        + @"|^(?:open|make|start|create)(?: me)? (?:an?|another) (?:(?:new|blank|empty) )*(?:document|doc|file|sheet|spreadsheet|workbook|presentation|note) in (?<app>(?:ms |microsoft )?(?:word|excel|powerpoint|power point)|notepad)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Create a Word document", "a new Excel sheet": the app, and in it an empty one.</summary>
    private static IReadOnlyList<Command>? NewDocument(string clause) =>
        Documents.Match(clause) is { Success: true } match ? [new Command.Open([Regex.Replace(match.Groups["app"].Value.ToLowerInvariant(), "^(?:ms|microsoft) |(?<=power) (?=point)", "")]), new Command.Shortcut("new_file")] : null;

    /// <summary>"Copy everything": nothing is marked for that yet.</summary>
    private static readonly Regex Whole = new(
        @"^(?<act>copy|cut) (?:all(?: of (?:it|this|that))?|everything|the whole thing|all (?:the |of the |this |that )?(?:text|words|contents?)|(?:the|this) (?:whole|entire|full) (?:text|page|document|note|file|contents?))(?: (?:here|(?:in|on|from) (?:this|the|that) (?:page|document|file|note|window|screen)))?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private const int Most = 50;
    private static readonly HashSet<string> Opens = ["open", "make", "start", "launch", "create", "add"], News = ["new", "more", "empty", "blank", "extra", "fresh", "other", "different", "separate", "single"];

    private static int? CountOf(string word) => int.TryParse(word, out var n) || Lexicon.English.Numbers.TryGetValue(word, out n) ? n is >= 1 and <= Most ? n : null : null;

    /// <summary>"Open ten Chrome tabs", "close three tabs", "press Tab five times".</summary>
    private static IReadOnlyList<Command>? Counted(string clause)
    {
        var words = Text.Words(clause);
        if (words.Count < 3) return null;
        // "... five times", "... twice"
        var (often, said) = words[^1] == "twice" ? (2, 1) : words[^1] == "times" ? (CountOf(words[^2]), 2) : ((int?)null, 0);
        if (often is { } times)
        {
            var once = Regex.Replace(clause.TrimEnd(' ', '.', '!'), @"(?:[\s,]+\S+){" + said + "}$", "");
            return FromIntent(once, once) switch
            {
                [Command.Press press] => [press with { Times = times }],
                [Command.Shortcut shortcut] => [shortcut with { Times = times }],
                [Command.Scroll scroll] => [scroll with { Amount = Math.Min(20, scroll.Amount * times) }],
                _ => null,
            };
        }
        // "Open Chrome with ten tabs"
        if (Opens.Contains(words[0]) && words[^1] is "tab" or "tabs" && words.LastIndexOf("with") is >= 2 and <= 4 and var with && CountOf(words[with + 1]) is { } some && words[(with + 2)..^1].All(News.Contains))
            return [new Command.Open([string.Join(' ', words[1..with].Where(w => w is not ("the" or "my")))]), new Command.Shortcut("new_tab") { Times = some }];
        var closes = words[0] == "close";
        if (!closes && !Opens.Contains(words[0])) return null;
        var at = words.FindIndex(w => w is "tab" or "tabs" or "window" or "windows");
        if (at < 2) return null;
        var between = words[1..at];
        if (between.Any(w => w is "incognito" or "private" or "inprivate")) return null;
        int? count = CountOf(between[0]) ?? (between[0] is "a" or "an" or "another" ? 1 : null);
        if (count is not null) between.RemoveAt(0);
        var isNew = between.RemoveAll(News.Contains) > 0;
        var isTab = words[at].StartsWith("tab", StringComparison.Ordinal);
        // "Open ten tabs in Chrome"
        var after = words[(at + 1)..];
        while (after.Count > 2 && after[^1] is "browser" or "app" or "window") after.RemoveAt(after.Count - 1);
        // "... and ten tabs in it"
        if (after is ["in" or "on" or "with", "it" or "there" or "that"]) after = [];
        if (after.Count > 0)
        {
            if (between.Count > 0 || after is not ["in" or "on" or "with", _, ..]) return null;
            between = [.. after.Skip(1).Where(w => w is not ("the" or "my"))];
        }
        // "Open the Downloads tab" is one that is there already, and "open a new tab" the lexicon knows.
        if ((count is null && !isNew) || between.Count > 3 || (between.Count == 0 && count is null or 1)) return null;
        if (closes) return isTab && !isNew && between.Count == 0 ? [new Command.Shortcut("close_tab") { Times = count!.Value }] : null;
        var opening = new Command.Shortcut(isTab ? "new_tab" : "new_window") { Times = count ?? 1 };
        return between.Count == 0 ? [opening] : [new Command.Open([string.Join(' ', between)]), opening];
    }

    private static IReadOnlyList<Command>? FromIntent(string bare, string original)
    {
        // A mark can be the key itself.
        if (Regex.Match(original.Trim(), @"^(?:press|hit|push) (\S)$", RegexOptions.IgnoreCase) is { Success: true } mark && KeyCombo.Parse(mark.Groups[1].Value) is { } key) return [new Command.Press(key)];
        if (Lexicon.Understand(bare) is not { } said) return null;
        var (family, detail) = said.Intent.Split('.', 2) is [var f, var d] ? (f, d) : (said.Intent, "");
        switch (family)
        {
            case "scroll": return [ScrollOf(detail, said["n"])];
            case "again": return [new Command.Repeat(detail == "all")];
            case "stop": return [new Command.Stop()];
            case "key": return [new Command.Shortcut(detail)];
            case "find": return [new Command.Find(Text.Unquoted(said["text"]))];
            case "place": return [new Command.Place(PlaceOf(detail))];
            case "close": return [new Command.CloseWindow(detail == "named" ? said["app"] : null) { IsThis = detail == "this" }];
            case "quit": return detail == "front" ? [new Command.Quit("")] : EndsLikeAControl(said["app"]) || Clauses.Split(original).Count > 1 ? null : [new Command.Quit(said["app"])];
            case "point": return [new Command.Point(WithoutArticle(said["what"]))];
            case "this": return [new Command.UnderMouse(detail == "click")];
            case "press": return KeysOf(said["keys"]);
            case "type":
                // Just as it was said: "thanks" and "!" at the end are part of it.
                var text = Regex.Match(original.Trim(), @"^(?:type|dictate)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } raw ? raw.Groups[1].Value : said["text"];
                // "Type hello into the search box" names a field, so the planner looks for it.
                if (FieldEntry.In(original) is not null || Regex.IsMatch(text, "^(?:in|into|on) (?:the|my) ", RegexOptions.IgnoreCase)) return null;
                // "Type hello and press Enter": the words end before that.
                if (Clauses.Split(original).Skip(1).Any(Clauses.EndsWords)) return null;
                return [new Command.Type(Text.Quoted(text) is { } quoted && Text.Unquoted(text) == quoted ? quoted : text)];
            case "open":
                if (EndsLikeAControl(said["app"])) return null;
                var names = Regex.Split(said["app"], @"\s*,\s*(?:and\s+)?|\s+(?:and|y|et|und|e|i|un)\s+").Where(n => n.Length > 0).Select(WithoutArticle).ToList();
                // "Open Paint and scroll up" is two clauses. Right after "open", "Google" is a name: "open Google Chrome".
                return names.Count > 0 && !names.Select((n, i) => (n, i)).Any(x => Text.Words(x.n) is [var first, _, ..] && (first == "me" || Lexicon.IsVerb(first) && !(x.i == 0 && first == "google"))) ? [new Command.Open([.. names.Select(n => n.ToLowerInvariant())])] : null;
            default: return null;
        }
    }

    /// <summary>"The Downloads tab", "the Sound section of Settings": a thing in the window, not an app.</summary>
    private static bool EndsLikeAControl(string name) =>
        Regex.IsMatch(name, @"\b(?:tab|section|page|panel|menu|pane|button|link|dialog|popup|pop-up|banner|sidebar|email|message|chat)(?: (?:of|in|on|from|about) .+)?$", RegexOptions.IgnoreCase);

    private static string WithoutArticle(string text) => Regex.Replace(text, "^(?:the|my|a|an) ", "", RegexOptions.IgnoreCase);

    private static Command.Scroll ScrollOf(string detail, string count)
    {
        var direction = detail.StartsWith("up", StringComparison.Ordinal) || detail == "start" ? Direction.Up : Direction.Down;
        if (count.Length > 0) return new(direction, Math.Clamp(int.Parse(count, System.Globalization.CultureInfo.InvariantCulture), 1, 20));
        return new(direction, detail is "end" or "start" ? 20 : detail.EndsWith("far", StringComparison.Ordinal) ? 5 : 1);
    }

    private static WindowPlace PlaceOf(string detail) => detail switch
    {
        "maximize" => WindowPlace.Maximize, "minimize" => WindowPlace.Minimize, "restore" => WindowPlace.Restore, "left" => WindowPlace.LeftHalf, "right" => WindowPlace.RightHalf,
        "top" => WindowPlace.TopHalf, "bottom" => WindowPlace.BottomHalf, "topleft" => WindowPlace.TopLeft, "topright" => WindowPlace.TopRight, "bottomleft" => WindowPlace.BottomLeft,
        "bottomright" => WindowPlace.BottomRight, "other" => WindowPlace.OtherScreen, "half" => WindowPlace.HalfWidth, "narrower" => WindowPlace.Narrower, "wider" => WindowPlace.Wider,
        "shorter" => WindowPlace.Shorter, "taller" => WindowPlace.Taller, "smaller" => WindowPlace.Smaller, "bigger" => WindowPlace.Bigger, _ => WindowPlace.Center,
    };

    /// <summary>"Enter", "7, 8 and 9", "789"; null for a word that is a button.</summary>
    private static List<Command>? KeysOf(string said)
    {
        if (KeyCombo.Parse(said) is { } one) return [new Command.Press(one)];
        var keys = Regex.Split(said, @"[\s,]+(?:and\s+|then\s+)?").Where(k => k.Length > 0)
            .SelectMany(k => k.All(char.IsAsciiDigit) ? k.Select(c => c.ToString()) : [k]).Select(KeyCombo.Parse).ToList();
        return keys.Count > 1 && keys.All(k => k is not null) ? [.. keys.Select(k => new Command.Press(k!))] : null;
    }

    /// <summary>
    /// A clause of another language in the English words the planner goes by: "haz clic en Archivar" is
    /// "click Archivar". Names stay as they are, since they stand on the screen that way.
    /// </summary>
    public static string InEnglish(string clause)
    {
        if (Lexicon.English.Match(clause) is not null) return clause;
        foreach (var lexicon in Lexicon.All.Skip(1))
        {
            if (lexicon.Match(Phrasing.WithoutEnding(clause)) is not { } said) continue;
            var english = said.Intent switch
            {
                "do.click" => $"click {said["what"]}", "do.fill" => $"type {said["text"]} into the {said["field"]} field", "do.search" => $"search for {said["text"]}",
                "switch.on" => $"turn on {said["what"]}", "switch.off" => $"turn off {said["what"]}", "open" => $"open {said["app"]}", "type" => $"type {said["text"]}",
                "point" => $"where is {said["what"]}", _ => null,
            };
            if (english is not null) return english;
        }
        return clause;
    }
}

/// <summary>Cuts a request into its steps.</summary>
public static class Clauses
{
    /// <summary>
    /// A connector parts two clauses only when what follows can stand on its own: it starts with a verb, or
    /// is a whole command. So "milk and eggs" stays together, and so does what stands in quotation marks.
    /// </summary>
    public static List<string> Split(string text)
    {
        if (OfAList(text) is { } lines) return lines;
        text = ForEach(text);
        var result = new List<string>();
        var start = 0;
        foreach (var (at, length) in Joints(text))
        {
            if (at < start) continue;
            var rest = text[(at + length)..];
            if (!CanStandAlone(rest) || (IsDictation(text[start..at]) && !IsWholeCommand(rest) && !EndsWords(rest) && !FieldWords.NamesItsField(text[start..at])) || IsReplyWithWords(text[start..at], rest)) continue;
            Add(text[start..at]);
            start = at + length;
        }
        Add(text[start..]);
        return result;

        void Add(string clause)
        {
            clause = clause.Trim(' ', ',', ';', '.', '!', '?', '\u3002', '\uFF0C', '\uFF01', '\uFF1F');
            if (clause.Length == 0) return;
            // One verb for two switches.
            if (Lexicon.Understand(clause) is { Intent: "switch.on" or "switch.off" } both && Regex.Split(both["what"], @"\s*,\s*(?:and\s+)?|\s+and\s+") is { Length: > 1 } names)
                result.AddRange(names.Select(n => $"turn {(both.Intent == "switch.on" ? "on" : "off")} {n}"));
            else result.AddRange(FieldEntry.Several(clause));
        }
    }

    private static readonly Regex ToAList = new(@"^(?<verb>add|put) (?<items>.+?) (?<to>(?:to|on|in) (?:the |my |our )?(?:\S+ ){0,2}(?:lists?|to ?dos?|to-dos?|tasks|reminders|agenda|bag|basket|cart|trolley|favou?rites))(?:(?:\s*,)?\s+(?:and|then)\s+(?:then\s+)?(?<rest>.+))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Add buy stamps and call the dentist to my tasks": two lines for the list, and nobody is called.</summary>
    private static List<string>? OfAList(string text)
    {
        if (ToAList.Match(text.Trim().TrimEnd('.', '!')) is not { Success: true } match || Text.Quoted(match.Groups["items"].Value) is not null) return null;
        var (items, to) = (Regex.Split(match.Groups["items"].Value, @"\s*,\s*(?:and\s+)?|\s+and\s+", RegexOptions.IgnoreCase).Where(i => i.Length > 0).ToList(), match.Groups["to"].Value);
        if (items.Count < 2) return null;
        // "Dinner with Tom and Anna" is one thing, and so is "the salt and pepper set".
        var areTwo = match.Groups["items"].Value.Contains(',') || items.All(i => Text.Words(i) is [var first, _, ..] && Lexicon.IsVerb(first))
            || items.All(i => Text.Words(i) is [("the" or "a" or "an" or "one" or "two" or "three"), _, ..])
            || Text.Words(to)[^1] is not ("bag" or "basket" or "cart" or "trolley") && Text.Words(to).Any(w => w is "shopping" or "grocery" or "groceries" or "packing") && items.All(i => Text.Words(i).Count <= 3);
        return areTwo ? [.. items.Select(i => $"{match.Groups["verb"].Value} {i} {to}"), .. match.Groups["rest"].Success ? Split(match.Groups["rest"].Value) : []] : null;
    }

    private const string AThing = @"(?:the|my) (?!(?:first|second|third|fourth|fifth|last|next|previous|other|\d+(?:st|nd|rd|th))(?: (?:and|,)|,|$)).+?";
    private static readonly Regex TwoThings = new(
        @"(?<=^|[,;.] |\b(?:and|then) )(?:(?<verb>move|copy|put) (?<items>" + AThing + @"(?:,? and |, )" + AThing + @")(?<to> (?:to|into|in|onto|on) (?:the |my )?(?:(?!and\b|then\b)[\w'-]+ ?){1,4})|(?<verb>mark) (?<items>" + AThing + @" and " + AThing + @")(?<to> as \w+)"
        + @"|(?<verb>archive|delete|remove|flag|unflag|star|unstar|pin|unpin|tick off|tick|check off|cross off|complete|print|download|mute) (?<items>" + AThing + @" and " + AThing + @"))(?=\s*$|[.!?,;]|\s+(?:and|then) (?!(?:the|my)\b))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TheOne = new("^the (?:one|ones)(?= (?:from|about|by|called|named|with|for|to|that)\\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Archive the mail from Marta and the one from the bank", "move the plan and the old letter to Work": the verb is said once for both.</summary>
    private static string ForEach(string text) => TwoThings.Replace(text, match =>
    {
        var items = Regex.Split(match.Groups["items"].Value, @",? and (?=(?:the|my) )|, (?=(?:the|my) )", RegexOptions.IgnoreCase);
        // "The one from the bank" is a mail, when the other one was.
        var kind = Regex.Match(items[0], @"^(?:the|my) (?:\w+ )?(?<kind>\w+)(?= (?:from|about|by|called|named|with|for|to|that)\b)", RegexOptions.IgnoreCase) is { Success: true } first ? $"the {first.Groups["kind"].Value}" : null;
        return string.Join(" and ", items.Select((item, n) => $"{match.Groups["verb"].Value} {(n > 0 && kind is not null ? TheOne.Replace(item, kind) : item)}{match.Groups["to"].Value.TrimEnd()}"));
    });

    private static readonly Regex Follows = new(@"^(?:open|click|play|watch|read|show|select|choose|pick|start|download|go to)(?: on| me)?(?: it| (?:the |that |this )?(?:(?:very )?(?:first|second|third|fourth|fifth|last|top|1st|2nd|3rd)\b.*|(?:one|results?|articles?|pages?|videos?|links?|songs?)\b.*))[.!?]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// "Hummingbird and open the first result", "rainy sunday and turn on shuffle": what is searched for or played ends
    /// where another command begins. "How to open and close a bank account" is one thing.
    /// </summary>
    public static bool GoesOn(string text)
    {
        var asksHow = Regex.IsMatch(text, @"\b(?:how|ways?) to\b", RegexOptions.IgnoreCase);
        foreach (var (at, length) in Joints(text))
        {
            var rest = Phrasing.WithoutOpening(text[(at + length)..]);
            if (Follows.IsMatch(rest)) return true;
            if (asksHow || Text.Words(rest) is not [var first, _, ..] || !Lexicon.IsVerb(first)) continue;
            if (Lexicon.Understand(Phrasing.WithoutEnding(rest)) is { Intent: "switch.on" or "switch.off" } || Grammar.Clause(rest) is [Command.Media or Command.Pc or Command.Place or Command.Alarm, ..]) return true;
        }
        return false;
    }

    private static readonly Regex Joint = new(
        @"(?:\s*[,;]\s*|\s*[.!?\u3002\uFF0C]\s+|\s+)(?:(?:" + string.Join('|', Lexicon.All.SelectMany(l => l.Connectors).Where(c => !Phrase.IsWide(c[0])).OrderByDescending(c => c.Length).Select(Regex.Escape)) + @")\s+)|\s*[,;\uFF0C]\s*|[.!?\u3002]\s+"
        + string.Concat(Lexicon.All.SelectMany(l => l.Connectors).Where(c => Phrase.IsWide(c[0])).Select(c => "|" + Regex.Escape(c))),
        RegexOptions.IgnoreCase);

    private static IEnumerable<(int At, int Length)> Joints(string text)
    {
        var quoted = Regex.Matches(text, "\"[^\"]*\"|\u201C[^\u201D]*\u201D").Select(m => (m.Index, End: m.Index + m.Length)).ToList();
        return Joint.Matches(text).Where(m => m.Index > 0 && !quoted.Any(q => m.Index >= q.Index && m.Index < q.End)).Select(m => (m.Index, m.Length));
    }

    private static bool CanStandAlone(string rest)
    {
        rest = Phrasing.WithoutOpening(rest);
        return Text.Words(rest) is [var first, ..] && (Lexicon.IsVerb(first) || IsWholeCommand(rest) || Arithmetic.Begins(rest));
    }

    private static bool IsWholeCommand(string rest)
    {
        var end = Joints(rest).Select(j => j.At).Where(at => at > 0).DefaultIfEmpty(rest.Length).First();
        return Lexicon.Understand(Phrasing.WithoutEnding(rest[..end])) is not null and not { Intent: "again" or "again.all" or "stop" or "this.click" };
    }

    private static readonly Regex AfterWords = new(
        @"^(?:(?:(?:press|hit|push|tap) (?:the )?)?(?:enter|return)|(?:press|hit|push|tap) (?:the )?(?:tab|escape|space|backspace|control|ctrl|alt|shift|windows)\b[\w +]*?|(?:send|submit|save|post)(?: (?:it|that|this|them|the (?:message|mail|e-?mail|file|document|note|form|page|order|request|answers?)))?|(?:go to |start |make )?(?:a |the )?(?:new|next) line)(?: (?:key|button))?(?= (?:and|then) |[\s,.!?]*$|[,.!?] )",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"… and press Enter", "… and send it": no part of what was to be typed.</summary>
    public static bool EndsWords(string rest) => AfterWords.IsMatch(Phrasing.WithoutOpening(rest));

    /// <summary>"Reply to Sam and say thanks" is one job; "open Notepad and write thanks" is two.</summary>
    private static bool IsReplyWithWords(string clause, string rest) =>
        Text.Words(Phrasing.WithoutOpening(clause)) is ["reply" or "answer" or "respond" or "forward", ..] && Text.Words(rest) is ["say" or "write" or "tell", _, ..];

    /// <summary>"Say I will pay and ..." goes on being said until a real command follows.</summary>
    private static bool IsDictation(string clause) => Text.Words(clause) is [var first, _, ..] && first is "type" or "dictate";
}

/// <summary>What the speaker took back: "open Mail, no, Notes".</summary>
public static class Corrections
{
    private sealed record Marker(int At, int End, bool GivesUp);

    /// <summary>"You made it full screen, can you undo that?": what happened, and then the request.</summary>
    private static readonly Regex Telling = new(@"^(?:no\W+)?(?:you|that|it) (?:just )?(?:made|moved|closed|opened|clicked|changed|resized|did|was|went) [^,.;!]{2,60}[,.;!]\s*(?=\S)", RegexOptions.IgnoreCase);

    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly Regex No = new(@"^\W*(?:(?:no|nope|nah|wrong|nahi|nahin|\u0928\u0939\u0940\u0902)\b(?<pause>\W*))+(?:(?:wait|sorry|actually)\b\W*)*(?<rest>\S.*)$", Plain);
    private static readonly Regex Wrong = new(@"^\W*(?:(?:no|sorry|wait)\W+)*(?:that(?:'s| is| was) (?:wrong|not (?:it|right|what i (?:said|meant|mean|wanted|asked(?: for)?)))|not (?:that|this)(?: one)?|(?:i|we) (?:said|meant|mean))\b\W*(?<rest>\w.*)$", Plain);
    private static readonly Regex Instead = new(@"^(?<rest>\w+(?:\W+\w+){1,5}?)\W+instead\W*$", Plain);
    /// <summary>"No, thanks", "no, that's fine": all is well.</summary>
    private static readonly Regex Closes = new(@"^(?:thanks?|thank|nothing|never|don't|do not|leave|keep|it's|it is|that's|that is|that was|i'm|i am|not now|problem|worries)\b", Plain);

    /// <summary>
    /// "No, open Edge", "I meant Edge", "open Edge instead": the request before was understood wrongly. This is
    /// what is asked for now, without the words that say so; null when nothing is corrected.
    /// </summary>
    public static string? Begins(string text)
    {
        text = text.Replace('\u2019', '\'').Trim();
        if (Wrong.Match(text) is { Success: true } wrong) return wrong.Groups["rest"].Value;
        // In "type call me instead" the word is part of the text.
        if (Instead.Match(text) is { Success: true } other && Grammar.Parse(other.Groups["rest"].Value) is not null && !Text.Words(text).Any(w => Lexicon.All.Any(l => l.TypingWords.Contains(w)))) return other.Groups["rest"].Value;
        if (No.Match(text) is not { Success: true } no) return null;
        var rest = no.Groups["rest"].Value;
        // "No more tabs" is one thought; with a pause, or a request after it, the "no" stands alone.
        return !Closes.IsMatch(rest) && (no.Groups["pause"].Captures.Any(p => p.Value.Trim().Length > 0) || Text.Words(rest) is ["the", _, ..] || IsRequest(rest)) ? rest : null;
    }

    private static bool IsRequest(string text) => Text.Words(text) is [var first, _, ..] && Lexicon.IsVerb(first) || Grammar.Parse(text) is not null || Hindi.IsRequest(text);

    public static string Apply(string text)
    {
        if (Telling.Match(text) is { Success: true } told) text = Phrasing.WithoutOpening(text[told.Length..]);
        for (var round = 0; round < 4 && Last(text) is { } marker; round++)
        {
            var before = text[..marker.At].TrimEnd(' ', ',', '.', ';', '-', '\u2013', '\u2014', '\u2026');
            var after = text[marker.End..].TrimStart(' ', ',', '.', ';', '-', '\u2013', '\u2014', '\u2026').Trim();
            if (after.Length == 0) return marker.GivesUp ? "stop" : before;
            text = Replace(before, after);
        }
        return text;
    }

    /// <summary>The last place where something is taken back, when it is no part of what is typed or named.</summary>
    private static Marker? Last(string text)
    {
        Marker? found = null;
        var lowered = text.Replace('\u2019', '\'').ToLowerInvariant();
        foreach (var lexicon in Lexicon.All)
        {
            Look(lexicon.TakebackSure, false, false);
            Look(lexicon.TakebackAfterPause, true, false);
            Look(lexicon.GivesUp, true, true);
        }
        return found;

        void Look(IReadOnlyList<string> phrases, bool needsPause, bool givesUp)
        {
            foreach (var phrase in phrases)
            {
                for (var at = lowered.IndexOf(phrase, StringComparison.Ordinal); at > 0; at = lowered.IndexOf(phrase, at + 1, StringComparison.Ordinal))
                {
                    var end = at + phrase.Length;
                    var wide = Phrase.IsWide(phrase[0]);
                    if (!wide && (char.IsLetterOrDigit(lowered[at - 1]) || (end < lowered.Length && char.IsLetterOrDigit(lowered[end])))) continue;
                    var before = lowered[..at].TrimEnd();
                    var paused = before.Length > 0 && before[^1] is ',' or '.' or ';' or '-' or '\u2013' or '\u2014' or '\u2026' or '\uFF0C' or '\u3002';
                    var rest = lowered[end..].Trim(' ', ',', '.', '!', '?');
                    if (needsPause && !paused) continue;
                    if (givesUp != (rest.Length == 0)) continue;
                    if (IsSpokenText(lowered[..at])) continue;
                    if (found is null || at > found.At || (at == found.At && end > found.End)) found = new Marker(at, end, givesUp);
                }
            }
        }
    }

    private static bool IsSpokenText(string before)
    {
        if (before.Count(c => c is '"' or '\u201C' or '\u201D') % 2 == 1) return true;
        var last = Clauses.Split(before).LastOrDefault() ?? "";
        // "Press Reply" is no typing, though "reply" may be: only the clause's own verb counts.
        var words = Text.Words(last);
        var own = words.FirstOrDefault(w => Lexicon.IsVerb(w) || IsTyping(w));
        return (own is not null && IsTyping(own)) || words.Any(w => Phrase.IsWide(w[0]) && IsTyping(w));

        static bool IsTyping(string word) => Lexicon.All.Any(l => l.TypingWords.Contains(word));
    }

    private static readonly string[][] Opposites =
    [
        ["on", "off"], ["up", "down"], ["left", "right"], ["top", "bottom"], ["first", "second", "third", "fourth", "fifth", "last"], ["next", "previous"],
        ["today", "tomorrow", "yesterday"], ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"], ["in", "out"],
    ];

    private static string Replace(string before, string after)
    {
        var clauses = Clauses.Split(before);
        var last = clauses.Count == 0 ? "" : clauses[^1];
        var start = last.Length == 0 ? before.Length : before.LastIndexOf(last, StringComparison.Ordinal);
        // A clause that was rewritten while splitting stands nowhere in the text as such.
        if (start < 0) (start, last) = (0, before);
        var kept = before[..start];

        var words = Text.Words(after);
        // A whole new command, or a thing that takes the place of the old one.
        if (words.Count > 0 && Lexicon.IsVerb(words[0]) && (words.Count > 1 || Text.Words(last).Count < 2)) return kept + after;
        if (words.Count == 1 && Opposites.FirstOrDefault(o => o.Contains(words[0])) is { } axis)
        {
            var same = Regex.Matches(last, @"\b(?:" + string.Join('|', axis) + @")\b", RegexOptions.IgnoreCase).LastOrDefault();
            if (same is not null) return kept + last[..same.Index] + after + last[(same.Index + same.Length)..];
        }
        // "A line that says lunch is included, no wait, dinner is included": only what it says is another.
        if (words.Count > 1 && Regex.Match(last, @"^.+?\b(?:says|saying|reads|reading|with the (?:text|words))\b[\s:,]+(?=\S)", RegexOptions.IgnoreCase) is { Success: true } saying) return kept + saying.Value + after;
        var lead = Regex.Match(last, @"^\S+(?: (?:on|up|to|over|back|off|in|into|at|for|me))*(?: (?:the|my|a|an))? ", RegexOptions.IgnoreCase);
        // Not "the the": the new words may bring their own article.
        var head = Regex.IsMatch(after, "^(?:the|my|a|an) ", RegexOptions.IgnoreCase) ? Regex.Replace(lead.Value, "(?:the|my|a|an) $", "", RegexOptions.IgnoreCase) : lead.Value;
        return lead.Success ? kept + head + after : kept + after;
    }
}

/// <summary>The polite words around a request.</summary>
public static class Phrasing
{
    public static string WithoutOpening(string text)
    {
        var rest = text.Trim().Replace('\u2019', '\'').TrimStart('\u00BF', '\u00A1');
        for (var again = true; again;)
        {
            again = false;
            foreach (var opening in Lexicon.All.SelectMany(l => l.Before))
            {
                if (!rest.StartsWith(opening, StringComparison.OrdinalIgnoreCase) || rest.Length == opening.Length) continue;
                var next = rest[opening.Length];
                if (!Phrase.IsWide(opening[^1]) && next is not (' ' or ',')) continue;
                var after = rest[opening.Length..].TrimStart(' ', ',', '\uFF0C');
                if (after.Length == 0) continue;
                (rest, again) = (after, true);
                break;
            }
        }
        return rest;
    }

    private static readonly string[] Asking = ["please"];

    /// <summary>For words that go to somebody: "thank you", "right now" and "works for me" at the end are a part of them, and "please" is not.</summary>
    public static string WithoutAsking(string text) => WithoutEnding(text, Asking);

    public static string WithoutEnding(string text) => WithoutEnding(text, Lexicon.All.SelectMany(l => l.After));

    private static string WithoutEnding(string text, IEnumerable<string> endings)
    {
        var rest = Phrase.Tidy(text);
        for (var again = true; again;)
        {
            again = false;
            foreach (var ending in endings)
            {
                if (rest.Length <= ending.Length + 1 || !rest.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) continue;
                if (!Phrase.IsWide(ending[0]) && rest[^(ending.Length + 1)] is not (' ' or ',')) continue;
                (rest, again) = (Phrase.Tidy(rest[..^ending.Length]), true);
                break;
            }
        }
        return rest;
    }
}
