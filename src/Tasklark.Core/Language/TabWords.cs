using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// Tabs by their place or by what is in them, said short or long: "second tab", "go to the Instagram tab", "close YouTube",
/// "search in the second tab for cats". And "this tab", which is the one in front.
/// </summary>
public static class TabWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly string Place = $"(?<place>{PageWords.Ordinal}|last)";
    private static readonly string Tab = $@"(?:the |my |a )?(?:{Place} (?:(?!tab\b)\w+ )?tab|tab (?:number |no\.? )?(?<nr>one|two|to|three|four|five|six|seven|eight|\d))";
    private const string This = "(?:(?:in|on|at|inside|into|to) )?(?:(?:this|that|the same|same|the current|current|the open) (?:very )?(?:tab|web ?site|site|window)|here)";
    private const string For = "(?:[ ,]+(?:(?:and )?(?:search|look) )?for (?<what>.+))?";
    private const string GoTo = "(?:(?:go|switch|change|jump|move|get|come|return)(?: me)?(?: back| over)? to|take me(?: back)? to|back to|open|show(?: me)?|select|activate|choose|click(?: on)?|bring up|focus(?: on)?)";
    private const string Closing = "(?:close|shut|exit|quit)(?: down)?";
    /// <summary>What may stand before "tab" and is no part of a name.</summary>
    private static readonly string NoName = $@"(?!(?:the|my|a|an|new|next|prev|previous|last|other|another|this|that|same|current|all|every|both|empty|blank|closed|incognito|private|inprivate|extra|more|active|front|right|left|in|on|into|inside|at|to|with|and|or|for|from|of|browser|\d+|one|two|three|four|five|six|seven|eight|nine|ten|{PageWords.Ordinal})\b)";
    private static readonly string Name = $@"(?<name>{NoName}[^\s,]+(?: {NoName}[^\s,]+){{0,3}}?)";

    private static readonly Regex ByPlace = new($"^{Tab}$", Plain);
    private static readonly Regex Into = new($"^(?:no,? |and )?(?:in|on|into|inside) {Tab}$", Plain);
    private static readonly Regex InFront = new($"^(?:(?:{GoTo}|stay (?:on|in)|use|keep) )?(?:the )?(?:this|that|same|current) (?:very )?tab(?: only)?$", Plain);
    private static readonly Regex SeeksThere = new($"^(?:search|look|find)(?: up)? (?:(?:in|on|at|inside|into) )?{Tab}{For}$", Plain);
    private static readonly Regex SeeksAt = new($"^(?:search|look up|google|find)(?: for)? (?<what>.+?),? (?:in|on|at|inside) {Tab}$", Plain);
    private static readonly Regex SeeksHere = new($"^(?:search|look)(?: up)? {This}{For}$", Plain);
    private static readonly Regex SeeksInThis = new($"^(?:search|look up|google)(?: for)? (?<what>.+?),? {This}$", Plain);
    private static readonly Regex SeeksNamed = new($"^search (?:(?:in|on) )?(?:the |my )?{Name} tab{For}$", Plain);
    private static readonly Regex ByName = new($"^{GoTo} (?:the |my )?{Name} tab$|^{GoTo} the tab (?:with|of|for|called|named) (?:the |my )?(?<name>.+)$|^(?:the |my )?{Name} (?<bare>tab)$", Plain);
    private static readonly Regex Closes = new($"^{Closing} (?:the |my )?{Name} (?:tab|page|web ?page|web ?site|site)$|^(?:close|shut) the tab (?:with|of|for|called|named) (?:the |my )?(?<name>.+)$", Plain);
    private static readonly Regex Both = new($"^{Closing} (?:them )?both(?: of (?:them|these|those|the tabs))?(?: (?:of )?(?:the |these |those |my )?tabs)?$|^(?:close|shut) (?:the |these |those )?two tabs$", Plain);
    private static readonly Regex BothWindows = new($"^{Closing} (?:both(?: of)?|the two|these two|those two) (?:(?:the|my|these|those|open) )*(?:windows|apps|programs|applications)$", Plain);
    /// <summary>"Close the website": the page in front, whatever its name is.</summary>
    private static readonly Regex ThePage = new($"^{Closing} (?:this |the |that )?(?:current |open )?(?:web ?site|site|web ?page|video|movie|film|clip|article|search|results?)$", Plain);
    private static readonly Regex TheFolder = new($"^{Closing} (?:this |the |that |my )?(?:current |open )?(?:folder|folder window|files? window|explorer)$", Plain);
    private static readonly Regex InBrowser = new("^(?:no,? )?(?:(?:in|on|with|using|use|inside|into|open it in|click|click on|select|choose) )?(?:the |my )?(?<browser>google chrome|chrome|microsoft edge|edge|mozilla firefox|firefox|brave|opera|vivaldi)(?: browser| window)?(?: instead)?$", Plain);

    public static IReadOnlyList<Command>? Parse(string said)
    {
        var text = said.Trim().TrimEnd('.', '!', '?', ' ');
        if (text.Length is < 4 or > 160) return null;
        if (InBrowser.Match(text) is { Success: true } browser) return [new Command.InBrowser(Urls.BrowserNamed(browser.Groups["browser"].Value)!)];
        if (InFront.IsMatch(text)) return [new Command.ToTab(0)];
        if (ByPlace.Match(text) is { Success: true } place) return [To(place)];
        if (Into.Match(text) is { Success: true } into) return [To(into) with { Amends = true }];
        if (SeeksThere.Match(text) is { Success: true } there) return [To(there), new Command.Search(What(there))];
        if (SeeksHere.Match(text) is { Success: true } here) return [new Command.Search(What(here))];
        // "Hotels in the first tab and flights in the second" are two pages of their own.
        if (SeeksAt.Match(text) is { Success: true } at && !HasTab(at)) return [To(at), new Command.Search(What(at))];
        if (SeeksInThis.Match(text) is { Success: true } within && !HasTab(within)) return [new Command.Search(What(within))];
        if (SeeksNamed.Match(text) is { Success: true } named && IsName(named)) return [new Command.ToTabCalled(named.Groups["name"].Value), new Command.Search(What(named))];
        if (Both.IsMatch(text)) return [new Command.CloseAll(true) { IsThem = true, AreTwo = true }];
        if (BothWindows.IsMatch(text)) return [new Command.CloseAll(false) { IsThem = true, AreTwo = true }];
        if (ThePage.IsMatch(text)) return [new Command.ClosePage()];
        if (TheFolder.IsMatch(text)) return [new Command.ClosePage { IsFolder = true }];
        if (Closes.Match(text) is { Success: true } closes && IsName(closes)) return [new Command.CloseCalled(closes.Groups["name"].Value)];
        // "Reload tab" is no tab called "reload".
        return ByName.Match(text) is { Success: true } name && IsName(name) && !(name.Groups["bare"].Success && Text.Words(text) is [var first, ..] && Lexicon.IsVerb(first)) ? [new Command.ToTabCalled(name.Groups["name"].Value)] : null;
    }

    private static readonly Regex Added = new(@" [-\u2013] (?:Memory usage|High memory usage|Audio (?:playing|muted)|Pinned|Inactive|Sleeping|Crashed|Network error|Part of|Camera|Microphone|Tab content shared|Playing in picture).*$", Plain);
    /// <summary>The page of a tab, without what the browser adds: "YouTube - Audio playing - Memory usage - 194 MB".</summary>
    public static string PageOf(string label) => Added.Replace(label, "");

    /// <summary>Whether a tab shows what was named. Its label may go on, and a name may be said in two words: "you tube".</summary>
    public static bool Says(string label, string name)
    {
        var joined = Joined(name);
        return Text.HasPhrase(label, name) || (joined.Length > 3 && Joined(label).Contains(joined, StringComparison.Ordinal));

        static string Joined(string text) => Text.Normalized(text).Replace(" ", "");
    }

    /// <summary>A browser is no page: "the Chrome tab" is any of its tabs.</summary>
    private static bool IsName(Match match) => Urls.BrowserNamed(match.Groups["name"].Value) is null;
    private static string What(Match match) => Text.Unquoted(match.Groups["what"].Value.Trim());
    private static bool HasTab(Match match) => Regex.IsMatch(match.Groups["what"].Value, @"\btabs?\b", Plain);

    private static Command.ToTab To(Match match) => new(match.Groups["place"].Value.Equals("last", StringComparison.OrdinalIgnoreCase) ? 9 : PageWords.Number(match) ?? 1);
}
