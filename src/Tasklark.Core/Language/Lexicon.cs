using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// What people say, kept as data: one file for each language in `lexicon`. A phrase is written the way it
/// is spoken, with [words that may be left out], (one|of|these) and a {slot} for the rest.
/// </summary>
public sealed class Lexicon
{
    /// <param name="Sites">What the address or the title of a page says when the thing is open in a browser.</param>
    public sealed record Topic(string Name, WordSet Words, IReadOnlyList<string> Apps, IReadOnlyList<string> Sites);
    public sealed record Said(string Intent, IReadOnlyDictionary<string, string> Slots, Lexicon Language)
    {
        public string this[string slot] => Slots.TryGetValue(slot, out var text) ? text : "";
    }

    public string Code { get; private init; } = "";
    public string Name { get; private init; } = "";
    public HashSet<string> Verbs { get; private init; } = [];
    /// <summary>Verbs that only lead to a thing. "Click Save" is about "Save", but "archive it" is about "Archive".</summary>
    public HashSet<string> Reaching { get; private init; } = [];
    public HashSet<string> TypingWords { get; private init; } = [];
    /// <summary>Buttons that bring up the rest of a list.</summary>
    public HashSet<string> More { get; private init; } = [];
    public HashSet<string> SmallWords { get; private init; } = [];
    public IReadOnlyList<string> Connectors { get; private init; } = [];
    public IReadOnlyList<string> Before { get; private init; } = [];
    public IReadOnlyList<string> After { get; private init; } = [];
    public IReadOnlyList<string> TakebackSure { get; private init; } = [];
    public IReadOnlyList<string> TakebackAfterPause { get; private init; } = [];
    public IReadOnlyList<string> GivesUp { get; private init; } = [];
    public IReadOnlyList<string> Questions { get; private init; } = [];
    public HashSet<string> Yes { get; private init; } = [];
    public HashSet<string> No { get; private init; } = [];
    public HashSet<string> Filler { get; private init; } = [];
    public IReadOnlyDictionary<Harm, WordSet> Harms { get; private init; } = new Dictionary<Harm, WordSet>();
    public WordSet BacksOut { get; private init; } = WordSet.Empty;
    /// <summary>Buttons that do nothing yet: they bring up a form, or turn something down.</summary>
    public WordSet Opens { get; private init; } = WordSet.Empty;
    /// <summary>The same in an app for mails and messages, where "Reply" starts a draft. On a page it may post what was typed.</summary>
    public WordSet Drafts { get; private init; } = WordSet.Empty;
    /// <summary>What may post on a page, and in a mail does not.</summary>
    public WordSet Posts { get; private init; } = WordSet.Empty;
    /// <summary>"Not" at the start of a name, in normalized words.</summary>
    public IReadOnlyList<string> Nots { get; private init; } = [];
    /// <summary>Verbs on a button that nobody presses on a guess: the request has to say them.</summary>
    public HashSet<string> SaidOnly { get; private init; } = [];
    public HashSet<string> Makes { get; private init; } = [];
    /// <summary>"Third" is 3, "last" is -1.</summary>
    public IReadOnlyDictionary<string, int> Ordinals { get; private init; } = new Dictionary<string, int>();
    public IReadOnlyDictionary<string, int> Numbers { get; private init; } = new Dictionary<string, int>();
    public WordSet Weighty { get; private init; } = WordSet.Empty;
    public WordSet Secret { get; private init; } = WordSet.Empty;
    public WordSet Search { get; private init; } = WordSet.Empty;
    public WordSet Address { get; private init; } = WordSet.Empty;
    public IReadOnlyList<string[]> Alike { get; private init; } = [];
    public IReadOnlyList<(string Role, string Word)> Kinds { get; private init; } = [];
    public IReadOnlyList<Topic> Topics { get; private init; } = [];
    private readonly List<(string Intent, string[] Needs, Lazy<Regex> Pattern)> _phrases = [];

    /// <summary>English first: it is what the planner thinks in.</summary>
    public static IReadOnlyList<Lexicon> All { get; } = LoadAll();
    public static Lexicon English => All[0];

