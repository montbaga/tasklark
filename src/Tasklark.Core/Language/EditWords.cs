using System.Text.RegularExpressions;

namespace Tasklark;

public enum EditAct { Swap, Append, Prepend, Cut, Style }

/// <summary>
/// A change to a text that is there already: "change Friday to Monday", "add a line that says …", "delete the
/// last sentence", "make the first line bold". `Old` are the words it is about, or a part such as "last line".
/// </summary>
public sealed record TextEdit(EditAct Act, string Old, string New = "")
{
    /// <summary>"Last line": a part that has to be looked up in the text.</summary>
    public bool IsPart { get; init; }
}

public static class EditWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Units = "word|line|sentence|paragraph";

    private static readonly Regex Swaps = new(@"^(?:replace|swap|substitute|exchange)\s+(?:the\s+words?\s+|the\s+name\s+)?(?<old>.+?)\s+(?:with|by|for|to)\s+(?<new>.+)$", Plain);
    private static readonly Regex Lines = new($@"^(?:add|write|insert|put|type|append)\s+(?:(?:a|an|another|one\s+more|the|this)\s+)(?:new\s+|last\s+|final\s+|short\s+)?(?:{Units[5..]})(?:\s+(?:at|to)\s+the\s+(?:end|bottom))?(?:\s+(?:that|which))?(?:\s+(?:says?|saying|reads|reading|with\s+the\s+(?:text|words)|with))?[\s:,]+(?<new>.+)$", Plain);
    private static readonly Regex Ends = new(@"^(?:add|write|type|insert|append|put)\s+(?<new>.+?)\s+(?:at|to|on)\s+the\s+(?:very\s+)?(?<where>end|bottom|top|beginning|start)(?:\s+of\s+(?:it|this|(?:the|my)\s+(?:text|note|document|page|file|mail|email|message|letter)))?$", Plain);
    /// <summary>"Write buy new gloves under it"</summary>
    private static readonly Regex Below = new(@"^(?:add|write|type|insert|put)\s+(?<new>.+?)\s+(?:(?:right\s+)?(?:under|below|beneath|underneath|after)\s+(?:it|this|that|the\s+text|the\s+last\s+line)|underneath|(?<above>above|before)\s+(?:it|this|that|the\s+text|the\s+first\s+line))$", Plain);
    private static readonly Regex AtLast = new(@"(?<=\S)[\s,]+(?:at|to|on)\s+the\s+(?:very\s+)?(?<where>end|bottom|top|beginning|start)(?:\s+of\s+(?:it|this|(?:the|my)\s+(?:text|note|document|page|file|mail|email|message|letter)))?$", Plain);
    private static readonly Regex Parts = new($@"^(?:delete|remove|erase|cut|clear|take\s+out|get\s+rid\s+of)\s+(?:the\s+|my\s+)?(?<part>(?:last|first)\s+(?:(?:{Units})|(?<count>\w+)\s+words))$", Plain);
    private static readonly Regex Words = new(@"^(?:delete|remove|erase|take\s+out|get\s+rid\s+of)\s+the\s+(?:words?|phrase)\s+(?<old>.+)$", Plain);
    private static readonly Regex Styles = new($@"^(?:make|set|put|turn)\s+(?:the\s+(?:words?|phrase)\s+)?(?<old>.+?)\s+(?:in(?:to)?\s+)?(?<style>bold|italics?|underlined?)$|^(?<style>bold|underline|italici[sz]e)\s+(?:the\s+(?:words?|phrase)\s+)?(?<old>.+)$", Plain);
    private static readonly Regex Part = new($@"^(?:the\s+)?(?<part>(?:last|first)\s+(?:{Units}))$", Plain);
    // "A greeting", "the date": what it should be, and not the words themselves.
    private static readonly Regex Describes = new(@"^(?:an?|the|some|my|your|his|her|their|our)\s+\S+(?:\s+\S+){0,3}$|^(?:it|this|that|them|these|those)$", Plain);

    // "Lunch is included, no wait, dinner is included": nobody wants the "no wait" written down.
    private static readonly Regex Minds = new(@"[\s,.;\u2013\u2014-]+(?:oh\s+)?(?:no,?\s+wait|wait,?\s+no|no,?\s+i\s+mean|no,?\s+sorry|sorry,?\s+i\s+mean|scratch\s+that)[\s,.;:\u2013\u2014-]+", Plain);

    public static TextEdit? Parse(string clause)
    {
        var edit = Read(Phrasing.WithoutEnding(clause)) ?? Read(clause);
        if (edit is null || Minds.Matches(edit.New) is not { Count: > 0 } minds) return edit;
        // One word alone does not say which one it is for.
        var better = edit.New[(minds[^1].Index + minds[^1].Length)..];
        return Text.Words(better).Count < 2 ? null : edit with { New = edit.Act is EditAct.Append or EditAct.Prepend ? Sentence(Bare(better)) : Bare(better) };
    }

    private static TextEdit? Read(string clause)
    {
        var said = clause.Trim().TrimEnd('.');
        if (Swaps.Match(said) is { Success: true } swap) return Pointing(swap.Groups["old"].Value) ? null : new(EditAct.Swap, Bare(swap.Groups["old"].Value), Bare(swap.Groups["new"].Value));
        if (Lines.Match(said) is { Success: true } line)
        {
            // Where it goes may be said last: "add the line bring the ladder at the end".
            var (text, at) = (line.Groups["new"].Value, AtLast.Match(line.Groups["new"].Value));
            return at.Success ? new(at.Groups["where"].Value.ToLowerInvariant() is "end" or "bottom" ? EditAct.Append : EditAct.Prepend, "", Sentence(Bare(text[..at.Index]))) : new(EditAct.Append, "", Sentence(Bare(text)));
        }
        if (Below.Match(said) is { Success: true } below) return new(below.Groups["above"].Success ? EditAct.Prepend : EditAct.Append, "", Sentence(Bare(below.Groups["new"].Value)));
        if (Ends.Match(said) is { Success: true } end && !Describes.IsMatch(end.Groups["new"].Value))
            return new(end.Groups["where"].Value.ToLowerInvariant() is "end" or "bottom" ? EditAct.Append : EditAct.Prepend, "", Sentence(Bare(end.Groups["new"].Value)));
        if (Parts.Match(said) is { Success: true } part && (!part.Groups["count"].Success || CountOf(part.Groups["count"].Value) is not null)) return new(EditAct.Cut, part.Groups["part"].Value.ToLowerInvariant()) { IsPart = true };
        if (Words.Match(said) is { Success: true } words) return new(EditAct.Cut, Bare(words.Groups["old"].Value));
        if (Styles.Match(said) is { Success: true } style && !Pointing(style.Groups["old"].Value))
        {
            var kind = char.ToLowerInvariant(style.Groups["style"].Value[0]) switch { 'b' => "bold", 'i' => "italic", _ => "underlined" };
            return Part.Match(style.Groups["old"].Value) is { Success: true } some ? new(EditAct.Style, some.Groups["part"].Value.ToLowerInvariant(), kind) { IsPart = true } : new(EditAct.Style, Bare(style.Groups["old"].Value), kind);
        }
        return null;
    }

    private static int? CountOf(string word) => int.TryParse(word, out var n) || Lexicon.English.Numbers.TryGetValue(word.ToLowerInvariant(), out n) ? n is > 0 and < 100 ? n : null : null;

    /// <summary>The "last line" of a text: the words of it, and nothing around them.</summary>
    public static string? PartOf(string text, string part)
    {
        var (last, unit) = (part.StartsWith("last", StringComparison.Ordinal), part[(part.IndexOf(' ') + 1)..]);
        // "Last three words", as they stand there
        if (unit.EndsWith(" words", StringComparison.Ordinal) && CountOf(unit.Split(' ')[0]) is { } count)
        {
            var words = Regex.Matches(text, @"\S+").ToList();
            if (words.Count == 0) return null;
            var (from, to) = last ? (words[Math.Max(0, words.Count - count)], words[^1]) : (words[0], words[Math.Min(count, words.Count) - 1]);
            return text[from.Index..(to.Index + to.Length)];
        }
        var all = (unit switch
        {
            "word" => Regex.Matches(text, @"\S+").Select(m => m.Value),
            "sentence" => Regex.Split(text, @"(?<=[.!?\u2026])\s+|[\r\n]+"),
            _ => Regex.Split(text, @"[\r\n]+"),
        }).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        return all.Count == 0 ? null : last ? all[^1] : all[0];
    }

    /// <summary>Whether the words stand in the text as words, and not inside others.</summary>
    public static bool Has(string text, string words) => words.Length > 0 && Regex.IsMatch(text, $@"(?<!\w){Regex.Escape(words)}(?!\w)", Plain);

    private static bool Pointing(string words) => Regex.IsMatch(words.Trim(), @"^(?:it|this|that|them|these|those|everything|all|(?:the|this|my)\s+(?:text|selection|whole\s+thing))$", Plain);
    private static string Bare(string words) => Text.Unquoted(words.Trim().TrimEnd(','));
    private static string Sentence(string words) => words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
}
