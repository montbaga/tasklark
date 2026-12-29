using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Close all tabs", "close all tabs but this one", "close the YouTube tabs", "close all windows": one command, however many there are.</summary>
public static class CloseWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private const string Things = "tabs?|pages|windows?|apps?|applications?|programs?";
    private static readonly Regex All = new(
        @"^(?:close|shut|quit|exit|kill)\s+(?:down\s+)?(?:(?<other>(?:(?:all|every)\s+(?:of\s+)?)?(?:the\s+|my\s+)?other)|all(?:\s+of)?|every(?:\s+single)?|each(?:\s+of)?)\b(?:\s+(?:the|my|these|those|this|open(?:ed)?|remaining|new|empty|\d+|ten|twenty))*(?<about>(?:\s+(?!(?:" + Things + @")\b)[\w.'-]+){0,3}?)\s+(?<thing>" + Things + @")\b(?<rest>.*)$", Plain);
    /// <summary>"Close the YouTube tabs": more than one, so it needs no "all".</summary>
    private static readonly Regex Several = new(@"^(?:close|shut)\s+(?:the\s+|my\s+)?(?<about>(?!the\b|my\b)[\w.'-]+(?:\s+[\w.'-]+)?)\s+(?<thing>tabs)(?<rest>)$", Plain);
    private static readonly Regex Them = new(@"^(?:close|shut)\s+(?:down\s+)?(?:them(?:\s+all)?|those|all(?:\s+of\s+(?:them|it|this|that|these|those))?|all\s+(?:these|those|this|that)|it\s+all|(?<everything>everything))(?:\s+(?:down|now|open))*(?<rest>\s*,?\s*(?:but|except|apart|other than|besides|excluding|and\s+(?:keep|leave))\b.+)?$", Plain);
    private static readonly Regex But = new(@"^\s*,?\s*(?:but|except(?:\s+for)?|apart\s+from|other\s+than|besides|excluding|and\s+(?:keep|leave))\s+(?:only\s+)?(?:the\s+|my\s+)?(?<what>.+?)(?:\s+(?:tab|window|page|one))?(?:\s+open)?$", Plain);
    private static readonly Regex Where = new(@"^\s*(?:in|on|of|from|inside)\s+(?:the\s+|my\s+)?(?<app>[\w .'-]+?)(?:\s+(?:window|browser|app))?$", Plain);
    private static readonly Regex Fits = new(@"^(?:\s*(?:now|down|please|that\s+are\s+open|which\s+are\s+open|open|at\s+once|together|here|too|also|in\s+one\s+go))*\s*$", Plain);
    private static readonly Regex Here = new(@"^(?:this|current|active|front|this\s+current|present|(?:the\s+)?(?:one\s+)?(?:i\s+am|i'm)\s+(?:on|in))(?:\s+(?:one|tab|window))?$", Plain);
    private static readonly HashSet<string> Browsers = ["browser", "browsers", "internet", "web"];

    public static Command.CloseAll? Parse(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!');
        if (Them.Match(said) is { Success: true } them)
        {
            var most = them.Groups["everything"].Success ? new Command.CloseAll(false) : new(true) { IsThem = true };
            return them.Groups["rest"].Success ? Without(most, them.Groups["rest"].Value) : most;
        }
        if ((All.Match(said) is { Success: true } all ? all : Several.Match(said)) is not { Success: true } match) return null;
        // "Close three tabs" is counted, and so not all of them.
        if (!match.Groups["other"].Success && Text.Words(match.Groups["about"].Value) is [var first, ..] && (char.IsDigit(first[0]) || Lexicon.English.Numbers.ContainsKey(first))) return null;
        var tabs = match.Groups["thing"].Value.ToLowerInvariant() is "tab" or "tabs" or "pages" or "page";
        var (about, rest) = (match.Groups["about"].Value.Trim(), match.Groups["rest"].Value);
        var command = new Command.CloseAll(tabs) { ButThis = match.Groups["other"].Success, About = about.Length == 0 || Browsers.Contains(about.ToLowerInvariant()) ? null : about };
        if (Fits.IsMatch(rest)) return command;
        if (Without(command, rest) is { } without) return without;
        if (But.IsMatch(rest)) return null;
        if (Where.Match(rest) is { Success: true } where && Text.Words(where.Groups["app"].Value).Count <= 3)
            return Browsers.Contains(where.Groups["app"].Value.ToLowerInvariant()) ? command : command with { App = where.Groups["app"].Value };
        return null;
    }

    /// <summary>"… but this one", "… except Chrome".</summary>
    private static Command.CloseAll? Without(Command.CloseAll command, string rest) => But.Match(rest) is not { Success: true } but ? null
        : Here.IsMatch(but.Groups["what"].Value) ? command with { ButThis = true } : but.Groups["what"].Value.ToLowerInvariant() is var kept && Text.Words(kept).Count <= 4 ? command with { Except = kept } : null;
}
