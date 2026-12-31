using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Move Chrome to the left and Notepad to the right", "maximize Chrome", "close Notepad and Calculator": windows by the name of their app.</summary>
public static partial class WindowWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string To = @"(?:to|on|at|in|onto|into)\s+(?:the\s+|my\s+)?";
    private const string Side = @"(?:hand\s+)?(?:\s*(?:side|half|part))?(?:\s+of\s+(?:the|my)\s+screen)?";

    [GeneratedRegex(@"^(?:move|put|snap|place|dock|send|open|show|set|bring)\s+(?<a>.+?)(?:\s+window)?\s+" + To + @"(?<left>left|right|top|bottom)\b\s*" + Side + @"(?:\s*,?\s+and\s+|\s*,\s*)(?:(?:move|put|snap|place|dock|send|open|show)\s+)?(?<b>.+?)(?:\s+window)?\s+" + To + @"(?<right>left|right|top|bottom)\b\s*" + Side + "$", Plain)]
    private static partial Regex Two();
    [GeneratedRegex(@"^(?:move|put|snap|place|dock|send|open|show|set)\s+(?<a>.+?)(?:\s+window)?\s+" + To + @"(?<left>left|right|top|bottom)\b\s*" + Side + "$", Plain)]
    private static partial Regex One();
    [GeneratedRegex(@"^(?:open|put|place|show|arrange|snap|set|have|move)\s+(?<a>.+?)\s+(?:and|with|,)\s+(?<b>.+?)\s+(?:side\s+by\s+side|next\s+to\s+each\s+other|beside\s+each\s+other)$", Plain)]
    private static partial Regex Beside();
    [GeneratedRegex(@"^(?:(?<max>maximi[sz]e)|(?<min>minimi[sz]e|hide)|(?<back>restore|unmaximi[sz]e))\s+(?:the\s+|my\s+)?(?<a>.+?)(?:\s+(?:window|app))?$|^make\s+(?:the\s+|my\s+)?(?<a>.+?)(?:\s+window)?\s+(?<max>full\s?screen|fill\s+the\s+screen|full\s+size)$", Plain)]
    private static partial Regex Sized();
    [GeneratedRegex(@"^(?:(?:minimi[sz]e|hide)\s+(?:all|everything|all\s+(?:the\s+|my\s+|open\s+)*(?:windows?|apps?|programs?))|(?:show|go(?:\s+back)?\s+to|take\s+me\s+to|open|see)\s+(?:me\s+)?(?:the\s+|my\s+)?(?:desktop|home\s+screen|main\s+screen))$", Plain)]
    private static partial Regex Desktop();
    [GeneratedRegex(@"^(?:take|make|capture|grab)\s+(?:me\s+)?(?:(?:a|the|another)\s+)?(?:screen\s?shot|screen\s+capture|picture\s+of\s+(?:the|my)\s+screen)(?:\s+of\s+(?:the|my)\s+(?:whole\s+)?screen)?(?:\s+and\s+save\s+it)?$", Plain)]
    private static partial Regex Screenshot();
    [GeneratedRegex(@"^(?:(?:switch|change|swap)(?:\s+(?:the|my))?\s+(?:windows?|apps?|programs?)|(?:(?:go|switch|change|move|take\s+me)(?:\s+back)?\s+to\s+|show(?:\s+me)?\s+|back\s+to\s+)?(?:the\s+|my\s+)?(?:next|other|previous|last)\s+(?:window|app|program)|alt[\s+-]*tab)$", Plain)]
    private static partial Regex Turns();
    [GeneratedRegex(@"^(?:close|quit|exit)\s+(?<all>.+)$", Plain)]
    private static partial Regex Closes();
    [GeneratedRegex(@"\b(?:it|this|that|these|those|them|all|everything|every|other|others|window|windows|tabs?|pages?|current|both|image|picture|text|file|folder|menu|ribbon|video|movie|clip|song|film|player)\b", Plain)]
    private static partial Regex NoName();
    /// <summary>These are called like a part of a window, and are apps: "File Explorer", "the text editor".</summary>
    [GeneratedRegex(@"\b(?:(?:file|windows)\s+explorer|(?:text|image|picture|video|movie|film|file)\s+(?:editor|player|viewer|reader|manager)|windows\s+(?:media\s+player|terminal|security))\b", Plain)]
    private static partial Regex AppNames();
    private static bool IsNoName(string said) => NoName().IsMatch(AppNames().Replace(said, "app"));

    /// <summary>The apps by name; whether there are such is up to whoever knows what is installed.</summary>
    public static IReadOnlyList<Command>? Parse(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!');
        if (Desktop().IsMatch(said)) return [new Command.Press(new KeyCombo(false, false, false, true, "m"))];
        if (Turns().IsMatch(said)) return [new Command.OtherWindow()];
        // Windows itself saves it, in Pictures under Screenshots.
        if (Screenshot().IsMatch(said)) return [new Command.Press(new KeyCombo(false, false, false, true, "printscreen"))];
        if (Two().Match(said) is { Success: true } two) return Named(two, "a", "b") ? [Open(two, "a"), At(two, "left"), Open(two, "b"), At(two, "right")] : null;
        if (Beside().Match(said) is { Success: true } both) return Named(both, "a", "b") ? [Open(both, "a"), new Command.Place(WindowPlace.LeftHalf), Open(both, "b"), new Command.Place(WindowPlace.RightHalf)] : null;
        if (One().Match(said) is { Success: true } one) return Named(one, "a") ? [Open(one, "a"), At(one, "left")] : null;
        if (Sized().Match(said) is { Success: true } sized)
            return Named(sized, "a") ? [Open(sized, "a"), new Command.Place(sized.Groups["max"].Success ? WindowPlace.Maximize : sized.Groups["min"].Success ? WindowPlace.Minimize : WindowPlace.Restore)] : null;
        if (Closes().Match(said) is not { Success: true } closes || IsNoName(closes.Groups["all"].Value)) return null;
        var names = Regex.Split(closes.Groups["all"].Value, @"\s*,\s*(?:and\s+)?|\s+and\s+", Plain).Select(n => Regex.Replace(n.Trim(), @"^(?:the|my|close)\s+|\s+app$", "", Plain)).Where(n => n.Length > 0).ToList();
        // "Close Edge and open YouTube" is no app called "open YouTube".
        return names.Count is > 1 and < 8 && !names.Any(n => Text.Words(n) is [var first, _, ..] && Lexicon.IsVerb(first)) ? [.. names.Select(n => new Command.Quit(n))] : null;
    }

    private static bool Named(Match match, params string[] groups) => groups.All(g => match.Groups[g].Value.Trim().Length is > 1 and < 40 && !Regex.IsMatch(match.Groups[g].Value.Trim(), "^(?:the|my|an?|its?)$", Plain) && !IsNoName(match.Groups[g].Value));
    /// <summary>An app, or a page such as YouTube.</summary>
    private static Command Open(Match match, string group)
    {
        var name = Regex.Replace(match.Groups[group].Value.Trim(), @"^(?:the|my)\s+|\s+app$", "", Plain);
        return Urls.ParseOpen("open " + name) is { } page ? page : new Command.Open([name]);
    }

    private static Command At(Match match, string group) => new Command.Place(match.Groups[group].Value.ToLowerInvariant() switch { "left" => WindowPlace.LeftHalf, "right" => WindowPlace.RightHalf, "top" => WindowPlace.TopHalf, _ => WindowPlace.BottomHalf });
}
