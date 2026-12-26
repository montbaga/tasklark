using System.Text.RegularExpressions;

namespace Tasklark;

public enum Direction { Up, Down }

public enum WindowPlace
{
    Maximize, Minimize, Restore, LeftHalf, RightHalf, TopHalf, BottomHalf, TopLeft, TopRight, BottomLeft, BottomRight, Center,
    OtherScreen, HalfWidth, Narrower, Wider, Shorter, Taller, Smaller, Bigger,
}

/// <summary>A request the rules understand on their own, without the model.</summary>
public abstract record Command
{
    public sealed record Scroll(Direction Direction, int Amount) : Command;
    /// <summary>`Name` is looked up in keymap.json, for the app in front.</summary>
    public sealed record Shortcut(string Name) : Command
    {
        /// <summary>"next_tab" for a person: "next tab".</summary>
        public string Verb => Name.Replace('_', ' ').Replace("prev ", "previous ");
        public int Times { get; init; } = 1;
    }
    public sealed record Find(string Text) : Command;
    public sealed record Press(KeyCombo Keys) : Command { public int Times { get; init; } = 1; }
    public sealed record Type(string Text) : Command;
    /// <summary>No name: the app in front.</summary>
    public sealed record Quit(string Name) : Command;
    public sealed record CloseWindow(string? AppName) : Command;
    /// <summary>Tabs or whole windows, as many as there are. `About`: only those of this app or page.</summary>
    public sealed record CloseAll(bool Tabs) : Command
    {
        public string? About { get; init; }
        public string? App { get; init; }
        /// <summary>All but the one in front.</summary>
        public bool ButThis { get; init; }
        public string? Except { get; init; }
        /// <summary>"Close them all": whatever is in front has to say what they are.</summary>
        public bool IsThem { get; init; }
    }
    public sealed record Open(IReadOnlyList<string> Names) : Command;
    public sealed record OpenUrl(string Url, string? Browser) : Command
    {
        /// <summary>The name it was called by, when nothing but the name was said: an app of that name goes first.</summary>
        public string? Site { get; init; }
        /// <summary>The site that is searched, when no browser was named: an app of that name searches better.</summary>
        public string? Searches { get; init; }
        /// <summary>What the whole web is searched for: on a site that was just opened it is searched there.</summary>
        public string? Words { get; init; }
        /// <summary>"In the second tab": an empty one that is there already is used for it.</summary>
        public int? Tab { get; init; }
        /// <summary>Only this one page was asked for: then that tab may hold another page so far.</summary>
        public bool IsAlone { get; init; }
        /// <summary>One of several, each in a tab of its own.</summary>
        public bool IsNew { get; init; }
    }
    /// <summary>To a tab that is there, counted from the left; 9 is the last one.</summary>
    public sealed record ToTab(int Number) : Command;
    public sealed record Point(string Target) : Command;
    /// <summary>"Click this", "what does this do?": whatever is under the mouse.</summary>
    public sealed record UnderMouse(bool Click) : Command;
    public sealed record Repeat : Command;
    public sealed record Stop : Command;
    public sealed record Place(WindowPlace Where) : Command;
    /// <summary>`Amount`: seconds for a place in what plays, percent for the volume.</summary>
    public sealed record Media(MediaAct Act, double Amount = 0) : Command;
    /// <summary>`In`: a folder by its name, or "it" for the one made last; null for where the person is.</summary>
    public sealed record MakeFile(bool IsFolder, string Name, string? In) : Command { public string Text { get; init; } = ""; }
    /// <summary>No name: what was made last.</summary>
    public sealed record OpenFile(string Name, bool IsFolder) : Command { public string? In { get; init; } }
    /// <summary>To the recycle bin, never for good.</summary>
    public sealed record DeleteFile(string Name, bool IsFolder, string? In) : Command;
    /// <summary>To a folder, or to a new name where it is.</summary>
    public sealed record MoveFile(string Name, bool IsFolder, string To) : Command
    {
        public bool Renames { get; init; }
        public bool Copies { get; init; }
        public string? In { get; init; }
    }
    /// <summary>More words for the file that was made last.</summary>
    public sealed record WriteFile(string Text) : Command;
}

public static class Grammar
{
    /// <summary>The commands a request is made of; null as soon as one clause is not a plain command.</summary>
    public static IReadOnlyList<Command>? Parse(string request)
    {
        var said = Phrasing.WithoutOpening(request);
        if (said.Length == 0) return null;
        if (Clause(said) is { } whole) return whole;
        var clauses = Clauses.Split(said);
        if (clauses.Count < 2) return null;
        var all = new List<Command>();
        foreach (var clause in clauses)
        {
            if (Clause(clause) is not { } commands) return null;
            all.AddRange(commands);
        }
        return all;
    }

