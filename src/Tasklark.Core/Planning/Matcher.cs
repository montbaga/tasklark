using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>What a clause says about the thing it means: its words, its kind, and which one of many.</summary>
public sealed record Wanted(IReadOnlyList<string> Words, IReadOnlyList<string> Roles, string Name, int? Nth)
{
    /// <summary>"Open the second report tab": report, a tab, number 2.</summary>
    public static Wanted Of(string clause)
    {
        var name = Text.Unquoted(NameIn(clause));
        var words = Text.Words(name);
        int? nth = null;
        var place = words.FindIndex(w => Lexicon.All.Any(l => l.Ordinals.ContainsKey(w)));
        // "Top" and "last" count only in front of something: "the last email", not "back to top".
        if (place >= 0 && (words.Count > place + 1 || words.Count == 1))
        {
            nth = Lexicon.All.First(l => l.Ordinals.ContainsKey(words[place])).Ordinals[words[place]];
            words.RemoveAt(place);
        }
        var roles = new List<string>();
        var kept = new List<string>();
        var about = words.FindIndex(w => w is "about" or "called" or "named" or "titled");
        for (var i = 0; i < words.Count; i++)
        {
            // "The one about the photos": nothing has "one" written on it.
            if (words[i] is "one" or "ones" && i + 1 < words.Count && Lexicon.IsSmall(words[i + 1]) && words.Skip(i + 1).Any(w => !Lexicon.IsSmall(w))) continue;
            var kinds = Lexicon.All.SelectMany(l => l.Kinds).Where(k => k.Word == words[i] || k.Word + "s" == words[i]).Select(k => k.Role).ToList();
            // The kind comes last, or before "about", "from" and the like. In "the mail about the photos" these are what it is about.
            if (kinds.Count > 0 && !(about >= 0 && i > about) && (i == words.Count - 1 || Lexicon.IsSmall(words[i + 1]) || (words.Count > 1 && i == 0 && !Lexicon.IsSmall(words[1]) && !(words.Count == 2 && Lexicon.IsKind(words[1]))))) roles.AddRange(kinds);
            else if (!Lexicon.IsSmall(words[i])) kept.Add(words[i]);
        }
        return new Wanted(kept, roles, Text.Normalized(name), nth);
    }

    /// <summary>What a clause is about: "click on the Archive button" is "Archive button", "archive this" stays as it is.</summary>
    public static string NameIn(string clause)
    {
        var said = Phrasing.WithoutEnding(Phrasing.WithoutOpening(clause));
        var parts = said.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var words = parts.Select(p => Text.Normalized(p)).ToList();
        var skip = 0;
        if (words.Count > 1 && Lexicon.IsReaching(words[0]))
        {
            skip = 1;
            while (skip < words.Count - 1 && words[skip] is "on" or "to" or "up" or "at" or "for" or "me" or "over" or "into" or "in" or "out" or "back") skip++;
        }
        while (skip < words.Count - 1 && words[skip] is "the" or "my" or "a" or "an" or "this" or "that") skip++;
        return string.Join(' ', parts.Skip(skip));
    }
}

/// <summary>
/// Finds the thing a request means by the words on it. A word that stands on many things in the window says
/// little, a rare one much; so each word weighs as much as it is rare there.
/// </summary>
public sealed class Matcher
{
    private sealed class Entry(Element element, List<string> words)
    {
        public Element Element { get; } = element;
        public List<string> Words { get; } = words;
        public string Name { get; } = string.Join(' ', words);
    }

    private readonly List<Entry> _entries;
    private readonly IReadOnlyList<Element> _around;
    private readonly Dictionary<string, int> _counts = [];

    /// <summary>`around`: everything in the window, to tell rows apart by what stands beside them.</summary>
    public Matcher(IEnumerable<Element> elements, IReadOnlyList<Element> around)
    {
        _around = around;
        _entries = [.. elements.Where(e => e.Enabled).Select(e => new Entry(e, Text.Words(WithoutKeys(e.Label))))];
        foreach (var word in _entries.SelectMany(e => e.Words.Distinct())) _counts[word] = _counts.GetValueOrDefault(word) + 1;
    }

