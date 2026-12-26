using System.Text.RegularExpressions;

namespace Tasklark;

/// <summary>"Create a folder called Paris trip in Documents", "make a text file called packing list and write passport in it", "open the Paris trip folder".</summary>
public static partial class FileWords
{
    private const RegexOptions Plain = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^(?:create|make|add|set\s+up)\s+(?:me\s+)?(?:(?:an?|another|one|the)\s+)?(?:(?:new|empty|blank|simple)\s+)*(?:(?<folder>(?:sub\s?)?folder|directory)|(?:text\s+|txt\s+|note\s+)?file|text\s+document)(?:\s+(?:in|on|inside|into|under|within)\s+(?:(?:the|my|this|that)\s+)?(?<at>[\w][\w :'-]*?)(?:\s+(?:folder|directory))?(?=,?\s+(?:and\s+)?(?:called|named|call\s+it|name\s+it|titled|with\s+(?:the\s+|a\s+)?name|by\s+the\s+name)\b))?,?\s+(?:(?:and\s+)?(?<named>called|named|call\s+it|name\s+it|titled|with\s+(?:the\s+|a\s+)?name(?:\s+of)?|by\s+the\s+name(?:\s+of)?)\s+)?(?<name>.+)$", Plain)]
    private static partial Regex Makes();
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
    [GeneratedRegex(@"(?<=^(?:create|make|add)\s.*\b(?:folder|file|directory)\b.*)(?:\s*,)?\s+(?:and|then)\s+(?:then\s+|also\s+)*(?=(?:an?|another|one)\s+(?:(?:new|text|empty)\s+)*(?:folder|file)\b)", Plain)]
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

    /// <summary>The kinds of file that are nothing but text.</summary>
    private static readonly string[] Texts = [".txt", ".md", ".csv", ".html", ".json", ".log"];

    /// <summary>"In Documents, create a folder" as "open the documents folder and create a folder".</summary>
    public static string PlaceFirst(string request)
    {
        var said = First().Replace(request, m => $"open the {m.Groups["place"].Value.ToLowerInvariant()} folder and ");
        if (!said.Contains("folder", StringComparison.OrdinalIgnoreCase) && !said.Contains("file", StringComparison.OrdinalIgnoreCase)) return said;
        said = InsideIt().Replace(said, m => $" and create {m.Groups["what"].Value} in it");
        return OneMore().Replace(said, " and create ");
    }

    /// <summary>A folder or a text file to be made. The name stays as it was said.</summary>
    public static Command.MakeFile? Making(string clause)
    {
        var said = clause.Trim().TrimEnd('.', '!');
        var match = Makes().Match(said) is { Success: true } plain ? plain : MakesNamed().Match(said);
        // "... and open it" is a request of its own.
        if (!match.Success || Clauses.Split(said).Count > 1) return null;
        var isFolder = match.Groups["folder"].Success;
        var (name, place) = (match.Groups["name"].Value + match.Groups["rest"].Value, match.Groups["at"].Success ? Placed(match.Groups["at"].Value) : null);
        if (place is not null) { }
        else if (Text.Quoted(name) is null || Where().Match(name) is { Success: true })
            if (Where().Match(name) is { Success: true } where)
            {
                name = where.Groups["name"].Value;
                place = where.Groups["other"].Success ? where.Groups["other"].Value : where.Groups["place"].Value.ToLowerInvariant() is var known && known is "there" or "folder" ? "it" : where.Groups["place"].Value.ToLowerInvariant();
            }
        // "Create a new folder" is a key of the file manager, and "a file for the taxes" no name.
        if (name.Trim().Length == 0 ? place is null : !match.Groups["named"].Success && !MakesNamed().IsMatch(said) && Text.Words(name) is [var first, ..] && first is "for" or "with" or "of" or "from" or "that" or "and" or "to") return null;
        var isNamed = name.Trim().Length > 0;
        name = FileName(Text.Unquoted(name), isFolder);
        // A name that cannot be, such as that of a program.
        return isNamed && name.Length == 0 ? null : new Command.MakeFile(isFolder, name.Length > 0 ? name : isFolder ? "New folder" : "New file.txt", place);
    }

    private static string Placed(string at) => at.Trim().ToLowerInvariant() is "it" or "there" or "that" or "this" or "folder" ? "it" : at.Trim();

    /// <summary>"Create two folders called Work and Home on the desktop".</summary>
    public static IReadOnlyList<Command>? MakingSeveral(string clause)
    {
        if (MakesSeveral().Match(clause.Trim().TrimEnd('.', '!')) is not { Success: true } match || Clauses.Split(clause).Count > 1) return null;
        var (names, place) = (match.Groups["names"].Value, match.Groups["at"].Success ? Placed(match.Groups["at"].Value) : null);
        if (place is null && Where().Match(names) is { Success: true } where && where.Groups["name"].Value.Trim().Length > 0)
            (names, place) = (where.Groups["name"].Value, where.Groups["other"].Success ? where.Groups["other"].Value : Placed(where.Groups["place"].Value));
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
            // The folders of Windows itself stay.
            if (Text.Words(name).Count is 0 or > 6 || name.ToLowerInvariant() is "it" or "this" or "that" or "all" || (isFolder && (WindowsPlaces.Find(name) ?? WindowsPlaces.Find(name + " folder")) is not null)) return null;
            return (Regex.Replace(name, @"\s+dot\s+(?=\w{2,4}$)", ".", Plain), isFolder, match.Groups["in"].Success ? Placed(match.Groups["in"].Value) : null);
        }
    }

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
        if (Where().Match(name) is { Success: true } where && where.Groups["name"].Value.Trim().Length > 0) (name, place) = (Regex.Replace(where.Groups["name"].Value.Trim(), @"\s+folder$", "", Plain), where.Groups["other"].Success ? where.Groups["other"].Value : Placed(where.Groups["place"].Value));
        return Text.Words(name).Count is 0 or > 6 || (WindowsPlaces.Find(name) ?? WindowsPlaces.Find(name + " folder")) is not null ? null : new Command.OpenFile(name, match.Groups["kind"].Value.EndsWith("folder", StringComparison.OrdinalIgnoreCase)) { In = place };
    }
}
