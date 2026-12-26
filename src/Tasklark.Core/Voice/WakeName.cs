using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tasklark.Voice;

/// <summary>
/// The name that Tasklark is called by. The person chooses it, so nothing is known about it but its letters: what
/// was heard is compared by sound. "Taski" comes back from the recognizer as "Tasky" or "Tusky".
/// </summary>
public sealed class WakeName
{
    public const string Default = "Taski";
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly Regex Greeting = new(@"^\W*(?:hey|hi|hay|hello|ok|okay)\b", Plain);
    /// <summary>What is left of a greeting that was hardly heard: "A Tasky, open Notepad".</summary>
    private static readonly Regex Remnant = new(@"^\W*(?:a|i|he|eh|hate)\b", Plain);
    /// <summary>Where a call may start in the middle: at a greeting, or with a new sentence.</summary>
    private static readonly Regex Within = new(@"\b(?:hey|hi|hello|okay)\b\W*|[.!?]\s+", Plain);
    private static readonly Regex Word = new(@"[\p{L}\p{M}\p{N}']+", Plain);
    private static readonly string[] Glued = ["hey", "hi"];

    private readonly string _sound;
    private readonly int _words;

    public string Name { get; }

    public WakeName(string? name)
    {
        Name = Clean(name) is { Length: > 0 } clean && Problem(clean) is null ? clean : Default;
        _sound = Sound(Name);
        _words = Word.Count(Name);
    }

    public static string Clean(string? name) => string.Join(' ', (name ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Why this can't be the name; null when it can.</summary>
    public static string? Problem(string name)
    {
        name = Clean(name);
        if (name.Any(c => !char.IsLetter(c) && c is not (' ' or '-' or '\'' or '.') && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)) return "Use letters only, please.";
        var words = Text.Words(name);
        if (Sound(name).Length < 3) return "That is too short to be heard. Three letters or more, please.";
        if (name.Length > 24 || words.Count > 3) return "That is too long. One or two words are best.";
        if (words.Count == 1 && (Lexicon.IsVerb(words[0]) || Lexicon.IsSmall(words[0])) || SpeechGate.Answer(name) is not null || SpeechGate.IsStop(name) || SpeechGate.IsFiller(name) || Greeting.IsMatch(name))
            return $"\u201C{name}\u201D already means something to me. Choose another name, please.";
        return null;
    }

    /// <summary>What follows the name; empty when it was called and no more, null when it was not.</summary>
    public string? After(string text)
    {
        // After a greeting it may be further off, since nobody greets by chance.
        if (Greeting.Match(text) is { Success: true } hello && Called(text, hello.Length, _sound, _words + 2, Math.Min(2, _sound.Length * 0.28)) is { } greeted) return greeted;
        if (Remnant.Match(text) is { Success: true } rest && Called(text, rest.Length, _sound, _words + 1, 0.5) is { } half) return half;
        if (Called(text, 0, _sound, _words + 1, 0.5) is { } plain) return plain;
        // "Haitaski, what time is it?"
        if (_sound.Length < 4) return null;
        if (Glued.Select(g => Called(text, 0, g + _sound, _words + 1, 1)).FirstOrDefault(r => r is not null) is { } glued) return glued;
        // Somebody else was speaking until then: "...across the river. Hey Taski, open Pinterest."
        return Within.Matches(text).Reverse().Select(m => Called(text, m.Index + m.Length, _sound, _words, 0.5)).FirstOrDefault(r => r is not null);
    }

    /// <summary>A typed request without "Hey Taski, " in front. "Computer settings" stays whole when the name is Computer.</summary>
    public string Without(string request) =>
        (Greeting.IsMatch(request) || Regex.IsMatch(request, @"^\W*" + Regex.Escape(Name) + @"\s*[,:]", Plain)) && After(request) is { Length: > 0 } rest ? rest : request;

    private static string? Called(string text, int from, string sound, int most, double limit)
    {
        var (best, end) = (double.MaxValue, 0);
        var heard = new StringBuilder();
        foreach (var word in Word.Matches(text, from).Take(most))
        {
            heard.Append(word.Value);
            var now = Sound(heard.ToString());
            // "Task" is not "Taski": a word that only starts like the name is most likely that word.
            if (now.Length < sound.Length && limit <= 0.5) continue;
            var off = Distance(sound, now);
            if (off < best) (best, end) = (off, word.Index + word.Length);
        }
        return best <= limit ? string.Concat(text[end..].SkipWhile(c => char.IsWhiteSpace(c) || char.IsPunctuation(c))).TrimEnd() : null;
    }

    // Sounds ---------------------------------------------------------------------------------

    private static readonly (string From, string To)[] Spellings =
    [
        ("tch", "c"), ("sch", "s"), ("sh", "s"), ("ch", "k"), ("ck", "k"), ("ph", "f"), ("th", "t"), ("gh", "g"), ("wh", "w"), ("qu", "kw"), ("x", "ks"),
        ("ce", "se"), ("ci", "si"), ("cy", "si"), ("c", "k"), ("q", "k"), ("z", "s"), ("ie", "i"), ("ee", "i"), ("ea", "i"), ("ey", "i"), ("oo", "u"), ("ou", "u"),
    ];

    /// <summary>One letter for one sound, roughly: "Tasky", "Taskie" and "Taski" are the same.</summary>
    public static string Sound(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) plain.Append(c);
        var said = plain.ToString();
        foreach (var (from, to) in Spellings) said = said.Replace(from, to, StringComparison.Ordinal);
        if (said.Length > 1) said = said[0] + said[1..].Replace('y', 'i');
        var once = new StringBuilder();
        foreach (var c in said) if (once.Length == 0 || once[^1] != c) once.Append(c);
        return once.ToString();
    }

    private static bool IsVowel(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u';
    private static readonly string[] Near = ["td", "kg", "sj", "pb", "fv", "mn", "lr", "wv"];

    private static double Swap(char a, char b) => a == b ? 0 : (IsVowel(a) && IsVowel(b)) || Near.Any(n => n.Contains(a) && n.Contains(b)) ? 0.5 : 1;
    private static double Drop(char c) => IsVowel(c) || c == 'h' ? 0.5 : 1;

    /// <summary>How far two words are apart, where a vowel weighs half as much as a consonant.</summary>
    public static double Distance(string a, string b)
    {
        var row = new double[b.Length + 1];
        for (var j = 1; j <= b.Length; j++) row[j] = row[j - 1] + Drop(b[j - 1]);
        foreach (var x in a)
        {
            var corner = row[0];
            row[0] += Drop(x);
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above + Drop(x), row[j - 1] + Drop(b[j - 1])), corner + Swap(x, b[j - 1]));
                corner = above;
            }
        }
        return row[b.Length];
    }
}
