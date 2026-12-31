using Tasklark.Win;

namespace Tasklark.Body;

/// <summary>
/// Chrome, and apps that are made with it, tell nobody what is on their pages unless they are started with a word for it.
/// So each of them gets a starter of its own in the person's folder: the same as the one of the app, with that word.
/// The app itself is not touched, and without the starter all is as before.
/// </summary>
public static class Pages
{
    private const string Word = "--force-renderer-accessibility", Mark = "X-Tasklark-Pages=true";
    private static readonly string[] Browsers = ["google-chrome", "google-chrome-beta", "com.google.Chrome", "chromium", "chromium-browser", "chromium_chromium", "org.chromium.Chromium", "microsoft-edge", "com.microsoft.Edge", "brave-browser", "brave_brave", "com.brave.Browser", "vivaldi-stable", "com.vivaldi.Vivaldi", "opera", "opera_opera", "com.opera.Opera"];
    private static readonly string[] Others = ["code", "code_code", "com.visualstudio.code", "codium", "cursor", "slack", "slack_slack", "com.slack.Slack", "discord", "discord_discord", "com.discordapp.Discord", "teams-for-linux", "teams-for-linux_teams-for-linux", "com.github.IsmaelMartinez.teams_for_linux", "spotify", "spotify_spotify", "com.spotify.Client", "obsidian", "obsidian_obsidian", "md.obsidian.Obsidian", "signal-desktop", "signal-desktop_signal-desktop", "org.signal.Signal", "notion-desktop", "postman_postman", "element-desktop", "io.element.Element", "claude-desktop"];

    internal static string Own { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "applications");
    internal static Func<IEnumerable<string>> Shared { get; set; } = () => AppCatalog.Folders().Where(f => f != Own);

    /// <summary>At each start, because the starter of an app may have changed with its update.</summary>
    public static void Apply(bool on)
    {
        try
        {
            var (isNew, has) = (false, false);
            foreach (var id in Browsers.Concat(Others))
            {
                var own = Path.Combine(Own, id + ".desktop");
                var isOurs = File.Exists(own) && IsOurs(own);
                // One that the person made is theirs.
                if (File.Exists(own) && !isOurs) continue;
                var from = Shared().Select(f => Path.Combine(f, id + ".desktop")).FirstOrDefault(File.Exists);
                if (!on || from is null) { if (isOurs) { File.Delete(own); isNew = true; } continue; }
                has = true;
                var wanted = With(File.ReadAllLines(from));
                if (isOurs && File.ReadAllText(own) == wanted) continue;
                Directory.CreateDirectory(Own);
                File.WriteAllText(own + ".new", wanted);
                File.Move(own + ".new", own, true);
                isNew = true;
            }
            // Which app opens pages is looked up in a list beside the starters. Without a new one these would hide the browser from it.
            if (isNew || has && !File.Exists(Path.Combine(Own, "mimeinfo.cache"))) Run.Does("update-desktop-database", Own);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("pages", e.Message); }
    }

    private static bool IsOurs(string file) => File.ReadLines(file).Any(l => l == Mark);

    /// <summary>The word goes before the place where the addresses come in, or to the end.</summary>
    internal static string With(IEnumerable<string> lines)
    {
        List<string> made = [];
        foreach (var line in lines)
        {
            if (line == Mark) continue;
            made.Add(line.StartsWith("Exec=", StringComparison.Ordinal) && !line.Contains(Word, StringComparison.Ordinal) ? "Exec=" + Added(line[5..].TrimEnd()) : line);
            if (line == "[Desktop Entry]") made.Add(Mark);
        }
        return string.Join('\n', made) + "\n";
    }

    private static string Added(string command)
    {
        var words = command.Split(' ').ToList();
        var at = words.FindIndex(w => w.StartsWith('%') || w.StartsWith("@@", StringComparison.Ordinal));
        words.Insert(at < 0 ? words.Count : at, Word);
        return string.Join(' ', words);
    }
}
