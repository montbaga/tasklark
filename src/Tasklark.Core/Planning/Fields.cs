using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Turn on dark mode": a switch by name, and how it should end up.</summary>
public sealed record SwitchTo(string Name, bool On)
{
    public static SwitchTo? In(string clause) =>
        Lexicon.Understand(Phrasing.WithoutEnding(clause)) is { Intent: "switch.on" or "switch.off" } said ? new(said["what"], said.Intent == "switch.on") : WindowsPlaces.Toggled(Phrasing.WithoutEnding(clause));

    /// <summary>Words that belong to the sentence around a name, not to the name.</summary>
    private static List<string> Core(string name) => [.. Text.Words(name).Where(w => !Lexicon.IsSmall(w) && w is not ("setting" or "settings" or "mode" or "option" or "switch" or "toggle" or "checkbox"))];

    /// <summary>The one switch that is meant; null when there is none, or more than one.</summary>
    public Element? Find(IEnumerable<Element> elements)
    {
        var wanted = Core(Name);
        if (wanted.Count == 0) wanted = Text.Words(Name);
        var joined = string.Concat(wanted);
        var fits = new List<(Element Element, int Extra)>();
        foreach (var element in elements.Where(e => e.IsSwitch && e.Enabled))
        {
            var label = Core(element.Label);
            if (label.Count == 0) label = Text.Words(element.Label);
            // "Wi-Fi" and "wifi" are one word or two.
            var glued = string.Concat(label);
            if (glued == joined) fits.Add((element, 0));
            else if (wanted.All(w => label.Any(l => Matcher.Closeness(w, l) >= 0.8)) || (joined.Length >= 4 && glued.Contains(joined, StringComparison.Ordinal))) fits.Add((element, label.Count - wanted.Count + 1));
        }
        // "Dark mode" goes before "Dark mode for web pages".
        var best = fits.OrderBy(f => f.Extra).ToList();
        return best.Count == 1 || (best.Count > 1 && best[0].Extra < best[1].Extra) ? best[0].Element : null;
    }

    /// <summary>
    /// What to pick where a mode is a list and no switch: "dark mode" is Dark under "Choose your mode", and
    /// without it Light. Null when the name is no mode, or nothing says what comes instead.
    /// </summary>
    public string? Choice => Text.Words(Name) is not [.. { Count: > 0 } mode, "mode"] ? null
        : On ? string.Join(' ', mode) : mode is ["dark"] ? "light" : mode is ["light"] ? "dark" : null;

    /// <summary>The one list of modes on the page.</summary>
    public static Element? ListOfModes(IEnumerable<Element> elements) =>
        elements.Where(e => e.Role == "combo box" && e.Enabled && Text.Words(e.Label).Contains("mode")).Take(2).ToList() is [var one] ? one : null;

    /// <summary>"Hide previews" is on when previews are off.</summary>
    public bool Means(Element element)
    {
        var first = Text.Words(element.Label).FirstOrDefault() ?? "";
        var isInverse = first is "hide" or "disable" or "block" or "prevent" or "don" or "mute" or "never" or "pause" or "stop";
        return isInverse && !Text.Words(Name).Contains(first) ? !On : On;
    }
}

/// <summary>"Where do I turn on dark mode?", and then "can you turn it on for me?".</summary>
public static class Topic
{
    private static readonly Regex It = new(@"^(?<polite>(?:(?:can|could|would|will) you |please |and |now |okay |then )*)(?<turn>turn|switch) (?:it|that) (?<on>on|off)(?<rest>(?: again| back)?)(?: for me)?(?:,? please)?[.?!]*$", RegexOptions.IgnoreCase);

    /// <summary>The request with a name in place of "it", when the last one had a name; and `last` becomes the name in this one.</summary>
    public static string Named(string request, ref string? last)
    {
        if (last is not null && It.Match(request) is { Success: true } it) return $"turn {it.Groups["on"].Value.ToLowerInvariant()} {last}";
        last = SwitchTo.In(request) is { } to ? to.Name : Grammar.Parse(request) is [Command.Point point] && WindowsPlaces.PageWithSwitch(point.Target) is not null ? point.Target : null;
        return request;
    }
}