    private static readonly Regex Keys = new(@"(?<=\S)\s+\((?:[A-Za-z]|F\d{1,2}|(?:(?:Ctrl|Shift|Alt|Win|Windows)\s*\+\s*)+[^()]{1,12})\)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>"Pause (k)" and "Refresh (F5)" are called "Pause" and "Refresh"; the rest is the key for it.</summary>
    private static string WithoutKeys(string label) => label.EndsWith(')') ? Keys.Replace(label, "") : label;

    private double Weight(string word) => Lexicon.IsSmall(word) ? 0.1 : Math.Log(1 + (_entries.Count + 1.0) / (1 + _counts.GetValueOrDefault(word)));

    private static readonly Dictionary<string, List<int>> Alike = Lexicon.All.SelectMany(l => l.Alike).SelectMany((group, i) => group.Select(word => (word, i)))
        .GroupBy(p => p.word).ToDictionary(g => g.Key, g => g.Select(p => p.i).ToList());

    /// <summary>How much of what one word means the other means too.</summary>
    public static double Closeness(string a, string b)
    {
        if (a == b) return 1;
        if (IsSameStem(a, b)) return 0.95;
        if (GroupsOf(a) is { } mine && GroupsOf(b) is { } other && mine.Any(other.Contains)) return 0.6;
        // One wrong letter in a long word: misheard or mistyped.
        if (Math.Min(a.Length, b.Length) >= 5 && Math.Abs(a.Length - b.Length) <= 1 && Text.Distance(a, b) == 1 && Text.SameDigits(a, b)) return 0.8;
        return Math.Min(a.Length, b.Length) >= 4 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)) ? 0.7 : 0;
    }

    private static List<int>? GroupsOf(string word) => Alike.GetValueOrDefault(word) ?? (word.Length > 3 && word[^1] == 's' ? Alike.GetValueOrDefault(word[..^1]) : null);

    private static bool IsSameStem(string a, string b)
    {
        var (s, l) = a.Length < b.Length ? (a, b) : (b, a);
        return s.Length >= 3 && l.StartsWith(s, StringComparison.Ordinal) && l[s.Length..] is "s" or "es" or "d" or "ed" or "ing";
    }

    private double Score(Entry entry, Wanted wanted)
    {
        double asked = 0, met = 0, said = 0, used = 0;
        foreach (var word in wanted.Words)
        {
            var weight = Weight(word);
            asked += weight;
            met += weight * entry.Words.Select(w => Closeness(word, w)).DefaultIfEmpty(0).Max();
        }
        foreach (var word in entry.Words)
        {
            var weight = Weight(word);
            said += weight;
            used += weight * wanted.Words.Select(w => Closeness(w, word)).DefaultIfEmpty(0).Max();
        }
        var fit = asked == 0 ? 0 : met / asked * (0.65 + 0.35 * (said == 0 ? 0 : used / said));
        return fit + (wanted.Roles.Count > 0 && wanted.Roles.Contains(entry.Element.Role) ? 0.08 : 0);
    }

    // Sure without a model --------------------------------------------------------------

    /// <summary>Things that are called exactly what was said.</summary>
    public List<Element> Called(string clause)
    {
        var wanted = Wanted.Of(clause);
        var said = new[] { wanted.Name, Text.Normalized(clause) }.Where(n => n.Length > 0).ToHashSet();
        var core = string.Join(' ', wanted.Words);
        var hits = _entries.Where(e => e.Name.Length > 0 && (said.Contains(e.Name) || (core.Length > 0 && string.Join(' ', e.Words.Where(w => !Lexicon.IsSmall(w))) == core))).ToList();
        if (hits.Count > 1 && wanted.Roles.Count > 0 && hits.Where(h => wanted.Roles.Contains(h.Element.Role)).ToList() is { Count: > 0 } ofKind) hits = ofKind;
        // "Reply" is not "Reply all", though "all" says little.
        if (hits.Count > 1 && hits.Where(h => said.Contains(h.Name)).ToList() is { Count: > 0 } exact) hits = exact;
        return OneEach(hits.Select(h => h.Element));
    }

    /// <summary>The only thing with just these words on it, whatever they mean: "Last Christmas" is no last one here.</summary>
    public Element? Titled(string name) => Text.Words(name) is { Count: > 0 } said && OneEach(_entries.Where(e => e.Name == string.Join(' ', said)).Select(e => e.Element)) is [var one] ? one : null;

    /// <summary>
    /// The only thing that has every word of the request on it. For a button the request must also have
    /// every word of the button: "open the report" is no reason to press "Send report".
    /// </summary>
    /// <param name="isPart">A few words of its name will do: "the bike" for the box "Pick up the bike".</param>
    public Element? OnlyOne(string clause, bool isPart = false)
    {
        var wanted = Wanted.Of(clause);
        if (wanted.Words.Count == 0) return null;
        var clauseWords = Text.Words(clause);
        var hits = OneEach(_entries.Where(e => e.Words.Count > 0 && wanted.Words.All(w => e.Words.Any(x => Closeness(w, x) >= 0.95))
            && (isPart || IsOpened(e.Element) || e.Words.All(x => Lexicon.IsSmall(x) || x.All(char.IsDigit) || clauseWords.Any(w => Closeness(w, x) >= 0.95)))).Select(e => e.Element));
        if (hits.Count > 1 && wanted.Roles.Count > 0 && hits.Where(h => wanted.Roles.Contains(h.Role)).ToList() is { Count: > 0 } ofKind) hits = ofKind;
        return hits.Count == 1 ? hits[0] : null;
    }

    /// <summary>
    /// "Subscribe" for "Subscribe to Some Channel", "like this video" for "like this video along with 200 other people":
    /// the only button that begins with what was said and goes on.
    /// </summary>
    public Element? Begins(string clause)
    {
        var said = Text.Words(Phrasing.WithoutEnding(clause)).Where(w => !Lexicon.IsSmall(w)).ToList();
        if (said.Count == 0 || Lexicon.IsReaching(said[0])) return null;
        var hits = OneEach(_entries.Where(e => e.Element.Role is "button" or "split button" or "check box" && e.Words.Where(w => !Lexicon.IsSmall(w)).ToList() is var own && own.Count > 0 && Fits(own)).Select(e => e.Element));
        return hits.Count == 1 ? hits[0] : null;

        bool Fits(List<string> own)
        {
            var kept = said.Where((w, i) => i == 0 || !Lexicon.IsKind(w) || own.Contains(w)).ToList();
            return own.Count > kept.Count && own.Take(kept.Count).SequenceEqual(kept);
        }
    }

    /// <summary>Clicking it only shows something.</summary>
    private static bool IsOpened(Element e) => e.Role is "list item" or "data item" or "tree item" or "link" or "tab" or "radio button";

    /// <summary>
    /// "Mark the dentist reminder as completed" has all of "Mark as completed" in it. What is left over has
    /// to stand beside the button, or nothing may be left over.
    /// </summary>
    public Element? Inside(string clause)
    {
        var said = Text.Words(Phrasing.WithoutEnding(clause));
        var hits = _entries.Where(e => e.Element.Role is "button" or "split button" or "check box" or "menu item" && Heavy(e.Words) is var own && (own.Count >= 2 && own.All(o => said.Any(s => Closeness(s, o) >= 0.95 || (s == "put" && o == "add")))
            || own is ["accept" or "allow"] && e.Words.Count <= 2 && said.Contains(own[0]) && said.Any(s => s is "cookie" or "cookies"))).ToList();
        if (hits.Count == 0) return null;
        var most = hits.Max(h => Heavy(h.Words).Count);
        hits.RemoveAll(h => Heavy(h.Words).Count < most);
        if (hits.Any(h => h.Name != hits[0].Name)) return null;
        var own = Heavy(hits[0].Words);
        var rest = Heavy(said).Where(s => !Lexicon.IsKind(s) && s != "put" && !own.Any(o => Closeness(s, o) >= 0.95)).ToList();
        var twins = OneEach(hits.Select(h => h.Element));
        // "Accept all cookies" is "Accept all", and "accept only the necessary cookies" is "Only necessary cookies".
        if (rest.Count == 0 || said.Any(s => s is "cookie" or "cookies") && rest.All(s => s is "cookie" or "cookies" or "accept" or "allow" or "take")) return twins.Count == 1 ? twins[0] : null;
        // One button may stand far from the row it is for, but then it is a guess.
        return twins.Count > 1 ? InRow(twins, string.Join(' ', rest)) : null;

        static List<string> Heavy(List<string> words) => [.. words.Where(w => !Lexicon.IsSmall(w))];
    }

    /// <summary>"The third email", "the last result", "the second Edit button"; null when the clause counts nothing.</summary>
    public Element? Nth(string clause)
    {
        var wanted = Wanted.Of(clause);
        if (wanted.Nth is not { } nth) return null;
        List<Element> line;
        if (IsAboutResults(clause) && Results() is { Count: > 0 } results) line = results;
        // What a search on a site with videos found.
        else if (IsAboutResults(clause) && Text.Words(clause).Any(w => w is "result" or "hit") && Videos() is { Count: > 0 } found) line = found;
        // On a page without any, the first entry of the menu beside it is not meant.
        else if ((IsAboutVideos(clause) || IsAboutAny(clause) && Videos().Count > 2) && Videos() is var videos && (videos.Count > 0 || _entries.Any(e => e.Element.InPage))) line = videos;
        else if (wanted.Words.Count > 0) line = OneEach(_entries.Where(e => wanted.Words.All(w => e.Words.Any(x => Closeness(w, x) >= 0.95))).Select(e => e.Element));
        else
        {
            var kinds = wanted.Roles.Count > 0 ? wanted.Roles.ToHashSet() : ["list item"];
            if (kinds.Contains("list item")) kinds.UnionWith(["data item", "tree item"]);
            var ofKind = OneEach(_entries.Where(e => kinds.Contains(e.Element.Role) && e.Name.Length > 0).Select(e => e.Element));
            // The results of a web search are links and no rows.
            if (ofKind.Count == 0 && kinds.Contains("list item")) ofKind = OneEach(_entries.Where(e => e.Element is { Role: "link", InPage: true } && e.Name.Length > 0).Select(e => e.Element));
            // The longest list of the window: a mail's rows, not the folders beside them.
            line = ofKind.GroupBy(e => e.Bounds.X / 40).OrderByDescending(g => g.Sum(e => (long)e.Bounds.Width * e.Bounds.Height)).FirstOrDefault()?.ToList() ?? [];
        }
        line = [.. line.OrderBy(e => e.Bounds.Y).ThenBy(e => e.Bounds.X)];
        var index = nth < 0 ? line.Count - 1 : nth - 1;
        return index >= 0 && index < line.Count ? line[index] : null;
    }

    /// <summary>"The first result", with no other word that says which.</summary>
    public static bool IsAboutResults(string clause) => Wanted.Of(clause) is { Nth: not null, Words.Count: 0 } && Text.Words(clause).Any(w => w is "result" or "results" or "hit" or "website" or "site" or "link");

    /// <summary>"Click the first one": on a page full of videos it is one of those.</summary>
    private static bool IsAboutAny(string clause) => Text.Words(clause) is ["click" or "tap" or "open" or "press" or "select" or "choose" or "show" or "start", .., "one"];

    public static bool IsAboutVideos(string clause) => Wanted.Of(clause) is { Nth: not null, Words.Count: 0 } && Text.Words(clause) is var words && (words.Any(w => w is "video" or "videos" or "clip" or "song") || (words[0] is "play" or "watch" && !words.Any(Lexicon.IsKind)) || (words[0] is "play" or "watch" && words.Contains("one")));

    /// <summary>
    /// Links that say how long they play, and what is live: its name stands right before the channel. An advertisement
    /// and the menu beside the videos have neither.
    /// </summary>
    public List<Element> Videos() => OneEach(_entries.Where((e, i) => e.Element is { Role: "link", InPage: true } && (Regex.IsMatch(e.Element.Label, @"\S.* \d+ (?:hour|minute|second)s?\b")
        || (e.Element.Bounds.Width > 120 && _entries.Skip(i + 1).Take(2).Any(n => n.Element is { Role: "link", InPage: true } && n.Element.Label.StartsWith("Go to channel", StringComparison.OrdinalIgnoreCase))))).Select(e => e.Element));

    /// <summary>How many links the page has, to tell whether it still loads.</summary>
    public int Links => _entries.Count(e => e.Element is { Role: "link", InPage: true });

    /// <summary>How much there is to see.</summary>
    public int Count => _around.Count;
    /// <summary>How much of it is on the page, and not of the browser itself.</summary>
    public int InPage => _entries.Count(e => e.Element.InPage);

    /// <summary>What a web search found: links that carry their address. The filters, maps and cards around them have none.</summary>
    public List<Element> Results() => OneEach(_entries.Where(e => e.Element is { Role: "link", InPage: true } && Regex.IsMatch(e.Element.Label, @"\S.*\bhttps?://\S")).Select(e => e.Element));

    /// <summary>A row and the text inside it, or a tab and its icon, are one thing to a person.</summary>
    private static List<Element> OneEach(IEnumerable<Element> hits)
    {
        var all = hits.ToList();
        var result = new List<Element>();
        foreach (var hit in all)
        {
            var isInside = all.Any(o => !ReferenceEquals(o, hit) && o.Bounds != hit.Bounds && !o.Bounds.IsEmpty && o.Bounds.Contains(hit.Bounds) && o.Role is not ("document" or "group" or "window"));
            if (!isInside && !result.Any(r => r.Bounds == hit.Bounds && r.Label == hit.Label)) result.Add(hit);
        }
        return result;
    }

    /// <summary>
    /// A name in the window that sounds like what was said: "clawed code" for "Claude Code". Speech
    /// recognition knows no names, but the window has them. Null when two are as close.
    /// </summary>
    public Element? Heard(string clause)
    {
        var wanted = Wanted.Of(clause);
        var said = string.Concat(wanted.Words);
        if (said.Length < 5) return null;
        var near = OneEach(_entries.Where(e => e.Name.Length > 0).Select(e => (e.Element, Name: string.Concat(e.Words.Where(w => !Lexicon.IsSmall(w)))))
            .Where(e => Math.Abs(e.Name.Length - said.Length) <= said.Length / 4 && Text.SameDigits(e.Name, said)).Select(e => (e.Element, Distance: Text.Distance(e.Name, said)))
            .Where(e => e.Distance > 0 && e.Distance <= Math.Max(1, said.Length / 4)).GroupBy(e => e.Distance).MinBy(g => g.Key)?.Select(e => e.Element) ?? []);
        return near.Count == 1 ? near[0] : null;
    }

    // Several with one name ----------------------------------------------------------------

    /// <summary>
    /// Every row has an Edit button: the one meant stands beside the words of the request. Null when no
    /// row stands out.
    /// </summary>
    public Element? InRow(IReadOnlyList<Element> twins, string request)
    {
        if (twins.Count == 1) return twins[0];
        var own = Text.Words(twins[0].Label);
        var words = Text.Words(request).Where(w => !Lexicon.IsSmall(w) && !own.Contains(w) && !Lexicon.IsVerb(w)).Distinct().ToList();
        if (words.Count == 0) return null;
        var rated = twins.Select(twin =>
        {
            var best = (Label: "", Score: 0.0);
            foreach (var other in _around)
            {
                if (other.Bounds.IsEmpty || other.Bounds.Height > 220 || other.Label == twin.Label) continue;
                var apart = Math.Abs(other.Bounds.CenterY - twin.Bounds.CenterY);
                if (apart > Math.Max(other.Bounds.Height, twin.Bounds.Height) / 2 + 2) continue;
                var beside = Text.Words(other.Label);
                var score = words.Sum(w => Weight(w) * beside.Select(b => Closeness(w, b)).DefaultIfEmpty(0).Max());
                if (score > best.Score) best = (other.Label, score);
            }
            return (Twin: twin, best.Label, best.Score);
        }).OrderByDescending(r => r.Score).ToList();
        return rated[0].Score > 0.3 && rated[0].Score > rated[1].Score * 1.2 ? rated[0].Twin with { Row = rated[0].Label } : OnCard(twins, words);
    }

    private static readonly Regex Baskets = new(@"\b(?:bag|basket|cart|trolley)\b", RegexOptions.IgnoreCase);

    /// <summary>A shop says "bag", and the person "basket": the clause in the words of the shop, or null when they are the same.</summary>
    public string? InItsWords(string clause)
    {
        if (Baskets.Match(clause) is not { Success: true } said || _entries.Any(e => e.Words.Contains(said.Value.ToLowerInvariant()))) return null;
        return _entries.Where(e => !e.Element.IsField).Select(e => Baskets.Match(e.Name)).FirstOrDefault(m => m.Success) is { } its ? Baskets.Replace(clause, its.Value) : null;
    }

    /// <summary>In a shop the name stands above its button, with a price between them: then all the words have to be there, and on one card only.</summary>
    private Element? OnCard(IReadOnlyList<Element> twins, List<string> words)
    {
        var all = _around.ToList();
        var places = twins.Select(t => all.IndexOf(t)).ToList();
        if (places.Contains(-1)) return null;
        var fits = new List<Element>();
        foreach (var (n, at) in places.Index())
        {
            var card = Enumerable.Range(1, 8).Select(back => at - back).TakeWhile(i => i >= 0 && !places.Contains(i)).Select(i => all[i]).ToList();
            if (!words.All(w => card.Any(c => Text.Words(c.Label).Any(l => Closeness(w, l) >= 0.8)))) continue;
            fits.Add(twins[n] with { Row = card.MaxBy(c => words.Count(w => Text.Words(c.Label).Any(l => Closeness(w, l) >= 0.8)))!.Label });
        }
        return fits.Count == 1 ? fits[0] : null;
    }

    private static readonly Regex Price = new(@"(?:[\u00A3$\u20AC\u20B9]|\b(?:rs\.?|usd|eur|gbp|inr))\s?(?<n>\d[\d.,]*)|(?<n>\d[\d.,]*)\s?(?:\u20AC|\u00A3|\$|\u20B9|\b(?:eur|usd|gbp|kr|z\u0142)\b)", RegexOptions.IgnoreCase);
    private static readonly Regex NoPrice = new(@"\b(?:delivery|shipping|postage|save|off|per month|a month|deposit|min(?:imum)?|orders? over|total|subtotal)\b\D*\d|\d\D{0,3}\b(?:off|delivery|shipping|postage|per month|a month)\b", RegexOptions.IgnoreCase);

    /// <summary>What an amount is worth: "1,299.00", "39,50" and "1.299,00".</summary>
    private static double? Worth(string label)
    {
        double? least = null;
        if (NoPrice.IsMatch(label)) return null;
        foreach (Match match in Price.Matches(label))
        {
            var said = match.Groups["n"].Value.TrimEnd('.', ',');
            var mark = said.LastIndexOfAny(['.', ',']);
            var hasCents = mark >= 0 && said.Length - mark == 3;
            var digits = string.Concat(said.Where(char.IsDigit));
            if (digits.Length is 0 or > 12) continue;
            var worth = double.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) / (hasCents ? 100 : 1);
            // "Was 60, now 40"
            least = Math.Min(least ?? worth, worth);
        }
        return least;
    }

    private static readonly Regex ByPrice = new(@"\b(?:the |my )?(?:(?<low>cheapest|least expensive|lowest[ -]priced|most affordable)|most expensive|priciest|dearest|highest[ -]priced)\b(?: (?<what>(?!(?:to|in|into|on|from|and|for|at)\b)\S+(?: (?!(?:to|in|into|on|from|and|for|at)\b)\S+){0,3}))?", RegexOptions.IgnoreCase);

    /// <summary>
    /// "Add the cheapest kettle to my bag" with the name of that kettle in place of "the cheapest kettle", and what it
    /// costs. Null when the request says nothing of the kind, or the window shows no prices.
    /// </summary>
    public (string Clause, string Name, string Price)? Priced(string clause)
    {
        if (ByPrice.Match(clause) is not { Success: true } said) return null;
        var wanted = Text.Words(said.Groups["what"].Value).Where(w => !Lexicon.IsSmall(w) && !Lexicon.IsKind(w) && w is not ("product" or "thing" or "offer")).ToList();
        var goods = new List<(string Name, string Price, double Worth)>();
        foreach (var (i, item) in _around.Index())
        {
            if (item.IsField || Worth(item.Label) is not { } worth) continue;
            // The name stands before the price: in the same row, or right above it.
            var own = Text.Words(Price.Replace(item.Label, "")).Count(w => w.Length > 2 && !w.All(char.IsDigit)) >= 2 && item.Role is not "text" ? item
                : _around.Take(i).Reverse().Take(6).FirstOrDefault(e => e.Role is "link" or "list item" or "data item" && Text.Words(e.Label).Any(w => w.Length > 2) && Worth(e.Label) is null);
            if (own is not null) goods.Add((own.Label, Price.Match(item.Label).Value, worth));
        }
        var fits = goods.Where(g => Text.Words(g.Name) is var name && wanted.All(w => name.Any(n => Closeness(w, n) >= 0.95))).GroupBy(g => g.Name).Select(g => g.MinBy(p => p.Worth)).ToList();
        if (fits.Count == 0) return null;
        var isLow = said.Groups["low"].Success;
        var most = (isLow ? fits.OrderBy(f => f.Worth) : fits.OrderByDescending(f => f.Worth)).ThenBy(f => f.Name.Length).First();
        return (clause[..said.Index] + "the " + most.Name + clause[(said.Index + said.Length)..], most.Name, most.Price);
    }

    /// <summary>"Edit for the green teapot", "more options on Budget.xlsx": a name, and the row it is in.</summary>
    public (List<Element> Twins, Element? One) ByRow(string clause, string request)
    {
        var words = clause.Split(' ');
        for (var i = words.Length - 1; i > 0; i--)
        {
            if (Text.Normalized(words[i]) is not ("for" or "of" or "in" or "on" or "at" or "by" or "from" or "beside" or "under" or "to" or "next" or "with")) continue;
            // "Sign in with a code": the "in" belongs to the verb.
            // "Archive the one about the photos" is about that one, and "archive" stands on a button too.
            if (i > 1 && Text.Normalized(words[i - 1]) is "one" or "ones") continue;
            if (i == 1 && Text.Normalized(words[0]) is "sign" or "log" or "zoom" or "check" or "opt" or "clock" or "fill") continue;
            var twins = Called(string.Join(' ', words[..i]));
            if (twins.Count > 1) return (twins, InRow(twins, clause) ?? InRow(twins, request));
        }
        return ([], null);
    }

    // For the model --------------------------------------------------------------------------

    /// <summary>
    /// What the model gets to choose from, best first in groups of `size`, each in the order of the window.
    /// When the first group has nothing that fits, the next one is asked about.
    /// </summary>
    public IEnumerable<List<Element>> Offers(string clause, int size)
    {
        var named = _entries.Where(e => e.Name.Length > 0).ToList();
        if (named.Count <= size) return named.Count == 0 ? [] : [[.. named.Select(e => e.Element)]];
        var wanted = Wanted.Of(clause);
        return named.Select((e, i) => (e.Element, Index: i, Score: Score(e, wanted) + (e.Element.IsField ? 0.05 : 0) + (e.Element.Role is "list item" or "data item" ? 0 : 0.02)))
            .OrderByDescending(e => e.Score).ThenBy(e => e.Index).Chunk(size)
            .Select(chunk => chunk.OrderBy(e => e.Index).Select(e => e.Element).ToList());
    }

    // Later ------------------------------------------------------------------------------------

    /// <summary>The same thing on a newer reading of the window; null when it is gone, or there are two now.</summary>
    public static Element? Again(Element before, IReadOnlyList<Element> now)
    {
        if (before.RuntimeId.Length > 0)
        {
            var same = now.FirstOrDefault(e => e.RuntimeId == before.RuntimeId && e.Role == before.Role);
            // A row may get another name while its object stays: only a field may be called differently.
            if (same is not null && (same.Label == before.Label || same.IsField)) return same.Dialog == before.Dialog ? same with { Row = before.Row } : null;
        }
        var alike = now.Where(e => e.Role == before.Role && e.Label == before.Label && e.Dialog == before.Dialog).ToList();
        if (alike.Count == 0) return null;
        var nearest = alike.MinBy(Apart)!;
        return alike.Count == 1 || Apart(nearest) <= 20 ? nearest with { Row = before.Row } : null;

        double Apart(Element e) => double.Hypot(e.Bounds.CenterX - before.Bounds.CenterX, e.Bounds.CenterY - before.Bounds.CenterY);
    }
}
