using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark;

public enum PcAct { Brightness, Brighter, Dark, Light }

/// <summary>What people ask of the PC itself, whatever window is in front: "dim the screen", "dark mode", "how much battery is left".</summary>
public static partial class PcWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Screen = "(?:(?:the|my|this) )?(?:screen|display|monitor)";
    private const string Bright = "(?:(?:the|my) )?(?:(?:screen|display)(?:'s|s)? )?brightness(?: of (?:the|my) (?:screen|display))?";
    private const string By = @"(?: by (?<n>\d+)(?: ?%| percent)?)?";

    /// <summary>"It's too dark", "the screen is too bright": what makes people want it changed.</summary>
    private const string Too = "(?:(?:it's|it is|its|this is|that's|that is|the (?:screen|display|monitor) is) )?(?:too|very|so|really|a bit) ";

    [GeneratedRegex($"^(?:(?:increase|raise|boost|turn up|put up) {Bright}|turn {Bright} up|make {Screen} (?<more>a (?:bit|little|lot) )?brighter|{Bright} up|(?<more>a (?:bit|little|lot) )?brighter|more brightness|{Too}dark|{Screen} is too dark|i can't see (?:anything|the screen)){By}$", Plain)]
    private static partial Regex Up();
    [GeneratedRegex($"^(?:(?:decrease|lower|reduce|turn down|put down|dim) {Bright}|turn {Bright} down|dim {Screen}(?: (?<more>a (?:bit|little|lot)))?|make {Screen} (?<more>a (?:bit|little|lot) )?(?:darker|dimmer|less bright)|{Bright} down|(?<more>a (?:bit|little|lot) )?(?:dimmer|less bright)|less brightness|{Too}bright|{Screen} is too bright|{Too}bright for my eyes){By}$", Plain)]
    private static partial Regex Down();
    [GeneratedRegex($@"^(?:(?:set|turn|put|change|make|increase|decrease|raise|lower) )?{Bright}(?: up| down)?(?: to| at)? (?<n>\d+)(?: ?%| percent)?$|^(?:(?:set|turn|put|change) )?{Bright}(?: up| down)?(?: to)?(?: the)? (?<most>full|max|maximum|highest)$|^(?:(?:set|turn|put|change) )?{Bright}(?: up| down)?(?: to)?(?: the)? (?<least>min|minimum|lowest)$|^(?<most>full|max|maximum) brightness$|^(?<least>min|minimum) brightness$", Plain)]
    private static partial Regex Level();
    [GeneratedRegex("^(?:(?:turn|switch|put) (?<on>on|off) (?:the )?(?<mode>dark|light|night|black) (?:mode|theme)|(?:turn|switch|put) (?:the )?(?<mode>dark|light|night|black) (?:mode|theme) (?<on>on|off)|(?:(?<not>disable|deactivate|stop|exit|leave)|enable|activate|use|start|switch to|change to|go to|set|make it) (?:the )?(?<mode>dark|light|black) (?:mode|theme)|(?<mode>dark|light) (?:mode|theme)(?: (?<on>on|off))?|make (?:windows|(?:the|my) (?:pc|computer|laptop)) (?<mode>dark|light))$", Plain)]
    private static partial Regex Mode();
    [GeneratedRegex("^(?:(?:can|could) you )?(?:(?:show|tell|check|see|what is|what's|whats) )?(?:me )?(?:how much )?(?:the |my )?(?:laptop )?battery(?: (?:level|percentage|percent|status|life|charge))?(?: (?:do i have|have i got|is|left|is left|is there|remaining|is remaining|i have|now|right now))*$|^(?:is|am) (?:the|my|this|i)(?: (?:laptop|pc|computer|battery))? (?:charging|plugged in|full)$|^how (?:full|charged) is (?:the|my) (?:laptop|battery)$", Plain)]
    private static partial Regex Battery();
    private const string Drive = "(?:(?:the|my|this|c) )?(?:(?:hard |ssd |system )?(?:disk|drive)|hard drive|ssd|pc|computer|laptop|c drive)";
    [GeneratedRegex($"^(?:(?:can|could) you )?(?:(?:show|tell|check|see|what is|what's|whats) )?(?:me )?(?:how much )?(?:the |my )?(?:free |disk |drive )?(?:space|storage|disk space)(?: (?:do i have|have i got|is|left|is left|is there|remaining|is free|free|i have|on {Drive}|now))*$|^how (?:full|much free) is {Drive}$|^is {Drive} (?:full|almost full|running out of space)$|^am i running out of (?:space|storage|disk space)$", Plain)]
    private static partial Regex Storage();

    public static bool IsAboutStorage(string request) => Storage().IsMatch(Phrase.Tidy(request).ToLowerInvariant().TrimEnd('?', '.', '!'));

    public static Command.Pc? Parse(string clause)
    {
        var said = Arithmetic.Digits(Phrase.Tidy(clause).ToLowerInvariant());
        if (said.Length is 0 or > 80) return null;
        if (Up().Match(said) is { Success: true } up) return new(PcAct.Brighter, Much(up));
        if (Down().Match(said) is { Success: true } down) return new(PcAct.Brighter, -Much(down));
        if (Level().Match(said) is { Success: true } level) return new(PcAct.Brightness, level.Groups["most"].Success ? 100 : level.Groups["least"].Success ? 0 : Math.Clamp(Of(level), 0, 100));
        if (Mode().Match(said) is not { Success: true } mode) return null;
        var isOff = mode.Groups["on"].Value == "off" || mode.Groups["not"].Success;
        return new(mode.Groups["mode"].Value == "light" == isOff ? PcAct.Dark : PcAct.Light);
    }

    public static bool IsAboutBattery(string request) => Battery().IsMatch(Phrase.Tidy(request));

    private static double Much(Match said) => said.Groups["n"].Success ? Of(said) : said.Groups["more"].Value.Contains("lot", StringComparison.Ordinal) ? 40 : said.Groups["more"].Success ? 10 : 20;
    private static double Of(Match said) => double.Parse(said.Groups["n"].Value, CultureInfo.InvariantCulture);
}