/// <summary>Words, and the field that a request wants them in.</summary>
public sealed record FieldEntry(string Text, string Field)
{
    /// <summary>"My name is Dana": told, and nothing else to do when there is no such field.</summary>
    public bool IsTold { get; init; }
    private static readonly HashSet<string> Holders = ["field", "box", "bar", "input", "textbox", "line", "area"];

    /// <summary>"Type red shoes into the search box", "fill in the name field with Dana", "set the title to Plan".</summary>
    public static FieldEntry? In(string clause)
    {
        var said = Phrasing.WithoutEnding(clause);
        if (Regex.IsMatch(said, @"\b(?:cursor|focus|caret)\b", RegexOptions.IgnoreCase)) return null;
        if (Regex.Match(said, @"^(?:fill|set|change|fix|correct|update)(?: in| out)?(?: the| my)? (?<field>.+?)(?: (?:field|box|line|input))? (?:with|to) (?<text>.+)$", RegexOptions.IgnoreCase) is { Success: true } fill)
            return Tasklark.Text.Words(fill.Groups["field"].Value).All(w => w is "it" or "that" or "this" or "one") ? null : new(Tasklark.Text.Unquoted(fill.Groups["text"].Value), fill.Groups["field"].Value);
        if (Regex.Match(said, @"^(?:type|write|put|enter|input|insert|add|paste) (?<text>.+) (?:into|in|to|on|at) (?:the |my )?(?<field>[^""\u201D]+)$", RegexOptions.IgnoreCase) is not { Success: true } into) return null;
        var words = Tasklark.Text.Words(into.Groups["field"].Value);
        // "Type hello in German" names no field.
        if (words.Count is < 2 or > 4 || !Holders.Contains(words[^1])) return null;
        return new(Tasklark.Text.Unquoted(into.Groups["text"].Value), string.Join(' ', words[..^1]));
    }

    /// <summary>"Type 5 in the first box and 7 in the second box": one verb for several fields.</summary>
    public static List<string> Several(string clause)
    {
        if (FieldWords.Several(clause) is { } named) return named;
        const string part = @"(?<part>.+? (?:into|in|to|on) (?:the |my )?[^,]+? (?:field|box|line|input))";
        if (Regex.Match(clause, $@"^(?<verb>type|write|put|enter|input|insert) {part}(?:,? and |, ){part}(?:(?:,? and |, ){part})*$", RegexOptions.IgnoreCase) is not { Success: true } match)
        {
            // "Set first name to Dana and city to Riga"; but "and remind me to eat" is another request.
            match = Regex.Match(clause, @"^(?<verb>set|change) (?<part>.+? to .+?)(?:(?:,? and |, )(?<part>(?:the |my )?[\w ]{2,30}? to .+?))+$", RegexOptions.IgnoreCase);
            if (!match.Success || match.Groups["part"].Captures.Skip(1).Any(p => Lexicon.IsVerb(Tasklark.Text.Words(p.Value)[0]))) return [clause];
        }
        return [.. match.Groups["part"].Captures.Select(p => $"{match.Groups["verb"].Value} {p.Value}")];
    }

