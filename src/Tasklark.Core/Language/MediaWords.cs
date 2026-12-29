using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark;

public enum MediaAct { Play, Pause, Next, Previous, To, By, Mute, Unmute, Volume, Louder, Faster, Speed, FullScreen, LeaveFullScreen }

/// <summary>What people say to a player: "pause", "jump to one minute thirty", "a bit louder".</summary>
public static class MediaWords
{
    private const string Thing = "(?:(?:the |this |that |my )?(?:video|music|song|track|movie|film|clip|podcast|episode|show|player|playback|playhead))";
    private const string It = $"(?:{Thing}|it)";
    private const string Kind = "(?:video|song|track|episode|clip|music|tune)";
    private const string Film = "(?:the |this |that |my )?(?:video|movie|film|clip|player)";
    private const string Sound = "(?:the |my )?(?:volume|sound)";
    private const string Number = @"(?:\d+(?:\.\d+)?|an?|half an?|a few)";
    private const string Unit = "(?:hours?|minutes?|mins?|seconds?|secs?)";
    private const string Span = $@"(?:{Number} {Unit}(?:,? (?:and )?{Number} {Unit})*(?: (?:and )?\d+)?|(?:minute|second) \d+|\d+:\d\d(?::\d\d)?)";

    private static readonly (string Said, MediaAct Act, double Amount)[] Phrases =
    [
        ($"(?:pause|freeze)(?: {It})?|stop {Thing}|stop playing(?: {It})?", MediaAct.Pause, 0),
        ($"(?:play|unpause|resume|continue playing|keep playing|continue|start)(?: playing)? {Thing}(?: again)?|play(?: it)?(?: again)?|unpause(?: it)?|resume|(?:continue|keep) playing", MediaAct.Play, 0),
        ($"(?:play |skip to |go to |change to |switch to |put on )?(?:the |a )?(?:next|another|different|other|new) {Kind}|(?:skip|change) {Kind}|(?:skip|change)(?: this| the| that| my) {Kind}|play (?:the )?next(?: one)?|play (?:another|a different) one|play something else", MediaAct.Next, 0),
        ($"(?:play |go (?:back )?to |back to )?(?:the )?(?:previous|last) {Kind}|play the (?:previous one|one before)", MediaAct.Previous, 0),
        ($"(?:(?:jump|go|skip|seek|start|play)(?: back)? (?:to|from) the (?:start|beginning) of {Thing}|(?:restart|rewind) {Thing}|(?:start|play) {It} (?:from the (?:start|beginning)|over))", MediaAct.To, 0),
        ("(?:rewind|(?:skip|jump) back(?:wards?)?)(?: a (?:bit|little))?", MediaAct.By, -10), ("(?:fast forward|(?:skip|jump) (?:ahead|forwards?))(?: a (?:bit|little))?", MediaAct.By, 10),
        ($"(?:mute|silence)(?: (?:{It}|(?:the )?(?:sound|volume|audio|tab|computer|pc|speakers?)|everything))?|(?:turn|switch) (?:the )?(?:sound|audio) off|(?:turn|switch) off the (?:sound|audio)", MediaAct.Mute, 0),
        ($"unmute(?: (?:{It}|(?:the )?(?:sound|volume|audio|tab|computer|pc|speakers?)|everything))?|(?:turn|switch) (?:the )?(?:sound|audio) (?:back )?on|(?:turn|switch) (?:back )?on the (?:sound|audio)", MediaAct.Unmute, 0),
        ($"(?:(?:go|enter|make|put|show|watch|switch|open)(?: {It})?(?: in| to| into| on)?(?: the)? )?full ?screen(?: mode)?", MediaAct.FullScreen, 0),
        ("(?:leave|exit|close|end|quit|get out of) (?:the )?full ?screen(?: mode)?", MediaAct.LeaveFullScreen, 0),
        ($"make {Film} (?:a (?:bit|little|lot) )?(?:bigger|larger|big|large|full ?screen|full size|fill the screen)|(?:expand|enlarge|maximi[sz]e) {Film}|(?:bigger|larger|big|large) (?:video|movie|film|player)", MediaAct.FullScreen, 0),
        ($"make {Film} (?:a (?:bit|little|lot) )?(?:smaller|small|normal(?: again)?)|(?:shrink|minimi[sz]e) {Film}|(?:smaller|small|normal) (?:video|movie|film|player)", MediaAct.LeaveFullScreen, 0),
        ($"(?:full|maximum|max|highest) volume|{Sound} (?:to )?(?:the )?(?:full|maximum|max|highest)|(?:turn|put|set|make|increase|raise|crank|pump|bring|turn up) (?:{Sound}|it)(?: all the way)?(?: up)? (?:to )?(?:full|the maximum|maximum|max|the max|the top|full volume)|(?:turn|crank|pump) (?:{Sound}|it) all the way up", MediaAct.Volume, 100),
        ($"half volume|{Sound} (?:to |at )?half|(?:turn|put|set|make|bring) {Sound} (?:down )?(?:to )?half", MediaAct.Volume, 50),
        ($"(?:minimum|min|lowest) volume|{Sound} (?:to )?(?:the )?(?:minimum|min|lowest)|(?:turn|put|set|make|bring) {Sound} (?:down )?(?:to )?(?:the )?(?:minimum|min|lowest)", MediaAct.Volume, 0),
    ];

