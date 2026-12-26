using System.Globalization;
using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>
/// What is on nobody's screen and everybody looks up: the weather, the news, a score, pictures of something. The web
/// has it at once, so there is no need to look for it in the window, or to let somebody think about it.
/// </summary>
public static class WebWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private const string Lead = "(?:(?:show|tell|give|get|check|find|see|read|bring)(?: me| us)?(?: up)?(?: about| for)? |(?:what|how)(?: is|'s|s| was| are| will)(?: be)? )?";
    private const string Kinds = "(?:(?:the|today's|todays|tomorrow's|tomorrows|current|latest|live|local|recent|breaking|top|some|any|world|sports?|business|a|an|all) )*";
    private const string When = "(?:like|now|today|tonight|tomorrow|outside|update|updates|report|live|please|right now|yesterday|(?:this|next) (?:week|weekend|morning|afternoon|evening|month)|on (?:mon|tues|wednes|thurs|fri|satur|sun)day)";
    private const string Topics = "weather(?: forecast)?|forecast|temperature|news|headlines|(?:cricket|football|soccer|hockey|tennis|basketball|match|ipl|nba|nfl|live|game|world cup)(?: match| game)?(?: live)? (?:scores?|results?|scorecard)|(?:gold|silver|bitcoin|petrol|diesel|gas|oil|stock|share) (?:price|rate)s?|exchange rates?|sunrise|sunset";
    private static readonly Regex Topic = new($"^{Lead}{Kinds}(?<topic>{Topics})(?: {When})*(?: (?:in|at|for|of|from|about|near|around) .+?)?(?: {When})*$", Plain);
    private static readonly Regex Rain = new("^(?:will|is|does|do|should)(?: it| there| i| we)?(?: \\w+){0,4} (?:rain|raining|snow|snowing|sunny|cloudy|windy|umbrella|(?:cold|hot|warm) (?:outside|today|tomorrow))\\b.*$", Plain);
    private static readonly Regex Pictures = new($"^(?:(?:show|find|get|give|search|look up|google|see)(?: me| us)?(?: for)? )?(?:(?:some|a few|the|more|nice|beautiful|best|good|a|an) )*(?:(?<film>videos?|clips?)|pictures?|photos?|images?|pics?|wallpapers?) (?:of|about) (?<what>.+)$", Plain);
    private static readonly Regex Converts = new("^(?:convert (?=\\S+ \\S+ (?:to|into|in) )|how (?:much|many) (?:is|are) (?=\\d))(?<what>.+ (?:to|into|in) .+)$", Plain);
    private static readonly Regex Translates = new("^translate .+ (?:to|into|in) \\p{L}+$|^how (?:do|can) (?:you|i|we) say .+ in \\p{L}+$|^what is .+ in (?:latvian|english|hindi|russian|german|french|spanish|italian|polish|estonian|lithuanian|punjabi|gujarati|tamil|telugu|bengali|marathi|urdu|arabic|chinese|japanese|korean|turkish)$", Plain);
    private static readonly Regex Defines = new("^(?:define|(?:the |what is the |what's the )?(?:meaning|definition|synonyms?|antonyms?|capital|population|currency) of) .+$", Plain);
    private static readonly Regex Places = new("^(?:(?:show|find|get|give)(?: me| us)?(?: for)? )?(?:(?:the|a|an|some|any|best|good|cheap|cheapest|nearest|closest|top|new|nice|direct|vegetarian|indian|italian|chinese) )*(?:hotels?|restaurants?|flights?|jobs?|shops?|stores?|caf[e\u00E9]s?|coffee shops?|places|things to do|trains?|bus(?:es)?|tickets?|atms?|hospitals?|pharmac(?:y|ies)|gyms?|parks?|events|directions|recipes?) (?:(?:in|near|nearby|to|from|for|around|of|close to|with)\\b.*|nearby)$", Plain);

    /// <summary>What is on the screen, on this PC, or was spoken of before: the web knows nothing about that.</summary>
    private static readonly Regex Refers = new(@"\b(?:this|that|these|those|here|it|its|there|screen|page|text|paragraphs?|sentences?|window|tabs?|e-?mails?|mails?|inbox|messages?|files?|folders?|documents?|apps?|chat|playing|selected|written|wrote|says?|said|button|field|error|table|slide|cell|row|column|first|second|third|last|next|previous|one|ones|my|mine|our|i|we|me|us|you|your|he|she|they|him|her|them|his|their|opened|above|below|selection|clipboard|computer|pc|laptop|claude|password)\b", Plain);
    private static readonly Regex AsksHow = new(@"^(?:how (?:do|can|could|should|would|to)(?: (?:i|we|you|one))?|where can (?:i|we)|what should (?:i|we)|(?:can|could) you tell (?:me|us)|(?:tell|show|teach|give) (?:me|us)(?: about| how to| how)?)\b", Plain);
    private static readonly Regex NearMe = new(@"\b(?:near|around|close to|for) (?:me|us|here)\b", Plain);
    private static readonly Regex Asks = new(@"^(?:please )?(?:(?:can|could) you )?(?:show|tell|give|get|find|check|bring|see|look up|search|google)(?: me| us)?(?: up)?(?: about| for)? (?:(?:the|some|a few) )?(?=\S)", Plain);

    private static readonly Regex TimeIn = new("^(?:(?:what(?:'s| is)?|tell me|show me) )?(?:the )?(?:current |local |exact )?time(?: is it)?(?: right)?(?: now)? in (?!this\\b|the\\b|my\\b)\\p{L}.+$", Plain);
    private static readonly Regex OfPage = new("^translate (?:this|the|that|it|whole|entire) ?(?:whole |entire )?(?:web ?)?(?:page|site|website|article)?(?: (?:to|into|in) (?<to>\\p{L}+))?$", Plain);

    /// <summary>"Translate this page to Hindi": the short name of the language, English when none was named. Null for everything else.</summary>
    public static string? Translating(string clause)
    {
        if (OfPage.Match(Phrase.Tidy(clause)) is not { Success: true } match || !Regex.IsMatch(match.Value, "page|site|article", Plain)) return null;
        return !match.Groups["to"].Success ? "en" : CultureInfo.GetCultures(CultureTypes.NeutralCultures).FirstOrDefault(c => c.EnglishName.Equals(match.Groups["to"].Value, StringComparison.OrdinalIgnoreCase))?.TwoLetterISOLanguageName;
    }

    /// <summary>Null when it may as well be about the window.</summary>
    public static Command.LookUp? Parse(string clause)
    {
        var said = Phrase.Tidy(clause);
        if (said.Length is < 4 or > 160) return null;
        if (Pictures.Match(said) is { Success: true } pictures && !Refers.IsMatch(pictures.Groups["what"].Value))
            return pictures.Groups["film"].Success ? new(Urls.SearchAt("https://www.youtube.com", pictures.Groups["what"].Value)!, "video") : new(Urls.SearchAt("https://images.google.com", pictures.Groups["what"].Value)!, "photo");
        if (Topic.Match(said) is { Success: true } topic && !Refers.IsMatch(said[topic.Groups["topic"].Index..])) return new(Urls.WebSearch(Bare(said)), Text.Words(topic.Groups["topic"].Value)[0]);
        if (Rain.IsMatch(said)) return new(Urls.WebSearch(said), "weather");
        if (Converts.Match(said) is { Success: true } converts && !Refers.IsMatch(converts.Groups["what"].Value) && !Regex.IsMatch(said, @"\b(?:pdf|docx?|word|excel|mp[34]|png|jpe?g)\b", Plain)) return new(Urls.WebSearch(said), "");
        if (TimeIn.IsMatch(said)) return new(Urls.WebSearch(Bare(said)), "");
        if ((Translates.IsMatch(said) || Defines.IsMatch(said) || Places.IsMatch(said)) && !IsAboutHere(said)) return new(Urls.WebSearch(Bare(said)), "");
        return null;
    }

    private static readonly Regex Wonders = new("^(?:who|whom|whose|what|whats|when|where|which|why|how|is|are|was|were|do|does|did|can|could|will|would|should|has|have|tell|explain|give|define)\\b", Plain);
    /// <summary>"What is the price": of something on the page, and the web would have to guess of what.</summary>
    private static readonly Regex OfSomething = new("^(?:(?:who|what|when|where|how (?:much|many|long|old|big))(?:'s| is| are| was| were)?|tell me|give me) (?:the |its )?(?:\\w+ )?(?:price|cost|titles?|authors?|channel|names?|address|numbers?|description|dates?|deadline|subject|sender|total|amount|status|ratings?|reviews?|comments?|views?|likes|subscribers?|summary|answer|links?|text|options?|results?)(?: name| about)?$", Plain);

    /// <summary>"Who is the president of India": nothing in it is about this screen or this person.</summary>
    public static bool IsOfTheWorld(string question) =>
        Phrase.Tidy(Phrasing.WithoutOpening(question)) is var asked && Text.Words(asked).Count is >= 3 and <= 25 && Wonders.IsMatch(asked) && !OfSomething.IsMatch(asked) && !IsAboutHere(asked);

    /// <summary>"Feed the cat", "crop the picture": a thing to do, although no list has the word for it.</summary>
    private static readonly Regex Orders = new(@"^(?!(?:over|under|behind|beyond|before|after|around|through|across|against|between|during|inside|outside|near|like|than|because|while)\b)\w+ (?:the|a|an|some)\b", Plain);

    /// <summary>
    /// What to look up for "virat kohli wife" or "show me red shoes", once the window has nothing like it. Null for
    /// what is about the window, for an order, and for scraps of talk.
    /// </summary>
    public static string? Sought(string clause)
    {
        var said = Phrase.Tidy(Phrasing.WithoutEnding(Phrasing.WithoutOpening(clause)));
        var words = Text.Words(said);
        if (words.Count is < 2 or > 12 || Phrase.IsWide(said[0])) return null;
        var bare = Regex.IsMatch(said, "^(?:show|get|give|find) (?:me|us) ", Plain) ? Bare(said) : Lexicon.IsVerb(words[0]) ? null : said;
        if (bare is null || Refers.IsMatch(bare) || (Orders.IsMatch(bare) && !Lexicon.IsSmall(words[0]))) return null;
        var telling = Text.Words(bare).Where(w => !Lexicon.IsSmall(w) && !Lexicon.All.Any(l => l.Filler.Contains(w))).ToList();
        return telling.Count == 0 || telling.Any(w => Lexicon.IsKind(w) || Lexicon.IsVerb(w)) ? null : bare;
    }

    private static string Bare(string said) => Asks.Replace(said, "", 1);
    private static bool IsAboutHere(string said) => Refers.IsMatch(NearMe.Replace(AsksHow.Replace(said, ""), ""));
}
