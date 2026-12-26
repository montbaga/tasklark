using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tasklark.Voice;

namespace Tasklark;

/// <summary>
/// Hindi, and Hindi mixed with English as most people speak it to a PC. The verb stands at the end and English words are
/// heard in Devanagari, so a request is put into the English command that the planner knows: "क्रोम में दस टैब खोलो" is
/// "open 10 tabs in Chrome". All the words are in `hindi.json`.
/// </summary>
public static class Hindi
{
    private enum Kind { Heard, Word, Name, Verb, Number, Dropped }
    /// <param name="Key">What rules go by: "tab", "Chrome", "&lt;open&gt;", "10", or the plain Hindi word.</param>
    private sealed record Token(string Key, string Heard, Kind Kind);
    private sealed record Rule(string[] Needs, Lazy<Regex> Pattern, string English);
    private sealed record Verb(string Name, Regex Whole, HashSet<string> Bare);

    private const RegexOptions Plain = RegexOptions.CultureInvariant;
    private static readonly List<Verb> Verbs = [];
    private static readonly Dictionary<string, (string Key, Kind Kind)> Known = [];
    private static readonly Dictionary<string, int> Numbers = [];
    private static readonly Dictionary<string, string> FromLatin = [], Whole = [];
    private static readonly HashSet<string> And = [], Small = [], Ask = [], English = [];
    private static readonly List<Rule> Rules = [];
    private static readonly List<(Regex Heard, string Meant)> Misheard = [];
    private static readonly List<(string Name, string Sound)> NameSounds = [];
    private static readonly HashSet<string> Before = ["में", "पर", "का", "कि", "के", "को", "से"];
    private static readonly HashSet<string> NameFields = ["name", "first name", "last name", "city", "address", "email", "username", "user name", "phone"];

    static Hindi()
    {
        using var stream = typeof(Hindi).Assembly.GetManifestResourceStream("Tasklark.hindi.json")!;
        using var file = JsonDocument.Parse(stream);
        var json = file.RootElement;
        IEnumerable<string> List(string name) => json.GetProperty(name).EnumerateArray().Select(w => Clean(w.GetString()!));
        foreach (var verb in json.GetProperty("verbs").EnumerateObject())
        {
            var forms = verb.Value.EnumerateArray().Select(v => v.GetString()!).ToList();
            Verbs.Add(new(verb.Name, new Regex("^(?:" + string.Join('|', forms.Select(Form)) + ")$", Plain), [.. forms.Where(f => f[0] == '=' && !f.Contains(' ')).Select(f => Clean(f[1..]))]));
        }
        foreach (var (part, kind) in new[] { ("words", Kind.Word), ("names", Kind.Name) })
            foreach (var word in json.GetProperty(part).EnumerateObject())
                foreach (var heard in word.Value.EnumerateArray()) Known.TryAdd(Clean(heard.GetString()!), (word.Name, kind));
        foreach (var word in List("drop")) Known.TryAdd(word, (word, Kind.Dropped));
        foreach (var number in json.GetProperty("numbers").EnumerateObject()) Numbers[Clean(number.Name)] = number.Value.GetInt32();
        foreach (var latin in json.GetProperty("latin").EnumerateObject()) FromLatin[latin.Name] = latin.Value.GetString()!;
        foreach (var whole in json.GetProperty("whole").EnumerateObject())
            foreach (var said in whole.Value.EnumerateArray()) Whole[Clean(said.GetString()!)] = whole.Name;
        And.UnionWith(List("and")); Small.UnionWith(List("small")); Ask.UnionWith(List("ask"));
        foreach (var rule in json.GetProperty("say").EnumerateArray())
        {
            // Written the way it is spelled, and compared the way it is heard.
            var pattern = Regex.Replace(rule[0].GetString()!, @"[\u0900-\u097F]+", m => Clean(m.Value));
            Rules.Add(new([.. Phrase.Needs(pattern).Select(n => n.ToLowerInvariant())], new(() => Phrase.Compile(pattern, true)), rule[1].GetString()!));
        }
        var numbers = string.Join('|', Numbers.Keys.Select(Regex.Escape));
        var tab = json.GetProperty("mishears").GetProperty("tab").GetString()!;
        foreach (var rule in json.GetProperty("misheard").EnumerateArray())
            Misheard.Add((new($"(?:^|(?<= )){rule[0].GetString()!.Replace("{tab}", $"(?:{tab})").Replace("{do}", "(?:बंद|खोल|खो |खुल|घोल|खल|क्लोज|ओपन|हटा)").Replace("{number}", $"(?:{numbers}|[0-9]+)")}(?= |$)"), rule[1].GetString()!));
        NameSounds.AddRange(json.GetProperty("names").EnumerateObject().Select(n => (n.Name, WakeName.Sound(n.Name))));
        var en = Lexicon.English;
        English.UnionWith([.. en.Verbs, .. en.SmallWords, .. en.Reaching, .. en.TypingWords, .. en.Questions.SelectMany(Text.Words), .. en.Kinds.Select(k => k.Word), .. en.Alike.SelectMany(a => a), .. en.Numbers.Keys,
            "tabs", "windows", "window", "screen", "volume", "computer", "app", "please", "bottom", "top", "bigger", "smaller", "left", "right", "time", "today", "weather", "news", "music"]);
    }

