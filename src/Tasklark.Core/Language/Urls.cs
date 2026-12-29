using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>Web addresses in a request: "open github.com in Firefox", "search YouTube for cats".</summary>
public static class Urls
{
    /// <summary>`IsWord`: its name is an everyday word too, such as "Target", and only a browser or "website" beside it makes it a site.</summary>
    private sealed record Site(string[] Names, string Home, string? Search, bool IsWord)
    {
        /// <summary>What it has a page of its own for: "messages", "my profile".</summary>
        public IReadOnlyDictionary<string, string> Pages { get; init; } = new Dictionary<string, string>();
        public string[] Sounds { get; } = [.. Names.Select(Voice.WakeName.Sound)];
    }

    /// <summary>Known sites, from sites.json; the first one searches the whole web.</summary>
    private static readonly List<Site> Sites = Load();

    public static IEnumerable<string> SiteNames => Sites.Where(s => !s.IsWord).SelectMany(s => s.Names);

    private static List<Site> Load()
    {
        using var stream = typeof(Urls).Assembly.GetManifestResourceStream("Tasklark.sites.json")!;
        using var json = JsonDocument.Parse(stream);
        return [.. json.RootElement.EnumerateObject().Select(s => new Site(
            s.Value.TryGetProperty("names", out var names) ? [.. names.EnumerateArray().Select(n => n.GetString()!)] : [s.Name],
            s.Value.GetProperty("home").GetString()!, s.Value.TryGetProperty("search", out var search) ? search.GetString() : null, s.Value.TryGetProperty("word", out _))
        {
            // "messages|inbox": several names for one page
            Pages = s.Value.TryGetProperty("pages", out var pages) ? pages.EnumerateObject().SelectMany(p => p.Name.Split('|').Select(n => (n, p.Value.GetString()!))).ToDictionary(p => p.n, p => p.Item2) : new Dictionary<string, string>(),
        })];
    }

    /// <summary>What people call the browsers, and the name Tasklark goes by.</summary>
    private static readonly Dictionary<string, string> Browsers = new()
    {
        ["chrome"] = "chrome", ["google chrome"] = "chrome", ["edge"] = "edge", ["microsoft edge"] = "edge", ["firefox"] = "firefox", ["mozilla firefox"] = "firefox",
        ["brave"] = "brave", ["opera"] = "opera", ["vivaldi"] = "vivaldi",
    };

    private const string AnyBrowser = "google chrome|chrome|microsoft edge|edge|mozilla firefox|firefox|brave|opera|vivaldi";

    /// <summary>The browser that a program is, by the name Tasklark uses for it.</summary>
    public static string? BrowserOf(string exe) => Path.GetFileNameWithoutExtension(exe).ToLowerInvariant() is var name && name == "msedge" ? "edge" : Browsers.ContainsValue(name) ? name : null;

    /// <summary>By the name on the tab, or by the title of the window that shows it.</summary>
    public static bool IsEmptyTab(string title) => EmptyTab.IsMatch(title);
    private static readonly Regex EmptyTab = new(@"^(?:new (?:incognito |inprivate )?tab|about:blank|jauna cilne|neuer tab|nouvel onglet|nueva pesta\u00F1a|nuova scheda|nieuw tabblad|nowa karta|nova guia|yeni sekme|\u041D\u043E\u0432\u0430\u044F \u0432\u043A\u043B\u0430\u0434\u043A\u0430|\u65B0\u3057\u3044\u30BF\u30D6|\u65B0\u6807\u7B7E\u9875|\u0928\u092F\u093E \u091F\u0948\u092C)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>"Chrome", "the Chrome browser": which one it is; null when it is no browser.</summary>
    public static string? BrowserNamed(string said) => Browsers.GetValueOrDefault(Regex.Replace(Text.Normalized(said), "^(?:the|my|a) | browser$", ""));

    /// <summary>An address that may be opened, spelled out; null for everything else. Only the web, never a file, a script or a setting.</summary>
    public static string? Validate(string raw)
    {
        var said = raw.Trim();
        if (said.Length is < 4 or > 2000 || said.Any(c => c <= ' ' || c is '"' or '\\' or '<' or '>' or '\u007F')) return null;
        if (!Regex.IsMatch(said, "^[a-z][a-z0-9+.-]*:(?!\\d)", RegexOptions.IgnoreCase)) said = "https://" + said;
        if (!Uri.TryCreate(said, UriKind.Absolute, out var url) || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp)) return null;
        // "https://bank.com@evil.example" goes to evil.example.
        if (url.UserInfo.Length > 0 || url.Host.Length == 0) return null;
        var isNumber = url.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6;
        return isNumber || url.IsLoopback || Regex.IsMatch(url.IdnHost, @"^(?:[a-z0-9-]{1,63}\.)+[a-z][a-z0-9-]+$", RegexOptions.IgnoreCase) ? url.AbsoluteUri : null;
    }

