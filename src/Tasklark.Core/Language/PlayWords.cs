using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Play Last Christmas", "play some Hindi songs", "watch the news", "skip the ad": something to hear or see, by its name.</summary>
public static class PlayWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Kinds = "songs?|videos?|tracks?|musics?|movies?|films?|trailers?|clips?";
    private const string OneOfThem = "(?:one|song|video|track|movie|film|trailer|clip|result|episode|item|link|recording|reel|short|playlist|album)";

    private static readonly Regex Plays = new($@"^(?:(?:start |begin )?play(?:ing)?|watch|listen to|(?<on>put on))(?: me| us)? (?<what>.+)$", Plain);
    /// <summary>"Play it", "play the second one", "play all": about what is on the screen or plays already.</summary>
    private static readonly Regex Points = new($@"^(?:(?:the |this |that |my )?(?:it|this|that|these|those|them|all|next|previous|now|again|here|there|everything|one|out)(?: (?:one|now|again|here))?|(?:the |this |that |my )?(?:{PageWords.Ordinal}|last|next|previous|other|same|top|bottom)(?: {OneOfThem}(?: (?:on|in|of|from|here|there|again|now|below|above)\b.*)?)?|(?:(?:the |this |that |my )?(?:{PageWords.Ordinal})|the last) .+ {OneOfThem}|(?:the |this |that |my )(?:{Kinds}|one|playlist|album|file|recording|message|slide ?show|presentation|show|podcast|episode|game))$", Plain);
    /// <summary>To play a game is another thing.</summary>
    private static readonly Regex Games = new(@"\b(?:games?|chess|ludo|cards|sudoku|solitaire|poker|tetris|minesweeper)\b", Plain);
    private static readonly Regex Heard = new(@"\b(?:songs?|music|videos?|playlist|album|track|movie|film)\b", Plain);
    private static readonly Regex Ends = new("(?:,? (?:now|again|please|for me|for us|right now))+$", Plain);
    private static readonly Regex Some = new("^(?:(?:some|a|an|any|the|my|more|other|another|new|nice|good|random|different)(?: |$))+", Plain);
    private static readonly Regex Called = new($@"^(?:{Kinds}) (?:(?:is |which is |that is )?(?:called|named|titled) |(?!by\b|of\b|from\b|about\b|for\b|in\b|on\b|to\b|with\b|that\b|and\b))(?<name>.+)$", Plain);
    private static readonly Regex OnYouTube = new("(?<=\\S),? (?:on|in|from) (?:the )?you ?tube$", Plain);
    private static readonly Regex Skips = new("^(?:please )?(?:skip|close|stop|remove|pass|hide)(?: (?:the|this|that|these|all|all the))? (?:ads?|advert|adverts|advertisements?|add|commercials?)$", Plain);

    public static Command? Parse(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!', '?', ' ');
        if (Skips.IsMatch(said)) return new Command.SkipAd();
        if (Plays.Match(said) is not { Success: true } match) return null;
        var what = Text.Unquoted(match.Groups["what"].Value.Trim());
        // Whatever has no other place is looked for there anyway.
        if (match.Groups["on"].Success) what = OnYouTube.Replace(what, "");
        // "Put on Bluetooth" is a switch.
        if (match.Groups["on"].Success && !Heard.IsMatch(what) && !OnYouTube.IsMatch(match.Groups["what"].Value)) return null;
        if (Points.IsMatch(what) || Games.IsMatch(what) || Regex.IsMatch(what, @"\btabs?\b", Plain)) return null;
        if (Clauses.GoesOn(what)) return null;
        // "Watch Netflix"
        if (Urls.HomeOf(what) is { } home) return new Command.OpenUrl(home, null) { Site = what.ToLowerInvariant() };
        var name = Some.Replace(Ends.Replace(what, ""), "");
        if (name.Length == 0 || Regex.IsMatch(name, $"^(?:{Kinds}|something|anything|stuff)$", Plain))
            return new Command.Play(Regex.IsMatch(name, "^(?:video|movie|film|clip|trailer)", Plain) ? "video" : "music") { IsAnything = true };
        return new Command.Play(Called.Match(name) is { Success: true } called ? called.Groups["name"].Value : name);
    }
}
