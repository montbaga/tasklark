using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// Languages that have no phrase table here. The small model puts what was said into the English command that the planner
/// knows; a question stays as it was asked, so that it gets its answer in that language.
/// </summary>
public static partial class Foreign
{
    /// <summary>What Whisper can listen for, by its own codes. Those that the quick recognizers know are not here.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Languages =
    [
        ("af", "Afrikaans"), ("sq", "Albanian"), ("am", "Amharic"), ("ar", "Arabic"), ("hy", "Armenian"), ("as", "Assamese"), ("az", "Azerbaijani"), ("eu", "Basque"), ("be", "Belarusian"),
        ("bn", "Bengali"), ("bs", "Bosnian"), ("my", "Burmese"), ("ca", "Catalan"), ("zh", "Chinese"), ("gl", "Galician"), ("ka", "Georgian"), ("gu", "Gujarati"), ("he", "Hebrew"),
        ("is", "Icelandic"), ("id", "Indonesian"), ("ja", "Japanese"), ("kn", "Kannada"), ("kk", "Kazakh"), ("km", "Khmer"), ("ko", "Korean"), ("lo", "Lao"), ("mk", "Macedonian"), ("ms", "Malay"),
        ("ml", "Malayalam"), ("mr", "Marathi"), ("mn", "Mongolian"), ("ne", "Nepali"), ("no", "Norwegian"), ("ps", "Pashto"), ("fa", "Persian"), ("pa", "Punjabi"), ("sr", "Serbian"), ("sd", "Sindhi"),
        ("si", "Sinhala"), ("so", "Somali"), ("sw", "Swahili"), ("tl", "Tagalog"), ("ta", "Tamil"), ("te", "Telugu"), ("th", "Thai"), ("tr", "Turkish"), ("ur", "Urdu"), ("uz", "Uzbek"), ("vi", "Vietnamese"), ("cy", "Welsh"), ("yo", "Yoruba"),
    ];

    public static string? NameOf(string code) => Languages.FirstOrDefault(l => l.Code == code).Name;

    private static readonly Regex Chosen = new(@"^(?:i (?:also )?speak|i will speak|i want to speak|listen (?:in|to|for)|understand|(?:change|set|switch) (?:the |your |my )?language to|let me speak|speak) (?<name>[a-z]+)(?: (?:too|as well|now|please))?$", RegexOptions.CultureInvariant);