    /// <summary>"An email to Dana with the subject Lunch saying see you at noon", field by field.</summary>
    public static List<FieldEntry> OfMessage(string clause)
    {
        var said = Phrasing.WithoutEnding(clause);
        var result = new List<FieldEntry>();
        if (!Regex.IsMatch(said, @"\b(?:e-?mail|mail|message|letter)\b", RegexOptions.IgnoreCase)) return result;
        const string stop = @"(?=,? (?:with|about|saying|that says|telling|asking|and say|subject)\b|$)";
        if (Regex.Match(said, @"\bto (?<who>[^,]+?)" + stop, RegexOptions.IgnoreCase) is { Success: true } to) result.Add(new(Tasklark.Text.Unquoted(to.Groups["who"].Value), "to"));
        if (Regex.Match(said, @"\b(?:with (?:the |a )?subject|subject|about)(?: line)?:? (?<what>.+?)(?=,? (?:saying|that says|telling|asking|and say)\b|$)", RegexOptions.IgnoreCase) is { Success: true } about) result.Add(new(Tasklark.Text.Unquoted(about.Groups["what"].Value), "subject"));
        return result;
    }

    /// <summary>The one field with this name; null when none fits or two do.</summary>
    public static Element? FieldCalled(string name, IEnumerable<Element> elements)
    {
        var fields = elements.Where(e => e is { Enabled: true, IsField: true }).ToList();
        // A page says "mobile", and the person "phone".
        var names = FieldWords.AlsoCalled(name).ToList();
        foreach (var called in names)
            if (OneCalled(called, fields, true) is { } field) return field;
        foreach (var called in names)
            if (OneCalled(called, fields, false) is { } field) return field;
        return null;
    }

    /// <summary>Words that many fields share, and that make none the right one.</summary>
    private static readonly HashSet<string> Common = ["code", "number", "name", "address", "id", "line", "date"];

    private static Element? OneCalled(string name, List<Element> fields, bool isWhole)
    {
        var wanted = Tasklark.Text.Words(name).Where(w => !Holders.Contains(w)).ToList();
        if (wanted.Count > 1) wanted = [.. wanted.Where(w => !Lexicon.IsSmall(w))];
        if (wanted.Count == 0) return null;
        if (wanted is ["search"] && !isWhole) return null;
        if (wanted is ["search"])
        {
            // "The search box" of a page, not the address bar that also says "search".
            var searches = fields.Where(Safety.IsSearch).ToList();
            var own = searches.Where(f => !Lexicon.Any(l => l.Address, f.Label)).ToList();
            return own.Count > 0 ? (own.Count == 1 ? own[0] : own.FirstOrDefault(f => f.Focused)) : searches.Count == 1 ? searches[0] : null;
        }
        if (wanted is ["to"]) wanted = ["to", "recipient", "recipients"];
        var rated = fields.Select(f => (Field: f, Hits: Tasklark.Text.Words(f.Label) is var label ? wanted.Count(w => label.Any(l => Matcher.Closeness(w, l) >= 0.8)) : 0)).Where(r => r.Hits > 0).ToList();
        if (rated.Count == 0) return null;
        var most = rated.Max(r => r.Hits);
        if (isWhole && most < wanted.Count) return null;
        // "Zip code" is not "Promo code"; but a field that is only called "Name" may take the first one.
        if (most < wanted.Count) rated = [.. rated.Where(r => Tasklark.Text.Words(r.Field.Label) is var label && (label.All(wanted.Contains) || wanted.Any(w => !Common.Contains(w) && label.Any(l => Matcher.Closeness(w, l) >= 0.8))))];
        if (rated.Count == 0) return null;
        var best = rated.Where(r => r.Hits == most).Select(r => r.Field).ToList();
        // "The address" on a page is not where the browser shows its own.
        var isBar = Tasklark.Text.Words(name).Contains("bar");
        if (best.Count > 1 && best.Any(b => b.InPage != isBar)) best = [.. best.Where(b => b.InPage != isBar)];
        if (best.Count == 1) return best[0];
        if (best.FirstOrDefault(b => Tasklark.Text.Normalized(b.Label) == Tasklark.Text.Normalized(name)) is { } exact) return exact;
        // The same field at the top and at the foot of a page.
        return best.FirstOrDefault(b => b.Focused) ?? (best.Select(b => Tasklark.Text.Normalized(b.Label)).Distinct().Count() == 1 && best[0].InPage ? best[0] : null);
    }
}

