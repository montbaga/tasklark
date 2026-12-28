using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Delete the email" on a page to sign in, "clear the search box", "delete what I typed": a field to be emptied.</summary>
/// <param name="Name">What the field is called; empty for the one that is worked in.</param>
public sealed record Clearing(string Name)
{
    /// <summary>"The email box", "the text in the email": a field and nothing else.</summary>
    public bool IsField { get; init; }
    /// <summary>"Clear" and "erase" are for fields. "Delete" is for a mail or a file as well.</summary>
    public bool IsSure { get; init; }
    /// <summary>"Everything", "all the text": also a long one.</summary>
    public bool IsAll { get; init; }
}

/// <summary>The names that fields in forms have, and what people say about them.</summary>
public static class FieldWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Holder = "(?:fields?|box(?:es)?|bar|input|text\\s?box|line|area|entry|blank)";
    private const string Mail = @"(?:e-?\s?)?mails?(?:\s+(?:address|id))?";
    private const string Secret = @"pass\s?(?:word|code|phrase)|pin(?!\s+code\b)";
    private const string Simple = Mail + @"|user\s?(?:name|id)|login(?:\s+name)?|(?:first|last|middle|full|given|family|sur|nick)\s?name|name|(?:(?:tele)?phone|mobile|cell|contact)(?:\s+number)?|(?:street\s+|home\s+)?address(?:\s+line\s+\w+)?|street|city|town|country|"
        + @"zip(?:\s?code)?|post(?:al)?\s?code|pin\s+code|age|date\s+of\s+birth|birth\s?(?:day|date)|(?:promo|coupon|discount|voucher)(?:\s?code)?";
    private const string Wide = @"state|province|region|company(?:\s+name)?|organi[sz]ation|subject|title|message|comments?|description|date|time|amount|quantity|code|otp|website|url";

    private static readonly Regex Verb = new(@"^(?<verb>delete|clear|erase|empty|remove|wipe|blank|scrap|scratch|get\s+rid\s+of|take\s+out|undo\s+what)(?:\s+(?:out|up|away|off))?(?:\s+|$)", Plain);
    private static readonly Regex Where = new(@"(?:,?\s+(?:that|which|what)(?:'s|\s+is|\s+was|\s+are)?)?(?:\s+(?:open(?:ed)?|shown|visible|written|typed|entered|filled|currently|right|already))*\s+(?:(?:in|on|from|at)\s+(?:the|this|my|that)\s+(?:(?:open(?:ed)?|current|front|same|whole|active|entire|visible)\s+)*(?:screen|page|window|tab|site|website|form|browser|app)|(?:in|on)\s+screen|in\s+front(?:\s+of\s+(?:me|us))?|in\s+there)$", Plain);
    private static readonly Regex Typed = new(@"(?:\s*\b(?:that|which|what))?\s*\b(?:i|you|we)(?:'ve|\s+have|\s+had)?(?:\s+(?:just|already|have|now))*\s+(?:type|typed|wrote|write|written|enter|entered|said|put|filled|inserted|added)(?:\s+(?:in|there|here|down|by\s+mistake|wrong(?:ly)?))*$", Plain);
    private static readonly Regex Late = new(@"\s+(?:again|now|completely|there|here|first|once\s+more|for\s+me)$", Plain);
    private static readonly Regex Lead = new(@"^(?:(?:the|my|your|this|that|these|those|all|of|whole|entire|existing|current|old|wrong|incorrect|open(?:ed)?)\s+)+", Plain);
    private static readonly Regex Inside = new(@"^(?:(?<all>everything|anything|all(?:\s+of\s+it)?|what(?:ever)?(?:'s|\s+is)?|it|this|that)|(?:the\s+|all\s+)*(?:text|words?|contents?|value|input|stuff|letters|" + Mail + @"))(?:\s+(?:that|which)(?:'s|\s+is|\s+was))?(?:\s+(?:written|typed|entered))?\s+(?:in|from|inside|of|out\s+of)\s+(?:the\s+|my\s+|this\s+|that\s+)?(?<name>.+?)(?<holder>\s+" + Holder + ")?$", Plain);
    private static readonly Regex Pointing = new(@"^(?:it|this|that|one|text|words?|everything|all(?:\s+of\s+(?:it|this|that))?|what|whatever|input|contents?|" + Holder + ")?$", Plain);

    /// <summary>Null when the clause takes nothing out.</summary>
    public static Clearing? Clear(string clause)
    {
        var said = Phrasing.WithoutEnding(clause).Trim().TrimEnd('.', '!');
        if (Verb.Match(said) is not { Success: true } verb) return null;
        var what = said[verb.Length..].Trim();
        var isSure = Text.Words(verb.Value)[0] is "clear" or "erase" or "empty" or "wipe" or "blank" or "scratch" or "undo";
        var isTyped = false;
        for (var before = ""; before != what;)
        {
            before = what;
            what = Late.Replace(what, "");
            what = Where.Replace(what, "");
            if (Typed.Match(what) is { Success: true } typed) (what, isTyped) = (what[..typed.Index].Trim(), true);
        }
        if (Inside.Match(what) is { Success: true } inside && (inside.Groups["holder"].Success || IsName(inside.Groups["name"].Value)))
            return new(Lead.Replace(inside.Groups["name"].Value, "").Trim()) { IsField = true, IsSure = true, IsAll = true };
        var isAll = Regex.IsMatch(what, @"^(?:all|everything|(?:the\s+)?(?:whole|entire)\s+text)\b", Plain);
        if (Pointing.IsMatch(what)) return new("") { IsField = isTyped || Regex.IsMatch(what, $"^{Holder}$", Plain), IsSure = isSure || isTyped, IsAll = isAll };
        var name = Lead.Replace(what, "").Trim();
        if (Pointing.IsMatch(name)) return new("") { IsField = isTyped || Regex.IsMatch(name, $"^{Holder}$", Plain), IsSure = isSure || isTyped || Text.Words(name) is ["text"], IsAll = isAll || Text.Words(name) is ["text"] };
        if (Regex.Match(name, $@"^(?<name>.+?)\s+{Holder}$", Plain) is { Success: true } held) return new(held.Groups["name"].Value + (Text.Words(name)[^1] == "bar" ? " bar" : "")) { IsField = true, IsSure = true };
        return Text.Words(name).Count > 4 ? null : new(name) { IsField = isTyped, IsSure = isSure || isTyped };
    }

    /// <summary>A name that fields in forms have: "email", "last name". A file or a photo is none.</summary>
    public static bool IsName(string name) => Regex.IsMatch(name.Trim(), $"^(?:the\\s+|my\\s+)?(?:{Simple}|{Wide}|{Secret}|search(?:\\s+(?:term|words?|text))?)$", Plain);
    public static bool IsMail(string name) => Regex.IsMatch(name.Trim(), $"^{Mail}$", Plain);
    public static bool IsSecret(string name) => Regex.IsMatch(name.Trim(), $"^(?:{Secret})$", Plain);
    /// <summary>A field for one line, whatever its size.</summary>
    public static bool IsShort(string name) => Regex.IsMatch(name.Trim(), $"^(?:{Simple}|{Secret})$", Plain);

    private const string Not = @"(?!(?:to|from|of|for|in|into|on|about|that|which|and|or|at|as|is|it|this|field|box|here|there|with|address|id|number|saying|says|called|named|page|button|link|tab|settings?|box|list)\b)";
    private static readonly Regex Enters = new($@"^(?:type|write|put|enter|input|insert|fill\s+in|fill\s+out|use|give|add)\s+(?:in\s+)?(?:the\s+|my\s+|your\s+|this\s+)?(?<field>{Simple}|{Wide}|{Secret})(?:\s+(?:as|is|with|to|equals)|\s*[:,=])?\s+{Not}(?<text>.+)$", Plain);
    private static readonly Regex EntersAs = new($@"^(?:type|write|put|enter|input|insert|use|give|add)\s+(?:in\s+)?(?<text>(?!(?:thanks|thank|sorry)\b).+?)\s+(?:as\s+(?:the|my|your)\s+(?<field>{Simple}|{Wide}|{Secret})|for\s+(?:the|my|your)\s+(?<field>{Simple}|{Secret}))$", Plain);
    private static readonly Regex States = new($@"^(?:and\s+)?(?:the\s+|my\s+|our\s+)?(?<field>{Simple}|{Wide}|{Secret})\s*(?:\s+is|\s+should\s+be|\s+will\s+be|:|=)\s+(?!(?:wrong|not|incorrect|missing|empty|right|correct|ok|okay|bad|too|a|an|the|already)\b)(?<text>.+)$", Plain);
    private static readonly Regex Bare = new($@"^(?:the\s+|my\s+)?(?<field>{Simple}|{Secret})\s*,?\s+{Not}(?!(?:me|us|him|her|them|the|a|an|my)\b)(?<text>.+)$", Plain);
    private static readonly Regex SignsIn = new(@"^(?:sign|log)\s?(?:in|on|up)\s+(?:with|using|as|by)\s+(?:the\s+|my\s+)?(?:" + Mail + @"\s+)?(?<text>.+)$", Plain);

    /// <summary>
    /// "Enter email john at gmail dot com", "my name is Dana", "city Riga": a field that is named without "in the …
    /// field". Only the window can tell whether there is one.
    /// </summary>
    public static FieldEntry? Named(string clause)
    {
        // "Enter emailmara.berg at gmail.com": two words that were heard as one.
        var said = Glued.Replace(Phrasing.WithoutEnding(clause), "${mail} ");
        if (SignsIn.Match(said) is { Success: true } sign) return Spoken.Address(sign.Groups["text"].Value, true) is { } address ? new(address, "email") : null;
        // "Add phone Dana to the list" fills in no form.
        if ((Enters.Match(said) is { Success: true } enters && !Regex.IsMatch(said, @"^add\b.*\sto\s(?:the|my|our)\s", Plain) ? enters : States.Match(said)) is { Success: true } sure) return Entry(sure) with { IsTold = !Enters.IsMatch(said) };
        // "Type Riga as the city"
        if (EntersAs.Match(said) is { Success: true } last) return Entry(last);
        if (Bare.Match(said) is not { Success: true } bare) return null;
        var entry = Entry(bare);
        // "Email Sam" writes to somebody, and "phone home" calls.
        if (IsMail(entry.Field)) return Spoken.Address(entry.Text, true) is { } written ? new(written, entry.Field) : null;
        // Without a verb it takes a name or a number: "City Riga", and not "login page".
        if (entry.Text.Length == 0 || !(char.IsUpper(entry.Text[0]) || entry.Text.Any(char.IsDigit) || Spoken.Number(entry.Text) is not null)) return null;
        return Regex.IsMatch(entry.Field, "phone|mobile|cell|contact|age|zip|pin|pass|code|date|birth", Plain) && !entry.Text.Any(char.IsDigit) && Spoken.Number(entry.Text) is null ? null : entry;

        static FieldEntry Entry(Match match) => new(Text.Unquoted(match.Groups["text"].Value), Regex.Replace(match.Groups["field"].Value, @"\s+", " ").ToLowerInvariant());
    }

    private static readonly Regex Glued = new(@"\b(?<mail>e-?mail(?:\s?(?:address|id))?)(?=[a-z0-9][a-z0-9._-]*\s*(?:@|\bat\b))", Plain);

    private static readonly Regex Many = new($@"^(?<verb>type|write|put|enter|input|insert|fill\s+in|use)\s+(?<part>(?:the\s+|my\s+)?(?:{Simple}|{Wide}|{Secret})\s+{Not.Replace("|as|is", "")}.+?)(?:(?:\s*,?\s+and\s+|\s*,\s*)(?<part>(?:the\s+|my\s+)?(?:{Simple}|{Wide}|{Secret})\s+.+?))+$", Plain);

    private static readonly Regex Form = new($@"^(?:fill\s+(?:in|out)|complete)\s+(?:(?:the|this|that|my)\s+)?(?:\w+\s+)?(?:form|fields|details|page)\s*(?:\s+with|\s+using|:|,)\s+(?<part>(?:the\s+|my\s+|a\s+)?(?:{Simple}|{Wide}|{Secret})\s+{Not.Replace("|as|is", "")}.+?)(?:(?:\s*,?\s+and\s+|\s*,\s*)(?<part>(?:the\s+|my\s+|a\s+)?(?:{Simple}|{Wide}|{Secret})\s+.+?))*$", Plain);

    private static readonly Regex Told = new($@"^(?<part>(?:my|the)\s+(?:{Simple}|{Wide})\s+is\s+.+?)(?:(?:\s*,?\s+and\s+|\s*,\s*)(?<part>(?:my|the)\s+(?:{Simple}|{Wide})\s+is\s+.+?))+$", Plain);

    /// <summary>"Type Riga as the city": the words end with the name of their field, so what follows is something else.</summary>
    public static bool NamesItsField(string clause) => EntersAs.IsMatch(clause.Trim()) || FieldEntry.In(clause) is not null;

    /// <summary>"Enter name Dana, city Riga and email …": one request for each field.</summary>
    public static List<string>? Several(string clause) =>
        Told.Match(clause) is { Success: true } told ? [.. told.Groups["part"].Captures.Select(p => p.Value)] :
        Many.Match(clause) is { Success: true } many ? [.. many.Groups["part"].Captures.Select(p => $"{many.Groups["verb"].Value} {p.Value}")]
            : Form.Match(clause) is { Success: true } form ? [.. form.Groups["part"].Captures.Select(p => $"enter {p.Value}")] : null;

    /// <summary>Other words for the same field, the one that was said first.</summary>
    public static IEnumerable<string> AlsoCalled(string name)
    {
        yield return name;
        var said = Text.Normalized(name);
        if (IsMail(name)) foreach (var other in (string[])["email", "e mail", "mail", "username", "login"]) if (other != said) yield return other;
        if (Regex.IsMatch(said, "^(?:(?:tele)?phone|mobile|cell|contact)(?: number)?$")) foreach (var other in (string[])["phone", "mobile", "telephone", "cell"]) yield return other;
        if (Regex.IsMatch(said, "^(?:zip ?code|zip|post(?:al)? ?code|pin code)$")) foreach (var other in (string[])["postcode", "postal code", "zip", "zip code", "pin code"]) yield return other;
        if (Regex.IsMatch(said, "^(?:user ?name|user ?id|login(?: name)?)$")) foreach (var other in (string[])["username", "user name", "user id", "login", "email"]) yield return other;
        if (said is "surname" or "family name") yield return "last name";
        if (said is "last name") yield return "surname";
        if (said is "given name") yield return "first name";
        if (Regex.IsMatch(said, "^birth ?(?:day|date)$|^date of birth$")) foreach (var other in (string[])["date of birth", "birthday", "birth date", "birthdate"]) yield return other;
        if (said is "town") yield return "city";
    }
}
