using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Create a folder called Paris trip in Documents", "make a text file called packing list and write passport in it", "open the Paris trip folder".</summary>
public static partial class FileWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?:create|make|add|set\s+up|put(?=\s+(?:an?|another)\s))\s+(?:me\s+)?(?:(?:an?|another|one|the)\s+)?(?:(?:new|empty|blank|simple)\s+)*(?:(?<folder>(?:sub\s?)?folder|directory)|(?:text\s+|txt\s+|note\s+)?file|text\s+document)(?:\s+(?:in|on|inside|into|under|within)\s+(?:(?:the|my|this|that)\s+)?(?<at>[\w][\w :'-]*?)(?:\s+(?:folder|directory))?(?=,?\s+(?:and\s+)?(?:called|named|call\s+it|name\s+it|titled|with\s+(?:the\s+|a\s+)?name|by\s+the\s+name)\b))?,?\s+(?:(?:and\s+)?(?<named>called|named|call\s+it|name\s+it|titled|with\s+(?:the\s+|a\s+)?name(?:\s+of)?|by\s+the\s+name(?:\s+of)?)\s+)?(?<name>.+)$", Plain)]
    private static partial Regex Makes();
    /// <summary>"New folder", "create a file": the name comes later, or never.</summary>
    [GeneratedRegex(@"^(?:(?:create|make|add|set\s+up)\s+(?:me\s+)?(?:(?:an?|another|one(?:\s+more)?)\s+)?(?:(?:new|empty|blank)\s+)*|(?:open\s+)?(?:(?:an?|another)\s+)?(?:(?:new|empty|blank)\s+)+|(?:another|one\s+more)\s+)(?:(?<folder>(?:sub\s?)?folder|directory)|(?:text\s+|txt\s+)?file|text\s+document)(?:\s+here)?$", Plain)]
    private static partial Regex MakesBare();
    /// <summary>"Call it Bills", "rename it to Bills", "its name is Bills"</summary>
    [GeneratedRegex(@"^(?:and\s+)?(?:(?:call|name|rename|title)\s+(?:it|this|that|(?:the|this|that)\s+(?:new\s+)?(?:folder|file))(?:\s+(?:to|as|into))?|(?:its|the)\s+name\s+(?:is|should\s+be)|(?:change|set)\s+(?:its|the)\s+name\s+(?:to|as)|give\s+it\s+the\s+name)\s+(?<to>.+)$", Plain)]
    private static partial Regex NamesIt();
    /// <summary>"Make a Paris trip folder in Documents"</summary>
    [GeneratedRegex(@"^(?:create|make)\s+(?:an?|another)\s+(?:new\s+)?(?<name>(?!new\b|empty\b|blank\b)[\w'-]+(?:\s+[\w'-]+){0,3})\s+(?<folder>folder)(?<rest>\s+(?:in|on|inside)\s+.+)?$", Plain)]
    private static partial Regex MakesNamed();
    [GeneratedRegex(@"^(?<name>.*?)\s*\b(?:in|on|inside|into|within|under)\s+(?:(?:the|my|this|that)\s+)?(?<place>desktop|documents?|downloads?|pictures|photos|music|videos|it|here|there|folder|(?<other>" + Drives + @")|(?<other>[\w][\w '-]*?)\s+folder|folder\s+(?:called\s+|named\s+)?(?<other>[\w][\w '-]*))(?:\s+folder)?$", Plain)]
    private static partial Regex Where();
    private const string Drives = @"(?:local\s+)?(?:disk|disc|drive)\s+[a-z]\b:?|(?:[a-z]|sea|see|dee)\s+(?:drive|disk|disc)";
    [GeneratedRegex(@"^(?:the\s+|my\s+)?(?:(?:local\s+)?(?:disk|disc|drive)\s+\(?(?<letter>[a-z]|see|sea|dee)\b:?\)?|(?:local\s+)?(?<letter>[a-z]|sea|see|dee):?\s+(?:drive|disk|disc))$", Plain)]
    private static partial Regex IsDrive();
    /// <summary>"... and inside it create a file called notes", "... and a file called notes in it": put the way the rules know it.</summary>
    [GeneratedRegex(@"(?<=\b(?:folder|file|directory)\b.*)(?:\s*,)?\s+(?:and\s+|then\s+)*(?:in|inside|within)\s+(?:it|that|there|this|(?:the|that|this)\s+(?:new\s+)?folder)\s*,?\s+(?:(?:create|make|add|put)\s+)?(?<what>(?:an?|another|one)\s+(?:(?:new|text|empty|sub)\s+)*(?:folder|file|document))\b", Plain)]
    private static partial Regex InsideIt();
    [GeneratedRegex(@"(?<=^(?:create|make|add)\s.*\b(?:folder|file|directory)\b.*)(?:\s*,)?\s+(?:and|then)\s+(?:then\s+|also\s+)*(?:(?:put|place|save)\s+)?(?=(?:an?|another|one)\s+(?:(?:new|text|empty)\s+)*(?:folder|file)\b)", Plain)]
    private static partial Regex OneMore();
    [GeneratedRegex(@"^(?:create|make|add)\s+(?:me\s+)?(?:(?<count>\d|two|three|four|five|six|seven|eight|nine|some)\s+)?(?:(?:new|empty|different|separate)\s+)*(?:(?<folder>folders|directories)|(?:text\s+)?files)(?:\s+(?:in|on|inside|into|under)\s+(?:(?:the|my|this|that)\s+)?(?<at>[\w][\w :'-]*?)(?:\s+folder)?(?=[,:]?\s+(?:and\s+)?(?:called|named|call\s+them|name\s+them|with\s+the\s+names?)\b))?[,:]?\s+(?:(?:and\s+)?(?:called|named|call\s+them|name\s+them|with\s+the\s+names?|which\s+are)\s+)?(?<names>.+)$", Plain)]
    private static partial Regex MakesSeveral();
    private const string Thing = @"(?:the\s+|my\s+|that\s+|this\s+)?(?:(?:(?<kind>folder|directory|(?:text\s+)?file|document)\s+(?:called\s+|named\s+)?(?<name>(?!from\b|in\b|on\b|to\b)\S.*?))|(?<name>(?!the\b|this\b|that\b|selected\b|current\b|new\b|last\b|first\b|second\b)\S.*?)\s+(?<kind>folder|directory|(?:text\s+)?file))";
    private const string From = @"(?:\s+(?:from|in|on|inside)\s+(?:(?:the|my)\s+)?(?<in>[\w][\w :'-]*?)(?:\s+folder)?)?";
    [GeneratedRegex(@"^(?:delete|remove|erase|trash|throw\s+away|get\s+rid\s+of)\s+" + Thing + From + "$", Plain)]
    private static partial Regex Deletes();
    [GeneratedRegex(@"^(?:rename|change\s+the\s+name\s+of)\s+" + Thing + From + @"\s+(?:to|as|into)\s+(?<to>.+)$", Plain)]
    private static partial Regex Renames();
    [GeneratedRegex(@"^(?:(?<copy>copy)|move|put)\s+" + Thing + From + @"\s+(?:to|into|in|onto|on|inside)\s+(?:(?:the|my)\s+)?(?<to>[\w][\w :'-]*?)(?:\s+folder)?$", Plain)]
    private static partial Regex Moves();
    /// <summary>"Move the passport scan to the insurance folder": whether that is a file, only a folder in front can tell.</summary>
    [GeneratedRegex(@"^(?:(?<copy>copy)|move|put)\s+(?:(?:the|my|that|this)\s+)?(?<name>\S.*?)\s+(?:to|into|in|onto|on|inside)\s+(?:(?:the|my)\s+)?(?<to>[\w][\w :'-]*?)(?:\s+(?:folder|directory))?$", Plain)]
    private static partial Regex MovesBare();
    [GeneratedRegex(@"^(?<verb>\w+)\s+(?:me\s+)?(?:the|my)\s+(?:very\s+)?(?<by>newest|latest|most\s+recent|oldest|biggest|largest|smallest)(?:\s+(?<kind>files?|ones?|documents?|items?|things?|downloads?|(?<folder>folder)))?(?:\s+(?:in|from|on|of)\s+(?:the\s+|my\s+)?(?<at>desktop|documents|downloads|pictures|music|videos|this\s+folder|here)(?:\s+folder)?)?$", Plain)]
    private static partial Regex Extremes();

    /// <summary>"Open the biggest one", "delete the oldest file in Downloads": the first, once they are in that order.</summary>
    public static (string Verb, string By, bool IsDown, bool IsFolder, string? In)? Extreme(string clause)
    {
        if (Extremes().Match(Phrasing.WithoutEnding(clause)) is not { Success: true } match) return null;
        var by = Regex.Replace(match.Groups["by"].Value.ToLowerInvariant(), @"\s+", " ");
        var at = match.Groups["at"].Value.ToLowerInvariant();
        return (match.Groups["verb"].Value, by is "biggest" or "largest" or "smallest" ? "size" : "date", by is not ("oldest" or "smallest"), match.Groups["folder"].Success,
            at.Length > 0 && !at.StartsWith("this", StringComparison.Ordinal) && at != "here" ? at : match.Groups["kind"].Value.StartsWith("download", StringComparison.OrdinalIgnoreCase) ? "downloads" : null);
    }

    /// <summary>"Local disk C", "the D drive" as C:\ and D:\. A spoken C is easily heard as "see".</summary>
    public static string? Drive(string name) => IsDrive().Match(name.Trim()) is { Success: true } match ? (match.Groups["letter"].Value.ToLowerInvariant() switch { "see" or "sea" => "C", "dee" => "D", var letter => letter.ToUpperInvariant() }) + @":\" : null;

    /// <summary>"In Documents, create ...": the place goes first.</summary>
    [GeneratedRegex(@"^(?:in|on|inside|go\s+to)\s+(?:the\s+|my\s+)?(?<place>desktop|documents|downloads|pictures|music|videos)(?:\s+folder)?\s*,?\s+(?:and\s+)?(?=(?:create|make|add)\b)", Plain)]
    private static partial Regex First();
    [GeneratedRegex(@"^(?:write|type|put|add|say)\s+(?:down\s+)?(?<text>.+?)\s+(?:in|into|inside|to|on)\s+(?:it|there|(?:the|that|this)\s+(?:new\s+)?(?:text\s+)?(?:file|document))$", Plain | RegexOptions.Singleline)]
    private static partial Regex Writes();
    [GeneratedRegex(@"^open\s+(?:it|that|(?:the|that|this)\s+(?:new\s+)?(?:folder|file|text\s+file))(?:\s+up)?$", Plain)]
    private static partial Regex OpensIt();
    [GeneratedRegex(@"^(?:open|show)\s+(?:me\s+)?(?:the\s+|my\s+)?(?:(?<kind>folder|(?:text\s+)?file)\s+(?:called\s+|named\s+)?(?<name>.+)|(?<name>.+?)\s+(?<kind>folder|(?:text\s+)?file))$", Plain)]
    private static partial Regex Opens();

    [GeneratedRegex(@"^save\s+(?:(?:it|this|that|(?:(?:the|this|my)\s+)?(?:file|document|doc|note|text|picture|image|drawing))\s+)?(?:as|under|with|by|called|named)\s+(?:(?:the\s+|a\s+)?(?:new\s+)?(?:name|file)(?:\s+(?:of|called|named))?\s+)?(?<name>.+)$", Plain)]
    private static partial Regex Saves();
    /// <summary>"Save as PDF" is about the kind of file, and "save as a copy" gives no name.</summary>
    [GeneratedRegex(@"^(?:an?\s+|the\s+)?(?:(?:new|another|different|other)\s+)?(?:pdf|docx?|word|excel|xlsx|csv|html?|png|jpe?g|jpg|gif|template|copy|text|txt|web\s*page|draft|default|is|name|file|image|picture|it|this|that)(?:\s+(?:file|document|format|copy))?$", Plain)]
    private static partial Regex IsKind();

    [GeneratedRegex(@"^(?:sort|arrange|order|list)(?:\s+(?:it|them|this|these|those|everything|all|(?:(?:the|my|these|all)\s+)*(?:files?|folders?|list|items|documents|pictures|photos)))?\s+(?:by\s+|from\s+|with\s+)?(?<by>.+)$", Plain)]
    private static partial Regex Sorts();
    /// <summary>"Show the newest files first", "biggest on top"</summary>
    [GeneratedRegex(@"^(?:(?:show|put|list|sort|have)\s+(?:me\s+)?)?(?:the\s+)?(?<by>newest|latest|oldest|biggest|largest|smallest|most\s+recent)(?:\s+(?:files?|ones?|items?|things?|documents?|pictures?|photos?))?\s+(?:first|on\s+top|at\s+the\s+top)$", Plain)]
    private static partial Regex Leads();

    /// <summary>The order that a folder is to be shown in: the newest and the biggest go first unless the words say otherwise.</summary>
    public static (string By, bool IsDown)? Order(string clause)
    {
        if ((Sorts().Match(clause) is { Success: true } sorts ? sorts : Leads().Match(clause)) is not { Success: true } said) return null;
        var words = Text.Words(said.Groups["by"].Value);
        bool Says(params string[] any) => any.Any(words.Contains);
        var by = Says("size", "biggest", "largest", "smallest") ? "size" : Says("created", "creation") ? "date created" : Says("date", "time", "newest", "latest", "oldest", "recent", "modified", "changed") ? "date"
            : Says("type", "kind", "extension") ? "type" : Says("name", "names", "title", "alphabet", "alphabetical", "alphabetically") ? "name" : null;
        if (by is null) return null;
        var isDown = Says("newest", "latest", "recent", "biggest", "largest", "descending", "down", "reverse", "backwards") || (Says("z") && words.IndexOf("z") < words.IndexOf("a"));
        return (by, isDown || (by is not ("name" or "type") && !Says("oldest", "smallest", "ascending", "up")));
    }

    /// <summary>The kinds of file that are nothing but text.</summary>
    private static readonly string[] Texts = [".txt", ".md", ".csv", ".html", ".json", ".log"];

    /// <summary>"In Documents, create a folder" as "open the documents folder and create a folder".</summary>
    public static string PlaceFirst(string request)
    {
        // "Empty the recycle bin" is done by Windows, with no folder to open.
        if (SystemWords.Parse(request) is not null) return request;
        var said = First().Replace(request, m => $"open the {m.Groups["place"].Value.ToLowerInvariant()} folder and ");
        if (!said.Contains("folder", StringComparison.OrdinalIgnoreCase) && !said.Contains("file", StringComparison.OrdinalIgnoreCase)) return said;
        said = InsideIt().Replace(said, m => $" and create {m.Groups["what"].Value} in it");
        return OneMore().Replace(said, " and create ");
    }

    /// <summary>A folder or a text file to be made. The name stays as it was said.</summary>
    public static Command.MakeFile? Making(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!');
        if (MakesBare().Match(said) is { Success: true } bare) return new Command.MakeFile(bare.Groups["folder"].Success, bare.Groups["folder"].Success ? NewFolder : NewFile, null) { IsUnnamed = true };
        var match = Makes().Match(said) is { Success: true } plain ? plain : MakesNamed().Match(said);
        // "... and open it" is a request of its own.
        if (!match.Success || Clauses.Split(said).Count > 1) return null;
        var isFolder = match.Groups["folder"].Success;
        var (name, place) = (match.Groups["name"].Value + match.Groups["rest"].Value, match.Groups["at"].Success ? Placed(match.Groups["at"].Value) : null);
        if (place is not null) { }
        else (name, place) = Apart(name);
        // "A file for the taxes" is no name.
        if (name.Trim().Length == 0 ? place is null : !match.Groups["named"].Success && !MakesNamed().IsMatch(said) && Text.Words(name) is [var first, ..] && first is "for" or "with" or "of" or "from" or "that" or "and" or "to") return null;
        var isNamed = name.Trim().Length > 0;
        name = FileName(Text.Unquoted(name), isFolder);
        // A name that cannot be, such as that of a program.
        return isNamed && name.Length == 0 ? null : new Command.MakeFile(isFolder, name.Length > 0 ? name : isFolder ? NewFolder : NewFile, place) { IsUnnamed = name.Length == 0 };
    }

    private const string NewFolder = "New folder", NewFile = "New file.txt";

    /// <summary>The name for what was just made: "call it Bills".</summary>
    public static string? Naming(string clause) =>
        NamesIt().Match(clause.Trim().TrimEnd('.', '!')) is { Success: true } match && Clauses.Split(clause).Count == 1 && FileName(Text.Unquoted(match.Groups["to"].Value), true) is { Length: > 0 } name ? name : null;

    private static string Placed(string at)
    {
        if (at.Trim().ToLowerInvariant() is "it" or "there" or "that" or "this" or "folder") return "it";
        return (FolderAt().Match(at.Trim()) is { Success: true } first ? first : AtFolder().Match(at.Trim())) is { Success: true } both ? Inside(Placed(both.Groups["outer"].Value), both.Groups["inner"].Value) : at.Trim();
    }

    /// <summary>"The party folder on the desktop"</summary>
    [GeneratedRegex(@"^(?<inner>.+?)\s+(?:folder|directory)\s+(?:in|on|inside|within|under|from)\s+(?:(?:the|my)\s+)?(?<outer>.+?)(?:\s+(?:folder|directory))?$", Plain)]
    private static partial Regex FolderAt();
    /// <summary>"The desktop in the party folder"</summary>
    [GeneratedRegex(@"^(?<outer>desktop|documents?|downloads?|pictures|photos|music|videos|" + Drives + @")(?:\s+folder)?\s+(?:in|inside|into|within|under)\s+(?:(?:the|my)\s+)?(?<inner>.+?)(?:\s+(?:folder|directory))?$", Plain)]
    private static partial Regex AtFolder();
    /// <summary>A folder in another one is written as in an address: "desktop\party".</summary>
    private static string Inside(string outer, string inner) => outer.ToLowerInvariant() is "it" or "here" ? inner.Trim() : outer + '\\' + inner.Trim();
    /// <summary>"Desktop\party" as "party", for the person.</summary>
    public static string LastOf(string place) => place[(place.LastIndexOf('\\') + 1)..];

    /// <summary>What it is called, and where: "shopping in the party folder on the desktop".</summary>
    private static (string Name, string? Place) Apart(string said)
    {
        if (Where().Match(said) is not { Success: true } where) return (said, null);
        var (name, place) = (where.Groups["name"].Value, where.Groups["other"].Success ? Placed(where.Groups["other"].Value) : Placed(where.Groups["place"].Value.ToLowerInvariant()));
        // Only what is called a folder: "notes in class" may well be the name.
        return place != "it" && Regex.IsMatch(name, @"\s+(?:folder|directory)$", Plain) && Apart(name) is { Place: { } inner } rest && inner != "it" ? (rest.Name, Inside(place, inner)) : (name, place);
    }

    /// <summary>"Create two folders called Work and Home on the desktop".</summary>
    public static IReadOnlyList<Command>? MakingSeveral(string clause)
    {
        if (MakesSeveral().Match(clause.Trim().TrimEnd('.', '!')) is not { Success: true } match || Clauses.Split(clause).Count > 1) return null;
        var (names, place) = (match.Groups["names"].Value, match.Groups["at"].Success ? Placed(match.Groups["at"].Value) : null);
        if (place is null && Apart(names) is { Place: { } at } apart && apart.Name.Trim().Length > 0) (names, place) = (apart.Name, at);
        var isFolder = match.Groups["folder"].Success;
        var all = Regex.Split(names, @"\s*,\s*(?:and\s+)?|\s+and\s+", Plain).Select(n => FileName(Text.Unquoted(n), isFolder)).ToList();
        var said = match.Groups["count"].Value.ToLowerInvariant();
        if (all.Count is < 2 or > 20 || all.Any(n => n.Length == 0) || (said is not ("" or "some") && (int.TryParse(said, out var n) || Lexicon.English.Numbers.TryGetValue(said, out n)) && n != all.Count)) return null;
        return [.. all.Select(n => new Command.MakeFile(isFolder, n, place))];
    }

    /// <summary>"Delete the folder Work", "rename the Work folder to Office", "move the file notes to Documents".</summary>
    public static Command? Changing(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!');
        if (Clauses.Split(said).Count > 1) return null;
        if (Renames().Match(said) is { Success: true } renames)
            return Of(renames) is { } thing && FileName(Text.Unquoted(renames.Groups["to"].Value), true) is { Length: > 0 } to ? new Command.MoveFile(thing.Name, thing.IsFolder, to) { Renames = true, In = thing.In } : null;
        if (Deletes().Match(said) is { Success: true } deletes) return Of(deletes) is { } gone ? new Command.DeleteFile(gone.Name, gone.IsFolder, gone.In) : null;
        return Moves().Match(said) is { Success: true } moves && Of(moves) is { } moved ? new Command.MoveFile(moved.Name, moved.IsFolder, Placed(moves.Groups["to"].Value)) { Copies = moves.Groups["copy"].Success, In = moved.In } : null;

        static (string Name, bool IsFolder, string? In)? Of(Match match)
        {
            var name = Text.Unquoted(match.Groups["name"].Value.Trim());
            var isFolder = match.Groups["kind"].Value.ToLowerInvariant() is "folder" or "directory";
            // "Move File Explorer to the left" is about the app.
            if (!isFolder && name.Equals("explorer", StringComparison.OrdinalIgnoreCase)) return null;
            // The folders of Windows itself stay.
            if (Text.Words(name).Count is 0 or > 6 || name.ToLowerInvariant() is "it" or "this" or "that" or "all" || (isFolder && (WindowsPlaces.Find(name) ?? WindowsPlaces.Find(name + " folder")) is not null)) return null;
            return (Regex.Replace(name, @"\s+dot\s+(?=\w{2,4}$)", ".", Plain), isFolder, match.Groups["in"].Success ? Placed(match.Groups["in"].Value) : null);
        }
    }

    [GeneratedRegex(@"^rename\s+(?:(?:the|my|that|this)\s+)?(?<name>\S.*?)\s+(?:to|as|into)\s+(?<to>\S.*)$", Plain)]
    private static partial Regex RenamesBare();

    /// <summary>"Move the passport scan to the insurance folder", "rename it". So may a window, a mail or the PC be spoken of, so it counts only where such a file is.</summary>
    public static Command.MoveFile? Moving(string clause) =>
        RenamesBare().Match(Phrasing.WithoutEnding(clause)) is { Success: true } named && Text.Words(named.Groups["name"].Value) is { Count: >= 1 and <= 6 } old && old[0] is not ("it" or "this" or "that") && FileName(Text.Unquoted(named.Groups["to"].Value), true) is { Length: > 0 } called
            ? new(Text.Unquoted(named.Groups["name"].Value), false, called) { Renames = true, IsLoose = true } :
        MovesBare().Match(Phrasing.WithoutEnding(clause)) is { Success: true } bare && Text.Words(bare.Groups["name"].Value) is { Count: >= 1 and <= 6 } words && words[0] is not ("it" or "this" or "that" or "all" or "everything" or "a" or "an")
            ? new(Text.Unquoted(bare.Groups["name"].Value), false, Placed(bare.Groups["to"].Value)) { Copies = bare.Groups["copy"].Success, IsLoose = true } : null;

    /// <summary>A name that Windows takes: "notes dot txt" is notes.txt, and a file without an ending is a text.</summary>
    private static string FileName(string said, bool isFolder)
    {
        var name = Regex.Replace(said.Trim().Trim(',', '.', '!', '?', '"', '\u201C', '\u201D', ' '), @"\s+dot\s+(?=\w{2,4}$)", ".", Plain);
        name = string.Concat(name.Where(c => c >= ' ' && !"<>:\"/\\|?*".Contains(c))).Trim(' ', '.');
        if (name.Length is 0 or > 100) return "";
        if (isFolder) return name;
        var ending = Path.GetExtension(name).ToLowerInvariant();
        return Texts.Contains(ending) ? name : ending.Length is > 1 and < 6 && !ending.Contains(' ') ? "" : name + ".txt";
    }

    /// <summary>"Save it as shopping list", "save this as plan on the desktop".</summary>
    public static Command.SaveAs? Saving(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!');
        if (Saves().Match(said) is not { Success: true } match || Clauses.Split(said).Count > 1) return null;
        var (name, place) = (match.Groups["name"].Value, (string?)null);
        if (Text.Quoted(name) is null && Apart(name) is { Place: { } at } apart && apart.Name.Trim().Length > 0) (name, place) = (apart.Name, at);
        return IsKind().IsMatch(name.Trim()) || FileName(Text.Unquoted(name), true) is not { Length: > 0 } fit ? null : new Command.SaveAs(fit, place);
    }

    /// <summary>"Write milk and bread in it": the words for the file that was just made.</summary>
    public static string? Writing(string clause) => Writes().Match(clause.Trim().TrimEnd('.', '!')) is { Success: true } match ? Text.Unquoted(match.Groups["text"].Value) : null;

    /// <summary>"Open it", right after it was made.</summary>
    public static bool IsIt(string clause) => OpensIt().IsMatch(clause.Trim().TrimEnd('.', '!'));

    /// <summary>"Open the Paris trip folder", "open the file packing list".</summary>
    public static Command.OpenFile? Opening(string clause)
    {
        if (Opens().Match(clause.Trim().TrimEnd('.', '!')) is not { Success: true } match || Clauses.Split(clause).Count > 1) return null;
        var name = Text.Unquoted(match.Groups["name"].Value);
        string? place = null;
        // "Open the Bills folder in Work"
        if (Apart(name) is { Place: { } at } apart && apart.Name.Trim().Length > 0) (name, place) = (Regex.Replace(apart.Name.Trim(), @"\s+folder$", "", Plain), at);
        return Text.Words(name).Count is 0 or > 6 || (WindowsPlaces.Find(name) ?? WindowsPlaces.Find(name + " folder")) is not null ? null : new Command.OpenFile(name, match.Groups["kind"].Value.EndsWith("folder", StringComparison.OrdinalIgnoreCase)) { In = place };
    }
}
