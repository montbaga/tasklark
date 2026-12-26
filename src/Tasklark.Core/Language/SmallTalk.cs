using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Thank you", "who are you", "what can you do": said to Tasklark itself, and nothing to look for on the screen.</summary>
public static partial class SmallTalk
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?:(?:ok(?:ay)?|great|good|nice|perfect|wow|yes)[\s,.!]+)*(?:thanks?(?: you)?(?: (?:so|very) much| a lot| taski| buddy)*|good job|well done|great(?: job| work)?|nice(?: job| work| one)?|perfect|awesome|excellent|you are (?:great|good|awesome|the best))$", Plain)]
    private static partial Regex Thanks();
    [GeneratedRegex(@"^(?:hi|hello|hey|namaste|good (?:morning|afternoon|evening)|hi there|hello there)$", Plain)]
    private static partial Regex Greets();
    [GeneratedRegex(@"^(?:how are you(?: doing)?(?: today)?|how(?:'s| is) it going|are you (?:there|ok(?:ay)?|ready|listening|awake)|can you hear me|do you hear me)$", Plain)]
    private static partial Regex AsksHow();
    [GeneratedRegex(@"^(?:who (?:are|r) you|what(?:'s| is) your name|what are you|tell me (?:about yourself|your name)|introduce yourself|who (?:made|built|created) you)$", Plain)]
    private static partial Regex AsksWho();
    [GeneratedRegex(@"^(?:what (?:(?:all )?can (?:you|i) (?:do|say|ask)(?: for me| here| you)?|do you do|are your (?:commands|features)|else can you do)|help(?: me)?|how do(?: i|es this) (?:use (?:you|this)|work)|how can you help(?: me)?|show me (?:the |your |all )?commands|list (?:of )?commands)$", Plain)]
    private static partial Regex AsksWhat();

    /// <summary>A short answer; null for everything that asks for something.</summary>
    /// <param name="name">What the person calls Tasklark.</param>
    public static string? Answer(string request, string name)
    {
        var said = Phrase.Tidy(request);
        if (Thanks().IsMatch(said)) return "You are welcome.";
        if (Greets().IsMatch(said)) return "Hello. What shall I do?";
        if (AsksHow().IsMatch(said)) return "I am here. What shall I do?";
        if (AsksWho().IsMatch(said)) return $"I am {name}. I work this PC by your voice.";
        return AsksWhat().IsMatch(said) ? "I open apps and pages, search, play videos, type, click, and make folders. Try \u201Copen YouTube\u201D, \u201Cplay some music\u201D or \u201Cclose all tabs\u201D." : null;
    }
}