    /// <summary>"I speak Tamil": the language to listen for. "" for one that is always heard, null when it was something else.</summary>
    public static string? Asked(string request)
    {
        if (Chosen.Match(Text.Normalized(request)) is not { Success: true } match) return null;
        var name = match.Groups["name"].Value;
        return name == "english" ? "" : Languages.FirstOrDefault(l => l.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Code;
    }

    /// <summary>Written in letters that no phrase table here could read. Hindi has its own rules.</summary>
    public static bool Is(string text) => text.Any(c => char.IsLetter(c) && c > '\u024F' && c is not (>= '\u1E00' and <= '\u1EFF')) && !Hindi.Has(text) && Grammar.Parse(text) is null && !Job.IsQuestion(text);

    /// <remarks>What makes no sense comes out like one of the examples: none of them may close, delete or send anything.</remarks>
    public const string Instructions =
        """
        A person speaks {language}, perhaps mixed with English, to their Windows PC. Say the same as one short command in English, the way people talk to a PC: verb first.
        Names, titles and songs in Latin letters. Words that are to be typed, written or sent stay as they were said, in quotation marks. Speech recognition wrote it down: a word that makes no sense is one that sounds like it.
        They may first call their assistant by its name, "{name}", or by a word that sounds a little like it: leave that word out.
        Write only the command, or the word unclear when the words make no sense. If they want to know something, and nothing is to be done, write a question mark and then the question.
        mogle brasto tef -> unclear
        baja un poco la página -> scroll down
        ouvre la calculatrice -> open calculator
        schreib: ich komme später -> type "ich komme später"
        che cosa c'è scritto su questa pagina -> ? what does this page say
        """;

    /// <summary>The letters of the languages that are not written in Latin ones.</summary>
    private static readonly (string Codes, char From, char To)[] Letters =
    [
        ("be mk sr mn kk uz", '\u0400', '\u04FF'), ("hy", '\u0530', '\u058F'), ("he", '\u0590', '\u05FF'), ("ar fa ur ps sd", '\u0600', '\u077F'), ("hi mr ne", '\u0900', '\u097F'),
        ("bn as", '\u0980', '\u09FF'), ("pa", '\u0A00', '\u0A7F'), ("gu", '\u0A80', '\u0AFF'), ("ta", '\u0B80', '\u0BFF'), ("te", '\u0C00', '\u0C7F'), ("kn", '\u0C80', '\u0CFF'), ("ml", '\u0D00', '\u0D7F'),
        ("si", '\u0D80', '\u0DFF'), ("th", '\u0E00', '\u0E7F'), ("lo", '\u0E80', '\u0EFF'), ("my", '\u1000', '\u109F'), ("ka", '\u10A0', '\u10FF'), ("am", '\u1200', '\u139F'), ("km", '\u1780', '\u17FF'),
        ("zh ja", '\u3000', '\u9FFF'), ("ko", '\uAC00', '\uD7AF'),
    ];

    /// <summary>Whisper that has heard nothing it knows may answer in letters of another language.</summary>
    public static bool IsIn(string text, string code) => text.Where(char.IsLetter).All(c => c <= '\u024F' || c is >= '\u1E00' and <= '\u1EFF' or >= '\u02B0' and <= '\u02FF' || Letters.Any(l => c >= l.From && c <= l.To && l.Codes.Split(' ').Contains(code)));

    private static readonly ConcurrentQueue<string> Questions = new();

    /// <summary>Whether a sentence turned out to be a question when it was put into English.</summary>
    public static bool IsQuestion(string text) => Questions.Contains(Text.Normalized(text));

    /// <summary>The command in English, or the question as it was asked; empty when it makes no sense.</summary>
    public static async Task<string> InEnglishAsync(string said, string? language, string name, IModel model, CancellationToken ct)
    {
        var words = Text.OneLine(said, 400);
        string english;
        try { english = (await model.GenerateAsync(Instructions.Replace("{language}", language ?? "another language").Replace("{name}", name), words + " ->", 80, null, ct)).Split('\n')[0].Trim().TrimStart('-', '>', ' '); }
        catch (ModelUnavailableException) { return said; }
        if (english.StartsWith("unclear", StringComparison.OrdinalIgnoreCase)) return "";
        if (english.Length is 0 or > 300) return said;
        if (english[0] == '?' || english.EndsWith('?'))
        {
            Questions.Enqueue(Text.Normalized(words));
            while (Questions.Count > 20) Questions.TryDequeue(out _);
            return said;
        }
        // Nobody asked for typing when everything that was said is to be typed, or when it is the text of the example.
        if (Typed().Match(english) is { Success: true } typed && OnlyLetters(typed.Groups[1].Value) is var text && (text == OnlyLetters(words) || text == "ichkommespäter" && !OnlyLetters(words).Contains(text) || IsAll(typed.Groups[1].Value))) return "";
        return Hindi.Remember(english.TrimEnd('.'), said);

        // The same from the first word to the last, in other letters.
        bool IsAll(string text)
        {
            var (all, part) = (Text.Words(Romanized.Of(words)), Text.Words(text));
            return all.Count > 1 && part.Count > 1 && Alike(all[0], part[0]) && Alike(all[^1], part[^1]);
        }
        static bool Alike(string a, string b) => Voice.WakeName.Sound(a) is { Length: > 1 } x && Voice.WakeName.Sound(b) is { Length: > 1 } y && x[..2] == y[..2];
        static string OnlyLetters(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    }

    [GeneratedRegex("^(?:type|write) [\"\u201C](.+)[\"\u201D]\\.?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Typed();
}
