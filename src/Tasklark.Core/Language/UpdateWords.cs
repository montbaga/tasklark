using System.Text.RegularExpressions;
using Tasklark.Voice;

namespace Tasklark;

public enum UpdateAsk
{
    /// <summary>"Which version are you?"</summary>
    Which,
    /// <summary>"Is there a new version of you?"</summary>
    Look,
    /// <summary>"Update yourself."</summary>
    Update,
}

/// <summary>
/// What is said about Tasklark's own version. It has to be named, as "yourself" or by its name: "check for updates" is
/// about Windows, and "download the latest version" about the page in front.
/// </summary>
public static partial class UpdateWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string New = "(?:new|newer|newest|latest|recent)", Any = "(?:any |a |an |the )?", Who = "(?<who>[^,.?!]{2,30}?)";

    [GeneratedRegex($"^(?:update|upgrade) {Who}(?: now| to {Any}{New} version)*$|^(?:get|install|download) {Any}{New} version of {Who}$|^(?:get|install|download) your (?:{New} )?(?:version|updates?)$", Plain)]
    private static partial Regex Update();
    [GeneratedRegex($"^(?:is|are) there {Any}(?:{New} versions?|(?:{New} )?updates?) (?:of|for) {Who}$|^(?:do you have|have you got) {Any}(?:{New} versions?|(?:{New} )?updates?)$|^are you (?:still )?up to date$|^is {Who} (?:still )?up to date$|^(?:check|look|search) (?:for|if there (?:is|are)) {Any}(?:{New} versions?|(?:{New} )?updates?) (?:of|for) {Who}$|^check {Who} for updates$", Plain)]
    private static partial Regex Look();
    [GeneratedRegex($"^(?:what|which) version (?:are you(?: on)?|do you have|is {Who}|of {Who} (?:is (?:this|it|installed)|do i have|am i (?:on|using)))$|^(?:(?:what is|what s|what's|whats|tell me|show me) )?your version(?: number)?$", Plain)]
    private static partial Regex Which();

    [GeneratedRegex(@"^(?:(?:please|now|okay|ok|can you|could you|would you|will you|i want you to|go and|go)\b,? )+|,? (?:please|for me|right now)$", Plain)]
    private static partial Regex Polite();

    /// <summary>Null when it is about something else.</summary>
    public static UpdateAsk? Asked(string request, WakeName name)
    {
        var said = Polite().Replace(Phrase.Tidy(request), "");
        return Fits(Update()) ? UpdateAsk.Update : Fits(Look()) ? UpdateAsk.Look : Fits(Which()) ? UpdateAsk.Which : null;

        bool Fits(Regex form) => form.Match(said) is { Success: true } match && (!match.Groups["who"].Success || IsSelf(match.Groups["who"].Value, name));
    }

    private static bool IsSelf(string who, WakeName name) =>
        Text.Normalized(who) is "you" or "yourself" or "your self" or "tasklark" or "task lark" or "tasklark app" || name.After(who) is "";
}