    /// <summary>For the tests: builds every pattern, which throws when one is written wrongly.</summary>
    internal static int BuildAll() => Rules.Count(r => r.Pattern.Value is not null) + Misheard.Count;

    // Spelling -------------------------------------------------------------------------------

    private const string Matra = "\u093E-\u094C";
    /// <summary>One spelling for what sounds alike: long and short vowels, dots and signs that people and recognizers write as they like.</summary>
    internal static string Clean(string text)
    {
        var said = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
            said.Append(c switch
            {
                '\u093C' or '\u200C' or '\u200D' => "", '\u0901' => "\u0902", '\u0949' or '\u0945' => c == '\u0949' ? "\u094B" : "\u0947", '\u0911' => "\u0913", '\u090D' => "\u090F", '\u0948' => "\u0947", '\u0910' => "\u090F",
                '\u0940' => "\u093F", '\u0942' => "\u0941", '\u0908' => "\u0907", '\u090A' => "\u0909", >= '\u0966' and <= '\u096F' => ((char)('0' + (c - '\u0966'))).ToString(), '\u0964' or '\u0965' => ".",
                _ => c.ToString(),
            });
        // One sign for a vowel is all that a letter can have; recognizers sometimes write two.
        var word = Regex.Replace(said.ToString(), "[\u093E-\u094C]+(?=[\u093E-\u094C])", "");
        word = Regex.Replace(word, "([\u093F-\u094C])\u094D", "$1\u0902");
        word = Regex.Replace(word, "\u0902\u094D", "\u0902");
        word = Regex.Replace(word, "[\u0928\u0923]\u094D(?=[\u0915-\u0918\u091A-\u091D\u091F-\u0922\u0924-\u0927\u0938])|\u092E\u094D(?=[\u092A-\u092D])", "\u0902");
        return Regex.Replace(word, "(?<=[\u0915-\u0939" + Matra + "])\u092F\u0947(?= |$)", "\u090F");
    }

    private const string Give = "(?: (?:दो|दे|दें|दुं|दिजिए|दिजिएगा|देना|देते|लो|लें|ले|लिजिए|लेना|डालो|डाल दो|जाओ|रखो))?";
    /// <summary>"करना है", "कर सकते हो": wished for or asked for, and not told of what is.</summary>
    private const string Wish = "ना(?: (?:हे|हें|होगा|पडेगा|चाहिए|चाहता हुं|चाहति हुं))?", Can = " (?:सकते हो|सकते हें|सकता हे|सकति हो|सकति हे|सकोगे|पाओगे)";
    private static readonly string Do = $"(?:(?:कर(?:ो|े|ें|िए|िएगा|ा|ि|के)?|किजिए|किजिएगा|मारो|मार){Give}|कर{Wish}|कर{Can}|करदो|करदे|कर के)";

    /// <summary>"खोल" stands for खोलो, खोलें, खोल दो, खोलिए…; "ओपन +" for ओपन करो and all that goes with it; "=" for just that.</summary>
    private static string Form(string form)
    {
        if (form[0] == '=') return Regex.Escape(Clean(form[1..]));
        if (form.EndsWith(" +", StringComparison.Ordinal)) return Regex.Escape(Clean(form[..^2])) + " " + Do;
        var stem = Clean(form);
        var ends = Regex.IsMatch(stem, $"[{Matra}]$") ? "(?:ओ|एं|ए|इए|इएगा|कर)?" : "(?:ो|े|ें|िए|िएगा|कर)?";
        return Regex.Escape(stem) + $"(?:{ends}(?: कर| के)?{Give}|{Wish}|{Can})";
    }

    private static bool IsDevanagari(char c) => c is >= '\u0900' and <= '\u097F';
    public static bool Has(string text) => text.Any(IsDevanagari);

    public static bool Is(string text) => Regex.IsMatch(text, "^\\W*[\u0900-\u097F]") || IsLatin(text);

    private static readonly HashSet<string> LatinVerbs =
    [
        "karo", "kro", "kardo", "krdo", "karde", "karna", "karen", "kholo", "kholna", "kholiye", "jao", "chalao", "bajao", "lagao", "likho", "likhna", "dalo", "daalo", "dabao", "dikhao", "batao", "padho", "roko", "ruko", "hatao", "mitao",
        "dhundo", "dhoondo", "dhundho", "dhoondho", "khojo", "badhao", "ghatao", "bhejo", "banao", "sunao", "chuno", "haan", "nahi", "nahin",
    ];

    /// <summary>"Chrome kholo", "das tab band karo": Hindi in Latin letters, as people type it.</summary>
    private static bool IsLatin(string text) => !Has(text) && Text.Words(text) is var words && (words.Any(LatinVerbs.Contains) || (words is [.., "kar", "do"] or [.., "khol", "do"] or [.., "bata", "do"]));

