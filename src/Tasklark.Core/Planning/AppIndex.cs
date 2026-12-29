namespace Tasklark;

/// <summary>What a spoken or typed name stands for.</summary>
public abstract record AppMatch
{
    public sealed record Found(AppRef App) : AppMatch;
    /// <summary>Close, but not what was said: worth a question.</summary>
    public sealed record Maybe(IReadOnlyList<AppRef> Apps) : AppMatch;
    public sealed record None : AppMatch;
}

/// <summary>The apps of this PC by name.</summary>
public sealed class AppIndex
{
    private static readonly string[] Vendors = ["microsoft", "google", "mozilla", "adobe", "apple", "windows"];

    /// <summary>Everyday words for apps that the Start menu lists under another name.</summary>
    private static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["files"] = ["file explorer"], ["explorer"] = ["file explorer"], ["file manager"] = ["file explorer"], ["finder"] = ["file explorer"],
        ["my files"] = ["file explorer"], ["calc"] = ["calculator"], ["edge"] = ["microsoft edge"], ["chrome"] = ["google chrome"],
        ["vs code"] = ["visual studio code"], ["vscode"] = ["visual studio code"], ["code"] = ["visual studio code"],
        ["terminal"] = ["terminal", "windows terminal", "windows powershell"], ["command prompt"] = ["command prompt"], ["cmd"] = ["command prompt"],
        ["powershell"] = ["windows powershell", "powershell 7 (x64)"], ["store"] = ["microsoft store"], ["app store"] = ["microsoft store"],
        ["mail"] = ["outlook", "outlook (new)", "outlook (classic)", "mail"], ["email"] = ["outlook", "outlook (new)", "outlook (classic)", "mail"],
        ["my email"] = ["outlook", "outlook (new)", "outlook (classic)", "mail"], ["preferences"] = ["settings"], ["system settings"] = ["settings"],
        ["windows settings"] = ["settings"], ["screenshot tool"] = ["snipping tool"], ["music"] = ["media player", "spotify"],
        ["photo viewer"] = ["photos"], ["reminders"] = ["microsoft to do"], ["to do"] = ["microsoft to do"], ["todo"] = ["microsoft to do"],
        ["notes"] = ["sticky notes", "onenote", "notepad"], ["teams"] = ["microsoft teams"], ["alarm"] = ["clock"], ["alarms"] = ["clock"], ["timer"] = ["clock"],
    };

    private readonly List<(AppRef App, string Name, string Joined)> _apps;
    private readonly AppRef? _browser;
    private readonly Func<string?>? _inUse;
    public IEnumerable<string> Names => _apps.Select(a => a.App.Name);

    public AppIndex(IEnumerable<AppRef> apps, AppRef? defaultBrowser = null)
    {
        _apps = [.. apps.Select(a => (a, Text.Normalized(a.Name), string.Concat(Text.Words(a.Name)))).Where(a => a.Item2.Length > 0)];
        _browser = defaultBrowser;
    }

    private AppIndex(AppIndex other, Func<string?> inUse) => (_apps, _browser, _inUse) = (other._apps, other._browser, inUse);

    /// <summary>The same apps, but "the browser" is the one in use, whatever Windows opens by itself.</summary>
    public AppIndex WithBrowser(Func<string?> inUse) => new(this, inUse);

    public IEnumerable<AppRef> Apps => _apps.Select(a => a.App);

    /// <summary>The app with this very name, an alias of it, or its name without the vendor.</summary>
    public AppRef? Named(string said)
    {
        var name = Cleaned(said);
        if (name.Length == 0) return null;
        if (name is "default browser" or "default web browser") return _browser;
        if (name is "browser" or "web browser" or "internet" or "the internet") return _inUse?.Invoke() is { } used && Called(used) is { } own ? own : _browser;
        return Called(name) ?? (Shortened(name) is { } shorter ? Called(shorter) : null);
    }

    private AppRef? Called(string name)
    {
        if (Exact(name) is { } exact) return exact;
        if (Aliases.TryGetValue(name, out var others))
            foreach (var other in others)
                if (Exact(Text.Normalized(other)) is { } app) return app;
        return null;
    }

    /// <summary>"Microsoft Word" and "MS Word" for what is listed as "Word", "Chrome browser" for Chrome.</summary>
    private static string? Shortened(string name)
    {
        var words = name.Split(' ').ToList();
        if (words.Count > 1 && words[^1] is "browser" or "window") words.RemoveAt(words.Count - 1);
        if (words.Count > 1 && words[0] is "microsoft" or "ms") words.RemoveAt(0);
        return words.Count == name.Split(' ').Length ? null : string.Join(' ', words);
    }

    private AppRef? Exact(string name)
    {
        var joined = name.Replace(" ", "");
        var hit = _apps.FirstOrDefault(a => a.Name == name);
        if (hit.App is null) hit = _apps.FirstOrDefault(a => a.Joined == joined);
        if (hit.App is null) hit = _apps.FirstOrDefault(a => Vendors.Any(v => a.Name == v + " " + name));
        return hit.App;
    }

    private static string Cleaned(string said)
    {
        var words = Text.Words(said);
        while (words.Count > 1 && words[0] is "the" or "my" or "a" or "an" or "up") words.RemoveAt(0);
        if (words.Count > 1 && words[^1] is "app" or "application" or "program") words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }

    /// <summary>Everyday words that stand in the name of many an app: "home" is no reason to open "Dev Home", and "Google" is a page.</summary>
    private static readonly HashSet<string> Everyday =
        ["google", "home", "web", "page", "site", "website", "tab", "tabs", "window", "windows", "app", "apps", "video", "videos", "play", "help", "support", "center", "manager", "tool", "tools", "start", "next", "back", "top", "end",
        "new", "live", "get", "update", "installer", "screen", "desktop", "server", "service", "online", "free", "pro", "system", "search", "file", "folder"];

    /// <summary>Looser than `Named`: the start of a name, one of its words, or a name that was misheard.</summary>
    public AppMatch Resolve(string said)
    {
        if (Named(said) is { } app) return new AppMatch.Found(app);
        var name = Cleaned(said);
        if (name.Length < 3 || Everyday.Contains(name)) return new AppMatch.None();
        var words = name.Split(' ');
        var starts = _apps.Where(a => a.Name.StartsWith(name + " ", StringComparison.Ordinal)).ToList();
        if (starts.Count == 0) starts = [.. _apps.Where(a => words.All(w => a.Name.Split(' ').Contains(w)))];
        if (starts.Count == 1) return new AppMatch.Found(starts[0].App);
        // "WPS" is the whole of it, and not only its writer or its sheets.
        if (starts.Where(a => a.Name == name + " office" || a.Name == name + " app" || a.Name == name + " desktop").ToList() is [var suite]) return new AppMatch.Found(suite.App);
        if (starts.Count is > 1 and <= 4) return new AppMatch.Maybe([.. starts.Select(s => s.App)]);
        if (starts.Count > 4) return new AppMatch.None();
        var joined = name.Replace(" ", "");
        if (joined.Length < 5) return new AppMatch.None();
        var near = _apps.Where(a => Math.Abs(a.Joined.Length - joined.Length) <= 2)
            .Select(a => (a.App, Distance: Text.Distance(a.Joined, joined))).Where(a => a.Distance <= (joined.Length >= 8 ? 2 : 1) && Text.SameDigits(a.App.Name, joined))
            .OrderBy(a => a.Distance).Take(3).ToList();
        return near.Count > 0 ? new AppMatch.Maybe([.. near.Select(n => n.App)]) : new AppMatch.None();
    }
}
