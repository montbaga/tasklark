using System.Text;

namespace Tasklark;

/// <summary>Word handling shared by the rules. Everything is compared in lower case.</summary>
public static class Text
{
    /// <summary>"Don't Save" is "don", "t", "save".</summary>
    public static List<string> Words(string? text)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text)) return result;
        var word = new StringBuilder();
        foreach (var c in text)
        {
            // The vowels of Hindi are signs on the letter before.
            if (char.IsLetterOrDigit(c) || (word.Length > 0 && c is >= '\u0900' and <= '\u0963')) word.Append(char.ToLowerInvariant(c));
            else if (word.Length > 0) { result.Add(word.ToString()); word.Clear(); }
        }
        if (word.Length > 0) result.Add(word.ToString());
        return result;
    }

    public static string Normalized(string? text) => string.Join(' ', Words(text));

    /// <summary>True when the words of `phrase` stand in `text` in a row.</summary>
    public static bool HasPhrase(string? text, string phrase) =>
        (" " + Normalized(text) + " ").Contains(" " + Normalized(phrase) + " ", StringComparison.Ordinal);

    /// <summary>"receipts" and "receipt", "reminder" and "reminders".</summary>
    public static bool SameWord(string a, string b) =>
        a == b || (Math.Min(a.Length, b.Length) >= 4 && (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal)));

    /// <summary>The first thing in quotation marks, straight or curly.</summary>
    public static string? Quoted(string text)
    {
        foreach (var (open, close) in new[] { ('"', '"'), ('\u201C', '\u201D') })
        {
            var start = text.IndexOf(open);
            if (start < 0) continue;
            var end = text.IndexOf(close, start + 1);
            if (end > start + 1) return text[(start + 1)..end];
        }
        return null;
    }

    public static string Unquoted(string text) => text.Trim('"', '\u201C', '\u201D', '\'', ' ');

    /// <summary>As it stands at the beginning of a sentence.</summary>
    public static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>One line, no longer than `limit`, and nothing a model takes for the end of a turn.</summary>
    public static string OneLine(string? text, int limit)
    {
        var line = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Replace('<', '(').Replace('>', ')').Replace('|', '/');
        return line.Length > limit ? line[..limit] + "\u2026" : line;
    }

    /// <summary>Order 1001 is not order 2002, however much alike the rest is.</summary>
    public static bool SameDigits(string a, string b) => a.Where(char.IsDigit).SequenceEqual(b.Where(char.IsDigit));

    /// <summary>Edit distance, for names that were heard or typed almost right.</summary>
    public static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                corner = above;
            }
        }
        return row[b.Length];
    }
}