    /// <summary>One clause. "Press 7, 8 and 9" is one, and three keys.</summary>
    public static IReadOnlyList<Command>? Clause(string clause)
    {
        if (PageWords.Parse(Phrasing.WithoutEnding(clause)) is { } pages) return pages;
        if (Urls.ParseOpen(clause) is { } url) return [url];
        // With its polite ending first off, then as it stands: "type thanks" types that word.
        var bare = Phrasing.WithoutEnding(clause);
        if (CloseWords.Parse(bare) is { } all) return [all];
        if (FileWords.Making(bare) is { } made) return [made];
        if (FileWords.MakingSeveral(bare) is { } several) return several;
        if (FileWords.Changing(bare) is { } change) return [change];
        if (FileWords.Opening(bare) is { } file) return [file];
        if (WindowWords.Parse(bare) is { } windows) return windows;
        if (Counted(bare) is { } counted) return counted;
        if (MediaWords.Parse(bare) is { } media) return [media];
        return FromIntent(bare, clause) ?? (bare.Length == clause.Length ? null : FromIntent(clause, clause));
    }

    private const int Most = 50;
    private static readonly HashSet<string> Opens = ["open", "make", "start", "launch", "create", "add"], News = ["new", "more", "empty", "blank", "extra", "fresh", "other", "different", "separate", "single"];

    private static int? CountOf(string word) => int.TryParse(word, out var n) || Lexicon.English.Numbers.TryGetValue(word, out n) ? n is >= 1 and <= Most ? n : null : null;

    /// <summary>"Open ten Chrome tabs", "close three tabs", "press Tab five times".</summary>
    private static IReadOnlyList<Command>? Counted(string clause)
    {
        var words = Text.Words(clause);
        if (words.Count < 3) return null;
        // "... five times", "... twice"
        var (often, said) = words[^1] == "twice" ? (2, 1) : words[^1] == "times" ? (CountOf(words[^2]), 2) : ((int?)null, 0);
        if (often is { } times)
        {
            var once = Regex.Replace(clause.TrimEnd(' ', '.', '!'), @"(?:[\s,]+\S+){" + said + "}$", "");
            return FromIntent(once, once) switch
            {
                [Command.Press press] => [press with { Times = times }],
                [Command.Shortcut shortcut] => [shortcut with { Times = times }],
                _ => null,
            };
        }
        // "Open Chrome with ten tabs"
        if (Opens.Contains(words[0]) && words[^1] is "tab" or "tabs" && words.LastIndexOf("with") is >= 2 and <= 4 and var with && CountOf(words[with + 1]) is { } some && words[(with + 2)..^1].All(News.Contains))
            return [new Command.Open([string.Join(' ', words[1..with].Where(w => w is not ("the" or "my")))]), new Command.Shortcut("new_tab") { Times = some }];
        var closes = words[0] == "close";
        if (!closes && !Opens.Contains(words[0])) return null;
        var at = words.FindIndex(w => w is "tab" or "tabs" or "window" or "windows");
        if (at < 2) return null;
        var between = words[1..at];
        if (between.Any(w => w is "incognito" or "private" or "inprivate")) return null;
        int? count = CountOf(between[0]) ?? (between[0] is "a" or "an" or "another" ? 1 : null);
        if (count is not null) between.RemoveAt(0);
        var isNew = between.RemoveAll(News.Contains) > 0;
        var isTab = words[at].StartsWith("tab", StringComparison.Ordinal);
        // "Open ten tabs in Chrome"
        var after = words[(at + 1)..];
        while (after.Count > 2 && after[^1] is "browser" or "app" or "window") after.RemoveAt(after.Count - 1);
        // "... and ten tabs in it"
        if (after is ["in" or "on" or "with", "it" or "there" or "that"]) after = [];
        if (after.Count > 0)
        {
            if (between.Count > 0 || after is not ["in" or "on" or "with", _, ..]) return null;
            between = [.. after.Skip(1).Where(w => w is not ("the" or "my"))];
        }
        // "Open the Downloads tab" is one that is there already, and "open a new tab" the lexicon knows.
        if ((count is null && !isNew) || between.Count > 3 || (between.Count == 0 && count is null or 1)) return null;
        if (closes) return isTab && !isNew && between.Count == 0 ? [new Command.Shortcut("close_tab") { Times = count!.Value }] : null;
        var opening = new Command.Shortcut(isTab ? "new_tab" : "new_window") { Times = count ?? 1 };
        return between.Count == 0 ? [opening] : [new Command.Open([string.Join(' ', between)]), opening];
    }

