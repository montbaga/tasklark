using System.Text.RegularExpressions;

namespace Tasklark;

public enum JobKind { Command, Question, Switch, Fill, Search, Write, Edit, Sum, Act }

/// <summary>One clause of a request, read once: what kind of work it is, and the words it brings along.</summary>
public sealed class Job
{
    public required string Clause { get; init; }
    public required JobKind Kind { get; init; }
    public Command? Command { get; init; }
    /// <summary>For typing: the words themselves, as they were said.</summary>
    public string? Words { get; private set; }
    /// <summary>"A note called Plan": its title.</summary>
    public string? Title { get; private init; }
    public IReadOnlyList<FieldEntry> Entries { get; private init; } = [];
    public SwitchTo? Switch { get; private init; }
    public TextEdit? Edit { get; private init; }
    /// <summary>"My email is …": a field by its name, if the window has one.</summary>
    public FieldEntry? Named { get; private set; }
    /// <summary>"Clear the email": the same, for a field to be emptied.</summary>
    public Clearing? Clears { get; private set; }
    /// <summary>The button that makes room for the words: "Reply", "New note".</summary>
    public string? Maker { get; private init; }
    /// <summary>What has to be open first: the mail that is replied to.</summary>
    public string? About { get; private init; }
    /// <summary>"On read the docs": where on the web to search.</summary>
    public string? Site { get; private init; }
    /// <summary>It names words to type but not clearly which: the model is asked for them once.</summary>
    public bool WordsUnclear { get; private set; }

    // How far it is -------------------------------------------------------------------
    public List<Step> Steps { get; } = [];
    public bool IsOver { get; set; }
    /// <summary>How often the window was scrolled to find something, and which way.</summary>
    public int Looks { get; set; }
    public Direction? LooksGo { get; set; }
    public bool HasMade { get; set; }
    public bool HasOpenedAbout { get; set; }
    public bool HasWritten { get; set; }

    public string Verb => Text.Words(Clause).FirstOrDefault() ?? "";
    /// <summary>Clicks that only prepared the one that was asked for, such as "Load more".</summary>
    public int Aside { get; set; }
    public int Clicks => Steps.Count(s => s is Step.Click or Step.ClickPoint or Step.Menu) - Aside;
    /// <summary>"Folder" in "create a new folder called Taxes".</summary>
    public string? NewThing { get; private init; }

    public void Say(string? words) => (Words, WordsUnclear) = (words, false);

    public static Job Of(Command command, string clause) => new() { Clause = clause, Kind = JobKind.Command, Command = command, Named = command is Command.Type ? FieldWords.Named(clause) : null };

    /// <summary>A search by the field of the page in front.</summary>
    public static Job Seek(string words) => new() { Clause = $"search for {words}", Kind = JobKind.Search, Words = words };

    public static bool IsQuestion(string text)
    {
        if (Hindi.IsQuestion(text) || Foreign.IsQuestion(text)) return true;
        var said = Phrasing.WithoutOpening(text).ToLowerInvariant().Replace('\u2019', '\'');
        if (Lexicon.Understand(said) is not null) return false;
        return said.TrimEnd().EndsWith('?') || said.TrimEnd().EndsWith('\uFF1F')
            || Lexicon.All.SelectMany(l => l.Questions).Any(q => said.StartsWith(q, StringComparison.Ordinal) && (Phrase.IsWide(q[0]) || said.Length == q.Length || !char.IsLetterOrDigit(said[q.Length])));
    }

    private const string Says = "(?:saying|that says|which says|says|that reads|with the text|with the message|telling (?:him|her|them)(?: that)?|and say)";
    private const string Names = "(?:called|named|titled|with the title)";

    public static Job Read(string clause)
    {
        clause = Sayings.InPlainWords(Grammar.InEnglish(clause.Trim()));
        var job = OfWords(clause);
        if (job.Kind is JobKind.Act or JobKind.Write) (job.Named, job.Clears) = (FieldWords.Named(clause), FieldWords.Clear(clause));
        return job;
    }

