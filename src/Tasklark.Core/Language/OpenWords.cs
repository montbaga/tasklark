using System.Text.RegularExpressions;

namespace Tasklark;

public enum OpenThing { Tabs, Windows, Programs }

/// <summary>"How many tabs are open?", "which programs are running?": Windows knows it, so no model has to read and count.</summary>
public static class OpenWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Browser = "(?:google )?chrome|(?:microsoft )?edge|firefox|brave|opera|vivaldi|browser";

    private static readonly Regex Asks = new($"^(?:(?:(?:can|could) you )?(?:tell|show) me |say )?(?:(?<count>how many|count|the number of)|which|what(?: are)?|list)(?: (?:all|of|the|my|these|those|open|opened|running|different|{Browser}))* "
        + $"(?<what>tabs?|windows|programs?|apps|applications)(?: (?:are|is|do|does|did|have|has|there|i|we|you|it|open|opened|running|now|right|currently|in total|total|altogether|in|on|here|at the moment|the|this|my|window|screen|computer|pc|got|{Browser}))*$", Plain);
    private static readonly Regex Named = new($@"\b(?:{Browser})\b", Plain);
    private static readonly Regex AreOpen = new(@"\b(?:open|opened|running)\b", Plain);

    public static Command.Tell? Parse(string said)
    {
        if (Asks.Match(said.Trim().TrimEnd('.', '!', '?', ' ')) is not { Success: true } asks) return null;
        var (what, counts) = (asks.Groups["what"].Value.ToLowerInvariant(), asks.Groups["count"].Success);
        // "Which tab is this" is about one of them.
        if (what is "tab" or "program" && !counts) return null;
        // "What programs do I have" is about all that are installed.
        if (!what.StartsWith("tab", StringComparison.Ordinal) && !AreOpen.IsMatch(said)) return null;
        return new(what[0] == 't' ? OpenThing.Tabs : what[0] == 'w' ? OpenThing.Windows : OpenThing.Programs, counts)
        {
            Browser = Named.Match(said) is { Success: true } named ? Urls.BrowserNamed(named.Value) ?? "browser" : null,
        };
    }

    /// <summary>"3 tabs are open: YouTube, Instagram and Gmail." Many names are too much for one who only asked how many.</summary>
    public static string Told(Command.Tell asked, IReadOnlyList<string> names)
    {
        var thing = asked.What switch { OpenThing.Tabs => "tab", OpenThing.Windows => "window", _ => "program" };
        if (names.Count == 0) return $"No {thing} is open.";
        var most = asked.Counts ? 5 : 10;
        var said = names.Count == 1 ? $"One {thing} is open" : $"{names.Count} {thing}s are open";
        if (names.Count > most && asked.Counts) return said + ".";
        // Two windows of one program: "Notepad (2)".
        var each = names.GroupBy(n => n).Select(g => Text.OneLine(g.Key, 40) + (g.Count() > 1 ? $" ({g.Count()})" : "")).ToList();
        var left = each.Count - most;
        if (left > 0) each = [.. each.Take(most), $"{left} more"];
        return $"{said}: {(each.Count == 1 ? each[0] : string.Join(", ", each.SkipLast(1)) + " and " + each[^1])}.";
    }
}
