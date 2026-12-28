using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// Finds a name among the words on the picture of a window, for apps that don't tell Windows what they show.
/// There a name rarely stands alone: a channel has a sign in front, a person a tag behind.
/// </summary>
public static class InSight
{
    private static readonly HashSet<string> Kinds = ["channel", "channels", "voice", "text", "server", "chat", "button", "tab", "icon", "link", "menu", "entry", "item", "option"];

    /// <summary>"Maria Today at 14:05": the head of something she wrote, and no entry of a list.</summary>
    private static readonly Regex HasTime = new(@"\S\s*\d{1,2}[:.]\d\d\b", RegexOptions.CultureInvariant);

    /// <summary>What stands in the picture as a name of its own.</summary>
    public static IEnumerable<TextLine> Names(IEnumerable<TextLine> lines) => lines.Where(l => Text.Words(l.Text).Count <= 5 && !HasTime.IsMatch(l.Text));

    /// <summary>The lines that say it best. `freely`: also with something before or behind the name, or only its beginning.</summary>
    public static List<TextLine> Find(IReadOnlyList<TextLine> lines, string clause, bool freely)
    {
        var wanted = Wanted.Of(clause);
        if (wanted.Name.Length == 0) return [];
        var names = new List<string> { wanted.Name };
        if (freely && wanted.Nth is null)
        {
            names.Add(string.Join(' ', wanted.Words));
            names.Add(string.Join(' ', wanted.Words.Where(w => !Kinds.Contains(w))));
        }
        names = [.. names.Where(n => n.Length > 0).Distinct()];
        var best = lines.Select(l => (Line: l, Rank: names.Max(n => RankOf(l.Text, n, freely)))).Where(l => l.Rank > 0).ToList();
        var top = best.Count == 0 ? 0 : best.Max(b => b.Rank);
        return [.. best.Where(b => b.Rank == top).Select(b => b.Line)];
    }

    private static int RankOf(string line, string name, bool freely)
    {
        var seen = Text.Normalized(line);
        if (seen == name) return 5;
        if (name.Length >= 6 && Text.Distance(seen, name) == 1 && Text.SameDigits(seen, name)) return 4;
        if (!freely) return 0;
        var words = Text.Words(line);
        // Only signs, such as a "#" by itself.
        if (words.Count == 0) return 0;
        var bare = words.ToList();
        // What a sign or a small picture was taken for, and the number of new messages.
        while (bare.Count > 1 && bare[0].Length == 1 && !name.StartsWith(bare[0] + " ", StringComparison.Ordinal)) bare.RemoveAt(0);
        while (bare.Count > 1 && (bare[^1].Length == 1 || bare[^1].All(char.IsDigit)) && !name.EndsWith(" " + bare[^1], StringComparison.Ordinal)) bare.RemoveAt(bare.Count - 1);
        if (string.Concat(bare) == name.Replace(" ", "")) return Text.SameDigits(string.Join(' ', bare), name) ? 3 : 0;
        var many = Text.Words(name).Count;
        if (HasTime.IsMatch(line)) return 0;
        if (words.Count <= many + 3 && string.Join(' ', bare).StartsWith(name + " ", StringComparison.Ordinal) && !(char.IsDigit(name[^1]) || bare[many].All(char.IsDigit))) return 2;
        return many == 1 && name.Length >= 4 && words.Count <= 4 && bare[0].StartsWith(name, StringComparison.Ordinal) && !char.IsDigit(name[^1]) ? 1 : 0;
    }

    /// <summary>
    /// The one that is meant when the same name stands there more than once: a list at the side has it once, and beside it are
    /// the heading and what was written. Null when they stand below each other, like a button in every row.
    /// </summary>
    public static T? OneOf<T>(IReadOnlyList<T> same, Func<T, Box> place) where T : class
    {
        if (same.Count == 0) return null;
        var first = same.MinBy(s => place(s).X)!;
        return same.Count(s => Math.Abs(place(s).X - place(first).X) < 40) == 1 ? first : null;
    }