/// <summary>"Add 2 and 2", "twelve times seven": keys for the calculator.</summary>
public static class Arithmetic
{
    private const string N = @"-?\d+(?:\.\d+)?";
    private static readonly (string Said, string Sign)[] Signs =
        [("multiplied by", "*"), ("divided by", "/"), ("times", "*"), ("plus", "+"), ("minus", "-"), ("less", "-"), ("over", "/"), ("\u00D7", "*"), ("\u00F7", "/"), ("x", "*")];

    private const string Between = @"(?: ?, and| ?,| and| plus| to)?";

    /// <summary>Words for numbers as digits, and a comma in a list on its own.</summary>
    private static string Spelled(string clause) =>
        " " + Regex.Replace(Digits(Regex.Replace(Phrasing.WithoutEnding(clause).ToLowerInvariant(), @",(?=\s)", " ,")), @"(?<=\d),(?=\d{3}\b)", "") + " ";

    /// <summary>"Work out 15 percent of 240"; but "stretch and work out at home" is no sum.</summary>
    public static bool Begins(string clause) => Regex.IsMatch(Spelled(clause), @"^ (?:work out|figure out|calculate|compute) (?:(?:what|how much)(?: is)? )?(?:the (?:sum|total|product) of )?\d");

    public static string? Keys(string clause)
    {
        var said = Spelled(clause);
        said = Regex.Replace(said, @"^ (?:(?:calculate|compute|work out|figure out|tell me) (?:what|how much)(?: is)?|what is|what's|whats|how much is|calculate|compute|work out|figure out|type|enter|do|press) ", " ");
        said = Regex.Replace(said, @"(?<=\d) (?:is|makes|equals) $", " ");
        said = Listed(said, "add|add up|sum|sum up|total|(?:the )?(?:sum|total) of", "+");
        said = Listed(said, "(?:the )?product of|multiply", "*");
        said = Regex.Replace(said, $@"^ (?:subtract|take) ({N}) (?:from|away from) ({N}) $", " $2 - $1 ");
        said = Regex.Replace(said, $@"^ multiply ({N}) (?:by|with) ({N}) $", " $1 * $2 ");
        said = Regex.Replace(said, $@"^ divide ({N}) by ({N}) $", " $1 / $2 ");
        said = Regex.Replace(said, $@"^ ({N}) ?(?:percent|%) of ({N}) $", " $1 / 100 * $2 ");
        // "20 percent off 80", "80 minus 20 percent"
        said = Regex.Replace(said, $@"^ (?:({N}) ?(?:percent|%) off(?: of)? ({N})|({N}) (?:minus|less) ({N}) ?(?:percent|%)) $", m => Left(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[4].Value) is { } left ? $" {(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value)} * {left} / 100 " : m.Value);
        foreach (var (word, sign) in Signs) said = said.Replace($" {word} ", $" {sign} ");
        said = said.Replace(" ", "").TrimEnd('=');
        return Regex.IsMatch(said, $@"^{N}(?:[-+*/]{N})+$") ? said + "=" : null;
    }

    private static string? Left(string percent) => decimal.TryParse(percent, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var p) && p is >= 0 and <= 100 ? (100 - p).ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    /// <summary>"Add 15, 27 and 8": one verb for a list of numbers.</summary>
    private static string Listed(string said, string verbs, string sign) =>
        Regex.Match(said, $@"^ (?:{verbs}) (?<n>{N})(?:{Between} (?<n>{N}))+ $") is { Success: true } list ? $" {string.Join($" {sign} ", list.Groups["n"].Captures.Select(n => n.Value))} " : said;