    private const string ThisTab = "(?:in|on|into|inside) (?:this|that|the same|same|this same|the current|current|the open|my current) (?:very )?(?:browser )?(?:tab|page|window|one)";
    private static readonly Regex Here = new($"^(?<rest>.+?),? (?:(?:right |over )?here|{ThisTab})$|^(?:here|{ThisTab}),? (?<rest>.+)$", RegexOptions.IgnoreCase);
    /// <summary>"Change this tab to Instagram".</summary>
    private static readonly Regex Turns = new("^(?:change|turn|make|switch|set|replace) (?:this|the|the current|my) (?:tab|page) (?:to |into |with |to be )?(?<rest>.+)$", RegexOptions.IgnoreCase);

    public static Command.OpenUrl? ParseOpen(string clause)
    {
        var whole = Phrasing.WithoutEnding(clause);
        // "Open YouTube here", "in the same tab"
        if (Here.Match(whole) is { Success: true } here && ParseOpen(Opening(here.Groups["rest"].Value)) is { } there) return there with { Here = true, Site = null, Searches = null, Name = null };
        if (Turns.Match(whole) is { Success: true } turns && ParseOpen("open " + turns.Groups["rest"].Value) is { } other) return other with { Here = true, Site = null, Searches = null, Name = null };
        var (said, browser) = WithoutBrowser(whole);
        if (SearchOf(said) is { } results) return new(results.Address, browser) { Searches = browser is null ? results.Site : null };
        // "Search for cats in Chrome" is a search of the web. "Find cats in Chrome" may mean the page.
        if (browser is not null && Regex.Match(said, "^(?:search|look up|google)(?: for)? (?<text>.+)$", RegexOptions.IgnoreCase) is { Success: true } search) return new(WebSearch(Text.Unquoted(search.Groups["text"].Value)), browser) { Words = Text.Unquoted(search.Groups["text"].Value) };
        if (PageOf(said, browser is not null) is not { } page) return null;
        var goes = GoesThere.Match(said);
        return new(page.Address, browser) { Site = browser is null ? page.Site : null, Name = goes.Success ? page.Name : null, IsBack = goes.Groups["back"].Success };
    }

    /// <summary>To a page that may be open already.</summary>
    private static readonly Regex GoesThere = new("^(?:(?<back>(?:go|switch|get|take me|come|jump|return) back to|back to|return to|switch to|switch over to|change to|jump to)|go to|go on|take me to|bring up|pull up|show me|show) ", RegexOptions.IgnoreCase);

    private static string Opening(string rest) => Goes.IsMatch(rest) || Regex.IsMatch(rest, "^(?:play|watch|listen to) ", RegexOptions.IgnoreCase) ? rest : "open " + rest;

