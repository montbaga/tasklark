using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// Which requests are a big job, for the model on the internet. The person says so ("big job: …"), or the
/// words leave no doubt: many things to find and something to make of them. All else stays on this PC.
/// </summary>
public static class BigWork
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex Says = new(
        @"^(?:(?:please|now|can you|could you|i have|here is|here's|do|start|take on)[\s,]+)*(?:(?:a|an|the|this|my|as|one)\s+)*(?:big|pig|bigger|long|large|huge)\s+(?:jobs?|tasks?)\b[\s:;,.\u2013\u2014-]*(?:(?:for you|please)[\s:;,.\u2013\u2014-]*)?(?:to\s+)?(?<rest>.*)$", Plain);
    private static readonly Regex Calls = new(@"^(?:please\s+)?(?:(?:ask|let|have|tell|get|use)\s+claude\b[\s:,]*(?:to\s+)?|claude\s*[,:]\s*)(?<rest>.+)$", Plain);
    // Another AI by its name. "Tell Kimi I am late" may well be meant for a friend, so it takes clearer words than for Claude.
    private static readonly Regex Names = new($@"^(?:please\s+)?(?:(?:ask|have|get|use)\s+(?<who>{AiWords.Names})\b[\s:,]*\bto\s+|let\s+(?<who>{AiWords.Names})\s+|(?<who>{AiWords.Names})\s*[,:]\s*)(?<rest>.+)$", Plain);
    private static readonly Regex Again = new(@"^(?:do|try|finish|handle)\s+(?:it|this|that)(?:\s+(?:again|instead|for me))?[.!]?$", Plain);

    private static readonly Regex Gathers = new(@"\b(?:find|compare|research|collect|gather|look\s+up|go\s+through|check|get|list|pick)\b", Plain);
    private static readonly Regex Several = new(@"\b(?:[2-9]|[1-9]\d|two|three|four|five|six|seven|eight|nine|ten|dozen|several|a\s+few|all|every|each|different)\b", Plain);
    private static readonly Regex Makes = new(@"\b(?:put|write|make|create|build|prepare|draft|save|enter|copy)\b.*\b(?:table|spreadsheet|sheet|excel|word|document|report|presentation|slides|powerpoint|summary|overview|list|notepad|note|e-?mail|plan|itinerary|calendar)\b", Plain);
    // "Look up … and write them in a note": what was found has to be carried over.
    private static readonly Regex Carries = new(@"\b(?:and|then)\s+(?:then\s+)?(?:put|write|copy|save|enter|note|list|add|type|paste|draft)\s+(?:down\s+)?(?:it|them|that|those|these|this|the\s+(?:results?|answers?|numbers?|names?|prices?|dates?|address(?:es)?|totals?))\b.*\b(?:table|spreadsheet|sheet|excel|word|document|report|presentation|slides|powerpoint|list|notepad|note|e-?mail|mail|calendar)\b", Plain);
    private static readonly Regex Weighs = new(@"\b(?:compare|research)\b.*\b(?:and|with|between|versus|vs|against|for|on|about)\b", Plain);
    // "Rename each file to its invoice number": every one has to be opened and understood first.
    private static readonly Regex Changes = new(@"\b(?:rename|sort|move|group|label|file|copy|translate|summari[sz]e|convert|fill\s+in|organi[sz]e|add\s+up)\b", Plain);
    private static readonly Regex Reads = new(@"\b(?:its|their|according\s+to|based\s+on|depending\s+on|the\s+(?:sum|totals?|average))\b", Plain);
    private static readonly Regex Starts = new(@"^(?:please\s+|can\s+you\s+|could\s+you\s+)?(?:research|plan|organi[sz]e|compare)\b", Plain);

    // A text to be put in other words, which takes a good writer.
    private const string Written = @"(?:text|mail|e-?mail|message|letter|note|paragraph|sentence|draft|reply|document|essay|article|words?|spelling|grammar|typos?|mistakes?|wording|tone)";
    private static readonly Regex Rewrites = new(@"^(?:please\s+|can\s+you\s+|could\s+you\s+)?(?:(?:rewrite|rephrase|reword|proofread|polish|shorten|translate|summari[sz]e|correct|fix|improve)\b.{0,40}\b" + Written + @"\b|check\b.{0,40}\b(?:spelling|grammar|typos?|mistakes?)\b|make\s+(?:it|(?:this|the|my|that)\b.{0,30}?\b" + Written + @")\s+(?:sound|read|look)?\s*(?:a\s+(?:bit|little)\s+|much\s+)?(?:(?:more|less)\s+\w+|friendlier|nicer|shorter|longer|simpler|clearer|warmer|better|formal|polite|professional|casual|funnier)\b|add\s+(?:an?|some)\s+(?:greeting|introduction|summary|conclusion|heading|headline|closing|sign-off|ending)\b.*\b(?:end|top|start|beginning|bottom|" + Written + @")\b)", Plain);

    // Many fields to match with what was said, a drawing, a game: all need eyes.
    private static readonly Regex Hands = new(@"^(?:please\s+|can\s+you\s+|could\s+you\s+)?(?:fill\s+(?:in|out)\b.*\b(?:form|application|questionnaire|survey)\b|(?:open\s+\w+(?:\s+\w+)?,?\s+(?:and|then)\s+)?(?:draw|sketch)\s+(?:me\s+)?(?:an?|the|some|two|three)\s+(?!graph|chart|plot|table|line|border)|(?:open\s+.{2,40}?,?\s+(?:and|then)\s+)?play\s+(?:a\s+(?:round|game)\s+of|the\s+game)\b|(?:sort|organi[sz]e|move|put|tidy(?:\s+up)?)\b.*\b(?:files|photos|pictures|documents|downloads|folder|desktop)\b.*\binto\s+(?:\w+\s+)?(?:folders|subfolders|groups))", Plain);

    private static readonly Regex More = new(@"^(?:(?:please|now|and|then|also|ok|okay|can\s+you|could\s+you)[\s,]+)*(?:draw|sketch|paint|colou?r|make|change|add|put|write|rewrite|replace|remove|include|use|give|do|redo|repeat|fix|correct|shorten|translate|sort|move|set|round|highlight|underline)\b.*\b(?:it|its|them|that|those|these|this|there|again|instead|too|also|more|less|another|bigger|larger|smaller|thicker|thinner|longer|shorter|wider|darker|lighter|bolder)\b", Plain);

    /// <summary>"Now draw the hands again in red": more about what was just made. Plain commands are told apart before.</summary>
    public static bool GoesOn(string request) => Text.Words(request).Count >= 3 && More.IsMatch(request.Trim());

    /// <summary>To do something with the window in front, and never an answer.</summary>
    private static readonly HashSet<string> OwnVerbs = ["open", "close", "shut", "quit", "exit", "click", "tap", "press", "hit", "scroll", "play", "watch", "listen", "pause", "stop", "resume", "minimize", "minimise", "maximize", "maximise", "mute", "unmute", "reload", "refresh", "zoom", "undo", "redo", "skip", "go", "switch", "turn", "lock"];
    /// <summary>The same, unless it points at what the AI spoke of: "find it in the second one".</summary>
    private static readonly HashSet<string> Verbs = ["launch", "start", "search", "google", "look", "find", "show", "type", "select", "copy", "paste", "cut", "take", "read", "save", "delete", "bookmark", "download"];
    private static readonly Regex Refers = new(@"\b(?:it|its|that|this|them|those|these|they|ones?|both|all|none|neither|either|any|first|second|third|last|latter|former|others?|same|instead|you|yours?|claude|gemini|chatgpt|grok)\b", Plain);

    /// <summary>
    /// Whether this answers what the AI asked: "the second one", "Riga", "yes, in Word". "Open YouTube" stands on
    /// its own and has nothing to do with it.
    /// </summary>
    public static bool Answers(string request)
    {
        if (Grammar.Parse(request) is not null || Text.Words(Phrasing.WithoutOpening(request)) is not [var first, ..]) return false;
        return !OwnVerbs.Contains(first) && (!Verbs.Contains(first) || Refers.IsMatch(request));
    }

    /// <summary>One or two words that ask for nothing are a scrap of talk, and no job for anybody. Nor is "open" without a word of what.</summary>
    public static bool IsScrap(string request) =>
        Text.Words(Phrasing.WithoutEnding(Phrasing.WithoutOpening(request))) is { Count: <= 2 } words && (words.Count == 0 || words.Count == 1 && !Phrase.IsWide(words[0][0]) || !Lexicon.IsVerb(words[0]) && !Job.IsQuestion(request) && Job.Read(request).Chat is null);

    /// <summary>What is left of "big job: find me a flight"; null when it isn't called one. Empty for "big job" alone.</summary>
    public static string? Named(string request)
    {
        var said = request.Trim();
        if (Says.Match(said) is { Success: true } job) return job.Groups["rest"].Value.Trim();
        return Calls.Match(said) is { Success: true } call || (call = Names.Match(said)).Success ? call.Groups["rest"].Value.Trim() : null;
    }

    /// <summary>The AI that is asked for by name: "ask Gemini to …". Null when none is.</summary>
    public static Agents.AiMaker? Who(string request)
    {
        var said = request.Trim();
        if (Says.IsMatch(said)) return null;
        return Calls.IsMatch(said) ? Agents.AiCatalog.Of(Agents.AiCatalog.Claude) : Names.Match(said) is { Success: true } call ? Agents.AiCatalog.Called(call.Groups["who"].Value) : null;
    }

    /// <summary>"Let Claude do it" is about the request before.</summary>
    public static bool MeansTheLast(string rest) => rest.Length == 0 || Again.IsMatch(rest);

    private static readonly Regex Points = new(@"\b(?:this|these|here|on\s+(?:the|my)\s+screen|in\s+front|(?:open|current|selected|marked)\s+(?:page|window|tab|mail|e-?mail|message|document|file|video|note|chat|text))\b", Plain);
    /// <summary>What is done to a thing that shows.</summary>
    private static readonly HashSet<string> Touches = ["type", "select", "choose", "pick", "copy", "paste", "cut", "read", "save", "delete", "remove", "bookmark", "download", "upload", "reply", "answer", "forward", "send", "write", "enter", "fill", "tick", "untick", "check", "uncheck", "mark", "unmark", "star", "archive", "move", "rename", "add", "set", "change", "put", "sort", "filter", "like", "subscribe", "follow", "expand", "collapse", "drag", "show", "hide", "next", "previous", "back", "accept", "reject", "dismiss", "submit", "insert", "replace", "format", "highlight", "attach", "print", "share", "log", "sign", "join", "leave", "draw"];

    /// <summary>
    /// Whether it is about the window in front, so that the AI is told at once what that shows. "Find me a flight to Rome" is
    /// not, and then nothing of the window goes out unless the AI has a use for it.
    /// </summary>
    public static bool IsHere(string request)
    {
        var said = Phrasing.WithoutOpening(request);
        if (Points.IsMatch(said)) return true;
        return !Job.IsQuestion(said) && Text.Words(said) is [var first, ..] && (OwnVerbs.Contains(first) || Touches.Contains(first));
    }

    // "Tick everything that goes in the fridge": each thing has to be judged, and the small planner would do one and call it done.
    private static readonly Regex Sweep = new(@"^(?:tick|untick|check(?:\s+off)?|uncheck|cross\s+(?:off|out)|mark|unmark|select|unselect|deselect|choose|pick(?:\s+out)?|click|highlight|star|unstar|flag|like|remove|delete|archive|add|clear)\s+(?:(?:off|out|only|just)\s+)?(?:everything|anything|every|each|all)\b.{0,40}?\b(?:that(?!\s+text)|which|who|whose|where|with|without|except|but\s+not|older\s+than|newer\s+than|under|over|below|above|cheaper\s+than|(?:more|less)\s+than)\s+\S+", Plain);

    /// <summary>One wish for many things, of which only some are meant.</summary>
    public static bool Sweeps(string request)
    {
        var said = Phrasing.WithoutEnding(Phrasing.WithoutOpening(request));
        return Text.Words(said).Count >= 5 && Sweep.IsMatch(said) && Grammar.Parse(request) is null;
    }

    /// <summary>In doubt no: a small job that goes to the internet is the worse mistake.</summary>
    public static bool Looks(string request)
    {
        var words = Text.Words(request).Count;
        if (words >= 4 && Hands.IsMatch(request) && Grammar.Parse(request) is null) return true;
        if (words >= 3 && Rewrites.IsMatch(request) && Grammar.Parse(request) is null) return true;
        if (Sweeps(request)) return true;
        if (words < 7) return false;
        // "Open two tabs. YouTube in the first and …" is one plain thing in two sentences.
        if (PageWords.Parse(Phrasing.WithoutEnding(Phrasing.WithoutOpening(request))) is not null) return false;
        // Told in more than one sentence, of which not each is a plain command.
        if (Regex.Split(request.Trim(), @"(?<=[.?!])\s+") is { Length: > 1 } told && told.Any(t => Grammar.Parse(t) is null)) return true;
        if (Gathers.IsMatch(request) && Several.IsMatch(request) && Makes.IsMatch(request)) return true;
        if (Gathers.IsMatch(request) && Carries.IsMatch(request)) return true;
        if (words >= 9 && Changes.IsMatch(request) && Several.IsMatch(request) && Reads.IsMatch(request)) return true;
        return words >= 8 && Starts.IsMatch(request) && (Several.IsMatch(request) || Makes.IsMatch(request) || Weighs.IsMatch(request));
    }
}
