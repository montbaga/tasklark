using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark;

public enum MediaAct { Play, Pause, Next, Previous, To, By, Mute, Unmute, Volume, Louder, FullScreen, LeaveFullScreen }

/// <summary>What people say to a player: "pause", "jump to one minute thirty", "a bit louder".</summary>
public static class MediaWords
{
    private const string Thing = "(?:(?:the |this |that |my )?(?:video|music|song|track|movie|film|clip|podcast|episode|show|player|playback|playhead))";
    private const string It = $"(?:{Thing}|it)";
    private const string Number = @"(?:\d+(?:\.\d+)?|an?|half an?|a few)";
    private const string Unit = "(?:hours?|minutes?|mins?|seconds?|secs?)";
    private const string Span = $@"(?:{Number} {Unit}(?:,? (?:and )?{Number} {Unit})*(?: (?:and )?\d+)?|(?:minute|second) \d+|\d+:\d\d(?::\d\d)?)";

    private static readonly (string Said, MediaAct Act, double Amount)[] Phrases =
    [
        ($"(?:pause|freeze)(?: {It})?|stop {Thing}|stop playing(?: {It})?", MediaAct.Pause, 0),
        ($"(?:play|unpause|resume|continue playing|keep playing|continue|start)(?: playing)? {Thing}(?: again)?|play(?: it)?(?: again)?|unpause(?: it)?|resume|(?:continue|keep) playing", MediaAct.Play, 0),
        ("(?:play |skip to |go to )?(?:the )?next (?:video|song|track|episode)|skip (?:this|the) (?:video|song|track|episode)", MediaAct.Next, 0),
        ("(?:play |go (?:back )?to )?(?:the )?(?:previous|last) (?:video|song|track|episode)", MediaAct.Previous, 0),
        ($"(?:(?:jump|go|skip|seek|start|play)(?: back)? (?:to|from) the (?:start|beginning) of {Thing}|(?:restart|rewind) {Thing}|(?:start|play) {It} (?:from the (?:start|beginning)|over))", MediaAct.To, 0),
        ("rewind(?: a (?:bit|little))?", MediaAct.By, -10), ("fast forward(?: a (?:bit|little))?", MediaAct.By, 10),
        ($"(?:mute|silence)(?: (?:{It}|(?:the )?(?:sound|volume|audio|tab|computer|pc|speakers?)|everything))?|(?:turn|switch) (?:the )?(?:sound|audio) off|(?:turn|switch) off the (?:sound|audio)", MediaAct.Mute, 0),
        ($"unmute(?: (?:{It}|(?:the )?(?:sound|volume|audio|tab|computer|pc|speakers?)|everything))?|(?:turn|switch) (?:the )?(?:sound|audio) (?:back )?on|(?:turn|switch) (?:back )?on the (?:sound|audio)", MediaAct.Unmute, 0),
        ($"(?:(?:go|enter|make|put|show|watch|switch|open)(?: {It})?(?: in| to| into| on)?(?: the)? )?full ?screen(?: mode)?", MediaAct.FullScreen, 0),
        ("(?:leave|exit|close|end|quit|get out of) (?:the )?full ?screen(?: mode)?", MediaAct.LeaveFullScreen, 0),
        ("(?:full|maximum|max) volume|(?:turn|put|set) the (?:volume|sound) (?:to |up )?(?:to )?(?:full|the maximum|maximum|max)", MediaAct.Volume, 100),
    ];

    private static readonly List<(Regex Pattern, MediaAct Act, double Amount)> All = [.. Phrases.Select(p => (Whole(p.Said), p.Act, p.Amount))];