    // "unread, news (text channel)", "2 mentions, Maria (direct message)"
    private static readonly Regex Ahead = new(@"^(?:(?:unread|new|muted|\d+ (?:unread |new )?(?:mentions?|messages?)), )+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OfKind = new(@"^(?<name>.+?) \((?<kind>[^()]*\b(?:channel|message|thread|forum|group|chat|server))\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// A channel or a chat of the window that is called just that. With "news (text channel)" in front, "open news" is no wish for an app.
    /// One where people talk is only meant when it is said, or when there is no other.
    /// </summary>
    public static Element? Room(IEnumerable<Element> elements, string name)
    {
        var wanted = Text.Normalized(name);
        return elements.Where(e => e is { Enabled: true, InPage: true } && e.Role is "link" or "tree item" or "list item" && OfKind.Match(Ahead.Replace(e.Label, "")) is { Success: true } is_
            && Text.Normalized(is_.Groups["name"].Value) == wanted && !is_.Groups["kind"].Value.Contains("voice", StringComparison.OrdinalIgnoreCase)).MinBy(e => e.Bounds.X);
    }

    private static string KindOf(Element element) => OfKind.Match(Ahead.Replace(element.Label, "")).Groups["kind"].Value.ToLowerInvariant();
    /// <summary>"Maria (direct message)".</summary>
    public static bool IsChat(Element element) => KindOf(element) is var kind && (kind.EndsWith("message", StringComparison.Ordinal) || kind.EndsWith("chat", StringComparison.Ordinal));
    /// <summary>"news (text channel)".</summary>
    public static bool IsChannel(Element element) => KindOf(element).EndsWith("channel", StringComparison.Ordinal);

    private static readonly Regex Channel = new(@"^(?:(?:text )?channel (?:called |named )?(?<name>.+)|(?<name>.+?)(?: text)? channel)$", RegexOptions.CultureInvariant);

    /// <summary>"The birthday channel" has a name, and what has none of it is another one.</summary>
    public static bool NamesAChannel(string clause) => Channel.IsMatch(Wanted.Of(clause).Name);

    /// <summary>"Go to the project news channel": the entry of that name, and not the buttons for "channel details" beside it.</summary>
    public static Element? ChannelIn(IEnumerable<Element> elements, string clause)
    {
        if (Channel.Match(Wanted.Of(clause).Name) is not { Success: true } said || said.Groups["name"].Value is var name && name.EndsWith(" voice", StringComparison.Ordinal)) return null;
        var all = elements.ToList();
        return Room(all, name) ?? all.Where(e => e is { Enabled: true, InPage: true } && e.Role is "link" or "tree item" or "list item" && Text.Normalized(Ahead.Replace(e.Label, "")) == name).MinBy(e => e.Bounds.X);
    }

    // People ------------------------------------------------------------------------------------

    private static readonly Regex Behind = new(@"\s*[,(|\u2022\u00B7\r\n].*$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
    private static readonly Regex OfMyself = new(@"^(?:(?:un)?mute|(?:un)?deafen|user settings|turn (?:on|off) microphone)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Written = new(@"^[^:]{1,60}: \S", RegexOptions.CultureInvariant);
    private static readonly Regex Oneself = new(@"[,(]\s*you\b\)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Opens = ["message", "chat", "open"];

    /// <summary>
    /// The people that "Alex" may be, each once: "alexmatei", "ALEX323jh". Whoever is called just that goes before those whose name only starts so.
    /// </summary>
    public static List<Element> People(IEnumerable<Element> elements, string who)
    {
        var name = Text.Words(who);
        if (name.Count == 0) return [];
        var found = new List<(Element Element, string Key, int Rank)>();
        var all = elements.ToList();
        var own = all.Where(e => e.Role == "button" && OfMyself.IsMatch(e.Label)).ToList();
        var messages = all.Where(e => Written.IsMatch(Ahead.Replace(e.Label, "")) && !e.Bounds.IsEmpty).Select(e => e.Bounds).ToList();
        foreach (var element in all)
        {
            // A name on a message is its writer, and a click on it opens a card about them.
            if (messages.Any(m => m.Contains(element.Bounds.CenterX, element.Bounds.CenterY) && element.Bounds.Width < m.Width)) continue;
            // Beside "Mute" and "User Settings" stands the name of the person at the PC, and nobody writes to themselves.
            if (own.Any(o => o.Bounds.X >= element.Bounds.X && o.Bounds.X - element.Bounds.Right < 200 && o.Bounds.CenterY >= element.Bounds.Y && o.Bounds.CenterY < element.Bounds.Bottom)) continue;
            var label = Ahead.Replace(element.Label, "");
            // "Maria: see you at 4" is what she wrote, to whomever, and "Maria (you)" is oneself.
            if (Written.IsMatch(label) || Oneself.IsMatch(label)) continue;
            var words = Text.Words(label);
            if (words.Count > 1 && Opens.Contains(words[0])) words.RemoveRange(0, words.Count > 2 && words[1] is "with" ? 2 : 1);
            else if (element.Role == "button" && words.Count > 0 && Lexicon.IsVerb(words[0])) continue;
            var key = string.Join(' ', Text.Words(Behind.Replace(label, "")).Take(4));
            if (words.Count == 0) continue;
            var rank = key == string.Join(' ', name) ? 3 : Starts(words, name, (a, b) => a == b) ? 2 : name.Sum(n => n.Length) >= 3 && Starts(words, name, (a, b) => a.StartsWith(b, StringComparison.Ordinal)) ? 1 : 0;
            if (rank > 0) found.Add((element, key, rank));
        }
        if (found.Count == 0) return [];
        var top = found.Max(f => f.Rank);
        var people = new List<(Element Element, string Key)>();
        // The list at the side comes before what is written beside it.
        foreach (var (element, key, _) in found.Where(f => f.Rank == top || top == 2 && f.Rank == 1).OrderByDescending(f => OfKind.IsMatch(Ahead.Replace(f.Element.Label, ""))).ThenBy(f => f.Element.Bounds.X).ThenBy(f => f.Element.Bounds.Y))
            if (!people.Any(p => p.Key == key || p.Key.StartsWith(key + " ", StringComparison.Ordinal) || key.StartsWith(p.Key + " ", StringComparison.Ordinal))) people.Add((element, key));
        return [.. people.Select(p => p.Element)];
    }

    private static bool Starts(List<string> words, List<string> name, Func<string, string, bool> fits) =>
        words.Count >= name.Count && !name.Where((n, i) => !fits(words[i], n)).Any();
}
