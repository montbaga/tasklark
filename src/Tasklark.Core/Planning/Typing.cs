namespace Tasklark;

/// <summary>Whether a field shows what was typed into it.</summary>
public static class Typing
{
    /// <summary>
    /// True when about as many letters arrived as were typed, but others. An app that corrects a word, adds a
    /// bracket or shows nothing of its text is not taken for one that garbles.
    /// </summary>
    public static bool IsGarbled(string typed, string before, string now)
    {
        string wanted = Letters(typed), old = Letters(before), seen = Letters(now);
        if (wanted.Length < 4 || seen.Contains(wanted, StringComparison.Ordinal)) return false;
        var start = 0;
        while (start < old.Length && start < seen.Length && old[start] == seen[start]) start++;
        var end = 0;
        while (end < old.Length - start && end < seen.Length - start && old[^(end + 1)] == seen[^(end + 1)]) end++;
        var arrived = seen[start..^end];
        if (arrived.Length < wanted.Length / 2 || arrived.Length > wanted.Length * 2) return false;
        return InCommon(Head(wanted), Head(arrived)) < 0.8 * Math.Min(wanted.Length, 1000);

        static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
        static string Head(string text) => text.Length > 1000 ? text[..1000] : text;
    }

    /// <summary>How many letters two texts share in the same order.</summary>
    private static int InCommon(string a, string b)
    {
        var row = new int[b.Length + 1];
        foreach (var letter in a)
        {
            var corner = 0;
            for (var i = 1; i <= b.Length; i++)
            {
                var above = row[i];
                row[i] = letter == b[i - 1] ? corner + 1 : Math.Max(row[i], row[i - 1]);
                corner = above;
            }
        }
        return row[^1];
    }
}