    private static readonly List<(Regex Pattern, MediaAct Act, double Amount)> All = [.. Phrases.Select(p => (Whole(p.Said), p.Act, p.Amount))];

    private static readonly Regex To = Whole($"(?:jump|go|skip|seek|move|set|put|take|start|play|fast forward|rewind)(?: (?:{It}|me))?(?: back| ahead| forward| over)? (?:to|at|from) (?:the )?(?<t>{Span})(?: mark)?(?: (?:of|in|into) {It})?");
    private static readonly Regex Ahead = Whole($"(?:skip|jump|go|move|seek|fast forward)(?: {It})?(?: ahead| forward| on)?(?: by)? (?:the next )?(?<t>{Span})(?: ahead| forward| further| on)?");
    private static readonly Regex Back = Whole($"(?:rewind|(?:skip|jump|go|move|seek)(?: {It})? back|go backwards?)(?: {It})?(?: by)? (?:the last )?(?<t>{Span})|(?:skip|jump|go|move)(?: {It})? (?<t>{Span}) back(?:wards?)?");
    /// <summary>How much more: "a bit", "a lot", "even".</summary>
    private const string More = "(?<more>a (?:bit|little|lot|tad)|(?:a )?little bit|a lot more|much|way|even|slightly|some|a little more|a bit more|more|again)";
    private const string Loudness = "(?:it|that|this|(?:the |my )?(?:sound|volume|music|video|song|audio|speakers?|tv))";
    private const string Noise = "(?:the |my )?(?:volume|sound|music|audio)";
    /// <summary>"It's too quiet", "I can't hear it": what makes people want it louder.</summary>
    private const string TooQuiet = "(?:(?:it's|it is|its|this is|that's|that is|the (?:sound|volume|music|video) is) )?(?:too|very|so|really|a bit) (?:quiet|low|soft)|i (?:can't|cannot|can not|don't) hear (?:it|anything|that|this|the (?:sound|music|video|song))(?: (?:well|properly|at all))?";
    private const string TooLoud = "(?:(?:it's|it is|its|this is|that's|that is|the (?:sound|volume|music|video) is) )?(?:too|very|so|really|a bit) loud";
    private const string By = @"(?:,? (?:by )?(?<n>\d+)(?: ?%| percent)| by (?<n>\d+))?";

    private static readonly Regex Loud = Whole($@"(?:(?:make|turn|crank|pump) {Loudness} up|(?:make|turn) {Loudness} (?:{More} )?loud(?:er)?|turn up {Loudness}|(?:raise|increase|boost|up) {Noise}|(?:{More} )?louder|(?:volume|sound) up|more (?:volume|sound)|{TooQuiet})(?: {More})*{By}");
    private static readonly Regex Quiet = Whole($@"(?:(?:make|turn) {Loudness} down|(?:make|turn) {Loudness} (?:{More} )?(?:quieter|softer|lower)|turn down {Loudness}|(?:lower|decrease|reduce|drop) {Noise}|(?:{More} )?(?:quieter|softer)|(?:volume|sound) down|less (?:volume|sound)|{TooLoud})(?: {More})*{By}");
    private static readonly Regex Level = Whole(@"(?:(?:set|turn|put|change|make|increase|raise|lower|decrease|reduce|bring|take|turn up|turn down) )?(?:the |my )?(?:volume|sound)(?: level)?(?: up| down)?(?: to| at| on)? (?<n>\d+)(?: ?%| percent)?|(?:turn|crank|pump|bring) it (?:up|down) to (?<n>\d+)(?: ?%| percent)?");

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

    /// <summary>Percent: what was said, or 25 for "a lot", 6 for "a bit", and 10 otherwise.</summary>
    private static double Much(Match said)
    {
        if (said.Groups["n"].Success) return Of(said.Groups["n"].Value);
        var more = string.Join(' ', said.Groups["more"].Captures.Select(c => c.Value));
        return Regex.IsMatch(more, @"\b(?:lot|much|way)\b") ? 25 : Regex.IsMatch(more, @"\b(?:bit|little|tad|slightly|some)\b") ? 6 : 10;
    }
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