    private static List<Lexicon> LoadAll()
    {
        var assembly = typeof(Lexicon).Assembly;
        return [.. assembly.GetManifestResourceNames().Where(n => n.StartsWith("lexicon.", StringComparison.Ordinal)).OrderBy(n => n != "lexicon.en.json").ThenBy(n => n, StringComparer.Ordinal)
            .Select(n => { using var stream = assembly.GetManifestResourceStream(n)!; using var json = JsonDocument.Parse(stream); return Read(json.RootElement); })];
    }

    private static Lexicon Read(JsonElement json)
    {
        string[] List(string name, JsonElement? from = null) =>
            (from ?? json).TryGetProperty(name, out var list) ? [.. list.EnumerateArray().Select(w => w.GetString()!)] : [];
        JsonElement? Part(string name) => json.TryGetProperty(name, out var part) ? part : null;
        var takeback = Part("takeback");
        string[] Takeback(string name) => takeback is { } t ? List(name, t) : [];
        Dictionary<string, int> Counts(string name) => Part(name) is { } counts ? counts.EnumerateObject().ToDictionary(c => c.Name, c => c.Value.GetInt32()) : [];

        var lexicon = new Lexicon
        {
            Code = json.GetProperty("code").GetString()!, Name = json.GetProperty("name").GetString()!,
            Verbs = [.. List("verbs")], Reaching = [.. List("reaching")], More = [.. List("more").Select(Text.Normalized)], TypingWords = [.. List("typing")], SmallWords = [.. List("small")],
            Connectors = [.. List("and").OrderByDescending(c => c.Length)], Before = Plain(List("before")), After = Plain(List("after")),
            TakebackSure = Plain(Takeback("sure")), TakebackAfterPause = Plain(Takeback("after a pause")), GivesUp = Plain(Takeback("gives up")), Questions = Plain(List("ask")),
            Yes = [.. List("yes").Select(Text.Normalized)], No = [.. List("no").Select(Text.Normalized)], Filler = [.. List("filler")],
            Harms = Part("harm") is { } harms ? harms.EnumerateObject().ToDictionary(h => Enum.Parse<Harm>(h.Name, true), h => new WordSet(h.Value.EnumerateArray().Select(w => w.GetString()!))) : [],
            BacksOut = new(List("backs out")), Opens = new(List("opens")), Drafts = new(List("drafts")), Posts = new(List("posts")), Nots = [.. List("not").Select(Text.Normalized).OrderByDescending(n => n.Length)], SaidOnly = [.. List("said only")], Makes = [.. List("makes")],
            Ordinals = Counts("ordinals"), Numbers = Counts("numbers"), Weighty = new(List("weighty")), Secret = new(List("secret")), Search = new(List("search")), Address = new(List("address")),
            Alike = Part("alike") is { } alike ? [.. alike.EnumerateArray().Select(g => g.EnumerateArray().Select(w => w.GetString()!).ToArray())] : [],
            Kinds = Part("kinds") is { } kinds ? [.. kinds.EnumerateObject().SelectMany(k => k.Value.EnumerateArray().Select(w => (k.Name, w.GetString()!)))] : [],
            Topics = Part("topics") is { } topics ? [.. topics.EnumerateObject().Select(t => new Topic(t.Name, new WordSet(List("words", t.Value)), List("apps", t.Value), List("sites", t.Value)))] : [],
        };
        if (Part("say") is { } say)
            foreach (var intent in say.EnumerateObject())
                foreach (var phrase in intent.Value.EnumerateArray().Select(p => p.GetString()!)) lexicon._phrases.Add((intent.Name, Phrase.Needs(phrase), new Lazy<Regex>(() => Phrase.Compile(phrase))));
        return lexicon;
    }

    /// <summary>For the tests: builds every pattern, which throws when a phrase is written wrongly.</summary>
    internal int BuildAll() => _phrases.Count(p => p.Pattern.Value is not null);

    /// <summary>Longest first, so that "can you please" goes before "can you".</summary>
    private static string[] Plain(IEnumerable<string> phrases) => [.. phrases.Select(p => p.Replace('\u2019', '\'')).OrderByDescending(p => p.Length)];

    /// <summary>What a whole clause says, in the first language that knows it.</summary>
    public static Said? Understand(string clause)
    {
        foreach (var lexicon in All)
            if (lexicon.Match(clause) is { } said) return said;
        return null;
    }