    private static readonly Regex AtTheEnd = new($@"^(?<rest>.+?),? (?:in|with|using|on|from|and|inside|through|via)(?: (?:my|the|a|an))?(?: new| another)?(?: (?<browser>{AnyBrowser}))?(?: browser)?(?<tab> tab| window)?$", RegexOptions.IgnoreCase);
    private static readonly Regex AtTheFront = new($@"^(?:(?:in|on|with|using|open|launch|start|go to) )?(?:my |the )?(?<browser>{AnyBrowser})(?: browser)?,?(?: and then| then| and)?,? (?<rest>.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex Goes = new("^(?:open|go to|visit|load|navigate to|browse to|take me to|pull up|bring up|show me|show|launch|start|search|look|find|google) ", RegexOptions.IgnoreCase);

    /// <summary>
    /// "Pinterest in Chrome", "Pinterest in a new tab", "in Chrome open Pinterest", "open Chrome and go to Pinterest":
    /// what is left without the browser, and which one it was. "In" is easily heard as "and".
    /// </summary>
    private static (string Said, string? Browser) WithoutBrowser(string said)
    {
        if (AtTheEnd.Match(said) is { Success: true } end && (end.Groups["browser"].Success || end.Groups["tab"].Success))
            return (end.Groups["rest"].Value, end.Groups["browser"].Success ? Browsers[end.Groups["browser"].Value.ToLowerInvariant()] : null);
        if (AtTheFront.Match(said) is { Success: true } front && !Regex.IsMatch(front.Groups["rest"].Value, "^(?:tabs?|windows?|browser)\\b", RegexOptions.IgnoreCase))
        {
            var rest = front.Groups["rest"].Value;
            return (Goes.IsMatch(rest) ? rest : "open " + rest, Browsers[front.Groups["browser"].Value.ToLowerInvariant()]);
        }
        return (said, null);
    }

    private static (string Address, string? Site, string Name)? PageOf(string said, bool isForBrowser)
    {
        var match = Regex.Match(said, "^(?:(?<verb>(?:go|switch|get|take me|come|jump|return) back to|back to|return to|switch to|switch over to|change to|jump to|open|go to|go on|visit|load|navigate to|browse to|take me to|pull up|bring up|launch|start|show me|show) )?(?:up )?(?:the |my )?(?<what>.+?)(?<page> (?:website|web ?site|site|home ?page|page))?$", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var what = match.Groups["what"].Value.ToLowerInvariant();
        var verb = match.Groups["verb"].Success;
        var isPage = match.Groups["page"].Success || isForBrowser;
        if (verb && (Named(what) ?? Named(what.Replace(".com", "").Replace(" dot com", "")) ?? Sounding(what, isPage)) is { } site && (isPage || !(site.IsWord || what is "maps" or "web" or "internet" or "the internet" or "online"))) return (site.Home, match.Groups["page"].Success ? null : what, what);
        if (verb && PartOf(what + match.Groups["page"].Value.ToLowerInvariant()) is { } part) return (part, null, what);
        what = match.Groups["what"].Value.Replace(" dot ", ".").Replace(" slash ", "/");
        if (what.Contains(' ') || !what.Contains('.')) return null;
        var isSpelledOut = Regex.IsMatch(what, @"^(?:https?://|www\.)", RegexOptions.IgnoreCase);
        if (!verb && !isSpelledOut) return null;
        // "Open notes.txt" is about a file: most endings of files are no endings of sites.
        if (!isSpelledOut && !what.Contains('/') && IsFileEnding(what[(what.LastIndexOf('.') + 1)..])) return null;
        return Validate(what) is { } address ? (address, null, Regex.Replace(new Uri(address).Host, @"^www\.|\.[a-z]{2,6}(?:\.[a-z]{2})?$", "")) : null;
    }

    private static bool IsFileEnding(string ending) => Regex.IsMatch(ending, "^(?:txt|md|pdf|docx?|xlsx?|pptx?|csv|rtf|zip|7z|rar|png|jpe?g|gif|webp|svg|mp[34]|wav|mov|exe|msi|dll|bat|cmd|ps1|lnk|ini|log|json|xml|html?|css|js|ts|tsx|cs|csproj|sln|py|java|cpp|sql)$", RegexOptions.IgnoreCase);

    private static readonly Regex OfSite = new("^(?<page>.+?) (?:on|in|at|of|from) (?:my |the )?(?<site>.+)$", RegexOptions.IgnoreCase);

    /// <summary>"LinkedIn messages", "my profile on LinkedIn": the address of that page. Null when the site has none that is known.</summary>
    private static string? PartOf(string what)
    {
        var said = Regex.Replace(what, "(?<=\\w)'s\\b", "").Replace(" page", "");
        if (OfSite.Match(said) is { Success: true } of && Named(of.Groups["site"].Value) is { } there && Page(there, of.Groups["page"].Value) is { } found) return found;
        return Sites.Where(s => s.Pages.Count > 0).SelectMany(s => s.Names.Where(n => said.StartsWith(n + " ", StringComparison.Ordinal)).Select(n => Page(s, said[(n.Length + 1)..]))).FirstOrDefault(p => p is not null);

        static string? Page(Site site, string name) => site.Pages.GetValueOrDefault(Regex.Replace(name, "^(?:the|my|all|all my) ", ""));
    }

    private static Site? Named(string name) => Sites.FirstOrDefault(s => s.Names.Contains(name));

    /// <summary>"Pin interest", "Pintrest": a longer name that was heard almost right. With a browser named, a little more may be wrong.</summary>
    private static Site? Sounding(string name, bool isPage)
    {
        var sound = Voice.WakeName.Sound(name);
        if (sound.Length < 6) return null;
        var limit = isPage && sound.Length >= 7 ? 1 : 0.5;
        var near = Sites.Where(s => isPage || !s.IsWord).Select(s => (Site: s, Off: s.Sounds.Where(n => n.Length >= 6).Select(n => Voice.WakeName.Distance(n, sound)).DefaultIfEmpty(9).Min())).Where(n => n.Off <= limit).OrderBy(n => n.Off).Take(2).ToList();
        return near.Count == 1 || (near.Count == 2 && near[0].Off < near[1].Off) ? near[0].Site : null;
    }

    /// <summary>A site called by its name alone: "Taski, Pinterest".</summary>
    public static string? HomeOf(string name) => Named(Text.Normalized(name)) is { IsWord: false } site && site != Sites[0] ? site.Home : null;

    /// <summary>All the names of a site, since its tab may say another one: "X" for "Twitter". Any other name stands for itself.</summary>
    public static IReadOnlyList<string> NamesOf(string name) => Named(Text.Normalized(name)) is { } site ? [name, .. site.Names] : [name];

    /// <summary>What a page is called: "youtube" for any address there.</summary>
    public static string NameFor(string address)
    {
        var host = new Uri(address).Host;
        return Sites.FirstOrDefault(s => new Uri(s.Home).Host == host)?.Names[0] ?? Regex.Replace(host, @"^www\.|\.[a-z]{2,6}(?:\.[a-z]{2})?$", "");
    }

    /// <summary>"... and search for wall art", right after a site was opened: the results there. Null when it has no address for them.</summary>
    public static string? SearchAt(string home, string text) => Sites.FirstOrDefault(s => s.Home == home)?.Search is { } search ? string.Format(search, Uri.EscapeDataString(text.Trim())) : null;

    private static readonly Regex ByName = new($@"^(?:open|go to|visit|load|navigate to|browse to|take me to|pull up|bring up|launch|start) (?!(?:the|my|our|your|this|that|these|those|a|an|it|all|some|up|new) )(?<what>.+?)(?:,? (?:in|on|with|using|from|and) (?:the |my )?(?:{AnyBrowser}))?(?: browser)?(?<page> website| web site| site)?$", RegexOptions.IgnoreCase);

    /// <summary>"Khan Academy" in "open Khan Academy": a name, as of a site, and no part of a window such as "the second tab".</summary>
    public static string? NameIn(string clause)
    {
        if (ByName.Match(Phrasing.WithoutEnding(clause)) is not { Success: true } match) return null;
        var words = Text.Words(match.Groups["what"].Value);
        return words.Count is > 0 and <= 5 && !words.Any(w => w.Any(char.IsDigit) || Parts.Contains(w) || Lexicon.IsKind(w) || Lexicon.All.Any(l => l.Ordinals.ContainsKey(w))) ? match.Groups["what"].Value : null;
    }

    private static readonly HashSet<string> Parts = ["settings", "setting", "options", "preferences", "history", "downloads", "bookmarks", "bookmark", "favorites", "favourites", "extensions", "profile", "account", "accounts", "notifications",
        "help", "menu", "passwords", "password", "file", "files", "folder", "folders", "tab", "tabs", "window", "page", "link", "button", "search", "more", "details", "inbox", "cart", "basket", "incognito", "print", "zoom", "developer", "tools"];

    private static readonly Regex OnSite = new("^(?:search(?: for)?|look up|look for|find|show me|get me|pull up|play|watch|listen to) (?:me )?(?<text>.+) (?<on>on|in|at|from|through|via|using) (?:the )?(?<site>[^ ]+(?: [^ ]+){0,2})$", RegexOptions.IgnoreCase);
    private static readonly Regex SiteFor = new("^(?:search|check|look on|look at|go on) (?<site>[^ ]+(?: [^ ]+){0,2}?) for (?<text>.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex Googled = new("^google (?:for )?(?<text>.+)$", RegexOptions.IgnoreCase);

    /// <summary>The address of the results, for a search that names a known site.</summary>
    private static (string Address, string? Site)? SearchOf(string said)
    {
        if (Googled.Match(said) is { Success: true } google && Named(said.ToLowerInvariant()) is null && !Browsers.ContainsKey(said.ToLowerInvariant())) return (Results(Sites[0], google), null);
        foreach (var pattern in new[] { SiteFor, OnSite })
        {
            if (pattern.Match(said) is not { Success: true } match || Clauses.GoesOn(match.Groups["text"].Value) || Clauses.GoesOn(match.Groups["site"].Value)) continue;
            // "Songs in YouTube" is as good as "on YouTube", but "jobs in Target" and "flights from Wish" need the plain word.
            var (name, isPlain) = (match.Groups["site"].Value.ToLowerInvariant(), !match.Groups["on"].Success || match.Groups["on"].Value.Equals("on", StringComparison.OrdinalIgnoreCase));
            if ((Named(name) ?? (isPlain ? Sounding(name, true) : null)) is { } site && (isPlain || !site.IsWord)) return (Results(site, match), match.Groups["site"].Value);
        }
        return null;

        // A site without an address for searches is searched from outside.
        static string Results(Site site, Match match) => Text.Unquoted(match.Groups["text"].Value) is var text && site.Search is { } search ? string.Format(search, Uri.EscapeDataString(text)) : WebSearch($"site:{new Uri(site.Home).Host.Replace("www.", "")} {text}");
    }

    /// <summary>A search of the whole web.</summary>
    public static string WebSearch(string text) => string.Format(Sites[0].Search!, Uri.EscapeDataString(text.Trim()));
}