    /// <summary>Each word as rules know it, and as it was said. "Kardo" is two words, and was said once.</summary>
    private static IEnumerable<(string Clean, string Heard)> Pairs(string text, bool isLatin)
    {
        // "वाई-फाई"
        foreach (var word in Regex.Replace(text, "(?<=[\u0900-\u097F])-(?=[\u0900-\u097F])", " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var own = isLatin && FromLatin.TryGetValue(word.Trim(',', '.', '!', '?').ToLowerInvariant(), out var known) ? known.Split(' ') : Unglued(word);
            for (var i = 0; i < own.Length; i++)
                yield return (Clean(own[i]).Trim('.', ',', '!', '?', ':', ';', '"', '\u201C', '\u201D', '\'').ToLowerInvariant(), own.Length == 1 || !isLatin ? own.Length == 1 ? word : own[i] : i == 0 ? word : "");
        }
    }

    // Words ----------------------------------------------------------------------------------

    private static List<Token> Read(string text, bool isLatin = false)
    {
        var pairs = Pairs(text, isLatin).ToList();
        var (raw, clean) = (pairs.Select(p => p.Heard).ToList(), pairs.Select(p => p.Clean).ToList());
        var tokens = new List<Token>();
        for (var i = 0; i < raw.Count;)
        {
            if (clean[i].Length == 0) { i++; continue; }
            Token? token = null;
            var used = 1;
            for (var n = Math.Min(7, raw.Count - i); n > 0 && token is null; n--)
            {
                var said = string.Join(' ', clean.Skip(i).Take(n));
                var heard = string.Join(' ', raw.Skip(i).Take(n)).Trim();
                var follows = i + n < raw.Count ? clean[i + n] : "";
                var isKnown = Known.TryGetValue(said, out var known);
                if (Verbs.FirstOrDefault(v => v.Whole.IsMatch(said)) is { } verb)
                    // "सेव पर क्लिक करो": the word on a button, and not something to do yet.
                    token = verb.Bare.Contains(said) && Before.Contains(follows) ? new(isKnown ? known.Key : verb.Name, heard, Kind.Word) : new($"<{verb.Name}>", heard, Kind.Verb);
                else if (isKnown) token = new(known.Key, heard, known.Kind);
                if (token is not null) used = n;
            }
            token ??= Numbers.TryGetValue(clean[i], out var number) ? new(number.ToString(System.Globalization.CultureInfo.InvariantCulture), raw[i], Kind.Number)
                : clean[i].All(char.IsDigit) ? new(clean[i], raw[i], Kind.Number) : new(clean[i], raw[i], Kind.Heard);
            tokens.Add(token);
            i += used;
        }
        return Counted(tokens);
    }

    /// <summary>"गुणाचार" is "गुणा चार", and "द स्टैब" is "दस टैब".</summary>
    private static string[] Unglued(string word)
    {
        var said = Clean(word);
        return said.StartsWith("गुणा", StringComparison.Ordinal) && Numbers.ContainsKey(said[4..]) ? ["गुणा", said[4..]] : [word];
    }

    /// <summary>"एक सौ बीस" is one number.</summary>
    private static List<Token> Counted(List<Token> tokens)
    {
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Kind != Kind.Number || tokens[i + 1].Kind != Kind.Number || !int.TryParse(tokens[i].Key, out var one) || !int.TryParse(tokens[i + 1].Key, out var two)) continue;
            var sum = two is 100 or 1000 && one < two ? one * two : one is >= 100 and < 100000 && two < 100 && one % 100 == 0 ? one + two : -1;
            if (sum < 0) continue;
            tokens[i] = new(sum.ToString(System.Globalization.CultureInfo.InvariantCulture), tokens[i].Heard + " " + tokens[i + 1].Heard, Kind.Number);
            tokens.RemoveAt(i-- + 1);
            if (i >= 0) i--;
        }
        return tokens;
    }

    // Rules ----------------------------------------------------------------------------------

    private static readonly Regex Slot = new(@"\{(\w+)\}", Plain);

    /// <summary>One clause; null when no rule knows it.</summary>
    private static string? Clause(List<Token> all, int from, int to, AppIndex? apps)
    {
        // "को" says no more than the verb after it does.
        var kept = Enumerable.Range(from, to - from).Where(i => all[i].Kind != Kind.Dropped && !(all[i].Key == "को" && i + 1 < to && all[i + 1].Kind == Kind.Verb)).ToList();
        if (kept.Count == 0) return null;
        var starts = new List<int>();
        var said = new StringBuilder(" ");
        foreach (var i in kept) { if (starts.Count > 0) said.Append(' '); starts.Add(said.Length); said.Append(all[i].Key); }
        var text = said.ToString();
        var lowered = text.ToLowerInvariant();
        foreach (var rule in Rules)
        {
            if (rule.Needs.Length > 0 && !rule.Needs.Any(n => lowered.Contains(n, StringComparison.Ordinal))) continue;
            if (rule.Pattern.Value.Match(text) is not { Success: true } match) continue;
            (int First, int Last) Span(Group g) => (starts.FindLastIndex(s => s <= g.Index), starts.FindLastIndex(s => s < g.Index + g.Length));
            if (match.Groups["name"] is { Success: true } named && Span(named) is var (n1, n2) && Enumerable.Range(n1, n2 - n1 + 1).Any(i => all[kept[i]].Kind != Kind.Name)) continue;
            // "नाम में": the field is one that has a name, and no half sentence.
            if (match.Groups["field"] is { Success: true } field && Span(field) is var (f1, f2) && f2 - f1 > 2) continue;
            if (match.Groups.Cast<Group>().Any(g => g.Success && !char.IsDigit(g.Name[0]) && g.Name != "n" && And.Contains(all[kept[Span(g).First]].Key))) continue;
            var fieldName = match.Groups["field"] is { Success: true } f ? Named(Span(f), false) : rule.English.Contains("{it} field", StringComparison.Ordinal) ? all[kept[0]].Key : "";
            return Slot.Replace(rule.English, m => m.Groups[1].Value switch
            {
                "n" => match.Groups["n"].Value,
                "text" => Words(Span(match.Groups["text"]), NameFields.Contains(fieldName)),
                "app" => Named(Span(match.Groups["app"]), true),
                "it" => all[kept[0]].Key == "this" && kept.Count > 1 && all[kept[1]].Kind == Kind.Word ? "this " + all[kept[1]].Key : all[kept[0]].Key,
                var slot => Named(Span(match.Groups[slot]), false),
            }).Trim();
        }
        return null;

        // What was said, with everything that rules pass over, since it is to be typed or searched for.
        string Words((int First, int Last) span, bool inLatin)
        {
            var (first, last) = (span.First == 0 ? from : kept[span.First - 1] + 1, span.Last + 1 < kept.Count ? kept[span.Last + 1] : to);
            while (first < last && all[first].Key is "को" or "कि" && first < kept[span.First]) first++;
            while (last - 1 > kept[span.Last] && all[last - 1].Key == "को") last--;
            var those = all.GetRange(first, last - first);
            if (those.All(IsEnglish)) return string.Join(' ', those.Select(t => Has(t.Heard) ? t.Key : t.Heard));
            return inLatin ? string.Join(' ', those.Select(t => t.Kind is Kind.Word or Kind.Name or Kind.Number ? t.Key : Capital(Latin(t.Heard)))) : string.Join(' ', those.Select(t => t.Heard));
        }

        string Named((int First, int Last) span, bool isApp)
        {
            var parts = kept.Skip(span.First).Take(span.Last - span.First + 1).Select(i => all[i]).Where(t => !(Before.Contains(t.Key) || t.Key is "वाला" or "वालि" or "वाले")).ToList();
            var unknown = isApp ? string.Concat(parts.Where(t => t.Kind == Kind.Heard).Select(t => t.Heard)) : "";
            if (unknown.Length > 0 && parts.All(t => t.Kind == Kind.Heard) && Nearest(Latin(string.Join(' ', parts.Select(t => t.Heard))), apps) is { } near) return near;
            return string.Join(' ', parts.Select(t => t.Kind == Kind.Heard ? isApp ? Capital(Latin(t.Heard)) : t.Heard : t.Key.Trim('<', '>')));
        }
    }

    /// <summary>"हेलो" is "hello" in other letters, and "गाना" is a Hindi word for a song.</summary>
    private static bool IsEnglish(Token token) => token.Kind == Kind.Name || (token.Kind != Kind.Verb && !Has(token.Heard) && !FromLatin.ContainsKey(token.Heard.ToLowerInvariant()))
        || token.Kind == Kind.Word && SoundsLike(token.Heard, token.Key);

    private static string Capital(string word) => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..];

    /// <summary>The app or site that sounds most like it; null when none does.</summary>
    private static string? Nearest(string said, AppIndex? apps)
    {
        var sound = WakeName.Sound(said);
        if (sound.Length < 3) return null;
        var (name, off) = NameSounds.Concat((apps?.Names ?? []).Concat(Urls.SiteNames).Select(n => (Name: n, Sound: WakeName.Sound(n)))).Where(n => n.Sound.Length >= 3)
            .Select(n => (n.Name, Off: WakeName.Distance(n.Sound, sound) / Math.Max(n.Sound.Length, sound.Length))).MinBy(n => n.Off);
        return off <= 0.26 ? name : null;
    }

    // Requests -------------------------------------------------------------------------------

    private static readonly Regex Clock = new("(?:कितने|क्या).*(?:बजे|समय|टाइम|वक्त)|(?:समय|टाइम|वक्त).*(?:क्या|कितना|बता|बोल)", Plain);
    private static readonly Regex Tabs = new("^(?:\\S+ ){0,2}(?:(?<many>कितन\\S)|कौन\\S* कौन\\S*|कौन स\\S|कोन स\\S) (?:\\S+ )?(?:टैब|टेब|कैब)(?:\\S*)(?: \\S+){0,3}? (?:खुल|ओपन)\\S*(?: \\S+)?$", Plain);
    private static readonly Regex Today = new("(?:आज|आज की|आज कि).*(?:तारिख|डेट)|(?:तारिख|डेट).*(?:क्या|बता)", Plain);
    private static readonly Regex Weekday = new("आज.*(?:कोन सा|कोनसा|कौन सा|कौनसा) (?:दिन|वार)|आज क्या (?:दिन|वार)", Plain);
    private static readonly Regex Sum = new(@"^(?<a>\d+(?:\.\d+)?)(?: (?<op>गुणा|इंटु|टाइम्स|मल्टिप्लाइ|जोड|प्लस|धन|और|घटा|माइनस|<lower>|भाग|डिवाइड|बटा|डिवाइडेड बाइ|परसेंट ऑफ)(?: बाइ)? (?<b>\d+(?:\.\d+)?))+(?: (?:कितना|कितने|क्या|बराबर|कितनि).*| <tell>)?$", Plain);

    /// <summary>"सौ में से तीस घटाओ", "पांच को चार से गुणा करो".</summary>
    private static readonly Regex Turned = new(@"^(?<a>\d+) (?:में से|में|को|से) (?<b>\d+) (?:से |को )?(?<op>घटा|<lower>|माइनस|जोड|प्लस|गुणा|भाग)\S*(?: \S+){0,3}$", Plain);
    private static readonly Regex Big = new(@"^\s*(?:बड़ा|बड़ा|बडा|बिग|bada)\s+(?:काम|जॉब|kaam|kam|job)[\s:,]+(?:है\s+|hai\s+)?(?<job>.+)$", RegexOptions.IgnoreCase | Plain);
    private static readonly Regex Not = new("(?:^| )(?:मत|न) (?:कर|खोल|लिख|भेज|जा|चला|हटा|मिटा|रोक|दबा)", Plain);

    /// <summary>
    /// "सारे कैब बंद करो": short words are misheard now and then, and beside "all" and "close" it is plain which one was meant.
    /// Not where words are to be written or looked for.
    /// </summary>
    internal static string Mended(string text)
    {
        if (!Has(text) || !Opening.IsMatch(text) || Dictating.IsMatch(text)) return text;
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var (heard, meant) in Misheard)
        {
            var clean = string.Join(' ', words.Select(w => Clean(w).Trim('.', ',', '!', '?') is { Length: > 0 } c ? c.Replace(' ', '_') : "_"));
            foreach (var match in heard.Matches(clean).Reverse())
            {
                var first = clean.AsSpan(0, match.Index).Count(' ');
                words.RemoveRange(first, match.Value.Count(c => c == ' ') + 1);
                words.InsertRange(first, meant.Split(' '));
            }
        }
        return string.Join(' ', words);
    }

    private static readonly Regex Opening = new("बंद|खो|खु|घो|खल|को ?लो|कूलो|क्लोज|ओपन|हटा|अग|अब|अद|पि|पछ|(?:स्क|सक|स्र|रो)[^ ]* कर"), Dictating = new("लिख|टाइप|सर्च|ढूंढ|ढूँढ|खोज|भेज");

    /// <summary>The whole request in English; null when some of it is not known here.</summary>
    public static string? InEnglish(string said, AppIndex? apps = null)
    {
        var request = Mended(said);
        var isLatin = IsLatin(request);
        if (!isLatin && !Has(request)) return null;
        if (Big.Match(said) is { Success: true } big) return Remember("big job: " + big.Groups["job"].Value, request);
        var bare = string.Join(' ', Pairs(request, isLatin).Select(p => p.Clean));
        // "बंद मत करो": told not to, it stops.
        if (Not.IsMatch(bare)) return "stop";
        if (Whole.TryGetValue(Regex.Replace(bare, @"\s+", " "), out var whole)) return whole;
        var tokens = Read(request, isLatin);
        if (tokens.Count == 0) return null;
        if (SumOf(tokens) is { } sum) return Remember(sum, request);

        if (PagesOf(tokens) is { } pages) return Remember(pages, request);

        var parts = new List<string>();
        var from = 0;
        while (from < tokens.Count)
        {
            string? part = null;
            var end = 0;
            // A clause ends with its verb. "लिखो आज मौसम अच्छा है" goes on after it.
            for (var i = from; i < tokens.Count && part is null; i++)
            {
                if (tokens[i].Kind != Kind.Verb && i + 1 < tokens.Count) continue;
                end = i + 1;
                // "टैब खोलो क्रोम में": the place comes after the verb.
                if (end + 1 < tokens.Count && tokens[end].Kind == Kind.Name && tokens[end + 1].Key is "में" or "पर" && (end + 2 == tokens.Count || And.Contains(tokens[end + 2].Key)))
                {
                    List<Token> turned = [tokens[end], tokens[end + 1], .. tokens.GetRange(from, end - from)];
                    if ((part = Clause(turned, 0, turned.Count, apps)) is not null) { end += 2; break; }
                }
                part = Clause(tokens, from, end, apps);
                if (part is null && And.Contains(tokens[from].Key) && Clause(tokens, from + 1, end, apps) is { } after) part = parts.Count == 0 ? "and " + after : after;
            }
            if (part is null) return parts.Count > 0 && tokens.Skip(from).All(t => t.Kind == Kind.Dropped) ? Remember(string.Join(" and ", parts), request) : AsTime(bare, request);
            parts.Add(part);
            from = end;
        }
        // "यह पढ़ो और बताओ" and all that asks for something is a question, whatever verb it ends with.
        return Remember(string.Join(" and ", parts), request);
    }

    /// <summary>
    /// "क्रोम में दो टैब खोलो, पहले में यूट्यूब और दूसरे में इंस्टाग्राम": sites, each with its place before or behind it. The
    /// order stays as it was said, and `PageWords` knows both.
    /// </summary>
    private static string? PagesOf(List<Token> tokens)
    {
        var (count, browser) = ("", "");
        var said = new List<(string Text, bool IsPlace)>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var (key, _, kind) = tokens[i];
            var next = i + 1 < tokens.Count ? tokens[i + 1].Key : "";
            if (kind == Kind.Dropped || And.Contains(key) || key is "tab" or "new" or "में" or "पर" or "को" or "<open>" or "<make>" or "<go>" or "<do>") continue;
            if (kind == Kind.Name && Urls.BrowserNamed(key.ToLowerInvariant()) is not null) browser = key;
            else if (kind == Kind.Name && Urls.HomeOf(key) is not null) said.Add((key, false));
            else if (kind == Kind.Number && key == "1" && next is "tab" or "में") said.Add(("in one tab", true));
            else if (kind == Kind.Number && count.Length == 0 && next is "tab" or "new") count = key;
            else if (key is "other" or "next") said.Add(("in another tab", true));
            else if (key.StartsWith("the ", StringComparison.Ordinal) && next is "tab" or "में") said.Add(($"in {key} tab", true));
            else return null;
        }
        if (said.Count(s => !s.IsPlace) is var sites && (sites == 0 || (sites == 1 && !said.Any(s => s.IsPlace)))) return null;
        var isBefore = said[0].IsPlace;
        var text = new StringBuilder();
        foreach (var (word, isPlace) in said) text.Append(text.Length == 0 ? "" : isPlace == isBefore || !said.Any(s => s.IsPlace) ? ", " : " ").Append(word);
        var english = count.Length > 0 ? $"open {count} tabs{(browser.Length > 0 ? " in " + browser : "")}, {text}" : $"{(isBefore ? "" : "open ")}{text}{(said.Any(s => s.IsPlace) ? "" : " in separate tabs")}{(browser.Length > 0 ? " in " + browser : "")}";
        return PageWords.Parse(english) is null ? null : english;
    }

    private static string? AsTime(string bare, string request) =>
        Clock.IsMatch(bare) && Text.Words(bare).Count <= 6 ? Remember("what time is it", request) : Tabs.Match(bare) is { Success: true } tabs ? Remember(tabs.Groups["many"].Success ? "how many tabs are open" : "which tabs are open", request) : Weekday.IsMatch(bare) ? Remember("what day is it today", request) : Today.IsMatch(bare) ? Remember("what is the date today", request) : null;

    private static string? SumOf(List<Token> tokens)
    {
        var said = string.Join(' ', tokens.Where(t => t.Kind != Kind.Dropped).Select(t => t.Key));
        if (Turned.Match(said) is { Success: true } turned)
            return $"what is {turned.Groups["a"].Value} {(turned.Groups["op"].Value[..2] switch { "जो" or "प्" => "plus", "गु" => "times", "भा" => "divided by", _ => "minus" })} {turned.Groups["b"].Value}";
        if (Sum.Match(said) is not { Success: true } sum) return null;
        var text = new StringBuilder("what is " + sum.Groups["a"].Value);
        for (var i = 0; i < sum.Groups["op"].Captures.Count; i++)
            text.Append(sum.Groups["op"].Captures[i].Value switch
            {
                "गुणा" or "इंटु" or "टाइम्स" or "मल्टिप्लाइ" => " times ", "घटा" or "माइनस" or "<lower>" => " minus ", "भाग" or "डिवाइड" or "बटा" or "डिवाइडेड बाइ" => " divided by ", _ => " plus ",
            }).Append(sum.Groups["b"].Captures[i].Value);
        return text.ToString();
    }

    /// <summary>Something to be answered, and not done.</summary>
    public static bool IsQuestion(string text) =>
        Is(text) && Read(text, IsLatin(text)) is { Count: > 0 } tokens && (tokens.Any(t => t.Kind == Kind.Heard && Ask.Contains(t.Key)) || tokens[^1].Key is "<tell>" or "<read>" || text.TrimEnd().EndsWith('?') || tokens.Any(t => t.Heard is "सारांश" or "मतलब"));

    /// <summary>
    /// Whether it was said to the PC and not among people: "... बताओ" and all that ends by telling to do something, and what
    /// asks about the page. "मुझे जाना है" is none.
    /// </summary>
    public static bool IsRequest(string text)
    {
        if (!Is(text) || Read(text, IsLatin(text)).Where(t => t.Kind != Kind.Dropped).ToList() is not { Count: > 1 } tokens) return false;
        return tokens[^1].Kind == Kind.Verb && !Wished.IsMatch(Clean(tokens[^1].Heard)) || IsQuestion(text) && tokens.Any(t => OnThePc.Contains(t.Key));
    }

    private static readonly Regex Wished = new("ना(?: |$)", Plain);
    private static readonly HashSet<string> OnThePc = ["page", "window", "screen", "video", "email", "mail", "tab", "app", "website", "file", "स्क्रिन", "विडियो", "लेख", "वेबसाइट"];

    // What was said, for whoever understands Hindi ----------------------------------------------

    private static readonly ConcurrentQueue<(string English, string Said)> Lately = new();

    internal static string Remember(string english, string said)
    {
        Lately.Enqueue((Text.Normalized(english), said.Trim()));
        while (Lately.Count > 12) Lately.TryDequeue(out _);
        return english;
    }

    /// <summary>The Hindi words that a request was made of; null when it was said in English.</summary>
    public static string? Original(string english) => Lately.LastOrDefault(l => l.English == Text.Normalized(english)).Said;

    public const string Instructions =
        """
        A person speaks Hindi, often mixed with English, to their Windows PC. Say the same as one short command in English, the way people talk to a PC: verb first.
        Names, titles and songs in Latin letters. Words that are to be typed, written or sent stay as they were said, in quotation marks. Speech recognition wrote it down: a word that makes no sense is one that sounds like it.
        Write only the command.
        राहुल को मैसेज भेजो कि मैं देर से आऊंगा -> send Rahul a message saying "मैं देर से आऊंगा"
        सबसे सस्ता वाला चुनो -> select the cheapest one
        पुरानी फाइलें हटाओ -> delete the old files
        """;

    /// <summary>What no rule knows, the small model puts into English.</summary>
    public static async Task<string> InEnglishAsync(string request, IModel model, CancellationToken ct)
    {
        var said = Text.OneLine(request, 400);
        try
        {
            var english = (await model.GenerateAsync(Instructions, said + " ->", 80, null, ct)).Split('\n')[0].Trim().TrimStart('-', '>', ' ').TrimEnd('.');
            return english.Length is 0 or > 300 ? request : Remember(english, request);
        }
        catch (ModelUnavailableException) { return request; }
    }

    // Two recognizers ---------------------------------------------------------------------------

    /// <summary>
    /// One recognizer writes European languages and the other Hindi, and each makes something of whatever it hears. English
    /// that is a whole command stays English; what ends in a Hindi verb, or is made of Hindi words, is Hindi.
    /// </summary>
    public static string Choose(string other, string hindi, WakeName name, AppIndex apps, Func<bool>? hasTabs = null)
    {
        var words = hindi.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !Has(hindi) || SpeechGate.IsWhole(other, apps, name)) return other;
        var latinRest = name.After(other);
        var used = Called(words, name);
        // Heard by the other one only: as many words are the name here.
        if (used == 0 && latinRest is not null) used = Math.Min(words.Length, Math.Max(1, Text.Words(other).Count - Text.Words(latinRest).Count));
        var rest = string.Join(' ', words.Skip(used));
        if (rest.Length == 0) return latinRest is not null ? other : name.Name;
        var call = used > 0 ? name.Name + ", " : "";
        var share = EnglishShare(latinRest ?? other);
        if (InEnglish(rest, apps) is { } english && (english is "yes" or "no" or "stop" or "again" || IsHindi(Mended(rest))))
        {
            // A cough is no yes.
            if (english == "yes" && other.Length == 0) return other;
            // "टैब" with its first sound lost is "ऐप". One tab less is no harm; a browser that is gone is.
            if (english == "close this window" && rest.Contains("ऐप") && hasTabs?.Invoke() == true) english = "close this tab";
            // In English the verb stands first, in Hindi last.
            var latin = Text.Words(latinRest ?? other);
            var isCommand = Grammar.Parse(latinRest ?? other) is not null && share >= 0.75 || share >= 0.3 && latin.Count > 0 && Lexicon.English.Verbs.Contains(latin[0]) && !Read(rest).Any(IsHindiVerb);
            return isCommand || share >= 0.8 && latin.Count >= 5 ? other : call + english;
        }
        var those = words.Skip(used).Select(Clean).ToList();
        var isHindi = those.Count(Small.Contains) / (double)those.Count >= 0.34 || Read(rest).Any(t => t.Kind == Kind.Verb && Has(t.Heard) && t.Heard.Contains(' '));
        // Told in Hindi to do something: English of the same sound says less then.
        return isHindi && share < 0.5 || IsRequest(rest) && share < 0.8 && Grammar.Parse(latinRest ?? other) is null ? call + rest : other;
    }

    /// <summary>"सर्च फॉर चीप फ्लाइट्स" is English in other letters: nothing in it is a Hindi word.</summary>
    private static bool IsHindi(string text) => Read(text).Any(t => t.Kind switch
    {
        Kind.Verb => IsHindiVerb(t), Kind.Word => !IsEnglish(t), Kind.Number => false, _ => t.Heard == "लो" || Small.Contains(Clean(t.Heard)),
    });

    /// <summary>"सर्च करो" and "खोलो", but not "सर्च".</summary>
    private static bool IsHindiVerb(Token token) => token.Kind == Kind.Verb && (token.Heard.Contains(' ') || !SoundsLike(token.Heard, token.Key.Trim('<', '>')));

    private static bool SoundsLike(string heard, string english) =>
        (WakeName.Sound(Latin(heard)), WakeName.Sound(english)) is var (a, b) && WakeName.Distance(a, b) <= 0.36 * Math.Max(a.Length, b.Length);

    internal static bool IsEnglishWord(string word) => English.Contains(word);

    internal static double EnglishShare(string text) => Text.Words(text) is { Count: > 0 } words ? words.Count(English.Contains) / (double)words.Count : 0;

    /// <summary>How many of the first words are the name, by their sound; 0 when it was not called.</summary>
    private static int Called(string[] words, WakeName name)
    {
        var said = string.Join(' ', words.Select(w => Clean(w) is "हे" or "हेलो" or "हाय" or "ओके" or "अरे" or "सुनो" or "ए" ? "hey" : Latin(w)));
        return name.After(said) is { } rest ? words.Length - rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length : 0;
    }

    // Letters ------------------------------------------------------------------------------------

    private const string Consonants = "कखगघङचछजझञटठडढणतथदधनपफबभमयरलवशषसह";
    private static readonly string[] InLatin = ["k", "kh", "g", "gh", "n", "ch", "chh", "j", "jh", "n", "t", "th", "d", "dh", "n", "t", "th", "d", "dh", "n", "p", "f", "b", "bh", "m", "y", "r", "l", "v", "sh", "sh", "s", "h"];
    private static readonly Dictionary<char, string> Vowels = new()
    {
        ['अ'] = "a", ['आ'] = "a", ['इ'] = "i", ['ई'] = "i", ['उ'] = "u", ['ऊ'] = "u", ['ए'] = "e", ['ऐ'] = "ai", ['ओ'] = "o", ['औ'] = "au", ['ऑ'] = "o", ['ऍ'] = "e", ['ऋ'] = "ri",
        ['\u093E'] = "a", ['\u093F'] = "i", ['\u0940'] = "i", ['\u0941'] = "u", ['\u0942'] = "u", ['\u0943'] = "ri", ['\u0947'] = "e", ['\u0948'] = "ai", ['\u094B'] = "o", ['\u094C'] = "au", ['\u0949'] = "o", ['\u0945'] = "e",
    };

    /// <summary>"राहुल शर्मा" as "rahul sharma": the way a name would be spelled, more or less.</summary>
    public static string Latin(string text) => string.Join(' ', text.Split(' ').Select(OneInLatin));

    private static string OneInLatin(string word)
    {
        if (!Has(word)) return word;
        var said = word.Normalize(NormalizationForm.FormD).Replace("\u093C", "").Replace("\u200D", "").Replace("\u200C", "");
        // Each sound with the vowel after it; "?" is the short a that may not be spoken.
        var sounds = new List<(string Consonant, string Vowel)>();
        for (var i = 0; i < said.Length; i++)
        {
            var c = said[i];
            if (Consonants.IndexOf(c) is >= 0 and var at)
            {
                var next = i + 1 < said.Length ? said[i + 1] : ' ';
                if (next == '\u094D') { sounds.Add((InLatin[at], "")); i++; }
                else if (next is >= '\u093E' and <= '\u094C' && Vowels.TryGetValue(next, out var vowel)) { sounds.Add((InLatin[at], vowel)); i++; }
                else sounds.Add((InLatin[at], "?"));
            }
            else if (Vowels.TryGetValue(c, out var own)) sounds.Add(("", own));
            else if (c is '\u0902' or '\u0901') sounds.Add((i + 1 < said.Length && said[i + 1] is 'प' or 'ब' or 'फ' or 'भ' ? "m" : "n", ""));
            else if (!IsDevanagari(c)) sounds.Add((c.ToString(), ""));
        }
        var result = new StringBuilder();
        for (var i = 0; i < sounds.Count; i++)
        {
            var (consonant, vowel) = sounds[i];
            if (vowel == "?")
            {
                var isSilent = i == sounds.Count - 1 ? i > 0 : i > 0 && sounds[i - 1].Vowel is not "" and not "?" && sounds[i + 1] is (not "", not "" and not "?");
                vowel = isSilent ? "" : "a";
                sounds[i] = (consonant, vowel);
            }
            result.Append(consonant).Append(vowel);
        }
        return result.ToString();
    }

    // The screen ------------------------------------------------------------------------------------

    private static readonly Regex OfAThing = new(@"^(?:click|open|select|choose|press|delete|clear|turn (?:on|off)|close|download|share|accept|reject|read|show me|where is)\b", RegexOptions.IgnoreCase | Plain);
    public static bool NamesAThing(string request) => Has(request) && OfAThing.IsMatch(request);

    /// <summary>"click राहुल" on a screen that says "Rahul Sharma" is "click Rahul". What stands there in Hindi stays.</summary>
    public static string OnScreen(string request, IEnumerable<string> labels)
    {
        var all = labels.ToList();
        var there = all.SelectMany(Text.Words).Where(w => w.Length > 1).Distinct().ToList();
        var sounds = there.Where(w => !Has(w)).Select(w => (Word: w, Sound: WakeName.Sound(w))).ToList();
        return string.Join(' ', request.Split(' ').Select(word =>
        {
            if (!Has(word) || there.Contains(Text.Normalized(word))) return word;
            var clean = Clean(word);
            if (there.FirstOrDefault(w => Has(w) && Clean(w) == clean) is { } own) return own;
            var sound = WakeName.Sound(Latin(word));
            var near = sounds.Select(s => (s.Word, Off: WakeName.Distance(s.Sound, sound) / Math.Max(1, Math.Max(s.Sound.Length, sound.Length)))).OrderBy(s => s.Off).FirstOrDefault((Word: "", Off: 9));
            return near.Off <= 0.25 ? near.Word : all.Any(Has) ? word : Latin(word);
        }));
    }
}