    private static IReadOnlyList<Command>? FromIntent(string bare, string original)
    {
        // A mark can be the key itself.
        if (Regex.Match(original.Trim(), @"^(?:press|hit|push) (\S)$", RegexOptions.IgnoreCase) is { Success: true } mark && KeyCombo.Parse(mark.Groups[1].Value) is { } key) return [new Command.Press(key)];
        if (Lexicon.Understand(bare) is not { } said) return null;
        var (family, detail) = said.Intent.Split('.', 2) is [var f, var d] ? (f, d) : (said.Intent, "");
        switch (family)
        {
            case "scroll": return [ScrollOf(detail, said["n"])];
            case "again": return [new Command.Repeat()];
            case "stop": return [new Command.Stop()];
            case "key": return [new Command.Shortcut(detail)];
            case "find": return [new Command.Find(Text.Unquoted(said["text"]))];
            case "place": return [new Command.Place(PlaceOf(detail))];
            case "close": return [new Command.CloseWindow(detail == "named" ? said["app"] : null)];
            case "quit": return detail == "front" ? [new Command.Quit("")] : EndsLikeAControl(said["app"]) ? null : [new Command.Quit(said["app"])];
            case "point": return [new Command.Point(WithoutArticle(said["what"]))];
            case "this": return [new Command.UnderMouse(detail == "click")];
            case "press": return KeysOf(said["keys"]);
            case "type":
                // Just as it was said: "thanks" and "!" at the end are part of it.
                var text = Regex.Match(original.Trim(), @"^(?:type|dictate)\s+(.+)$", RegexOptions.IgnoreCase | RegexOptions.Singleline) is { Success: true } raw ? raw.Groups[1].Value : said["text"];
                // "Type hello into the search box" names a field, so the planner looks for it.
                if (FieldEntry.In(original) is not null || Regex.IsMatch(text, "^(?:in|into|on) (?:the|my) ", RegexOptions.IgnoreCase)) return null;
                return [new Command.Type(Text.Quoted(text) is { } quoted && Text.Unquoted(text) == quoted ? quoted : text)];
            case "open":
                if (EndsLikeAControl(said["app"])) return null;
                var names = Regex.Split(said["app"], @"\s*,\s*(?:and\s+)?|\s+(?:and|y|et|und|e|i|un)\s+").Where(n => n.Length > 0).Select(WithoutArticle).ToList();
                // "Open Paint and scroll up" is two clauses.
                return names.Count > 0 && !names.Any(n => Text.Words(n) is [var first, _, ..] && (first == "me" || Lexicon.IsVerb(first))) ? [new Command.Open([.. names.Select(n => n.ToLowerInvariant())])] : null;
            default: return null;
        }
    }

    /// <summary>"The Downloads tab", "the Sound section of Settings": a thing in the window, not an app.</summary>
    private static bool EndsLikeAControl(string name) =>
        Regex.IsMatch(name, @"\b(?:tab|section|page|panel|menu|pane|button|link|dialog|popup|pop-up|banner|sidebar|email|message|chat)(?: (?:of|in|on|from|about) .+)?$", RegexOptions.IgnoreCase);

    private static string WithoutArticle(string text) => Regex.Replace(text, "^(?:the|my|a|an) ", "", RegexOptions.IgnoreCase);

    private static Command.Scroll ScrollOf(string detail, string count)
    {
        var direction = detail.StartsWith("up", StringComparison.Ordinal) || detail == "start" ? Direction.Up : Direction.Down;
        if (count.Length > 0) return new(direction, Math.Clamp(int.Parse(count, System.Globalization.CultureInfo.InvariantCulture), 1, 20));
        return new(direction, detail is "end" or "start" ? 20 : detail.EndsWith("far", StringComparison.Ordinal) ? 5 : 1);
    }

