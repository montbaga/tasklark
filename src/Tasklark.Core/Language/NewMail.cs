using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// "Compose a message on Gmail", "write a new email to john at gmail dot com": an empty mail to write in, and nothing of what is in it.
/// `Place` is what was said to write it in, `To` the address, and `IsSure` whether it can be nothing but a mail: people also write messages in a chat.
/// </summary>
public sealed record NewMail(string? Place, string? To, bool IsSure)
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Where = @"(?:,? (?:on|in|at|with|using|via|from|through|inside) (?:my |the )?(?<place>g[\s-]?mail|google mail|outlook|(?:e-?)?mail))";
    private static readonly Regex Asked = new(
        $@"^(?:(?<verb>compose|draft|write|start|create|make|begin|open|send|new)(?: me| up)?(?: (?:an?|the|my|another|one))?(?: (?:new|blank|empty|fresh))?(?: (?<by>g[\s-]?mail))? (?<what>e-?mail|mail|message){Where}?(?: to (?<to>.+?))?{Where}?|compose{Where}?)$", Plain);

    public const string Gmail = "https://mail.google.com/mail/";

    public static NewMail? In(string clause)
    {
        if (Asked.Match(Phrasing.WithoutEnding(clause.Trim().TrimEnd('.', '!'))) is not { Success: true } said) return null;
        var place = said.Groups["place"].Success ? said.Groups["place"].Value : said.Groups["by"].Success ? "gmail" : null;
        if (place is not null) place = place.StartsWith('g') || place.StartsWith('G') ? "gmail" : place.Equals("outlook", StringComparison.OrdinalIgnoreCase) ? "outlook" : null;
        string? to = null;
        // "To Anna": who that is, only the app itself knows.
        if (said.Groups["to"].Success && (to = Spoken.Address(said.Groups["to"].Value, isForMail: true)) is null) return null;
        var verb = said.Groups["verb"].Value.ToLowerInvariant();
        // "Open the mail" is one that is there already, and "send the message" one that is written.
        if (verb is "open" or "send" && to is null && (verb == "open" ? !Regex.IsMatch(clause, @"\b(?:new|blank|empty|fresh)\b", Plain) : place is null || Regex.IsMatch(clause, @"\b(?:the|my) (?:e-?mail|mail|message)\b", Plain))) return null;
        var isMessage = said.Groups["what"].Value.Equals("message", StringComparison.OrdinalIgnoreCase);
        return new(place, to, place is not null || to is not null || said.Groups["what"].Success && (!isMessage || verb is "compose" or "draft"));
    }

    /// <summary>Gmail's own page for a new mail.</summary>
    public string AtGmail => $"{Gmail}?view=cm&fs=1{(To is null ? "" : "&to=" + Uri.EscapeDataString(To))}";
}