    private static Job OfWords(string clause)
    {
        if (Arithmetic.Keys(clause) is { } keys) return new() { Clause = clause, Kind = JobKind.Sum, Words = keys };
        if (SwitchTo.In(clause) is { } @switch) return new() { Clause = clause, Kind = JobKind.Switch, Switch = @switch };
        if (IsQuestion(clause)) return new() { Clause = clause, Kind = JobKind.Question };
        if (EditWords.Parse(clause) is { } edit) return new() { Clause = clause, Kind = JobKind.Edit, Edit = edit };
        if (FieldEntry.In(clause) is { } entry) return new() { Clause = clause, Kind = JobKind.Fill, Entries = [entry] };
        var said = Phrasing.WithoutEnding(clause);
        // "Search my messages for the tracking number": where, and then what.
        if (Match(said, "^(?:search|look)(?: in| through)? (?:the |my |our )?(?!for )(?<where>.+?) for (?<what>.+)$") is { } through && Text.Words(through.Groups["where"].Value).Count <= 3)
            return new() { Clause = clause, Kind = JobKind.Search, Words = Text.Unquoted(through.Groups["what"].Value), About = through.Groups["where"].Value };
        // "Find the setup guide on Mozilla's site", "look up tides on surf report": a place that is no app and no known site.
        if (Match(said, "^(?<verb>search for|search|look up|look for|find) (?<what>.+) on (?!the |my |this |that |our )(?<site>.+)$") is { } web
            && (web.Groups["verb"].Value.ToLowerInvariant() != "find" || Text.Words(web.Groups["site"].Value).Any(w => w is "site" or "website" or "docs" or "web" or "online" or "wiki" or "forum" or "com" or "org" or "net")))
            return new() { Clause = clause, Kind = JobKind.Search, Words = Text.Unquoted(web.Groups["what"].Value), Site = web.Groups["site"].Value };
        if (Match(said, "^(?:search|look)(?: for| up)? (.+)$|^google (.+)$|^find (?!the |my |this |that )(.+)$") is { } search)
            return new() { Clause = clause, Kind = JobKind.Search, Words = Text.Unquoted(search.Groups.Values.Skip(1).First(g => g.Success).Value) };
        return Writing(clause, said) ?? new() { Clause = clause, Kind = JobKind.Act };
    }

    private static Match? Match(string text, string pattern) => Regex.Match(text, pattern, RegexOptions.IgnoreCase) is { Success: true } match ? match : null;
    private static string Clean(string words) => Text.Unquoted(words.Trim().TrimEnd('.', ','));

    /// <summary>"Insert a picture": what an editor can put in, and no words to type.</summary>
    private const string Inserts = @"^insert (?:an? |the |some |another |new |one more )*(?:\w+ )?(?:tables?|pictures?|images?|photos?|charts?|graphs?|diagrams?|shapes?|icons?|links?|hyperlinks?|comments?|notes?|breaks?|pages?|numbers?|headers?|footers?|rows?|columns?|cells?|sheets?|slides?|emojis?|gifs?|symbols?|equations?|formulas?|boxes|box|videos?|audio|files?|attachments?|signatures?|bookmarks?|footnotes?|text ?box|date|time|function|line|bullets?|lists?|objects?|screenshots?|drawings?)(?: (?:here|below|above|there|with .+|of .+|from .+|to .+|at .+|on .+|after .+|before .+|in .+))?$";

    /// <summary>Every way to ask for words to be written down somewhere.</summary>
    private static Job? Writing(string clause, string said)
    {
        // "Remind me to water the plants", "add water the plants to my list": quick lines, sent with Enter.
        if (Match(said, "^remind me (?:to |about |that )(.+)$") is { } remind) return Line(remind.Groups[1].Value, "new reminder");
        if (Match(said, @"^(?:add|put) (.+?) (?:to|on|in) (?:the |my |our )?(?:\S+ ){0,2}(?:list|lists|to ?do|to-do|to-dos|todos|tasks|reminders|agenda)$") is { } add) return Line(add.Groups[1].Value, "add", Match(said, @" (?:to|on|in) (?:the |my |our )?(?<list>\S+(?: \S+)?) lists?$")?.Groups["list"].Value);
        if (Match(said, "^rename (?:.+? )?(?:to|as) (.+)$") is { } rename) return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(rename.Groups[1].Value), Maker = "rename", About = Match(said, "^rename (?:the |my )?(.+?) (?:to|as) ")?.Groups[1].Value };