    private static WindowPlace PlaceOf(string detail) => detail switch
    {
        "maximize" => WindowPlace.Maximize, "minimize" => WindowPlace.Minimize, "restore" => WindowPlace.Restore, "left" => WindowPlace.LeftHalf, "right" => WindowPlace.RightHalf,
        "top" => WindowPlace.TopHalf, "bottom" => WindowPlace.BottomHalf, "topleft" => WindowPlace.TopLeft, "topright" => WindowPlace.TopRight, "bottomleft" => WindowPlace.BottomLeft,
        "bottomright" => WindowPlace.BottomRight, "other" => WindowPlace.OtherScreen, "half" => WindowPlace.HalfWidth, "narrower" => WindowPlace.Narrower, "wider" => WindowPlace.Wider,
        "shorter" => WindowPlace.Shorter, "taller" => WindowPlace.Taller, "smaller" => WindowPlace.Smaller, "bigger" => WindowPlace.Bigger, _ => WindowPlace.Center,
    };

    /// <summary>"Enter", "7, 8 and 9", "789"; null for a word that is a button.</summary>
    private static List<Command>? KeysOf(string said)
    {
        if (KeyCombo.Parse(said) is { } one) return [new Command.Press(one)];
        var keys = Regex.Split(said, @"[\s,]+(?:and\s+|then\s+)?").Where(k => k.Length > 0)
            .SelectMany(k => k.All(char.IsAsciiDigit) ? k.Select(c => c.ToString()) : [k]).Select(KeyCombo.Parse).ToList();
        return keys.Count > 1 && keys.All(k => k is not null) ? [.. keys.Select(k => new Command.Press(k!))] : null;
    }

    /// <summary>
    /// A clause of another language in the English words the planner goes by: "haz clic en Archivar" is
    /// "click Archivar". Names stay as they are, since they stand on the screen that way.
    /// </summary>
    public static string InEnglish(string clause)
    {
        if (Lexicon.English.Match(clause) is not null) return clause;
        foreach (var lexicon in Lexicon.All.Skip(1))
        {
            if (lexicon.Match(Phrasing.WithoutEnding(clause)) is not { } said) continue;
            var english = said.Intent switch
            {
                "do.click" => $"click {said["what"]}", "do.fill" => $"type {said["text"]} into the {said["field"]} field", "do.search" => $"search for {said["text"]}",
                "switch.on" => $"turn on {said["what"]}", "switch.off" => $"turn off {said["what"]}", "open" => $"open {said["app"]}", "type" => $"type {said["text"]}",
                "point" => $"where is {said["what"]}", _ => null,
            };
            if (english is not null) return english;
        }
        return clause;
    }
}

/// <summary>Cuts a request into its steps.</summary>
public static class Clauses
{
    /// <summary>
    /// A connector parts two clauses only when what follows can stand on its own: it starts with a verb, or
    /// is a whole command. So "milk and eggs" stays together, and so does what stands in quotation marks.
    /// </summary>
    public static List<string> Split(string text)
    {
        var result = new List<string>();
        var start = 0;
        foreach (var (at, length) in Joints(text))
        {
            if (at < start) continue;
            var rest = text[(at + length)..];
            if (!CanStandAlone(rest) || (IsDictation(text[start..at]) && !IsWholeCommand(rest)) || IsReplyWithWords(text[start..at], rest)) continue;
            Add(text[start..at]);
            start = at + length;
        }
        Add(text[start..]);
        return result;

        void Add(string clause)
        {
            clause = clause.Trim(' ', ',', ';', '.', '!', '?', '\u3002', '\uFF0C', '\uFF01', '\uFF1F');
            if (clause.Length == 0) return;
            // One verb for two switches.
            if (Lexicon.Understand(clause) is { Intent: "switch.on" or "switch.off" } both && Regex.Split(both["what"], @"\s*,\s*(?:and\s+)?|\s+and\s+") is { Length: > 1 } names)
                result.AddRange(names.Select(n => $"turn {(both.Intent == "switch.on" ? "on" : "off")} {n}"));
            else result.AddRange(FieldEntry.Several(clause));
        }
    }

    private static readonly Regex Joint = new(
        @"(?:\s*[,;]\s*|\s*[.!?\u3002\uFF0C]\s+|\s+)(?:(?:" + string.Join('|', Lexicon.All.SelectMany(l => l.Connectors).Where(c => !Phrase.IsWide(c[0])).OrderByDescending(c => c.Length).Select(Regex.Escape)) + @")\s+)|\s*[,;\uFF0C]\s*|[.!?\u3002]\s+"
        + string.Concat(Lexicon.All.SelectMany(l => l.Connectors).Where(c => Phrase.IsWide(c[0])).Select(c => "|" + Regex.Escape(c))),
        RegexOptions.IgnoreCase);