    /// <summary>"Multiply that by 2", "plus 5": keys that go on from what the calculator shows.</summary>
    public static string? Next(string clause)
    {
        var said = Spelled(clause);
        foreach (var (words, sign) in ((string, string)[])[("(?:add|plus)", "+"), ("(?:subtract|minus|take away|take)", "-"), ("(?:multiply|multiplied|times)", "*"), ("(?:divide|divided)", "/")])
            if (Regex.Match(said, $@"^ (?:now )?{words}(?: (?:it|that|this|the result))?(?: by| with)? (\d+(?:\.\d+)?)(?: more)?(?: (?:to|from) (?:it|that|this|the result))? $") is { Success: true } more) return sign + more.Groups[1].Value + "=";
        return null;
    }

    /// <summary>
    /// The same sum for a calculator that works from left to right: "2+3*4" is typed as "3*4+2". Null when no
    /// order gives the right result.
    /// </summary>
    public static string? FromLeftToRight(string keys)
    {
        var terms = Regex.Matches("+" + keys.TrimEnd('='), $@"(?<sign>[-+])(?<term>{N}(?:[*/]{N})*)").Select(m => (Sign: m.Groups["sign"].Value, Term: m.Groups["term"].Value)).ToList();
        if (terms.Skip(1).Any(t => t.Term.StartsWith('-')) || Regex.IsMatch(keys, "[*/]-")) return null;
        var products = terms.Where(t => t.Term.AsSpan().ContainsAny('*', '/')).ToList();
        if (products.Count > 1) return null;
        if (products.Count == 0 || products[0] == terms[0]) return keys;
        // The result of the display is taken as a whole by what comes next, so the product goes first.
        return (products[0].Sign == "-" ? "-" : "") + products[0].Term + string.Concat(terms.Where(t => t != products[0]).Select(t => t.Term.StartsWith('-') ? t.Term : t.Sign + t.Term)) + "=";
    }

    /// <summary>"12*7=" is "84": no app is needed for that.</summary>
    public static string? Solve(string keys)
    {
        var parts = Regex.Matches(keys.TrimEnd('='), $@"(?<=^|[-+*/]){N}|[-+*/]").Select(m => m.Value).ToList();
        if (parts.Count % 2 == 0) return null;
        var terms = new List<decimal>();
        try
        {
            decimal Number(int i) => decimal.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
            var value = Number(0);
            for (var i = 1; i < parts.Count; i += 2)
            {
                if (parts[i] == "*") value *= Number(i + 1);
                else if (parts[i] == "/") value /= Number(i + 1);
                else
                {
                    terms.Add(value);
                    value = parts[i] == "-" ? -Number(i + 1) : Number(i + 1);
                }
            }
            return Math.Round(terms.Sum() + value, 10).ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is DivideByZeroException or OverflowException or FormatException) { return null; }
    }

    /// <summary>"Twenty five" as "25".</summary>
    internal static string Digits(string text)
    {
        var numbers = Lexicon.English.Numbers;
        var result = new List<string>();
        long sum = 0, part = 0;
        var open = false;
        var last = 0;
        var words = Regex.Replace(text, @"(?<=[a-z])-(?=[a-z])", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).Append("").ToArray();
        for (var i = 0; i < words.Length; i++)
        {
            var word = words[i];
            // "Four hundred and fifty" is one number.
            if (word == "and" && open && last >= 100 && i + 1 < words.Length && numbers.TryGetValue(words[i + 1], out var rest) && rest < 100) continue;
            if (numbers.TryGetValue(word, out var value) && (!open || value >= 100 || (last >= 20 && last < 100 && value < 10) || last >= 100))
            {
                if (value == 100) part = Math.Max(1, part) * 100;
                else if (value >= 1000) (sum, part) = (sum + Math.Max(1, part) * value, 0);
                else part += value;
                (open, last) = (true, value);
                continue;
            }
            if (open) { result.Add((sum + part).ToString(System.Globalization.CultureInfo.InvariantCulture)); (sum, part, open, last) = (0, 0, false, 0); }
            if (numbers.TryGetValue(word, out value)) (part, open, last) = (value, true, value);
            else if (word.Length > 0) result.Add(word);
        }
        return string.Join(' ', result);
    }
}
