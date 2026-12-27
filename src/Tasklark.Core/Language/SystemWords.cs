using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark;

public enum PowerAct { ShutDown, Restart, SignOut, Sleep, ScreenOff }

/// <summary>
/// What people ask of Windows itself, with no window to do it in: "shut down the computer", "set a timer for ten
/// minutes", "empty the recycle bin", "check for updates", "restart Chrome".
/// </summary>
public static partial class SystemWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Pc = "(?:(?:the|my|this) )?(?:computer|pc|laptop|system|machine|device|windows)";

    [GeneratedRegex($"^(?:shut ?down(?: {Pc})?|(?:turn|switch|power) off {Pc}|(?:turn|switch|power) {Pc} off|power down(?: {Pc})?|shut {Pc} down)$", Plain)]
    private static partial Regex ShutDown();
    [GeneratedRegex($"^(?:(?:restart|reboot) {Pc}|reboot|restart {Pc} now)$", Plain)]
    private static partial Regex Restart();
    // A bare "sign out" is about the website in front, so Windows has to be named.
    [GeneratedRegex($"^(?:sign|log) (?:out|off) (?:of|from) (?:windows|{Pc}|my (?:windows )?account)$", Plain)]
    private static partial Regex SignOut();
    // "Go to sleep" alone is said to Tasklark, not to the PC.
    [GeneratedRegex($"^(?:put {Pc} to sleep|(?:make )?{Pc} (?:go to )?sleep|sleep {Pc}|send {Pc} to sleep|sleep mode)$", Plain)]
    private static partial Regex Sleep();
    [GeneratedRegex("^(?:(?:turn|switch|shut) off (?:the |my )?(?:screens?|displays?|monitors?)|(?:turn|switch) (?:the |my )?(?:screens?|displays?|monitors?) off|screen off)$", Plain)]
    private static partial Regex ScreenOff();

    [GeneratedRegex("^(?:empty|clear|clean)(?: out)? (?:the |my )?(?:recycle ?bin|recycling bin|bin|trash(?: can| bin)?|wastebasket)(?: out)?$", Plain)]
    private static partial Regex EmptyBin();

    [GeneratedRegex("^(?:check for (?:windows )?updates|(?:look|search) for (?:windows )?updates|update windows|install (?:the )?(?:windows )?updates|are there (?:any )?(?:windows )?updates|(?:check|look) if there are (?:any )?updates)$", Plain)]
    private static partial Regex Updates();
    [GeneratedRegex("^(?:change|set|adjust|fix) (?:the |my )?(?:screen |display )?resolution|(?:screen|display) resolution$", Plain)]
    private static partial Regex Resolution();

    [GeneratedRegex("^(?:restart|relaunch) (?:the |my )?(?<app>.+?)(?: (?:app|application|program|browser))?$", Plain)]
    private static partial Regex RestartApp();

    // Timers, alarms and reminders --------------------------------------------------------------

    private const string Amount = @"(?:\d+(?:\.\d+)?|an?|one|half an?)";
    private const string Unit = "(?:hours?|hrs?|minutes?|mins?|seconds?|secs?)";
    private const string Span = $@"(?<span>{Amount} {Unit}(?:,? (?:and )?(?:\d+ {Unit}|a half))*|{Amount} and a half {Unit}|\d+ {Unit} and a half)";
    private const string At = @"(?<at>\d{1,2}(?:[:.]\d\d| \d\d)?(?: ?(?:am|pm|a m|p m|in the (?:morning|evening|afternoon)|at night|tonight|o'?clock))?|noon|midday|midnight)";
    private const string About = "(?:to|about|that|of)";

    [GeneratedRegex($"^(?:(?:set|start|make|create|put on|give me)(?: me)?(?: an?| the| one)? )?(?:timer|countdown)(?: for| of| on| to)? {Span}$|^(?:(?:set|start|make|create|put on|give me)(?: me)?(?: an?)? )?{Span} (?:timer|countdown)$|^count down {Span}$", Plain)]
    private static partial Regex Timer();
    [GeneratedRegex($"^(?:(?:set|make|create|put on|give me)(?: me)?(?: an?| the)? )?alarm (?:for|at|to)? ?{At}(?: (?:today|tomorrow))?$|^wake me(?: up)? at {At}(?: (?:today|tomorrow))?$", Plain)]
    private static partial Regex Alarm();
    [GeneratedRegex($"^remind me (?:in|after) {Span}(?: {About} (?<text>.+))?$|^remind me {About} (?<text>.+?) (?:in|after) {Span}$|^remind me at {At} {About} (?<text>.+)$|^remind me {About} (?<text>.+?) at {At}$|^(?:set|make|create) (?:me )?an? reminder (?:for|in) {Span}(?: {About} (?<text>.+))?$", Plain)]
    private static partial Regex Reminder();
    [GeneratedRegex("^(?:cancel|stop|delete|remove|clear|turn off|end)(?: the| my| that| this| all(?: the| my)?)? (?:timers?|alarms?|reminders?|countdowns?)$", Plain)]
    private static partial Regex Cancel();
    private const string Set = "(?:(?:the|my|this|that) )?(?:timers?|alarms?|reminders?|countdowns?)";
    [GeneratedRegex($"^(?:how (?:much time|many minutes|long) (?:is |do i have )?(?:left|remaining|to go)(?: on {Set})?|how long (?:until|till|before) {Set}(?: (?:rings|goes off|is done|is up))?|when (?:is|does|will) {Set}(?: (?:ring|go off|be done))?|what {Set} (?:do i have|are set|is set|have i set)|(?:show|list|tell me|check)(?: me)? {Set}|(?:is|are) there (?:any|an?) {Set}(?: set)?|any {Set})$", Plain)]
    private static partial Regex AboutAlarms();

    public static bool IsAboutAlarms(string request) => AboutAlarms().IsMatch(Phrase.Tidy(request).ToLowerInvariant().TrimEnd('?', '.', '!'));

    public static IReadOnlyList<Command>? Parse(string clause)
    {
        var said = Arithmetic.Digits(Phrase.Tidy(clause).ToLowerInvariant().Replace("a.m.", "am").Replace("p.m.", "pm"));
        if (said.Length is 0 or > 120) return null;
        if (ShutDown().IsMatch(said)) return [new Command.Power(PowerAct.ShutDown)];
        if (Restart().IsMatch(said)) return [new Command.Power(PowerAct.Restart)];
        if (SignOut().IsMatch(said)) return [new Command.Power(PowerAct.SignOut)];
        if (Sleep().IsMatch(said)) return [new Command.Power(PowerAct.Sleep)];
        if (ScreenOff().IsMatch(said)) return [new Command.Power(PowerAct.ScreenOff)];
        if (EmptyBin().IsMatch(said)) return [new Command.EmptyBin()];
        if (Updates().IsMatch(said)) return [new Command.SettingsPage("windowsupdate-action", "Windows Update")];
        if (Resolution().IsMatch(said)) return [new Command.SettingsPage("display", "Display")];
        if (Cancel().IsMatch(said)) return [new Command.CancelAlarms()];
        if (Timer().Match(said) is { Success: true } timer && Length(timer.Groups["span"].Value) is { } length) return [new Command.Alarm(length, null, "")];
        if (Alarm().Match(said) is { Success: true } alarm && TimeOf(alarm.Groups["at"].Value) is { } at)
            return [new Command.Alarm(null, at.Time, "") { IsClear = at.IsClear, Tomorrow = said.EndsWith("tomorrow", StringComparison.Ordinal) }];
        if (Reminder().Match(said) is { Success: true } remind)
        {
            // The words as they were said, not as digits.
            var text = remind.Groups["text"].Success ? Words(clause, remind.Groups["text"].Value) : "";
            if (remind.Groups["span"].Success && Length(remind.Groups["span"].Value) is { } after) return [new Command.Alarm(after, null, text)];
            if (remind.Groups["at"].Success && TimeOf(remind.Groups["at"].Value) is { } then) return [new Command.Alarm(null, then.Time, text) { IsClear = then.IsClear }];
        }
        if (RestartApp().Match(said) is { Success: true } app && app.Groups["app"].Value is var name && !Regex.IsMatch(name, @"\b(?:computer|pc|laptop|system|machine|device|windows|video|song|it|this|that)\b"))
            return [new Command.Quit(name), new Command.Open([name])];
        return null;
    }

    /// <summary>The part of the original words that the digits stand for: "call Mum" and not "call mum".</summary>
    private static string Words(string clause, string lower)
    {
        var at = clause.IndexOf(lower, StringComparison.OrdinalIgnoreCase);
        return Phrase.Tidy(at < 0 ? lower : clause.Substring(at, lower.Length));
    }

    /// <summary>"10 minutes", "an hour and a half", "1 minute 30 seconds". Null for nothing, or more than a day.</summary>
    public static TimeSpan? Length(string span)
    {
        var total = 0.0;
        var last = 0.0;
        foreach (Match part in Regex.Matches(span, $@"(?<n>{Amount}) (?:and a half )?(?<u>{Unit})|(?<half>and a half)|(?<n>\d+) (?<u>{Unit}) and a half"))
        {
            if (part.Groups["half"].Success) { total += last / 2; continue; }
            var unit = part.Groups["u"].Value[0] switch { 'h' => 3600.0, 'm' => 60, _ => 1 };
            var n = part.Groups["n"].Value switch { "a" or "an" or "one" => 1, var half when half.StartsWith("half", StringComparison.Ordinal) => 0.5, var digits => double.Parse(digits, CultureInfo.InvariantCulture) };
            if (part.Value.Contains("and a half", StringComparison.Ordinal)) n += 0.5;
            total += n * unit;
            last = unit;
        }
        return total is > 0 and <= 24 * 3600 ? TimeSpan.FromSeconds(total) : null;
    }

    /// <summary>"7", "7:30 pm", "7 30 in the evening", "noon"; and whether it said which half of the day.</summary>
    public static (TimeOnly Time, bool IsClear)? TimeOf(string at)
    {
        at = at.Trim();
        if (at is "noon" or "midday") return (new TimeOnly(12, 0), true);
        if (at == "midnight") return (new TimeOnly(0, 0), true);
        if (Regex.Match(at, @"^(?<h>\d{1,2})(?:[:. ](?<m>\d\d))?(?: ?(?<when>am|pm|a m|p m|in the morning|in the evening|in the afternoon|at night|tonight|o'?clock))?$") is not { Success: true } time) return null;
        var hour = int.Parse(time.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minute = time.Groups["m"].Success ? int.Parse(time.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
        if (hour > 23 || minute > 59) return null;
        var when = time.Groups["when"].Value.Replace(" ", "");
        var isLate = when is "pm" or "intheevening" or "intheafternoon" or "atnight" or "tonight";
        var isEarly = when is "am" or "inthemorning";
        if (hour < 12 && isLate) hour += 12;
        else if (hour == 12 && isEarly) hour = 0;
        return (new TimeOnly(hour, minute), isLate || isEarly || hour > 12 || hour == 0);
    }

    /// <summary>When an alarm at `at` rings: the next time the clock says so. "7" said at ten in the morning is seven in the evening.</summary>
    public static DateTime Next(TimeOnly at, bool isClear, DateTime now, bool tomorrow = false)
    {
        var today = now.Date + at.ToTimeSpan();
        if (tomorrow) return today.AddDays(1);
        if (today > now) return today;
        if (!isClear && at.Hour < 12 && today.AddHours(12) > now) return today.AddHours(12);
        return today.AddDays(1);
    }

    /// <summary>"5 minutes", "1 hour 30 minutes", "45 seconds".</summary>
    public static string Told(TimeSpan span)
    {
        var parts = new List<string>();
        if (span.Hours > 0 || span.Days > 0) parts.Add(Plural((int)span.TotalHours, "hour"));
        if (span.Minutes > 0) parts.Add(Plural(span.Minutes, "minute"));
        if (span.Seconds > 0 && span.TotalMinutes < 10) parts.Add(Plural(span.Seconds, "second"));
        return parts.Count == 0 ? "less than a second" : string.Join(" ", parts);

        static string Plural(int n, string unit) => n == 1 ? $"1 {unit}" : $"{n} {unit}s";
    }
}
