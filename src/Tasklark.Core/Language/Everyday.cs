using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// What people say in more words than a rule has: "paste it into Notepad", "scroll the chat up a little", "make a new
/// Google doc". None of this needs a model or an AI, so it is done at once.
/// </summary>
public static class Everyday
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string It = @"(?: (?:it|this|that|them|these|those|everything|all(?: of it)?|(?:the|my) (?:text|words?|link|picture|image|table|code|copied text)|what i(?:'ve| have)? copied))?";
    private const string NewTab = @",? (?:in|into|on|inside|to) (?:an?|another|one more) (?:(?:new|blank|empty|different|separate) )*tab";
    /// <summary>Where one is already: no name of an app.</summary>
    private const string RightHere = @"(?:the |this |that |my |our )?(?:same )?(?:open )?(?:chat|conversation|channel|document|doc|page|sheet|note|file|editor|e-?mail|mail|message|window|tab|app|folder|cell)|here|there|it";
    private const string Browsers = "(?:google )?chrome|(?:microsoft )?edge|(?:mozilla )?firefox|brave|opera|vivaldi";
    private const string Private = "(?:incognito|private|inprivate|in private)";
    private const string PrivateTab = $"{Private}(?: (?:browsing )?(?:mode|window|tab|browsing|session))?";

    private static readonly Regex PastesInTab = new($"^paste{It}{NewTab}$", Plain);
    private static readonly Regex PastesHere = new($"^paste{It} (?:in|into|to|on|inside) (?:{RightHere})$", Plain);
    private static readonly Regex PastesInto = new($@"^paste{It} (?:in|into|to|on|inside) (?:the |my |an? )?(?:new )?(?<app>(?!.*\b(?:field|box|bar|line|cell|chat|tab|row|column|subject|body|folder)\b)[\w.+-]+(?: [\w.+-]+){{0,2}}?)(?: (?:app|window|document|note|file))?$", Plain);
    private static readonly Regex PastesInField = new($@"^paste{It} (?:in|into|to|on|inside) (?:the |my )?(?<field>.+?)$", Plain);
    private static readonly Regex TypesInTab = new($"^(?<act>type|write|dictate) (?<what>.+?){NewTab}$", Plain);
    /// <summary>"Write hi in the chat": where the words go, and none of them. "Write a message in the chat" says none.</summary>
    private static readonly Regex TypesInChat = new(@"^(?<act>type|write|say|put|send|post) (?!(?:an?|the|some|my|it|this|that|them)\b)(?<what>.+?),? (?:in|into|to) (?:the |this |our |my )?(?:chat|conversation|channel|chat ?box|typing area)$", Plain);

    private static readonly Regex Beside = new(@"^(?:(?:put|place|show|arrange|snap|set|have|move|open|make) )?(?:(?:me )?(?:them|both(?: of them)?|these|those|(?:the |my |these |those |both )*(?:two |open )*(?:windows|apps|programs)|(?:these |those |the )?two)(?: be)? )?(?:side by side|next to each other|beside each other)$", Plain);
    private static readonly Regex OpensPrivate = new($"^(?:open|start|launch|use|go to|run)(?: up)? (?:the |my )?(?<app>{Browsers}|browser)(?: browser)?(?: (?:in|with|as|using))?(?: (?:an?|the))?(?: new)? {PrivateTab}$", Plain);
    private static readonly Regex PrivateOf = new($"^(?:(?:open|start|launch)(?: me)? )?(?:(?:an?|another) )?(?:new )?(?:{Private} (?<app>{Browsers})(?: (?:window|tab))?|{Private} (?:window|tab) (?:in|of|with|on) (?<app>{Browsers}))$", Plain);
    private static readonly Regex InPrivate = new($"^(?<what>.+?) (?:in|with|using)(?: (?:an?|the))?(?: new)? {PrivateTab}$", Plain);
    private static readonly Regex Seeks = new("^(?:search(?: for)?|look up|google) (?<what>.+)$", Plain);

    private const string FolderName = "(?:desktop|documents?|downloads?|pictures?|music|videos?)";
    private static readonly Regex FoldersInTabs = new(
        $"^(?:open|show|go to)(?: me)? (?:the |my )?(?<a>{FolderName})(?: folder)?(?:,? and (?:the |my )?(?<b>{FolderName})(?: folder)?)?(?: (?:folders?|both))? (?:in|on|as) (?:(?:an?|another|one more) (?:(?:new|separate|different|second) )*tab|(?:two |separate |different |new |their own |own )*tabs)$"
        + $"|^(?:open|make|give me|start|add)(?: me)? (?:an?|another|one more) (?:(?:new|second) )?tab (?:with|for|to|on|of|at|and (?:open|show|go to)) (?:the |my )?(?<a>{FolderName})(?: folder)?(?: in it)?$", Plain);

    /// <summary>"File" is a part of its name, and no file is meant.</summary>
    private static readonly Regex ExplorerTabs = new("^(?:open|start|launch)(?: up)? (?:the |an? |my )?(?:new )?(?:file |windows )?explorer(?: window)? with (?<n>two|three|four|five|six|seven|eight|nine|ten|\\d{1,2}) (?:(?:new|empty|different|separate|open) )*tabs$", Plain);

    private static readonly Regex MakesGoogle = new(
        @"^(?:(?<makes>make|create|start|write|compose|add|new)|open|give me|i need)(?: me)?(?: up)? (?:(?<one>an?|another|one more) )?(?<new>(?:(?:new|blank|empty|fresh) )+)?google (?<kind>doc|sheet|slide|form|calendar|meet)s?(?: (?:document|file|doc|sheet|spreadsheet|presentation|slideshow|event|entry|meeting|call))?$"
        + @"|^(?:(?<makes>make|create|start|write|compose|add|new)|open|give me|i need)(?: me)?(?: up)? (?:(?<one>an?|another|one more) )?(?<new>(?:(?:new|blank|empty|fresh) )+)?(?:document|file|doc|sheet|spreadsheet|presentation|slideshow|form|event|meeting) (?:in|on|with|using) (?:my )?google (?<kind>doc|sheet|slide|form|calendar|meet)s?$", Plain);
    private static readonly Dictionary<string, string> GoogleMakes = new()
    {
        ["doc"] = "https://docs.google.com/document/create", ["sheet"] = "https://docs.google.com/spreadsheets/create", ["slide"] = "https://docs.google.com/presentation/create",
        ["form"] = "https://docs.google.com/forms/create", ["calendar"] = "https://calendar.google.com/calendar/r/eventedit", ["meet"] = "https://meet.google.com/new",
    };

    private const string Count = @"(?<n>\d{1,4}|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|a|an)";
    private const string GoTo = "(?:(?:go|jump|move|turn|skip|scroll|flip|get|take me|bring me|show(?: me)?|open)(?: (?:down|up|back|forward|ahead|over|on))?(?: to)? )?";
    private static readonly Regex PageCalled = new($"^{GoTo}page (?:number |no\\.? )?{Count}$", Plain);
    private static readonly Regex PageBeside = new($"^{GoTo}(?:the )?(?:(?<on>next|following)|(?<back>previous|prev))(?: {Count})? pages?$", Plain);
    private static readonly Regex PageAtEnd = new($"^{GoTo}(?:the )?(?:very )?(?:(?<first>first)|last|final) page$", Plain);
    private static readonly Regex PagesOn = new($"^(?!go back an? )(?:go|jump|move|turn|skip|flip|page)(?: (?:down|forward|ahead|on|by|(?<back>up|back(?:wards?)?)))* {Count}(?: more)? pages?(?: (?:down|forward|ahead|on|further|(?<back>up|back(?:wards?)?)))?$", Plain);
    private static readonly Regex LineCalled = new($"^(?:(?:go|jump|move|get|take me|scroll)(?: (?:down|up|back))?(?: to)? )?(?:the )?line (?:number )?{Count}$", Plain);

    private static readonly Regex Faster = new(@"^(?:(?:play|make|run|watch|speed)(?: (?:it|this|that|(?:the |this )?(?:video|movie|clip|podcast|song|music)))?(?: go| play| up)? )?(?:a (?:bit|little|lot) )?(?<way>faster|slower|quicker)$|^(?<way>speed up|slow down) (?:it|this|that|(?:the |this )?(?:video|movie|clip|podcast|playback))$|^(?<way>speed|slow) (?:it|this|that|(?:the |this )?(?:video|movie|clip|podcast|playback)) (?:up|down)$|^(?:(?:increase|raise)|(?<way>decrease|reduce|lower)) the (?:playback |video )?speed$", Plain);
    private static readonly Regex AtSpeed = new(@"^(?:(?:play|watch|set|put|make|run|change)(?: (?:it|this|that|(?:the |this )?(?:video|movie|clip|podcast)))? )?(?:(?:the )?(?:playback |video )?speed )?(?:(?:at|in|to|on|with) )?(?:the )?(?:(?<normal>normal|regular|original)|(?<n>double|triple|half|(?:\d(?:\.\d{1,2})?))(?: ?x| times)?)(?: the)?(?: normal)? ?(?:playback |video )?(?<speed>speed)?$", Plain);

    /// <summary>The commands that a whole clause stands for; null when it is none of these.</summary>
    public static IReadOnlyList<Command>? Parse(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!', '?', ' ');
        if (said.Length is < 4 or > 200) return null;
        if (PastesInTab.IsMatch(said)) return [new Command.Shortcut("new_tab"), new Command.Shortcut("paste")];
        if (PastesHere.IsMatch(said)) return [new Command.Shortcut("paste")];
        if (PastesInto.Match(said) is { Success: true } into) return [new Command.Open([into.Groups["app"].Value.ToLowerInvariant()]), new Command.Shortcut("paste")];
        if (TypesInTab.Match(said) is { Success: true } types) return [new Command.Shortcut("new_tab"), new Command.Type(Text.Unquoted(types.Groups["what"].Value))];
        if (TypesInChat.Match(said) is { Success: true } chat && !Clauses.GoesOn(chat.Groups["what"].Value))
        {
            var words = new Command.Type(Text.Unquoted(chat.Groups["what"].Value));
            return chat.Groups["act"].Value.ToLowerInvariant() is "send" or "post" or "say" ? [words, new Command.Press(new KeyCombo(false, false, false, false, "enter"))] : [words];
        }
        if (Beside.IsMatch(said)) return [new Command.Place(WindowPlace.LeftHalf), new Command.OtherWindow(), new Command.Place(WindowPlace.RightHalf)];
        if ((OpensPrivate.Match(said) is { Success: true } opens ? opens : PrivateOf.Match(said)) is { Success: true } hidden) return [new Command.Open([hidden.Groups["app"].Value.ToLowerInvariant()]), new Command.Shortcut("private_window")];
        if (InPrivate.Match(said) is { Success: true } within)
        {
            if (Urls.ParseOpen(within.Groups["what"].Value) is { } page) return [new Command.Shortcut("private_window"), page with { Site = null, Searches = null, Name = null }];
            if (Seeks.Match(within.Groups["what"].Value) is { Success: true } seeks) return [new Command.Shortcut("private_window"), new Command.OpenUrl(Urls.WebSearch(Text.Unquoted(seeks.Groups["what"].Value)), null)];
        }
        if (FoldersInTabs.Match(said) is { Success: true } folders) return [new Command.FolderTabs([.. new[] { "a", "b" }.Select(g => folders.Groups[g]).Where(g => g.Success).Select(g => Folder(g.Value))])];
        if (ExplorerTabs.Match(said) is { Success: true } explorer && Number(explorer) is >= 2 and <= 20 and var tabs) return [new Command.Open(["file explorer"]), new Command.Shortcut("new_tab") { Times = tabs - 1 }];
        if (MakesGoogle.Match(said) is { Success: true } google && (google.Groups["makes"].Success || google.Groups["one"].Success || google.Groups["new"].Success)) return [new Command.OpenUrl(GoogleMakes[google.Groups["kind"].Value.ToLowerInvariant()], null)];
        if (PageCalled.Match(said) is { Success: true } called && called.Groups["n"].Value.ToLowerInvariant() is not ("a" or "an")) return [new Command.ToPage(Number(called), 0)];
        if (PageAtEnd.Match(said) is { Success: true } end) return [new Command.ToPage(end.Groups["first"].Success ? 1 : -1, 0)];
        if (PageBeside.Match(said) is { Success: true } beside) return [new Command.ToPage(null, (beside.Groups["back"].Success ? -1 : 1) * (beside.Groups["n"].Success ? Number(beside) : 1))];
        if (PagesOn.Match(said) is { Success: true } pages) return [new Command.ToPage(null, (pages.Groups["back"].Success ? -1 : 1) * Number(pages))];
        if (LineCalled.Match(said) is { Success: true } line && line.Groups["n"].Value.ToLowerInvariant() is not ("a" or "an")) return [new Command.ToLine(Number(line))];
        if (Faster.Match(said) is { Success: true } speed) return [new Command.Media(MediaAct.Faster, Regex.IsMatch(speed.Groups["way"].Value, "^(?:slow|decrease|reduce|lower)", Plain) || Regex.IsMatch(said, @"\bslow(?:er)?\b", Plain) ? -1 : 1)];
        if (AtSpeed.Match(said) is { Success: true } at && (at.Groups["speed"].Success || Regex.IsMatch(said, @"\bspeed\b|\d ?x$", Plain))) return [new Command.Media(MediaAct.Speed, SpeedOf(at))];
        return Scroll(said) is { } scroll ? [scroll] : null;
    }

    /// <summary>"Paste it into the search bar": the name of the field.</summary>
    public static string? FieldToPaste(string clause) => PastesInField.Match(clause) is { Success: true } into ? into.Groups["field"].Value : null;

    private static string Folder(string said) => said.ToLowerInvariant() switch { "document" => "documents", "download" => "downloads", "picture" => "pictures", "video" => "videos", var name => name };

    private static int Number(Match match) => match.Groups["n"].Value.ToLowerInvariant() is var word && int.TryParse(word, out var n) ? n : word is "a" or "an" ? 1 : Lexicon.English.Numbers.GetValueOrDefault(word, 1);

    private static double SpeedOf(Match at) => at.Groups["normal"].Success ? 1 : at.Groups["n"].Value.ToLowerInvariant() switch
    {
        "double" => 2, "triple" => 2, "half" => 0.5, var digits => Math.Clamp(double.Parse(digits, System.Globalization.CultureInfo.InvariantCulture), 0.25, 2),
    };

    // Scrolling ------------------------------------------------------------------------------

    private static readonly HashSet<string> Around =
    [
        "scroll", "scrolling", "keep", "go", "going", "please", "just", "the", "this", "that", "my", "it", "me", "a", "an", "bit", "little", "some", "more", "further", "slightly", "slowly", "gently", "smoothly", "again", "now", "here", "very",
        "in", "on", "of", "to", "through", "by", "for", "and", "page", "screen", "chat", "conversation", "messages", "window", "document", "feed", "website", "site", "list", "results", "text", "file", "email", "mail", "article", "channel", "of",
    ];
    private static readonly HashSet<string> Far = ["lot", "far", "way", "much", "fast", "quickly", "quick"];
    private static readonly HashSet<string> Ends = ["bottom", "end", "top", "beginning", "start"];
    private static readonly Regex AtTheSide = new(
        @"\b(?:(?:the |my )?(?:list of (?:channels|servers|chats|friends|folders|contacts|people|conversations)|(?:channels?|servers?|chats?|friends?|folders?|contacts?|members?|users?|conversations?|navigation|left|right)(?:'s)? (?:list|side ?bar|panel|pane|menu|side)|side ?bar|side (?:panel|menu)|(?:channels|servers|folders|friends)|(?:list|menu|panel|part) (?:on|at|to) the (?:left|right)(?: side)?|(?:on|at) the (?:left|right)(?: side)?))\b", Plain);

    /// <summary>"Scroll up in the chat a little bit more", "scroll the channel list down": every word has to be one of these, since "scroll to the comments" is about something on the page.</summary>
    private static Command.Scroll? Scroll(string said)
    {
        if (!Regex.IsMatch(said, "^(?:keep )?scroll(?:ing)?\\b|^(?:go|keep going) .*\\b(?:bottom|end|top|beginning|start) of (?:the |this )?(?:chat|conversation|channel|feed|article|site|website|results|messages|file|mail|email)$", Plain)) return null;
        var side = AtTheSide.Match(said) is { Success: true } at ? at.Value.ToLowerInvariant() : null;
        var words = Text.Words(side is null ? said : AtTheSide.Replace(said, " ", 1));
        var (up, down, far, end) = (false, false, false, "");
        var count = 0;
        foreach (var word in words)
        {
            if (word is "up" or "upwards" or "upward") up = true;
            else if (word is "down" or "downwards" or "downward") down = true;
            else if (Ends.Contains(word)) end = word;
            else if (word is "all") far = true;
            else if (Far.Contains(word)) far = true;
            else if (int.TryParse(word, out var n) || Lexicon.English.Numbers.TryGetValue(word, out n)) count = n;
            else if (word is "times" or "time" or "pages" or "steps" or "screens") count = Math.Max(1, count);
            else if (!Around.Contains(word)) return null;
        }
        if (up && down) return null;
        var isUp = up || end is "top" or "beginning" or "start" && !down;
        var isEnd = end.Length > 0 || Regex.IsMatch(said, @"\ball the way\b", Plain);
        return new(isUp ? Direction.Up : Direction.Down, isEnd ? 20 : count > 0 ? Math.Clamp(count, 1, 20) : far ? 5 : 1) { At = side };
    }

    // In fewer words ---------------------------------------------------------------------------

    private static readonly (Regex Said, string Means)[] Shorter =
    [
        (new(@"^(?:bring|get|put|pull|move) (?!(?:it|this|that|them|everything)\b)(?<what>.+?)(?: window)? (?:(?:back )?(?:to|in|into) (?:the )?(?:front|foreground)|forward|up front|on top)$", Plain), "go to ${what}"),
        (new(@"^(?<act>open|show(?: me)?|read|delete|reply to|answer|archive|forward|print) (?:the |my )?(?:very )?(?:latest|newest|most recent) (?<what>e-?mail|mail)$", Plain), "${act} the first ${what}"),
        (new(@"^(?<act>open|show(?: me)?|read|delete|reply to|answer|archive|forward|print) (?:the |my )?(?:very )?last (?<what>e-?mail|mail) (?:i (?:got|received)|that (?:came|arrived)(?: in)?|in my inbox)$", Plain), "${act} the first ${what}"),
        // To check is also to tick a box, and a mailbox is none.
        (new(@"^check(?: on| for)? (?:(?:the|my|our|any) )?(?:(?:new|latest|unread) )?(?<what>e-?mails?|mails?|inbox)$|^check(?: on)? my (?<what>messages|calendar|agenda|schedule|notifications|chats)$", Plain), "open my ${what}"),
        (new(@"^save (?:the |this |my )?(?:draft|e-?mail|mail|message)?(?: and|, then| then)+ close (?:it|this|that|the (?:draft|e-?mail|mail|message|window))$", Plain), "save and close"),
        (new(@"^find (?:the|this) (?:word|words|text|name|phrase|sentence) (?<what>.+)$", Plain), "find ${what}"),
    ];

    private static readonly Regex TheApp = new(@"^(?<act>open|start|launch|go to|show(?: me)?)(?: up)? (?:the |my )(?<what>.+?) (?:app|application|website)$", Plain);
    private static readonly Regex ATab = new(@"^(?:open|make|give me|start|add|i want)(?: me)? (?:an?|another|one more)(?: new)? (?<what>.+?) tab$", Plain);

    /// <summary>The clause as a rule knows it, or as it was.</summary>
    public static string InShort(string clause)
    {
        var said = clause.Trim();
        foreach (var (longer, means) in Shorter)
            if (longer.Match(Phrasing.WithoutEnding(said)) is { Success: true } match) return match.Result(means);
        // "Open the YouTube app" is the page where there is no such app; whoever knows what is installed goes for the app first.
        if (TheApp.Match(said) is { Success: true } app && Urls.HomeOf(app.Groups["what"].Value) is not null) return $"open {app.Groups["what"].Value}";
        if (ATab.Match(said) is { Success: true } tab && Urls.HomeOf(tab.Groups["what"].Value) is not null) return $"open {tab.Groups["what"].Value} in a new tab";
        return clause;
    }
}