    public Said? Match(string clause)
    {
        var text = " " + Phrase.Tidy(clause);
        var lowered = text.ToLowerInvariant();
        foreach (var (intent, needs, lazy) in _phrases)
        {
            // Of some 700 patterns only a handful is ever built.
            if (needs.Length > 0 && !needs.Any(n => lowered.Contains(n, StringComparison.Ordinal))) continue;
            var pattern = lazy.Value;
            if (pattern.Match(text) is not { Success: true } match) continue;
            var slots = new Dictionary<string, string>();
            foreach (var name in pattern.GetGroupNames())
                if (!char.IsDigit(name[0]) && match.Groups[name].Success) slots[name] = match.Groups[name].Value.Trim();
            return new Said(intent, slots, this);
        }
        return null;
    }

    public static bool IsVerb(string word) => All.Any(l => l.Verbs.Contains(word));
    public static bool IsReaching(string word) => All.Any(l => l.Reaching.Contains(word));
    public static bool IsSmall(string word) => All.Any(l => l.SmallWords.Contains(word));
    public static bool IsKind(string word) => All.Any(l => l.Kinds.Any(k => k.Word == word || k.Word + "s" == word));
    public static bool IsSaidOnly(string word) => All.Any(l => l.SaidOnly.Contains(word));
    public static bool IsMaker(string word) => All.Any(l => l.Makes.Contains(word));

    /// <summary>"Allow" for "Don't allow"; null when the name does not start with a "not".</summary>
    public static string? WithoutNot(string label)
    {
        var said = Text.Normalized(label);
        foreach (var not in All.SelectMany(l => l.Nots))
            if (said.StartsWith(not + " ", StringComparison.Ordinal)) return said[(not.Length + 1)..];
        return null;
    }
    public static bool Any(Func<Lexicon, WordSet> set, string? text) => All.Any(l => set(l).Matches(text));
    public static Harm HarmIn(string? text) => All.SelectMany(l => l.Harms).Where(h => h.Value.Matches(text)).Aggregate(Harm.None, (all, h) => all | h.Key);
}

/// <summary>Turns a phrase of a lexicon into a pattern for one whole clause.</summary>
public static class Phrase
{
    /// <summary>One space between words, straight apostrophes, no marks at the end.</summary>
    public static string Tidy(string text) =>
        Regex.Replace(text.Replace('\u2019', '\''), @"\s+", " ").Trim().TrimEnd('.', ',', '!', '?', ';', ':', '\u3002', '\uFF01', '\uFF1F', '\uFF0C').TrimStart('\u00BF', '\u00A1').Trim();

