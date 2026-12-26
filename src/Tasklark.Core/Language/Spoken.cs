using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>What people say for things that are written another way: "john dot smith at gmail dot com", "double two five".</summary>
public static class Spoken
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // "At the rate" is how much of the world reads the @.
    private static readonly Regex SureAt = new(@"\s*(?:@|\bat[\s-]+(?:the[\s-]+)?rate(?:[\s-]+(?:of|sign|symbol))?\b|\bat[\s-]+(?:sign|symbol)\b)\s*", Plain);
    private static readonly Regex MaybeAt = new(@"\s+at\s+", Plain | RegexOptions.RightToLeft);
    private static readonly Regex Dot = new(@"\s*(?:\.|\b(?:dot|point|full\s+stop|period)\b)\s*", Plain);
    private const string Big = "(?:gmail|googlemail|outlook|hotmail|live|msn|yahoo|ymail|icloud|proton|protonmail|aol|gmx|zoho|fastmail|rediffmail|yandex)";
    private static readonly Regex Known = new($@"^(?:{Big}|me|web|mail|inbox)\.", Plain);
    // The ear runs it together: "at the rategmail.com", "at therate gmail.com", "at the ratofoutlook.com".
    private static readonly Regex Rate = new($@"^(?:the\s*)?(?:r[a-z]{{1,4}}\s*)?(?:o[fv]?\s*)?(?={Big}\.)|^the\s*rates?\s*(?:of\s+)?(?=[a-z0-9-]+\.)", Plain);
    private static readonly Regex Asides = new(@"[\s,]*\b(?:(?:all|in|with)\s+)*(?:lower\s?case|small\s+(?:letters|case))\b[\s,]*|[\s,]*\b(?:with\s+)?(?:no|without)\s+(?:any\s+)?spaces?\b[\s,]*|[\s,]*\ball\s+(?:one|together)(?:\s+word)?\b[\s,]*", Plain);
    // "B for Bravo", "M as in Maria"
    private static readonly Regex Letter = new(@"\b(?<letter>[a-z])[\s,]+(?:as\s+in|for|like)\s+[a-z]+\b", Plain);
    private static readonly Regex Twice = new(@"\b(?<how>double|triple)\s+(?<what>[a-z0-9]|zero|oh|one|two|three|four|five|six|seven|eight|nine)\b", Plain);
    // "J-O-H-N" is how spelled letters come out of the ear.
    private static readonly Regex Letters = new(@"(?<![a-z0-9])[a-z0-9](?:-[a-z0-9]){2,}(?![a-z0-9])", Plain);
    private static readonly Regex Numbers = new($@"\b(?:{string.Join('|', Lexicon.English.Numbers.Keys.Where(k => k.Length >= 3).OrderByDescending(k => k.Length).Select(Regex.Escape))})(?:\s+(?:{string.Join('|', Lexicon.English.Numbers.Keys.Where(k => k.Length >= 3).OrderByDescending(k => k.Length).Select(Regex.Escape))}))*\b", Plain);
    private static readonly HashSet<string> Talk = ["me", "see", "you", "is", "are", "the", "mail", "email", "send", "contact", "write", "find", "us", "it", "to", "a", "an", "my", "and", "or", "look", "meet", "reach"];

    /// <summary>
    /// "John dot smith at the rate gmail dot com" as an address; null when it is none. For a field that takes an
    /// address the name may be two words that run together; elsewhere that takes a well-known place after the "at".
    /// </summary>
    public static string? Address(string words, bool isForMail = false)
    {
        var said = Text.Unquoted(words).TrimEnd('.', ',', '!', '?', ' ');
        var at = SureAt.Match(said) is { Success: true } sure ? sure : MaybeAt.Match(said);
        if (!at.Success) return null;
        var place = Dot.Replace(said[(at.Index + at.Length)..], ".").ToLowerInvariant();
        if (Regex.IsMatch(place, @"^(?:g\s?mail|outlook|hot\s?mail|yahoo|i\s?cloud|live)\s+com$")) place = place[..place.LastIndexOf(' ')] + ".com";
        place = Rate.Replace(place, "");
        // "G mail.com"; but nothing may follow the last part.
        if (Regex.IsMatch(place, @"\.[^.]*\s")) return null;
        place = Regex.Replace(place, @"\s+", "");
        if (!Regex.IsMatch(place, @"^[a-z0-9-]+(?:\.[a-z0-9-]+)*\.[a-z]{2,12}$")) return null;

        var who = Asides.Replace(said[..at.Index], " ").Trim().ToLowerInvariant();
        who = Letter.Replace(who, "${letter}");
        who = Letters.Replace(who, m => m.Value.Replace("-", ""));
        who = Twice.Replace(who, m => string.Join(' ', Enumerable.Repeat(m.Groups["what"].Value, m.Groups["how"].Value == "double" ? 2 : 3)));
        who = Numbers.Replace(who, m => Arithmetic.Digits(m.Value.ToLowerInvariant()).Replace(" ", ""));
        who = Regex.Replace(who, @"\s*\bunder\s?score\b\s*", "_");
        who = Regex.Replace(who, @"\s*\b(?:dash|hyphen|minus)\b\s*", "-");
        who = Regex.Replace(who, @"\s*\bplus\b\s*", "+");
        who = Dot.Replace(who, ".");
        var loose = Regex.Matches(who, @"[a-z]{2,}").Select(m => m.Value).ToList();
        // "Look at example.com" is no address.
        if (!isForMail && !SureAt.IsMatch(said) && !Known.IsMatch(place) && !Regex.IsMatch(who, "[0-9._+-]")) return null;
        if (Regex.IsMatch(who, @"[a-z]{2,}\s+[a-z]{2,}") && !isForMail && (!Known.IsMatch(place) || loose.Count > 3 || loose.Any(Talk.Contains))) return null;
        who = Regex.Replace(who, @"[\s,]+", "").Trim('.');
        return who.Length is > 0 and <= 64 && Regex.IsMatch(who, @"^[a-z0-9._%+'-]+$") ? $"{who}@{place}" : null;
    }

    /// <summary>"Two nine double four" as "2944"; null when there is more to it than numbers.</summary>
    public static string? Number(string words)
    {
        var said = Regex.Replace(Text.Unquoted(words).TrimEnd('.').ToLowerInvariant(), @"[\s,()-]+", " ").Trim();
        said = Twice.Replace(said, m => string.Join(' ', Enumerable.Repeat(m.Groups["what"].Value, m.Groups["how"].Value == "double" ? 2 : 3)));
        said = Regex.Replace(Regex.Replace(said, @"\b(?:oh|o)\b", "0"), @"^(?:plus\s+|\+)", "+ ");
        said = Arithmetic.Digits(said).Replace(" ", "");
        return Regex.IsMatch(said, @"^\+?\d+$") ? said : null;
    }

    private static readonly Regex TakesNumbers = new(@"\b(?:phone|mobile|telephone|cell|numbers?|code|zip|pin|otp|card|quantity|amount|age)\b", Plain);

    /// <summary>A field for an address of a person.</summary>
    public static bool IsForMail(Element? field) => Text.Words(field?.Label) is var label && (label is ["to"] or ["cc"] or ["bcc"] || label.Any(w => w is "email" or "emails" or "mail" or "recipient" or "recipients") || (label.Contains("e") && label.Contains("mail")));

    /// <summary>The words as they belong into this field.</summary>
    public static string For(Element? field, string words)
    {
        var isForMail = IsForMail(field);
        if (Address(words, isForMail) is { } address) return address;
        return field is { Role: not "document" } && TakesNumbers.IsMatch(field.Label) && Number(words) is { } number ? number : words;
    }
}