    private static readonly Regex To = Whole($"(?:jump|go|skip|seek|move|set|put|take|start|play|fast forward|rewind)(?: (?:{It}|me))?(?: back| ahead| forward| over)? (?:to|at|from) (?:the )?(?<t>{Span})(?: mark)?(?: (?:of|in|into) {It})?");
    private static readonly Regex Ahead = Whole($"(?:skip|jump|go|move|seek|fast forward)(?: {It})?(?: ahead| forward| on)?(?: by)? (?:the next )?(?<t>{Span})(?: ahead| forward| further| on)?");
    private static readonly Regex Back = Whole($"(?:rewind|(?:skip|jump|go|move|seek)(?: {It})? back|go backwards?)(?: {It})?(?: by)? (?:the last )?(?<t>{Span})|(?:skip|jump|go|move)(?: {It})? (?<t>{Span}) back(?:wards?)?");
    private static readonly Regex Loud = Whole(@"(?:(?:make|turn) (?:it|(?:the )?(?:sound|volume|music|video|song)) (?:up|(?<more>a (?:bit|little|lot)) louder|louder)(?: (?<more>a (?:bit|little|lot)))?|(?:(?<more>a (?:bit|little|lot)) )?louder|(?:volume|sound) up|turn up the (?:volume|sound|music)|(?:raise|increase) the (?:volume|sound))(?: by (?<n>\d+)(?: ?%| percent)?)?");
    private static readonly Regex Quiet = Whole(@"(?:(?:make|turn) (?:it|(?:the )?(?:sound|volume|music|video|song)) (?:down|(?<more>a (?:bit|little|lot)) (?:quieter|softer)|quieter|softer)(?: (?<more>a (?:bit|little|lot)))?|(?:(?<more>a (?:bit|little|lot)) )?(?:quieter|softer)|(?:volume|sound) down|turn down the (?:volume|sound|music)|(?:lower|decrease|reduce) the (?:volume|sound))(?: by (?<n>\d+)(?: ?%| percent)?)?");
    private static readonly Regex Level = Whole(@"(?:(?:set|turn|put|change) )?(?:the )?(?:volume|sound)(?: up| down)?(?: to| at)? (?<n>\d+)(?: ?%| percent)?");

    private static Regex Whole(string said) => new($"^(?:{said})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static Command.Media? Parse(string clause)
    {
        var said = Arithmetic.Digits(Phrase.Tidy(clause).ToLowerInvariant());
        if (said.Length is 0 or > 80) return null;
        foreach (var (pattern, act, amount) in All)
            if (pattern.IsMatch(said)) return new(act, amount);
        if (To.Match(said) is { Success: true } to) return new(MediaAct.To, Seconds(to.Groups["t"].Value));
        if (Back.Match(said) is { Success: true } back) return new(MediaAct.By, -Seconds(back.Groups["t"].Value));
        if (Ahead.Match(said) is { Success: true } ahead) return new(MediaAct.By, Seconds(ahead.Groups["t"].Value));
        if (Loud.Match(said) is { Success: true } loud) return new(MediaAct.Louder, Much(loud));
        if (Quiet.Match(said) is { Success: true } quiet) return new(MediaAct.Louder, -Much(quiet));
        return Level.Match(said) is { Success: true } level ? new(MediaAct.Volume, Math.Clamp(Of(level.Groups["n"].Value), 0, 100)) : null;
    }

    private static double Much(Match said) => said.Groups["n"].Success ? Of(said.Groups["n"].Value) : said.Groups["more"].Value.EndsWith("lot", StringComparison.Ordinal) ? 25 : said.Groups["more"].Success ? 6 : 10;
    private static double Of(string number) => double.Parse(number, CultureInfo.InvariantCulture);

    /// <summary>"1:30", "1 minute and 30 seconds", "1 minute 30", "half a minute".</summary>
    public static double Seconds(string span)
    {
        if (span.Contains(':')) return span.Split(':').Aggregate(0.0, (all, part) => all * 60 + Of(part));
        if (Regex.Match(span, @"^(?<u>minute|second) (?<n>\d+)$") is { Success: true } mark) return Of(mark.Groups["n"].Value) * (mark.Groups["u"].Value == "minute" ? 60 : 1);
        var sum = 0.0;
        var last = 0.0;
        foreach (Match part in Regex.Matches(span, $@"(?<n>{Number}) (?<u>{Unit})|(?<n>\d+)$"))
        {
            // "1 minute 30": of the next smaller kind.
            var unit = part.Groups["u"].Value is { Length: > 0 } u ? u[0] switch { 'h' => 3600.0, 'm' => 60, _ => 1 } : last / 60;
            var n = part.Groups["n"].Value switch { "a" or "an" => 1, "a few" => u0(unit), var half when half.StartsWith("half", StringComparison.Ordinal) => 0.5, var digits => Of(digits) };
            sum += n * unit;
            last = unit;
        }
        return sum;

        static double u0(double unit) => unit == 1 ? 10 : 3;
    }

    public static string Clock(double seconds) => TimeSpan.FromSeconds(seconds) is { TotalHours: >= 1 } long_ ? long_.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);
}
