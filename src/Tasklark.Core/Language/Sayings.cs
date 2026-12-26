using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>Other ways to say what a button or a rule has a plain word for: "rub out", "put it in the archive", "this mail is spam".</summary>
public static class Sayings
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Into = @"\s+(?:in|into|to)\s+(?:the\s+|my\s+)?";

    private static readonly (Regex Said, string Means)[] All =
    [
        (new($@"^(?:move|put|throw|drop|send|chuck|toss)\s+(?<what>.+?)(?:\s+away)?{Into}(?:trash(?:\s+can)?|bin|recycle\s+bin|rubbish(?:\s+bin)?|garbage)$", Plain), "delete ${what}"),
        (new($@"^(?:move|put|send|file)\s+(?<what>.+?)(?:\s+away)?{Into}archives?$", Plain), "archive ${what}"),
        (new($@"^(?:move|put|send)\s+(?<what>.+?){Into}(?:spam|junk)(?:\s+folder)?$", Plain), "report ${what} as spam"),
        (new(@"^(?:get\s+rid\s+of|rub\s+out|throw\s+(?:away|out)|trash|bin|ditch|dump|scrap|backspace)\s+(?<what>.+)$", Plain), "delete ${what}"),
        (new(@"^throw\s+(?<what>.+?)\s+(?:away|out)$", Plain), "delete ${what}"),
        (new(@"^(?<what>(?:this|that|the)(?:\s+(?:e-?mail|mail|message|one))?|it)(?:'s|\s+is)\s+(?:just\s+)?(?:spam|junk)$", Plain), "report ${what} as spam"),
        (new(@"^(?:reply|respond|answer|write\s+back)(?:\s+to)?\s+(?:everyone|everybody|all(?:\s+of\s+them)?|the\s+whole\s+group)$", Plain), "reply all"),
        (new(@"^(?:write\s+back|respond|answer)(?:\s+to)?\s+(?<what>(?:this|that|the)\s+(?:e-?mail|mail|message))$", Plain), "reply to ${what}"),
    ];

    /// <summary>The clause in the plain word, or as it was.</summary>
    public static string InPlainWords(string clause)
    {
        foreach (var (said, means) in All)
            if (said.IsMatch(clause)) return said.Replace(clause, means);
        return clause;
    }

    private static readonly Regex Remark = new(@"^(?<what>(?:the|that|this|my)\s+(?:\S+\s+){0,2}?\S+)(?:'s|\s+is|\s+was)\s+(?:(?:all|just|totally|completely|spelled|typed|written|not)\s+)*(?:wrong(?:ly)?|right|correct|incorrect|misspelled|old|outdated|no\s+good|a\s+(?:mistake|typo))$", Plain);
    private static readonly Regex It = new(@"\b(?:it|that(?:\s+one)?|this(?:\s+one)?)\b", Plain);

    /// <summary>"That email is wrong, delete it": the first part only says what the second is about.</summary>
    public static List<string> WithoutRemarks(List<string> clauses)
    {
        for (var i = 0; i + 1 < clauses.Count; i++)
        {
            if (Remark.Match(clauses[i]) is not { Success: true } remark || !It.IsMatch(clauses[i + 1])) continue;
            var what = Regex.Replace(remark.Groups["what"].Value, @"^\S+", "the");
            clauses[i + 1] = It.Replace(clauses[i + 1], what, 1);
            clauses.RemoveAt(i--);
        }
        return clauses;
    }
}