    private static IEnumerable<(int At, int Length)> Joints(string text)
    {
        var quoted = Regex.Matches(text, "\"[^\"]*\"|\u201C[^\u201D]*\u201D").Select(m => (m.Index, End: m.Index + m.Length)).ToList();
        return Joint.Matches(text).Where(m => m.Index > 0 && !quoted.Any(q => m.Index >= q.Index && m.Index < q.End)).Select(m => (m.Index, m.Length));
    }

    private static bool CanStandAlone(string rest)
    {
        rest = Phrasing.WithoutOpening(rest);
        return Text.Words(rest) is [var first, ..] && (Lexicon.IsVerb(first) || IsWholeCommand(rest));
    }

    private static bool IsWholeCommand(string rest)
    {
        var end = Joints(rest).Select(j => j.At).Where(at => at > 0).DefaultIfEmpty(rest.Length).First();
        return Lexicon.Understand(Phrasing.WithoutEnding(rest[..end])) is not null and not { Intent: "again" or "stop" or "this.click" };
    }

    /// <summary>"Reply to Sam and say thanks" is one job; "open Notepad and write thanks" is two.</summary>
    private static bool IsReplyWithWords(string clause, string rest) =>
        Text.Words(Phrasing.WithoutOpening(clause)) is ["reply" or "answer" or "respond" or "forward", ..] && Text.Words(rest) is ["say" or "write" or "tell", _, ..];

    /// <summary>"Say I will pay and ..." goes on being said until a real command follows.</summary>
    private static bool IsDictation(string clause) => Text.Words(clause) is [var first, _, ..] && first is "type" or "dictate";
}

/// <summary>What the speaker took back: "open Mail, no, Notes".</summary>
public static class Corrections
{
    private sealed record Marker(int At, int End, bool GivesUp);

    /// <summary>"You made it full screen, can you undo that?": what happened, and then the request.</summary>
    private static readonly Regex Telling = new(@"^(?:no\W+)?(?:you|that|it) (?:just )?(?:made|moved|closed|opened|clicked|changed|resized|did|was|went) [^,.;!]{2,60}[,.;!]\s*(?=\S)", RegexOptions.IgnoreCase);

    public static string Apply(string text)
    {
        if (Telling.Match(text) is { Success: true } told) text = Phrasing.WithoutOpening(text[told.Length..]);
        for (var round = 0; round < 4 && Last(text) is { } marker; round++)
        {
            var before = text[..marker.At].TrimEnd(' ', ',', '.', ';', '-', '\u2013', '\u2014', '\u2026');
            var after = text[marker.End..].TrimStart(' ', ',', '.', ';', '-', '\u2013', '\u2014', '\u2026').Trim();
            if (after.Length == 0) return marker.GivesUp ? "stop" : before;
            text = Replace(before, after);
        }
        return text;
    }

    /// <summary>The last place where something is taken back, when it is no part of what is typed or named.</summary>
    private static Marker? Last(string text)
    {
        Marker? found = null;
        var lowered = text.Replace('\u2019', '\'').ToLowerInvariant();
        foreach (var lexicon in Lexicon.All)
        {
            Look(lexicon.TakebackSure, false, false);
            Look(lexicon.TakebackAfterPause, true, false);
            Look(lexicon.GivesUp, true, true);
        }
        return found;

        void Look(IReadOnlyList<string> phrases, bool needsPause, bool givesUp)
        {
            foreach (var phrase in phrases)
            {
                for (var at = lowered.IndexOf(phrase, StringComparison.Ordinal); at > 0; at = lowered.IndexOf(phrase, at + 1, StringComparison.Ordinal))
                {
                    var end = at + phrase.Length;
                    var wide = Phrase.IsWide(phrase[0]);
                    if (!wide && (char.IsLetterOrDigit(lowered[at - 1]) || (end < lowered.Length && char.IsLetterOrDigit(lowered[end])))) continue;
                    var before = lowered[..at].TrimEnd();
                    var paused = before.Length > 0 && before[^1] is ',' or '.' or ';' or '-' or '\u2013' or '\u2014' or '\u2026' or '\uFF0C' or '\u3002';
                    var rest = lowered[end..].Trim(' ', ',', '.', '!', '?');
                    if (needsPause && !paused) continue;
                    if (givesUp != (rest.Length == 0)) continue;
                    if (IsSpokenText(lowered[..at])) continue;
                    if (found is null || at > found.At || (at == found.At && end > found.End)) found = new Marker(at, end, givesUp);
                }
            }
        }
    }

