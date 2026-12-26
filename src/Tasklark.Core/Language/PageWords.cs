using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// "Open two tabs in Chrome, YouTube in the first and Instagram in the second": several pages, each in a tab of
/// its own, in the order that was said. Also "open Instagram in the second tab" and "go to the first tab".
/// </summary>
public static class PageWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const int Most = 10;

    private static readonly Dictionary<string, int> Places = new(StringComparer.OrdinalIgnoreCase)
    {
        ["first"] = 1, ["1st"] = 1, ["fist"] = 1, ["second"] = 2, ["2nd"] = 2, ["third"] = 3, ["3rd"] = 3, ["fourth"] = 4, ["4th"] = 4, ["fifth"] = 5, ["5th"] = 5,
        ["sixth"] = 6, ["6th"] = 6, ["seventh"] = 7, ["7th"] = 7, ["eighth"] = 8, ["8th"] = 8, ["ninth"] = 9, ["9th"] = 9, ["tenth"] = 10, ["10th"] = 10,
    };

    internal static readonly string Ordinal = string.Join('|', Places.Keys);
    private const string Browser = @"(?:the |my |a )?(?:new )?(?<browser>google chrome|chrome|microsoft edge|edge|mozilla firefox|firefox|brave|opera|vivaldi|google|browser)(?: browser)?\b";
    // "Two" is easily heard as "to".
    private const string Count = @"(?<count>\d{1,2}|to|too|a|an|another|one|two|three|four|five|six|seven|eight|nine|ten)";
    private const string Opens = "(?:open|make|start|launch|create|add|give me|show me|show|get|i want|i need|i would like|i'd like|i want to have)(?: up)?(?: me)?";

    private static readonly Regex InBrowser = new($@"^(?:in|on|with|using) {Browser}[\s,:]+(?<rest>.+)$", Plain);
    /// <summary>"Open Google and …" is about the page.</summary>
    private static readonly string TrueBrowser = Browser.Replace("|google|", "|");
    private static readonly Regex OpensBrowser = new($@"^(?:open|start|launch)(?: up)? {TrueBrowser}(?:[\s,.:;]+(?:and|then|with)\b)*[\s,.:;]+(?<rest>.+)$", Plain);
    private static readonly Regex OpensTabs = new($@"^(?:{Opens} )?{Count}(?: (?:new|different|separate|more|empty|blank|extra|other|chrome|browser))* tabs?\b(?:,? (?:in|on|with|using|inside|of|from) {Browser})?(?<link>(?:[\s,.:;]+(?:and|then|with|for|of|which|that|have|has|having)\b)*)[\s,.:;]+(?<rest>.+)$", Plain);
    private static readonly Regex OfOneSite = new($@"^{Opens} {Count} (?<site>[^,.;]+?) tabs(?:,? (?:in|on|with|using) {Browser})?$", Plain);
    private static readonly Regex EndsInBrowser = new($@"^(?<rest>.+?),? (?:in|on|with|using|of) {Browser}$", Plain);
    private static readonly Regex StartsInBrowser = new($@"^(?:in|on|of|with|using) {Browser}[\s,]*(?<rest>.*)$", Plain);
    private static readonly Regex OfBrowser = new($@"\G,? (?:in|on|of) {Browser}", Plain);
    private static readonly Regex EndsInTabs = new($@"^(?<rest>.+?),? (?:(?:each|both|all)(?: of them)? )?(?:in|on|into) (?:(?:their own|its own|own|new|separate|different|the|{Count}) ?)+ tabs$|^(?<rest>.+?),? (?:each|both|all)(?: of them)? (?:in|on|into) (?:its|a|their|one)(?: own| new| separate| different)* tab$", Plain);

    /// <summary>"In the first tab", "in another", "the second one", "one with …" at the start of its part.</summary>
    private static readonly Regex Marker = new(
        $@"\b(?:in|on|into|inside|for|and|at) (?:the |a |an |my )?(?<place>{Ordinal}|another|other|one|next|last|new|separate|different)(?: (?:new|blank|empty|browser|chrome))? (?:tab|one)\b"
        + $@"|\b(?:in|on|into) (?:the )?(?<place>{Ordinal}|another|other|next|last)(?=\s*(?:$|[,;.:]|(?:and|then|open|go|search|play|put|load|show|it|please)\b))"
        + @"|\b(?:(?:in|on|into) )?(?:the )?tab (?:number |no\.? )?(?<nr>one|two|three|four|five|\d)\b"
        // "YouTube first tab Instagram second tab", "one with … one with …", "YouTube first and Instagram second"
        + $@"|(?<!\b(?:play|open|click|select|close|watch|choose|pick|show|read|delete|like|tap|press|take|use|find|on|of) (?:the )?)\b(?:the )?(?<place>{Ordinal}) (?:tab|one)\b|\b(?:the other |the |an)?(?<place>one|other)(?: tab)?(?= (?:with|for)\b)|(?<=\w\s+)(?:the )?(?<place>{Ordinal})(?=\s*(?:$|[,;.:]|(?:and|then)\b))"
        + $@"|(?:(?<=^\s*|[,;.:]\s*)|(?<=\b(?:and|then|also)\s+))(?:in )?(?:the )?(?<place>{Ordinal}|one|another|other|next|last)(?: (?:tab|one))?(?=[\s,:]+\S)", Plain);

    private static readonly Regex Between = new(@"\s*[,;]\s*(?:(?:and|then)\s+)*|\s+(?:(?:and|then|plus|&)\s+)+|\.\s+", Plain);
    private static readonly Regex Front = new(@"^(?:[\s,;.:\u2013\u2014-]+|(?:and|then|also|with|for|is|as|should|must|will|be|has|have|having|to|please|it|in it|there|go|open|put|load|visit|launch|start|navigate|browse|take me|bring up|pull up|show me|show|i want|i need|let it)(?=[\s,:]))+", Plain);
    private static readonly Regex Back = new(@"(?:[\s,;.:!?]+|\s(?:and|then|please|too|as well|there|open|opened))+$", Plain);
    private static readonly Regex Verb = new(@"\b(?:open|go to|visit|launch|start)\s*$|^\W*(?:(?:and|then)\s+)*(?:open|go to|visit|launch|start)\b", Plain);
    private static readonly Regex Seeks = new(@"^(?:search|look up|look for|google|find)(?: (?:the web|the internet|online|google))?(?: for)? (?<text>.+)$", Plain);
    private static readonly Regex Plays = new(@"^(?:play|watch|listen to) (?:me |some )?(?<text>(?!(?:it|this|that|the (?:first|second|third|last|next|video|song))\b).+?)(?: on youtube)?$", Plain);
    private static readonly Regex GoesTo = new($@"^(?:(?:go|switch|change|jump|move|take me)(?: back)? to|show me|show|select|activate|open) (?:the |my )?(?:(?<place>{Ordinal}|last) (?:\w+ )?tab|tab (?:number |no\.? )?(?<nr>one|two|three|four|five|six|seven|eight|\d))$", Plain);

    private static readonly Regex GoesFirst = new("^(?:go|switch|change|jump|move)(?: back)? to ", Plain);
    private static readonly Regex ClosesOne = new($@"^close (?:the |my )?(?:(?<place>{Ordinal}|last) (?:\w+ )?tab|tab (?:number |no\.? )?(?<nr>one|two|three|four|five|six|seven|eight|\d))$", Plain);

    private sealed record Page(string Url, bool IsSearch, bool IsKnown) { public bool Here { get; init; } }
    private sealed record Placed(Page Page, int? Place);

    /// <summary>`tabsWait`: empty tabs were just opened, so "YouTube and Gmail" is about these without a word of tabs.</summary>
    public static IReadOnlyList<Command>? Parse(string said, bool tabsWait = false)
    {
        var rest = Text.Unquoted(said.Trim()).TrimEnd('.', '!', '?', ' ');
        if (rest.Length < 8) return null;
        if (ClosesOne.Match(rest) is { Success: true } gone) return Parse("go to" + rest["close".Length..]) is { } there ? [.. there, new Command.Shortcut("close_tab")] : null;
        if (GoesTo.Match(rest) is { Success: true } go) return go.Groups["place"].Value.Equals("last", StringComparison.OrdinalIgnoreCase) ? [new Command.ToTab(9)] : Number(go) is { } nth and < 9 ? [new Command.ToTab(nth)] : null;
        if (!tabsWait && !Regex.IsMatch(rest, @"\btabs?\b|\b(?:first|1st|one)\b", Plain) && !(Regex.IsMatch(rest, @"\band\b|,", Plain) && (EndsInBrowser.IsMatch(rest) || InBrowser.IsMatch(rest) || OpensBrowser.IsMatch(rest)))) return null;

        string? browser = null;
        int? count = null;
        var (isTabs, isEach) = (false, false);
        if (OfOneSite.Match(rest) is { Success: true } same && Known(same.Groups["site"].Value) is { } site && Counted(same) is { } times)
            return [.. Enumerable.Repeat(site, times).Select(p => (Command)new Command.OpenUrl(p.Url, Named(same)) { IsNew = true })];
        if (InBrowser.Match(rest) is { Success: true } within) (browser, rest) = (Named(within), within.Groups["rest"].Value);
        if (OpensBrowser.Match(rest) is { Success: true } opened) (browser, rest) = (Named(opened), opened.Groups["rest"].Value);
        if (OpensTabs.Match(rest) is { Success: true } tabs)
        {
            if (Counted(tabs) is not { } n) return null;
            (count, browser, rest) = (n, Named(tabs) ?? browser, tabs.Groups["rest"].Value);
            isEach = Regex.IsMatch(tabs.Groups["link"].Value, @"\b(?:with|for|of)\b", Plain);
        }
        for (var i = 0; i < 2; i++)
        {
            if (EndsInBrowser.Match(rest) is { Success: true } last) (browser, rest) = (Named(last) ?? browser, last.Groups["rest"].Value);
            if (count is null && EndsInTabs.Match(rest) is { Success: true } own)
            {
                (isTabs, rest) = (true, own.Groups["rest"].Value);
                if (own.Groups["count"].Success) (count, isEach) = (Counted(own), true);
            }
        }

        if (PagesOf(rest, count, ref browser) is not { Count: > 0 } pages) return null;
        // "Go to the second tab and search for cats": on the page that is there.
        if (pages is [{ Page: { IsSearch: true, IsKnown: false } }] && GoesFirst.IsMatch(rest)) return null;
        var isPlaced = pages.Any(p => p.Place is not null);
        // "YouTube in the first and Gmail in the second", said after "open two tabs" and a breath.
        isTabs |= pages.All(p => p.Place is not null && p.Page.IsKnown) && pages.Count > 1
            || tabsWait && (pages.Count > 1 ? pages.All(p => p.Place is not null || p.Page.IsKnown) : isPlaced && pages[0].Page.IsKnown);
        // "First open Notepad and then Calculator" has no tabs. "Open Gmail and Calendar in Chrome" needs no word of them.
        var hasTabs = count is not null || isTabs || (isPlaced && Regex.IsMatch(rest, @"(?<!\b(?:notepad|explorer|terminal) )\btab\b", Plain));
        if (!hasTabs && !(browser is not null && pages.Count > 1 && pages.All(p => p.Page.IsKnown && !p.Page.IsSearch))) return null;
        // "Open five tabs with YouTube"
        if (pages is [{ Place: null, Page.IsKnown: true } only] && count > 1 && isEach) return [.. Enumerable.Repeat(only.Page, count.Value).Select(p => (Command)new Command.OpenUrl(p.Url, browser) { IsNew = true })];
        if (pages.Count == 1 && (count == 1 || (count is null && !isTabs)))
        {
            // "Open Instagram in the second tab": the one that is there, if it is.
            var (page, place) = (pages[0].Page, pages[0].Place);
            if (!page.IsKnown && !(page.IsSearch && place is not null)) return null;
            return [new Command.OpenUrl(page.Url, browser) { Tab = place > 0 ? place : null, IsAlone = true, IsNew = true }];
        }
        if (pages.Count == 1 && !isPlaced) return null;
        if (pages.Count > Most || pages.Count > (count ?? Most)) return null;
        return Ordered(pages, count, browser);
    }

    /// <summary>Each page in its place; the ones without a place fill the gaps, and what is left are empty tabs.</summary>
    private static List<Command> Ordered(List<Placed> pages, int? count, string? browser)
    {
        var all = new SortedDictionary<int, Page>();
        foreach (var page in pages.Where(p => p.Place > 0)) if (!all.TryAdd(page.Place!.Value, page.Page)) all[all.Keys.Last() + 1] = page.Page;
        var free = 1;
        foreach (var page in pages.Where(p => p.Place is not > 0))
        {
            while (all.ContainsKey(free)) free++;
            all[free] = page.Page;
        }
        // Said about tabs that may be there already.
        if (count is null) return [.. all.Select(p => (Command)new Command.OpenUrl(p.Value.Url, browser) { Tab = p.Value.Here ? null : p.Key, IsNew = true, Here = p.Value.Here })];
        var most = Math.Max(count.Value, all.Keys.Last());
        var commands = new List<Command>();
        for (var i = 1; i <= most; i++)
        {
            if (all.TryGetValue(i, out var page)) commands.Add(new Command.OpenUrl(page.Url, browser) { IsNew = true });
            else if (commands is [.., Command.Shortcut empty]) commands[^1] = empty with { Times = empty.Times + 1 };
            else commands.Add(new Command.Shortcut("new_tab"));
        }
        if (commands[0] is Command.Shortcut && browser is not null) commands.Insert(0, new Command.Open([browser]));
        return commands;
    }

    private static List<Placed>? PagesOf(string text, int? count, ref string? browser)
    {
        var marks = Marker.Matches(text).ToList();
        // "The first tab of Chrome"
        for (var i = 0; i < marks.Count; i++)
            if (OfBrowser.Match(text, marks[i].Index + marks[i].Length) is { Success: true } of && of.Index == marks[i].Index + marks[i].Length)
            {
                browser = Named(of) ?? browser;
                return PagesOf(text.Remove(of.Index, of.Length), count, ref browser);
            }
        var parts = new List<string>();
        var at = 0;
        foreach (var mark in marks) { parts.Add(text[at..mark.Index]); at = mark.Index + mark.Length; }
        parts.Add(text[at..]);

        var pages = new List<Placed>();
        var wasSearch = false;
        // "YouTube in the first" has its place behind it, "in the first YouTube" before it.
        var isBefore = marks.Count > 0 && IsEmpty(parts[0]);
        for (var i = 0; i < parts.Count; i++)
        {
            if (IsEmpty(parts[i])) { if (i > 0 && i < parts.Count - 1) isBefore = true; continue; }
            var mark = isBefore ? i > 0 ? marks[i - 1] : null : i < marks.Count ? marks[i] : null;
            int? place = mark is null ? null : Number(mark) ?? 0;
            if (Read(parts[i], mark is not null, count, wasSearch, ref browser) is not { } read) return null;
            // "… and search for cats" at the end is about the last page, and no page of its own.
            if (mark is null && marks.Count > 0 && !isBefore && read.Any(r => !r.IsKnown)) return null;
            wasSearch = read[^1].IsSearch;
            for (var k = 0; k < read.Count; k++) pages.Add(new(read[k], k == (isBefore ? 0 : read.Count - 1) ? place : null));
        }
        return pages;
    }

    /// <summary>What stands between two places: mostly one page, sometimes "YouTube, Instagram and Gmail".</summary>
    private static List<Page>? Read(string text, bool isPlaced, int? count, bool wasSearch, ref string? browser)
    {
        var pieces = Between.Split(text).Where(p => !IsEmpty(p)).ToList();
        var isList = pieces.Count > 1 && (pieces.Skip(1).Any(p => Known(Bare(p, out _)) is not null) || (!isPlaced && pieces.Count == count));
        if (!isList && PageIn(text, isPlaced || count == pieces.Count, wasSearch, ref browser) is { } one) return [one];
        if (pieces.Count < 2) return null;
        var pages = new List<Page>();
        foreach (var piece in pieces)
        {
            if (PageIn(piece, isPlaced || count == pieces.Count, wasSearch, ref browser) is not { } page) return null;
            wasSearch = page.IsSearch;
            pages.Add(page);
        }
        return pages;
    }

    private static Page? PageIn(string text, bool isSure, bool wasSearch, ref string? browser)
    {
        var said = Bare(text, out var hasVerb);
        if (StartsInBrowser.Match(said) is { Success: true } first) (browser, said) = (Named(first) ?? browser, Bare(first.Groups["rest"].Value, out _));
        if (EndsInBrowser.Match(said) is { Success: true } last) (browser, said) = (Named(last) ?? browser, Bare(last.Groups["rest"].Value, out _));
        if (said.Length == 0 || Urls.BrowserNamed(said) is not null) return null;
        if (Known(said) is { } page) return page;
        // "Look up the prices and write them down" is more than a page.
        if (Text.Words(said).Count > 12 || Regex.Matches(said, @"\b(?:and|then) (?:then )?(\w+)", Plain).Any(m => Lexicon.IsVerb(m.Groups[1].Value.ToLowerInvariant()))) return null;
        if (Plays.Match(said) is { Success: true } play) return new(Urls.SearchAt(Urls.HomeOf("youtube")!, play.Groups["text"].Value)!, true, false);
        if (Seeks.Match(said) is { Success: true } seek) return new(Urls.WebSearch(Text.Unquoted(seek.Groups["text"].Value)), true, false);
        var words = Text.Words(said);
        // "Cats in the first and dogs in the second": the second is a search as well.
        if (wasSearch && !hasVerb && words.Count <= 8) return new(Urls.WebSearch(said), true, false);
        // A name nobody here knows is looked up, but only where a page has to be meant.
        return isSure && words.Count is > 0 and <= 5 && words.Any(w => w.Length > 2) && !Lexicon.IsVerb(words[0]) && !Regex.IsMatch(said, @"\b(?:tabs?|windows?|folder|file|it|this|that|them)\b", Plain) ? new(Urls.WebSearch(said), false, false) : null;
    }

    /// <summary>A site by its name or address, or a search on one.</summary>
    private static Page? Known(string said)
    {
        if (said.Length == 0) return null;
        // In a browser "calendar" and "drive" are pages too.
        if (Regex.IsMatch(said, "^(?:the |my )?(?:calendar|photos|drive|docs|sheets|slides|translate|meet|keep)$", Plain)) said = "google " + said.Split(' ')[^1];
        if (Urls.ParseOpen($"open {said} in chrome") is { Words: null } page) return new(page.Url, false, true) { Here = page.Here };
        if (Urls.ParseOpen(said) is { } results) return new(results.Url, true, true) { Here = results.Here };
        return Regex.IsMatch(said, " on [^ ]+$", Plain) && Urls.ParseOpen("search " + said) is { } found ? new(found.Url, true, true) : null;
    }

    private static string Bare(string text, out bool hasVerb)
    {
        hasVerb = Verb.IsMatch(text);
        return Back.Replace(Front.Replace(text.Trim(), ""), "").Trim();
    }

    private static bool IsEmpty(string text) => Bare(text + " ", out _).Length == 0 || Regex.IsMatch(text, @"^\W*(?:(?:and|then|also|with|open|please|it|(?:go|switch|change|jump|move) to|in)\W*)*$", Plain);
    private static string? Named(Match match) => match.Groups["browser"].Success ? Urls.BrowserNamed(match.Groups["browser"].Value) : null;

    private static int? Counted(Match match) => match.Groups["count"].Value.ToLowerInvariant() switch
    {
        "a" or "an" or "another" => 1,
        "to" or "too" => 2,
        var word => (int.TryParse(word, out var n) || Lexicon.English.Numbers.TryGetValue(word, out n)) && n is >= 1 and <= Most ? n : null,
    };

    /// <summary>Its number from the left; null for "another", "the next one" and the like.</summary>
    internal static int? Number(Match match)
    {
        if (Places.TryGetValue(match.Groups["place"].Value, out var n)) return n;
        var nr = match.Groups["nr"].Value.ToLowerInvariant();
        if (nr == "to") return 2;
        return (int.TryParse(nr, out n) || Lexicon.English.Numbers.TryGetValue(nr, out n)) && n is >= 1 and <= Most ? n : null;
    }
}
