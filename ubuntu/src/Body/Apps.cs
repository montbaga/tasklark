using System.Collections.Concurrent;
using Tasklark.Win;

namespace Tasklark.Body;

/// <summary>An app of the grid, from its .desktop file.</summary>
public sealed record DesktopApp(string Id, string Name, string File, string Command, string PlainName);

/// <summary>The apps in the app grid, and the windows they have open.</summary>
public static class AppCatalog
{
    // What the shared parts call a program, whatever it is called on Ubuntu. They know the file manager as "explorer".
    private static readonly (string Id, string Known)[] KnownAs =
    [
        ("org.gnome.nautilus", "explorer"), ("nautilus", "explorer"), ("nemo", "explorer"), ("thunar", "explorer"), ("org.kde.dolphin", "explorer"), ("caja", "explorer"),
        ("org.gnome.texteditor", "notepad"), ("org.gnome.gedit", "notepad"), ("gedit", "notepad"), ("org.xfce.mousepad", "notepad"), ("mousepad", "notepad"), ("org.kde.kwrite", "notepad"),
        ("org.gnome.terminal", "windowsterminal"), ("org.gnome.ptyxis", "windowsterminal"), ("org.gnome.console", "windowsterminal"), ("com.mitchellh.ghostty", "windowsterminal"), ("com.gexperts.tilix", "windowsterminal"),
        ("terminator", "windowsterminal"), ("xterm", "windowsterminal"), ("debian-xterm", "windowsterminal"), ("debian-uxterm", "windowsterminal"), ("kitty", "kitty"), ("alacritty", "alacritty"), ("org.wezfurlong.wezterm", "wezterm"), ("org.kde.konsole", "windowsterminal"),
        ("google-chrome", "chrome"), ("chromium", "chrome"), ("chromium_chromium", "chrome"), ("microsoft-edge", "msedge"), ("firefox", "firefox"), ("firefox_firefox", "firefox"), ("org.mozilla.firefox", "firefox"),
        ("brave-browser", "brave"), ("brave_brave", "brave"), ("com.brave.browser", "brave"), ("opera", "opera"), ("vivaldi-stable", "vivaldi"), ("zen", "zen"), ("librewolf", "librewolf"),
        ("org.gnome.settings", "systemsettings"), ("gnome-control-center", "systemsettings"), ("org.gnome.systemmonitor", "taskmgr"), ("gnome-system-monitor", "taskmgr"), ("org.gnome.diskutility", "mmc"), ("gparted", "mmc"),
        ("software-properties-gtk", "mmc"), ("update-manager", "mmc"), ("synaptic", "mmc"),
        ("libreoffice-writer", "writer"), ("libreoffice-calc", "calc"), ("libreoffice-impress", "impress"), ("code", "code"), ("code_code", "code"), ("codium", "vscodium"), ("cursor", "cursor"), ("windsurf", "windsurf"),
        ("slack", "slack"), ("slack_slack", "slack"), ("com.slack.slack", "slack"), ("discord", "discord"), ("discord_discord", "discord"), ("com.discordapp.discord", "discord"), ("org.telegram.desktop", "telegram"),
        ("telegram-desktop_telegram-desktop", "telegram"), ("signal-desktop", "signal"), ("signal-desktop_signal-desktop", "signal"), ("teams-for-linux", "teams"), ("teams-for-linux_teams-for-linux", "teams"),
        ("thunderbird", "thunderbird"), ("thunderbird_thunderbird", "thunderbird"), ("spotify", "spotify"), ("spotify_spotify", "spotify"),
    ];

    /// <summary>Other names that people have for an app, when no app of this PC has that name itself.</summary>
    private static readonly (string Id, string[] Names)[] AlsoCalled =
    [
        ("org.gnome.nautilus", ["Files", "File Explorer"]), ("org.gnome.texteditor", ["Text Editor", "Notepad"]), ("org.gnome.gedit", ["Text Editor", "Notepad"]), ("org.gnome.calculator", ["Calculator"]),
        ("org.gnome.settings", ["Settings"]), ("gnome-control-center", ["Settings"]), ("org.gnome.ptyxis", ["Terminal", "Command Prompt"]), ("org.gnome.terminal", ["Terminal", "Command Prompt"]), ("org.gnome.console", ["Terminal", "Command Prompt"]),
        ("libreoffice-writer", ["Word", "Writer"]), ("libreoffice-calc", ["Excel", "Calc"]), ("libreoffice-impress", ["PowerPoint", "Impress"]), ("libreoffice-startcenter", ["Office"]),
        ("snap-store_snap-store", ["App Center", "Microsoft Store"]), ("snap-store_ubuntu-software", ["App Center", "Microsoft Store"]), ("org.gnome.software", ["Software", "App Center", "Microsoft Store"]),
        ("org.gnome.systemmonitor", ["System Monitor", "Task Manager"]), ("gnome-system-monitor", ["System Monitor", "Task Manager"]), ("net.nokyan.resources", ["Task Manager", "System Monitor"]),
        ("org.gnome.loupe", ["Photos", "Image Viewer"]), ("org.gnome.eog", ["Photos", "Image Viewer"]), ("org.gnome.shotwell", ["Photos"]), ("org.gnome.showtime", ["Media Player", "Video Player"]), ("org.gnome.totem", ["Media Player", "Videos"]),
        ("org.gnome.clocks", ["Clock"]), ("org.gnome.snapshot", ["Camera"]), ("org.gnome.cheese", ["Camera"]), ("thunderbird", ["Mail", "Outlook"]), ("thunderbird_thunderbird", ["Mail", "Outlook"]), ("org.gnome.geary", ["Mail"]), ("org.gnome.evolution", ["Mail", "Outlook"]),
        ("rhythmbox", ["Music"]), ("org.gnome.rhythmbox3", ["Music"]), ("org.gnome.music", ["Music"]), ("firefox_firefox", ["Firefox"]), ("org.gnome.papers", ["PDF Viewer", "Document Viewer"]), ("org.gnome.evince", ["PDF Viewer", "Document Viewer"]),
    ];