    private static bool IsSpokenText(string before)
    {
        if (before.Count(c => c is '"' or '\u201C' or '\u201D') % 2 == 1) return true;
        var last = Clauses.Split(before).LastOrDefault() ?? "";
        // "Press Reply" is no typing, though "reply" may be: only the clause's own verb counts.
        var words = Text.Words(last);
        var own = words.FirstOrDefault(w => Lexicon.IsVerb(w) || IsTyping(w));
        return (own is not null && IsTyping(own)) || words.Any(w => Phrase.IsWide(w[0]) && IsTyping(w));

        static bool IsTyping(string word) => Lexicon.All.Any(l => l.TypingWords.Contains(word));
    }

    private static readonly string[][] Opposites =
    [
        ["on", "off"], ["up", "down"], ["left", "right"], ["top", "bottom"], ["first", "second", "third", "fourth", "fifth", "last"], ["next", "previous"],
        ["today", "tomorrow", "yesterday"], ["monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday"], ["in", "out"],
    ];

    private static string Replace(string before, string after)
    {
        var clauses = Clauses.Split(before);
        var last = clauses.Count == 0 ? "" : clauses[^1];
        var start = last.Length == 0 ? before.Length : before.LastIndexOf(last, StringComparison.Ordinal);
        // A clause that was rewritten while splitting stands nowhere in the text as such.
        if (start < 0) (start, last) = (0, before);
        var kept = before[..start];

        var words = Text.Words(after);
        // A whole new command, or a thing that takes the place of the old one.
        if (words.Count > 0 && Lexicon.IsVerb(words[0]) && (words.Count > 1 || Text.Words(last).Count < 2)) return kept + after;
        if (words.Count == 1 && Opposites.FirstOrDefault(o => o.Contains(words[0])) is { } axis)
        {
            var same = Regex.Matches(last, @"\b(?:" + string.Join('|', axis) + @")\b", RegexOptions.IgnoreCase).LastOrDefault();
            if (same is not null) return kept + last[..same.Index] + after + last[(same.Index + same.Length)..];
        }
        // "A line that says lunch is included, no wait, dinner is included": only what it says is another.
        if (words.Count > 1 && Regex.Match(last, @"^.+?\b(?:says|saying|reads|reading|with the (?:text|words))\b[\s:,]+(?=\S)", RegexOptions.IgnoreCase) is { Success: true } saying) return kept + saying.Value + after;
        var lead = Regex.Match(last, @"^\S+(?: (?:on|up|to|over|back|off|in|into|at|for|me))*(?: (?:the|my|a|an))? ", RegexOptions.IgnoreCase);
        // Not "the the": the new words may bring their own article.
        var head = Regex.IsMatch(after, "^(?:the|my|a|an) ", RegexOptions.IgnoreCase) ? Regex.Replace(lead.Value, "(?:the|my|a|an) $", "", RegexOptions.IgnoreCase) : lead.Value;
        return lead.Success ? kept + head + after : kept + after;
    }
}

/// <summary>The polite words around a request.</summary>
public static class Phrasing
{
    public static string WithoutOpening(string text)
    {
        var rest = text.Trim().Replace('\u2019', '\'').TrimStart('\u00BF', '\u00A1');
        for (var again = true; again;)
        {
            again = false;
            foreach (var opening in Lexicon.All.SelectMany(l => l.Before))
            {
                if (!rest.StartsWith(opening, StringComparison.OrdinalIgnoreCase) || rest.Length == opening.Length) continue;
                var next = rest[opening.Length];
                if (!Phrase.IsWide(opening[^1]) && next is not (' ' or ',')) continue;
                var after = rest[opening.Length..].TrimStart(' ', ',', '\uFF0C');
                if (after.Length == 0) continue;
                (rest, again) = (after, true);
                break;
            }
        }
        return rest;
    }

    public static string WithoutEnding(string text)
    {
        var rest = Phrase.Tidy(text);
        for (var again = true; again;)
        {
            again = false;
            foreach (var ending in Lexicon.All.SelectMany(l => l.After))
            {
                if (rest.Length <= ending.Length + 1 || !rest.EndsWith(ending, StringComparison.OrdinalIgnoreCase)) continue;
                if (!Phrase.IsWide(ending[0]) && rest[^(ending.Length + 1)] is not (' ' or ',')) continue;
                (rest, again) = (Phrase.Tidy(rest[..^ending.Length]), true);
                break;
            }
        }
        return rest;
    }
}
