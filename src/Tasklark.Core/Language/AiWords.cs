using System.Text.RegularExpressions;
using Tasklark.Agents;

namespace Tasklark;

public abstract record AiAsk
{
    /// <summary>"Which AI do you use?"</summary>
    public sealed record Which : AiAsk;
    /// <summary>"Use Gemini for big jobs."</summary>
    public sealed record Use(AiMaker Maker) : AiAsk;
    /// <summary>"Connect Grok", "disconnect Gemini": the page is opened there, since both need a key or a second look.</summary>
    public sealed record Show(AiMaker? Maker) : AiAsk;
}

/// <summary>
/// What is said about the AI that does the big jobs. "Switch to Gemini" alone is none of it: there may well be a tab
/// of that name, and "open ChatGPT" is a page.
/// </summary>
public static class AiWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The names of all that can be asked for by name, the longest first.</summary>
    internal static readonly string Names = string.Join('|', AiCatalog.All.Where(m => m.Id != AiCatalog.Other).SelectMany(m => m.AlsoCalled.Append(m.Name)).Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderByDescending(n => n.Length).Select(n => Regex.Escape(n).Replace(@"\ ", @"[\s-]+")));

    private const string Jobs = @"(?:(?:the|my|your|all)\s+)*(?:big|long|large)\s+(?:jobs?|tasks?)";
    private static readonly Regex Uses = new($@"^(?:use|take)\s+(?<who>{Names})(?:\s+(?:for\s+(?:{Jobs}|everything|all|it\s+all)|from\s+now\s+on|as\s+(?:the|my|your)\s+ai|now|instead))*$|^(?:switch|change|go)\s+(?:over\s+)?to\s+(?<who>{Names})\s+(?:for\s+(?:{Jobs}|everything)|as\s+(?:the|my|your)\s+ai)$|^(?:switch|change|set)\s+(?:(?:the|my|your)\s+)?(?:ai|a\.\s?i\.?|ai\s+model|{Jobs})\s+to\s+(?<who>{Names})$", Plain);
    private static readonly Regex Asks = new(@"^(?:which|what)\s+(?:ai|a\.\s?i\.?|ai\s+model)\s+(?:are\s+you(?:\s+using)?|do\s+you\s+(?:use|have)|is\s+(?:it|this|on|in\s+use|connected)|does\s+(?:the|my)\s+big\s+jobs)$|^who\s+does\s+(?:the|my|your)\s+big\s+jobs$", Plain);
    private static readonly Regex Shows = new($@"^(?:(?:dis)?connect|set\s+up|add)\s+(?:(?:to|from|with)\s+)?(?:(?<who>{Names})|(?:an?|another|a\s+new|my)\s+(?:other\s+)?ai)$|^(?:open|show(?:\s+me)?|go\s+to)\s+(?:the\s+|your\s+)?(?:ai|big\s+jobs?)\s+settings$", Plain);
    private static readonly Regex Polite = new(@"^(?:(?:please|now|okay|ok|can you|could you|will you|i want you to)\b,?\s+)+|,?\s+(?:please|for me)$", Plain);

    /// <summary>Null when it is about something else.</summary>
    public static AiAsk? Asked(string request)
    {
        var said = Polite.Replace(request.Trim().TrimEnd('.', '!', '?').Trim(), "");
        if (Asks.IsMatch(said)) return new AiAsk.Which();
        if (Uses.Match(said) is { Success: true } uses && AiCatalog.Called(uses.Groups["who"].Value) is { } maker) return new AiAsk.Use(maker);
        return Shows.Match(said) is { Success: true } shows ? new AiAsk.Show(AiCatalog.Called(shows.Groups["who"].Value)) : null;
    }
}
