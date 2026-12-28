using System.Text.RegularExpressions;

namespace Tasklark.Voice;

/// <summary>
/// What becomes of a sentence that the quick recognizers made nothing of: Whisper hears it once more, in the language the
/// person has chosen, and the small model puts it into English.
/// </summary>
public sealed class SecondEar(SecondEar.Hear hear, IModel model, string language)
{
    /// <summary>`window`: over how many seconds it looks, up to 30. More takes longer, and mishears less.</summary>
    public delegate Task<string> Hear(float[] samples, string language, int window, Func<bool> isWanted);

    internal const int Quick = 10, Again = 16, Careful = 30;

    public const string HindiCode = "hi";
    /// <summary>In these a quick look gets every second word wrong: they get the long one at once.</summary>
    private static readonly string[] Patient = ["ta", "te", "kn", "ml", "bn", "as", "mr", "gu", "pa", "ne", "si"];
    /// <summary>How far a first word may be from the name, in sounds: "Bitu" for "Mithu", but not "Git".</summary>
    private const double Perhaps = 1, Called = 1.5;
    private static readonly Regex TakesAway = new(@"^(?:close|quit|exit|delete|remove|shut|send|clear|empty|end|kill|restart|turn off)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Whether it is worth asking: neither a command that is understood already, nor plain English.</summary>
    public bool Wants(string first, WakeName name, AppIndex apps)
    {
        var rest = name.After(first) ?? first;
        // Only the name was said, or nothing that could be heard.
        if (rest.Length == 0 || IsKnown(rest, apps)) return false;
        // "Delete email": every word is one, and it says what to do.
        if (Grammar.Parse(rest) is null && SpeechGate.IsCommand(rest) && Share(rest) == 1) return false;
        // Names are in no list of words.
        if (Job.Read(rest).Chat is not null) return false;
        if (!IsEnglish(rest)) return true;
        // "Me to CH", "It took best in sakmach": another language can sound like English that nobody says.
        return language != HindiCode && !SpeechGate.IsCommand(rest) && !Job.IsQuestion(rest) && Share(rest) < 1;
    }

    /// <summary>In another language the name comes out a little different too: "Itu", "Nitu". Whether it was called, both ears decide.</summary>
    public bool MayBeCalled(string first, WakeName name) => language != HindiCode && EndOfName(first, name, Perhaps) > 0;

    /// <summary>"Look for flights to Lisbon": a word in four may be a name, or a rare one.</summary>
    internal static bool IsEnglish(string text) => Text.Words(text) is { Count: >= 3 } words && Share(text) is var share && (share >= 0.7 || share >= 0.6 && Lexicon.English.Verbs.Contains(words[0])) || Text.Words(text).Count == 2 && Share(text) == 1;

    private static double Share(string text) => Text.Words(text) is { Count: > 0 } words ? words.Count(w => Common.Value.Contains(w) || Hindi.IsEnglishWord(w) || w.All(char.IsAsciiDigit)) / (double)words.Count : 0;

    private static readonly Lazy<HashSet<string>> Common = new(() =>
    {
        using var file = new StreamReader(typeof(SecondEar).Assembly.GetManifestResourceStream("Tasklark.lexicon.common.txt")!);
        return [.. file.ReadToEnd().Split('\n').Where(l => !l.StartsWith('#')).SelectMany(Text.Words)];
    });

    /// <summary>A command whose every word is known, down to the app or site it opens: "open Duk" is none.</summary>
    internal static bool IsKnown(string text, AppIndex apps)
    {
        if (SpeechGate.Answer(text) is not null || SpeechGate.IsStop(text) || SpeechGate.IsGoodbye(text) || BigWork.Named(text) is not null || Arithmetic.Keys(text) is not null) return true;
        return Grammar.Parse(text) is { Count: > 0 } all && all.All(c => c switch
        {
            Command.Open open => open.Names.All(n => apps.Named(n) is not null || Urls.HomeOf(n) is not null),
            Command.Quit { Name.Length: > 0 } quit => apps.Named(quit.Name) is not null,
            _ => true,
        });
    }

    /// <summary>The sentence as it is to be taken; null when the first one stays.</summary>
    public async Task<string?> HearAsync(float[] samples, string first, WakeName name, AppIndex apps, Func<bool> hasTabs, Func<bool> isWanted, CancellationToken ct = default)
    {
        var isCalled = name.After(first) is not null;
        if (language == HindiCode)
        {
            var chosen = Hindi.Choose("", await hear(samples, language, Quick, isWanted), name, apps, hasTabs);
            var command = name.After(chosen) ?? chosen;
            if (command.Length == 0 || !IsKnown(command, apps)) return null;
            return isCalled && name.After(chosen) is null ? $"{name.Name}, {command}" : chosen;
        }
        var isPerhaps = !isCalled && MayBeCalled(first, name);
        var call = name.Name + ", ";
        string? before = null;
        // A long sentence helps itself.
        var isShort = samples.Length < VoiceInput.Rate * 8;
        var isPatient = Patient.Contains(language);
        for (var window = isPatient ? Careful : Quick; window > 0;)
        {
            var heard = await hear(samples, language, window, isWanted);
            if (!isWanted()) return null;
            var isIn = heard.Length > 0 && Foreign.IsIn(heard, language);
            var end = isIn ? EndOfName(heard, name, isCalled ? Called : isPerhaps ? Perhaps : 0.5) : 0;
            var rest = heard[end..].Trim(' ', ',', '.', '!', '\u3001', '\uFF0C', '\u060C', '\u3002', '\u06D4', '\u0964');
            var english = !isIn || rest.Count(char.IsLetter) < 2 ? "" : IsKnown(rest, apps) ? rest : await Foreign.InEnglishAsync(rest, Foreign.NameOf(language), name.Name, model, ct);
            if (english.Length > 0)
            {
                var (isKnown, takesAway, meaning) = (IsKnown(english, apps) || Foreign.IsQuestion(english), TakesAway.IsMatch(english), Meaning(english));
                // What was only half heard must not close anything: twice the same, or it is asked for again.
                // After the long look the shorter one can only agree.
                var isSure = meaning == before || !takesAway && !(isPatient && window == Again);
                if (isKnown && isSure || !isShort || window == Careful && isSure)
                    // A word like the name, and no command that is known: somebody talks to somebody else.
                    return isPerhaps && !isKnown ? null : (isCalled || end > 0 ? call : "") + english;
                before = meaning;
                window = window == Quick && isKnown || window == Careful && isPatient ? Again : window == Careful || isPatient ? 0 : Careful;
            }
            else window = isShort && window != Careful && !isPatient ? Careful : 0;
        }
        // It was called, and no word could be made out: "Yes?" is better than a guess.
        return isCalled ? name.Name : null;
    }

    private static string Meaning(string english) => Grammar.Parse(english) is { } all ? string.Join(';', all) : Text.Normalized(english);

    /// <summary>Where the name ends that the sentence starts with, in whatever letters it was written; 0 without one.</summary>
    internal static int EndOfName(string heard, WakeName name, double limit)
    {
        var sound = WakeName.Sound(name.Name);
        var (best, end) = (double.MaxValue, 0);
        var start = heard.TakeWhile(c => !char.IsLetter(c)).Count();
        for (var i = start + 1; i <= Math.Min(heard.Length, start + name.Name.Length * 2 + 4); i++)
        {
            // Some languages have no spaces.
            if (i < heard.Length && char.IsLetterOrDigit(heard[i]) && !HasNoSpaces(heard[i - 1]) || i < heard.Length && char.GetUnicodeCategory(heard[i]) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark) continue;
            var latin = Romanized.Of(heard[start..i]);
            // Arabic letters leave most vowels out, and write "u" as "w".
            if (heard[start] is >= '\u0600' and <= '\u077F') latin = latin.Replace('w', 'u').Replace('y', 'i');
            var now = WakeName.Sound(latin);
            if (Hellos.FirstOrDefault(h => now.Length > h.Length && now.StartsWith(h, StringComparison.Ordinal) && !sound.StartsWith(h, StringComparison.Ordinal)) is { } hello && WakeName.Distance(sound, now[hello.Length..]) < WakeName.Distance(sound, now)) now = now[hello.Length..];
            var off = WakeName.Distance(sound, now);
            if (off < best) (best, end) = (off, i);
        }
        return best <= limit ? end : 0;
    }

    /// <summary>"Hey" in other letters.</summary>
    private static readonly string[] Hellos = ["hei", "hai", "ei", "ej", "ai", "he"];

    private static bool HasNoSpaces(char c) => c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u9FFF' or >= '\u0E00' and <= '\u0EFF' or >= '\u1000' and <= '\u109F' or >= '\u1780' and <= '\u17FF';
}