        // "Reply to Sam saying thanks", "answer that I'll be late", "tell Dana that it works".
        if (Match(said, $"^(?:reply|answer|respond)(?: to (?<who>.+?))?(?:,? {Says}|,? with|,? that| (?=yes|no|ok|thanks))[ :]+(?<words>.+)$") is { } reply)
            return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(reply.Groups["words"].Value), Maker = "reply", About = reply.Groups["who"].Success ? reply.Groups["who"].Value : null };
        // "Forward it to Dana", "add Dana as a guest": a button first, and then the name into its field.
        if (Match(said, "^forward (?<what>.+?) to (?:the |my )?(?<who>.+)$") is { } forward)
            return new() { Clause = clause, Kind = JobKind.Write, Maker = "forward", About = forward.Groups["what"].Value is var what && Text.Words(what) is ["it" or "this" or "that", ..] ? null : what, Entries = [new(Clean(forward.Groups["who"].Value), "to")] };
        if (Match(said, "^(?:add|invite) (?<who>.+?) as (?:a |an |the )?(?<role>\\w+)$") is { } guest)
            return new() { Clause = clause, Kind = JobKind.Write, Maker = "new", Entries = [new(Clean(guest.Groups["who"].Value), guest.Groups["role"].Value)] };
        if (Match(said, "^(?:tell|message|text) (?:the |my )?(?<who>\\S+)(?: that|,|:) (?<words>.+)$") is { } tell && tell.Groups["who"].Value.ToLowerInvariant() is not ("me" or "us"))
            return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(tell.Groups["words"].Value), About = tell.Groups["who"].Value };

        var body = Match(said, $@"\b{Says}:? (.+)$");
        var title = Match(body is null ? said : said[..body.Index], $@"\b{Names} (.+)$");
        var entries = FieldEntry.OfMessage(said);
        var makes = Text.Words(said) is var words && (Lexicon.IsMaker(words[0]) || words.Contains("new"));
        // "Open the note called Plan" looks for one, "open a new note called Plan" writes one.
        if (Lexicon.IsReaching(words[0]) && !makes) return null;
        if (body is not null || title is not null || (entries.Count > 0 && makes))
            return new()
            {
                Clause = clause, Kind = JobKind.Write, Words = body is null ? null : Clean(body.Groups[1].Value), Title = title is null ? null : Clean(title.Groups[1].Value),
                Entries = entries, Maker = makes ? "new" : null,
                NewThing = makes ? Match(said, $@"^(?:\w+ )?(?:an? |the |me an? )?(?:new )?(?<thing>\w+(?: \w+)?)(?= {Names}\b| {Says}\b)")?.Groups["thing"].Value.ToLowerInvariant() : null,
            };

        if (Text.Quoted(said) is { } quoted && words[0] is "type" or "write" or "enter" or "add" or "put" or "say" or "insert") return new() { Clause = clause, Kind = JobKind.Write, Words = Text.Quoted(said) };
        if (Match(said, Inserts) is not null) return null;
        if (Match(said, "^(?:type|enter|say|insert|dictate)(?: in)? (.+)$") is { } type) return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(type.Groups[1].Value) };
        // "Write a note about the weather" says what, not the words; "write hello" does.
        if (Match(said, "^write (.+)$") is { } write)
            return Match(write.Groups[1].Value, "^(?:a|an|the|my|some|another|me) ") is null ? new() { Clause = clause, Kind = JobKind.Write, Words = Clean(write.Groups[1].Value) }
                : new() { Clause = clause, Kind = JobKind.Write, Maker = "new", WordsUnclear = true };
        return Match(said, "^(?:put|fill in|fill out) .+ (?:in|into|on) ") is not null ? new() { Clause = clause, Kind = JobKind.Write, WordsUnclear = true } : null;

        Job Line(string text, string maker, string? list = null) => new() { About = list is null || list.ToLowerInvariant() is "to do" or "to-do" or "task" or "shopping" ? null : list, Clause = clause, Kind = JobKind.Write, Words = Clean(text), Maker = maker };
    }

    /// <summary>One short line, such as a reminder or a new name, is done with Enter. A mail or a note is not.</summary>
    public bool EndsWithEnter => Kind == JobKind.Search || Verb is "remind" or "rename" || (Verb is "add" or "put" && Maker == "add") || (Verb is "add" or "invite" && Entries.Count == 1) || NewThing == "folder";
}
