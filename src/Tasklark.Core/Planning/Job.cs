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
    /// <summary>"On 8 January at 3 pm": for the fields of a calendar.</summary>
    public IReadOnlyList<FieldEntry> When { get; private init; } = [];
    /// <summary>The title with the day and the time still in it, for a form that has no fields for them.</summary>
    public string? WholeTitle { get; private init; }
    /// <summary>"Tell Nadia that …": it is to get there, and not only to be written.</summary>
    public bool Sends { get; private init; }
    /// <summary>`About` is somebody, and the words are for nobody else.</summary>
    public bool IsForOne { get; private init; }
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
    /// <summary>"Message Alex": whose chat to open.</summary>
    public string? Chat { get; private init; }
    /// <summary>"Compose a message": an empty mail.</summary>
    public NewMail? NewMail { get; private set; }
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
    /// <summary>What the app asked back is answered.</summary>
    public bool HasAgreed { get; set; }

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

    /// <summary>"Message Alex". What was heard may also be a cough, with no word in it.</summary>
    public static bool IsChat(string text) => Text.Words(text).Count > 1 && Read(text).Chat is not null;

    public static Job Read(string clause)
    {
        clause = Sayings.InPlainWords(Grammar.InEnglish(Everyday.InShort(clause.Trim())));
        // "Send Anna an email about lunch" is an email to Anna.
        clause = MailsOne.Replace(clause, "${verb} ${what} to ${who}");
        var job = OfWords(clause);
        job.NewMail = NewMail.In(clause);
        if (job.Kind is JobKind.Act or JobKind.Write) (job.Named, job.Clears) = (FieldWords.Named(clause), FieldWords.Clear(clause));
        return job;
    }

    private const string One = @"(?!(?:an?|it|this|that|them|me|us|him|her|the|my|our)\b)[\w'-]+(?: (?!an?\b|the\b|message\b|text\b)[\w'-]+)?";
    private static readonly Regex MailsOne = new($@"^(?<verb>send|write|draft) (?:my |the |our )?(?<who>{One}) (?<what>an? (?:new |short |quick )?(?:e-?mail|mail))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private const string AMessage = "(?:an? |another )?(?:new |short |quick |little )?(?:(?:text|whats ?app|teams|slack|signal|telegram|chat|direct|private) )?(?:message|text|dm)";
    private static readonly Regex Messages = new($@"^(?<verb>send|write|drop|shoot|text) (?:(?:my |the |our )?(?<who>{One}) {AMessage}|{AMessage} to (?:my |the |our )?(?<who>{One}))(?:,? {Says}|,? that|\s*:|,)[ :]*(?<words>.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>In a mail app a message to somebody is a new mail.</summary>
    public Job AsMail() => new() { Clause = Clause, Kind = JobKind.Write, Words = Words, Entries = [new(About!, "to")], Maker = "new", NewThing = "mail", Sends = Sends };

    private const string Whom = @"(?:my |the |our )?(?<who>(?!(?:an?|it|this|that|them|me|us|him|her|all|every\w+|with|from|to|for|in|on|about|saying)\b)[\w'-]+(?: (?!(?:that|saying|about|and)\b)[\w'-]+){0,3}?)(?: (?:on|in) (?:discord|slack|teams|whats ?app|telegram|signal|messenger))?";
    /// <summary>"Message Alex", "open my chat with Alex". "Text size" is something else, so "text" needs a name.</summary>
    private static readonly Regex ChatsWith = new($@"^(?:(?:send a )?(?:message|dm)(?: to)?|text(?-i:(?= (?:my )?\p{{Lu}}))|(?:(?:open|show|go to|switch to|start)(?: me| up)? )?(?:the |my |our |a )?(?:private |direct )?(?:chat|dms?|conversation) with) {Whom}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>"Search for Maria in the direct messages": where it is looked for is no part of the words.</summary>
    private static readonly Regex AmongChats = new(@"^(?<find>(?:search|look)(?: for| up)? .+?) (?:in|inside|among) (?:the |my |our |this |these )?(?:(?:direct |private )?(?:messages|dms|chats?|conversations?)|friends?(?: list)?|channels?|servers?)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static Job OfWords(string clause)
    {
        if (Arithmetic.Keys(clause) is { } keys) return new() { Clause = clause, Kind = JobKind.Sum, Words = keys };
        if (SwitchTo.In(clause) is { } @switch) return new() { Clause = clause, Kind = JobKind.Switch, Switch = @switch };
        if (IsQuestion(clause)) return new() { Clause = clause, Kind = JobKind.Question };
        if (EditWords.Parse(clause) is { } edit) return new() { Clause = clause, Kind = JobKind.Edit, Edit = edit };
        if (FieldEntry.In(clause) is { } entry) return new() { Clause = clause, Kind = JobKind.Fill, Entries = [entry] };
        var said = Phrasing.WithoutEnding(clause);
        if (ChatsWith.Match(said) is { Success: true } chat) return new() { Clause = clause, Kind = JobKind.Act, Chat = chat.Groups["who"].Value };
        if (AmongChats.Match(said) is { Success: true } among) said = among.Groups["find"].Value;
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

    /// <summary>"Write a shopping list with milk, eggs and bread": what is on it, line by line.</summary>
    private static readonly Regex ListOf = new(@"^(?:write|make|create|start|type|note|jot)(?: me| down| up)* (?:an?|another|my|the|one) (?:new )?(?:[\w-]+ ){0,3}list(?: (?:with|saying|that says|that has|containing|including)|\s*:) (?<items>.+)$", RegexOptions.IgnoreCase);

    private const string Dates = "(?:event|appointment|meeting|call|lunch|dinner|breakfast|party|birthday|visit|trip|class|lesson|interview)";
    private static readonly Regex MakesDate = new($@"^(?:add|create|make|schedule|book|set up|plan|put|enter)(?: in)? (?:an? |my |the |another )?(?:new )?(?<what>(?:[\w'-]+ ){{0,3}}?{Dates}\b.*)$", RegexOptions.IgnoreCase);
    private static readonly Regex InCalendar = new(@",? (?:to|in|into|on) (?:my |the |our )?(?:calendar|schedule|agenda|diary)$", RegexOptions.IgnoreCase);
    /// <summary>"Put yoga with Lena in my calendar on Thursday from 6 to 7 pm": whatever it is, it goes into the calendar.</summary>
    private static readonly Regex ForCalendar = new(@"^(?:add|put|enter|write|note|save)(?: down)? (?<what>.+?),? (?:to|in|into|on) (?:my |the |our )?(?:calendar|diary)(?<when>,? .+)?$", RegexOptions.IgnoreCase);
    /// <summary>"Schedule yoga on Friday at 6"; but a mail that is scheduled is sent later.</summary>
    private static readonly Regex Schedules = new(@"^schedule (?!.*\b(?:e-?mails?|messages?|posts?|send|sending|updates?|scan)\b)(?:an? |my |the )?(?<what>.+)$", RegexOptions.IgnoreCase);

    /// <summary>"Make a new event called dentist on 8 January at 3 pm", "add lunch with Anna tomorrow at one": what, and when.</summary>
    private static Job? Event(string clause, string said)
    {
        var bare = InCalendar.Replace(said, "");
        string what;
        var isSure = false;
        if (ForCalendar.Match(said) is { Success: true } @for)
        {
            what = Regex.Replace(@for.Groups["what"].Value + @for.Groups["when"].Value, "^(?:an? |the |another )(?:new )?", "", RegexOptions.IgnoreCase);
            isSure = @for.Groups["what"].Value.ToLowerInvariant() is not ("it" or "this" or "that" or "them");
            if (!isSure) return null;
        }
        else if (MakesDate.Match(bare) is { Success: true } match) what = match.Groups["what"].Value;
        else if (Schedules.Match(bare) is { Success: true } schedules) what = schedules.Groups["what"].Value;
        else return null;
        var name = Match(what, $@"\b{Names} (.+)$");
        var (before, first) = WhenWords.Parted(name is null ? what : what[..name.Index]);
        var (title, second) = name is null ? (before, first) : WhenWords.Parted(name.Groups[1].Value);
        IReadOnlyList<FieldEntry> when = name is null ? first : [.. second, .. first.Where(f => !second.Any(s => s.Field == f.Field))];
        if (when.Count == 0 && !isSure) return null;
        // "An event for the club dinner" is that dinner.
        if (name is null) title = Regex.Replace(title, "^(?:event|appointment|meeting) (?:for|about) (?:the |my )?(?=\\S)|^(?:event|appointment)$", "", RegexOptions.IgnoreCase);
        title = Clean(title);
        if (title.Length == 0) return new() { Clause = clause, Kind = JobKind.Write, Maker = "new", NewThing = "event", When = when };
        title = char.ToUpperInvariant(title[0]) + title[1..];
        var whole = name is null ? what : name.Groups[1].Value;
        return new() { Clause = clause, Kind = JobKind.Write, Maker = "new", NewThing = "event", Title = title, WholeTitle = Clean(char.ToUpperInvariant(whole[0]) + whole[1..]), When = when };
    }

    /// <summary>Every way to ask for words to be written down somewhere.</summary>
    private static Job? Writing(string clause, string said)
    {
        // "Remind me to water the plants", "add water the plants to my list": quick lines, sent with Enter.
        if (Match(said, "^remind me (?:to |about |that )(.+)$") is { } remind) return Line(remind.Groups[1].Value, "new reminder");
        if (Match(said, @"^(?:add|put) (.+?) (?:to|on|in) (?:the |my |our )?(?:\S+ ){0,2}(?:list|lists|to ?do|to-do|to-dos|todos|tasks|reminders|agenda)$") is { } add) return Line(add.Groups[1].Value, "add", Match(said, @" (?:to|on|in) (?:the |my |our )?(?<list>\S+(?: \S+)?) lists?$")?.Groups["list"].Value);
        if (Match(said, "^rename (?:.+? )?(?:to|as) (.+)$") is { } rename) return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(rename.Groups[1].Value), Maker = "rename", About = Match(said, "^rename (?:the |my )?(.+?) (?:to|as) ")?.Groups[1].Value };

        // "Reply to Sam saying thanks", "answer that I'll be late", "tell Dana that it works".
        var whole = Phrasing.WithoutAsking(clause);
        if (Match(whole, $"^(?:reply|answer|respond)(?: to (?<who>.+?))?(?:,? {Says}|,? with|,? that| (?=yes|no|ok|thanks))[ :]+(?<words>.+)$") is { } reply)
            return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(reply.Groups["words"].Value), Maker = "reply", About = reply.Groups["who"].Success ? reply.Groups["who"].Value : null };
        // "Forward it to Dana", "add Dana as a guest": a button first, and then the name into its field.
        if (Match(said, "^forward (?<what>.+?) to (?:the |my )?(?<who>.+)$") is { } forward)
            return new() { Clause = clause, Kind = JobKind.Write, Maker = "forward", About = forward.Groups["what"].Value is var what && Text.Words(what) is ["it" or "this" or "that", ..] ? null : what, Entries = [new(Clean(forward.Groups["who"].Value), "to")] };
        if (Match(said, "^(?:add|invite) (?<who>.+?) as (?:a |an |the )?(?<role>\\w+)$") is { } guest)
            return new() { Clause = clause, Kind = JobKind.Write, Maker = "new", Entries = [new(Clean(guest.Groups["who"].Value), guest.Groups["role"].Value)] };
        if (Match(whole, "^(?:tell|message|text) (?:the |my )?(?<who>\\S+)(?: that|,|:) (?<words>.+)$") is { } tell && tell.Groups["who"].Value.ToLowerInvariant() is not ("me" or "us"))
            return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(tell.Groups["words"].Value), About = tell.Groups["who"].Value, Sends = true, IsForOne = true };
        // "Send Stefan a message saying …"; one that is only written waits for its "send it".
        if (Messages.Match(whole) is { Success: true } message)
            return new() { Clause = clause, Kind = JobKind.Write, Words = Clean(message.Groups["words"].Value), About = message.Groups["who"].Value, Sends = !message.Groups["verb"].Value.Equals("write", StringComparison.OrdinalIgnoreCase), IsForOne = true };
        if (ListOf.Match(said) is { Success: true } list && Regex.Split(list.Groups["items"].Value, @"\s*,\s*(?:and\s+)?|\s+and\s+", RegexOptions.IgnoreCase).Where(i => i.Trim().Length > 0).ToList() is { Count: > 1 } items)
            return new() { Clause = clause, Kind = JobKind.Write, Maker = "new", Words = string.Join('\n', items.Select(Clean)) };
        if (Event(clause, said) is { } dated) return dated;

        var body = Match(whole, $@"\b{Says}:? (.+)$");
        var title = Match(body is null ? said : whole[..body.Index], $@"\b{Names} (.+)$");
        var entries = FieldEntry.OfMessage(said);
        var makes = Text.Words(said) is var words && (Lexicon.IsMaker(words[0]) || words.Contains("new") || words[0] == "send" && body is not null && entries.Any(e => e.Field == "to"));
        // "Open the note called Plan" looks for one, "open a new note called Plan" writes one.
        if (Lexicon.IsReaching(words[0]) && !makes) return null;
        if (body is not null || title is not null || (entries.Count > 0 && makes))
            return new()
            {
                Clause = clause, Kind = JobKind.Write, Words = body is null ? null : Clean(body.Groups[1].Value), Title = title is null ? null : Clean(title.Groups[1].Value),
                Entries = entries, Maker = makes ? "new" : null,
                // "Send an email to Anna saying …" is to be sent; one that is written, or has no words yet, is not.
                Sends = words[0] == "send" && body is not null && entries.Any(e => e.Field == "to"),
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