    private static readonly Lock Gate = new();
    private static List<DesktopApp> _apps = [];

    /// <summary>All apps of the grid, as they were read last.</summary>
    public static IReadOnlyList<DesktopApp> Apps { get { lock (Gate) { if (_apps.Count == 0) _apps = Read(Folders()); return _apps; } } }

    internal static IEnumerable<string> Folders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var own = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } data ? data : Path.Combine(home, ".local", "share");
        var all = (Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dirs ? dirs : "/usr/local/share:/usr/share").Split(':', StringSplitOptions.RemoveEmptyEntries);
        return new[] { own, Path.Combine(own, "flatpak", "exports", "share") }.Concat(all).Concat(["/var/lib/snapd/desktop", "/var/lib/flatpak/exports/share", "/usr/share"]).Select(f => Path.Combine(f.TrimEnd('/'), "applications")).Distinct();
    }

    /// <summary>The first folder that has an app wins: a person may have a changed copy of one.</summary>
    internal static List<DesktopApp> Read(IEnumerable<string> folders)
    {
        var (apps, seen) = (new List<DesktopApp>(), new HashSet<string>());
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(folder, "*.desktop", SearchOption.AllDirectories).Order())
                    if (seen.Add(Path.GetRelativePath(folder, file).Replace('/', '-')) && Parse(file, Path.GetRelativePath(folder, file).Replace('/', '-')) is { } app) apps.Add(app);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return apps;
    }

    private static DesktopApp? Parse(string file, string id)
    {
        var said = Entry(file);
        if (said.GetValueOrDefault("Type") != "Application" || said.GetValueOrDefault("NoDisplay") == "true" || said.GetValueOrDefault("Hidden") == "true") return null;
        string[] desktops = ["GNOME", "ubuntu", "Unity"];
        if (said.GetValueOrDefault("OnlyShowIn") is { } only && !only.Split(';').Intersect(desktops).Any()) return null;
        if (said.GetValueOrDefault("NotShowIn") is { } not && not.Split(';').Contains("GNOME")) return null;
        if (!said.TryGetValue("Name", out var plain) || plain.Trim().Length == 0) return null;
        var language = (Environment.GetEnvironmentVariable("LC_MESSAGES") ?? Environment.GetEnvironmentVariable("LANG") ?? "").Split('.')[0];
        var name = said.GetValueOrDefault($"Name[{language}]") ?? said.GetValueOrDefault($"Name[{language.Split('_')[0]}]") ?? plain;
        return new DesktopApp(id, name.Trim(), file, said.GetValueOrDefault("Exec") ?? "", plain.Trim());
    }

    /// <summary>The first part of a .desktop file; what follows are its extra actions.</summary>
    internal static Dictionary<string, string> Entry(string file)
    {
        var said = new Dictionary<string, string>();
        try
        {
            var isIn = false;
            foreach (var line in File.ReadLines(file))
            {
                if (line.StartsWith('[')) { if (isIn) break; isIn = line.Trim() == "[Desktop Entry]"; continue; }
                if (isIn && line.IndexOf('=') is > 0 and var at) said.TryAdd(line[..at].Trim(), line[(at + 1)..].Trim());
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return said;
    }

    public static AppIndex Load()
    {
        var apps = Read(Folders());
        lock (Gate) _apps = apps;
        return new AppIndex(Named(apps), DefaultBrowser(apps));
    }

    /// <summary>Every app under its own name, and under the names people have for it.</summary>
    internal static List<AppRef> Named(IReadOnlyList<DesktopApp> apps)
    {
        var all = apps.Select(a => new AppRef(a.Name, a.Id)).ToList();
        foreach (var app in apps)
        {
            if (app.PlainName != app.Name) Add(app.PlainName, app.Id);
            foreach (var (id, names) in AlsoCalled) if (Bare(app.Id) == id) foreach (var name in names) Add(name, app.Id);
        }
        return all;

        void Add(string name, string id) { if (!all.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) all.Add(new AppRef(name, id)); }
    }

    private static string Bare(string id) => (id.EndsWith(".desktop", StringComparison.OrdinalIgnoreCase) ? id[..^8] : id).ToLowerInvariant();

    private static AppRef? DefaultBrowser(IReadOnlyList<DesktopApp> apps)
    {
        var id = Run.Read("xdg-settings", ["get", "default-web-browser"], 3000)?.Text.Trim() ?? "";
        var app = apps.FirstOrDefault(a => a.Id == id) ?? apps.FirstOrDefault(a => BrowserNameOf(a) is not null);
        return app is null ? null : new AppRef(app.Name, app.Id);
    }

    /// <summary>"chrome", "edge", "firefox"; null for an app that is no browser.</summary>
    public static string? BrowserNameOf(DesktopApp app) => ExeFor(app.Id) is { } exe ? Urls.BrowserOf(exe) : null;
    public static DesktopApp? Browser(string name) => Apps.FirstOrDefault(a => BrowserNameOf(a) == name);

    private static string? ExeFor(string id) => KnownAs.FirstOrDefault(k => k.Id == Bare(id)).Known;

    // Windows --------------------------------------------------------------------------------

    private static readonly ConcurrentDictionary<(string, int), (string Exe, string Name)> Names = new();

    /// <summary>What a person calls the program behind a window, and what the shared parts know it as.</summary>
    private static (string Exe, string Name) NameOf(ShellWindow window) => Names.GetOrAdd((window.App + "|" + window.Cls, window.Pid), _ =>
    {
        var program = Native.ExeOf((uint)Math.Max(0, window.Pid));
        var app = window.App.StartsWith("window:", StringComparison.Ordinal) ? null : Apps.FirstOrDefault(a => a.Id == window.App);
        var exe = ExeFor(window.App) ?? ExeFor(window.Cls) ?? (program.Length > 0 && !IsHost(Path.GetFileName(program)) ? Path.GetFileName(program) : Bare(window.Cls.Length > 0 ? window.Cls : window.App));
        // An app of its own that runs in Chrome is a window of Chrome to those who look for tabs.
        var name = app?.Name ?? (window.Cls.Length > 0 ? window.Cls.Split('.')[^1] : Path.GetFileName(program));
        return (exe, name.Length > 0 ? name : window.Title);

        static bool IsHost(string file) => file.StartsWith("python", StringComparison.Ordinal) || file is "gjs" or "gjs-console" or "java" or "node" or "electron" or "bash" or "sh" or "perl" or "ruby" or "mono" or "wine64-preloader";
    });

    public static bool IsOwn(ShellWindow window) => window.Pid == Environment.ProcessId || window.App.StartsWith("io.github.montbaga.Tasklark", StringComparison.Ordinal) || window.Cls.StartsWith("io.github.montbaga.Tasklark", StringComparison.Ordinal);

    /// <summary>One that a person would call a window: no menu, no dock, not the picture behind everything.</summary>
    public static bool IsApp(ShellWindow window) => window.Kind is "normal" or "dialog" or "utility" && !window.Hidden && window.Here && window.Parent == 0 && !IsOwn(window);

    public static WindowInfo Describe(ShellWindow window)
    {
        var (exe, name) = NameOf(window);
        return new WindowInfo((nint)window.Id, window.Pid, window.Title, exe, name) { Bounds = window.Box, IsElevated = Native.User != 0 && OwnerOf(window.Pid) == 0 };
    }

    private static uint OwnerOf(int process)
    {
        try { return uint.Parse(File.ReadLines($"/proc/{process}/status").First(l => l.StartsWith("Uid:", StringComparison.Ordinal)).Split('\t')[1], System.Globalization.CultureInfo.InvariantCulture); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException or IndexOutOfRangeException) { return uint.MaxValue; }
    }

    public static List<WindowInfo> Windows(ShellView view) => [.. view.Windows.Where(IsApp).Select(Describe)];

    /// <summary>The window of an app, the one used last first.</summary>
    public static WindowInfo? WindowOf(string app, ShellView view)
    {
        var wanted = Text.Normalized(app);
        var open = view.Windows.Where(IsApp).ToList();
        var ids = Named(Apps).Where(a => Text.Normalized(a.Name) == wanted).Select(a => a.Id).ToHashSet();
        var windows = open.Select(Describe).ToList();
        return windows.FirstOrDefault(w => Text.Normalized(w.AppName) == wanted)
            ?? (open.FirstOrDefault(w => ids.Contains(w.App)) is { } its ? Describe(its) : null)
            ?? windows.FirstOrDefault(w => Text.Normalized(w.Exe) == wanted)
            ?? windows.FirstOrDefault(w => Text.HasPhrase(w.AppName, wanted) || Text.HasPhrase(wanted, w.AppName))
            ?? windows.FirstOrDefault(w => (" " + Text.Normalized(w.Title)).EndsWith(" " + wanted, StringComparison.Ordinal));
    }
}