    /// <param name="apart">A {slot} stands between spaces, and never begins in the middle of a word.</param>
    public static Regex Compile(string phrase, bool apart = false)
    {
        var at = 0;
        var pattern = Sequence(phrase, ref at);
        if (at != phrase.Length) throw new FormatException($"Unbalanced phrase: {phrase}");
        if (apart) pattern = pattern.Replace(Joins, @"\s+", StringComparison.Ordinal).Replace(@"\s*(?<n>", @"\s+(?<n>", StringComparison.Ordinal);
        return new Regex("^" + pattern + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private const string Joins = @"\s*(?<![a-z\u00C0-\u024F](?=[a-z\u00C0-\u024F]))";

    /// <summary>
    /// Words of which a text must have one for the phrase to fit, found without building its pattern. Empty
    /// when there is no telling.
    /// </summary>
    public static string[] Needs(string phrase)
    {
        string[] best = [];
        for (var at = 0; at < phrase.Length;)
        {
            var c = phrase[at];
            if (c == '|') return [];
            if (c is '[' or '(' or '{')
            {
                var end = End(phrase, at);
                var inside = phrase[(at + 1)..end];
                if (c == '(' && inside.IndexOfAny(['[', '(', '{']) < 0) Offer([.. inside.Split('|').Select(a => a.Split(' ').MaxBy(w => w.Length)!)]);
                at = end + 1;
                continue;
            }
            var stop = phrase.IndexOfAny([' ', '|', '[', '(', '{'], at);
            if (stop < 0) stop = phrase.Length;
            if (stop > at) Offer([phrase[at..stop]]);
            at = Math.Max(stop, at + 1);
            if (stop < phrase.Length && phrase[stop] != ' ') at = stop;
        }
        return best;

        void Offer(string[] words)
        {
            if (words.Any(w => w.Length == 0)) return;
            if (best.Length == 0 || words.Min(w => w.Length) > best.Min(w => w.Length)) best = [.. words.Select(w => w.Replace('\u2019', '\'').ToLowerInvariant())];
        }
    }

    private static int End(string phrase, int from)
    {
        var depth = 0;
        for (var i = from; i < phrase.Length; i++)
        {
            if (phrase[i] is '[' or '(' or '{') depth++;
            else if (phrase[i] is ']' or ')' or '}' && --depth == 0) return i;
        }
        throw new FormatException($"Unbalanced phrase: {phrase}");
    }

    /// <summary>
    /// Every word brings the space before it, so that leaving one out leaves no gap. Letters right after a
    /// group, as in "cent(er|re)", belong to the same word.
    /// </summary>
    private static string Sequence(string p, ref int at)
    {
        var result = new StringBuilder("(?:");
        var glued = false;
        while (at < p.Length && p[at] is not (']' or ')'))
        {
            var c = p[at];
            if (c == ' ') { at++; glued = false; continue; }
            if (c == '|') { at++; result.Append('|'); glued = false; continue; }
            if (c is '[' or '(')
            {
                at++;
                var inner = glued ? Letters(p, ref at) : Sequence(p, ref at);
                if (at >= p.Length) throw new FormatException($"Unbalanced phrase: {p}");
                at++;
                result.Append(inner);
                if (c == '[') result.Append('?');
                glued = at < p.Length && p[at] is not (' ' or ')' or ']' or '|');
                continue;
            }
            if (c == '{')
            {
                var end = p.IndexOf('}', at);
                var name = p[(at + 1)..end];
                at = end + 1;
                // "Typed" is not "type" and a "d".
                result.Append(name == "n" ? @"\s*(?<n>\d{1,3})" : $@"{Joins}(?<{name}>\S.*?)");
                glued = false;
                continue;
            }
            var start = at;
            while (at < p.Length && p[at] is not (' ' or '|' or '[' or ']' or '(' or ')' or '{')) at++;
            var word = p[start..at];
            if (!glued) result.Append(IsWide(word[0]) ? @"\s*" : @"\s+");
            result.Append(Regex.Escape(word));
            glued = at < p.Length && p[at] is '(' or '[';
        }
        return result.Append(')').ToString();
    }

    private static string Letters(string p, ref int at)
    {
        var start = at;
        while (at < p.Length && p[at] is not (']' or ')')) at++;
        return "(?:" + string.Join('|', p[start..at].Split('|').Select(Regex.Escape)) + ")";
    }

    /// <summary>Chinese, Japanese and Korean, where words may stand without spaces.</summary>
    public static bool IsWide(char c) => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF';
}

/// <summary>
/// Words to look for in a name. "delet*" is any word that begins so, "=merge" the whole name, "^deploy to"
/// its beginning; (a|b) and ? work as in a pattern. Wide scripts are looked for inside words too.
/// </summary>
public sealed class WordSet
{
    public static readonly WordSet Empty = new([]);
    private readonly Regex? _pattern;

    public WordSet(IEnumerable<string> entries)
    {
        var parts = entries.Select(Part).ToList();
        if (parts.Count > 0) _pattern = new Regex(string.Join('|', parts), RegexOptions.CultureInvariant);
    }

    private static string Part(string entry)
    {
        var whole = entry[0] == '=';
        var start = whole || entry[0] == '^';
        var body = (start ? entry[1..] : entry).ToLowerInvariant().Replace("'", " ").Replace("*", @"\w*");
        if (body.Any(Phrase.IsWide)) return whole ? $"^ {body} $" : body;
        return (start ? "^ " : " ") + "(?:" + body + ")" + (whole ? " $" : " ");
    }

    public bool Matches(string? text) => _pattern is not null && !string.IsNullOrEmpty(text) && _pattern.IsMatch(" " + Text.Normalized(text) + " ");
}
