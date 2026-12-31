using System.Diagnostics;
using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>Folders and files: where they are, what may be done with them, and what the file manager shows.</summary>
public static class Files
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    // Places ----------------------------------------------------------------------------------

    /// <summary>"DOCUMENTS", as the desktop has it; people move these, and they have other names in other languages.</summary>
    internal static string Known(string name, string otherwise)
    {
        try
        {
            var list = Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } own ? own : Path.Combine(Home, ".config"), "user-dirs.dirs");
            if (File.Exists(list))
                foreach (var line in File.ReadLines(list))
                    if (line.StartsWith($"XDG_{name}_DIR=", StringComparison.Ordinal) && line[(line.IndexOf('=') + 1)..].Trim().Trim('"').Replace("$HOME", Home) is { Length: > 1 } at && at.TrimEnd('/') != Home) return at;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.Combine(Home, otherwise);
    }

    public static string Desktop => Known("DESKTOP", "Desktop");
    public static string Documents => Known("DOCUMENTS", "Documents");
    public static string Downloads => Known("DOWNLOAD", "Downloads");
    public static string Pictures => Known("PICTURES", "Pictures");
    public static string Music => Known("MUSIC", "Music");
    public static string Videos => Known("VIDEOS", "Videos");

    public static string? Of(string name) => Text.Normalized(name) switch
    {
        "desktop" => Desktop, "document" or "documents" => Documents, "pictures" or "photos" => Pictures, "music" => Music, "videos" => Videos, "download" or "downloads" => Downloads, "home" or "home folder" => Home,
        _ => FileWords.Drive(name),
    };

    /// <summary>What Windows calls "shell:Personal"; the shared parts ask by those names.</summary>
    public static string? OfShell(string id) => id switch
    {
        "Downloads" => Downloads, "Personal" => Documents, "My Pictures" => Pictures, "My Music" => Music, "My Video" => Videos, "Desktop" => Desktop, "Profile" => Home, "MyComputerFolder" => "/", "RecycleBinFolder" => "trash:///",
        "Startup" => Path.Combine(Home, ".config", "autostart"), _ => null,
    };

    // Finding -----------------------------------------------------------------------------------

    /// <summary>"Packing list" and "packing-list" sound the same.</summary>
    private static string Key(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
    private static IEnumerable<string> Below(string folder) => Entries(folder, Directory.EnumerateDirectories);
    private static IEnumerable<string> Entries(string folder, Func<string, IEnumerable<string>> list)
    {
        try { return [.. list(folder).Take(2000)]; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static IEnumerable<string> Named(string folder, string wanted, bool isFolder) =>
        (isFolder ? Below(folder) : Entries(folder, Directory.EnumerateFiles).Where(f => !Safety.IsProgram(f))).Where(p => Key(isFolder ? Path.GetFileName(p) : Path.GetFileNameWithoutExtension(p)) == wanted || Key(Path.GetFileName(p)) == wanted);

    public static string? Find(string name, bool isFolder, string? near, string? shown)
    {
        var wanted = Key(name);
        if (wanted.Length == 0) return null;
        // In the list that is in front it is opened there, by a click.
        if (shown is not null && Named(shown, wanted, isFolder).Any()) return null;
        var places = new[] { near, Desktop, Documents, Downloads, Pictures }.OfType<string>().Distinct().ToList();
        if (places.SelectMany(p => Named(p, wanted, isFolder)).FirstOrDefault() is { } right) return right;
        // Then further down, level by level, for as long as nobody notices.
        var clock = Stopwatch.StartNew();
        var level = new[] { shown }.OfType<string>().Concat(places).SelectMany(Below).Append(Home).ToList();
        for (var depth = 0; depth < 4 && level.Count > 0; depth++)
        {
            var next = new List<string>();
            foreach (var folder in level)
            {
                if (clock.ElapsedMilliseconds > 900) return null;
                if (Named(folder, wanted, isFolder).FirstOrDefault() is { } there) return there;
                next.AddRange(Below(folder).Where(f => Path.GetFileName(f) is var n && n[0] != '.' && n is not ("snap" or "node_modules" or "bin" or "obj")));
            }
            level = next;
        }
        return null;
    }

    public static string? Exactly(string name, bool isFolder, string? folder, string? near, string? shown)
    {
        var wanted = Key(name);
        if (wanted.Length == 0) return null;
        if (folder is not null) return Named(folder, wanted, isFolder).FirstOrDefault();
        return new[] { shown, near is null ? null : Path.GetDirectoryName(near), near, Desktop, Documents, Downloads, Pictures }.OfType<string>().Distinct().SelectMany(p => Named(p, wanted, isFolder)).FirstOrDefault();
    }

    // Changing ----------------------------------------------------------------------------------

    private static readonly string[] OfUbuntu = ["/bin", "/boot", "/dev", "/etc", "/lib", "/lib64", "/opt", "/proc", "/root", "/run", "/sbin", "/snap", "/srv", "/sys", "/tmp", "/usr", "/var", "/home", "/mnt", "/media"];

    /// <summary>
    /// Why this may not be moved or deleted; null when it may. The trash takes only what is on a disk of this PC and not
    /// too big; anything else would be gone for good.
    /// </summary>
    internal static string? Stays(string at, bool forBin)
    {
        var folder = Directory.Exists(at);
        if (!folder && !File.Exists(at)) return "It is not there any more.";
        var own = Path.TrimEndingDirectorySeparator(at);
        if (Path.GetDirectoryName(own) is null || new[] { Home, Desktop, Documents, Downloads, Pictures, Music, Videos, Path.Combine(Home, ".config"), Path.Combine(Home, ".local"), Path.Combine(Home, "snap") }.Contains(own) || OfUbuntu.Contains(own))
            return "That folder belongs to Ubuntu, so I left it.";
        // All of what is a person's own is below their home, or on a disk they put in.
        if (!own.StartsWith(Home + '/', StringComparison.Ordinal) && !own.StartsWith("/media/", StringComparison.Ordinal) && !own.StartsWith("/mnt/", StringComparison.Ordinal) && !own.StartsWith("/run/media/", StringComparison.Ordinal) && !own.StartsWith("/tmp/", StringComparison.Ordinal)) return "That belongs to Ubuntu, so I left it.";
        if (!forBin) return null;
        var (size, count, clock) = (0L, 0, Stopwatch.StartNew());
        foreach (var file in folder ? new DirectoryInfo(own).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }) : [new FileInfo(own)])
            if ((size += file.Length) > 2_000_000_000 || ++count > 20_000 || clock.ElapsedMilliseconds > 3000) return "That is a lot, and might not fit in the trash. Please delete it yourself.";
        return null;
    }

    private static (Func<bool> Back, DateTime At)? _last;

    /// <summary>"Undo that", right after something was moved, made or put in the trash here. Null when there is nothing to take back.</summary>
    public static StepResult? TakeBack()
    {
        if (_last is not { } last || DateTime.Now - last.At > TimeSpan.FromMinutes(3)) return null;
        _last = null;
        return last.Back() ? StepResult.Told("Taken back.") : StepResult.Failed("I could not take that back.");
    }

    /// <summary>What was in the trash before with the same name and place stays there.</summary>
    private static bool Restore(string at) =>
        InTrash().LastOrDefault(t => t.From == at) is { Address.Length: > 0 } its && !File.Exists(at) && !Directory.Exists(at) && Run.Does("gio", "trash", "--restore", its.Address) && (File.Exists(at) || Directory.Exists(at));

    internal static List<(string Address, string From)> InTrash() =>
        [.. (Run.Read("gio", ["trash", "--list"], 8000)?.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t', 2)).Where(l => l.Length == 2).Select(l => (l[0], l[1]))];

    public static StepResult Do(Step step, WindowInfo? front)
    {
        var result = Work(step, front);
        if (!result.Ok) return result;
        Func<bool>? back = step switch
        {
            Step.DeleteFile gone => () => Restore(gone.At),
            Step.MoveFile { Copies: false } move => () => !File.Exists(move.At) && !Directory.Exists(move.At) && Run.Does("mv", "--no-clobber", "--", move.To, move.At),
            Step.MoveFile copy => () => Run.Does("gio", "trash", "--", copy.To),
            Step.MakeFile made => () => Run.Does("gio", "trash", "--", made.At),
            _ => null,
        };
        if (back is not null) _last = (back, DateTime.Now);
        return result;
    }

    private static StepResult Work(Step step, WindowInfo? front)
    {
        try
        {
            switch (step)
            {
                case Step.MakeFile { IsFolder: true } folder:
                    if (File.Exists(folder.At)) return StepResult.Failed($"There is already a file called {Path.GetFileName(folder.At)}.");
                    Directory.CreateDirectory(folder.At);
                    return folder.Quiet ? StepResult.Done : Show(folder.At, front);
                case Step.MakeFile file:
                    if (File.Exists(file.At) || Directory.Exists(file.At)) return StepResult.Failed($"There is already a file called {Path.GetFileName(file.At)}. I left it as it is.");
                    using (var stream = new FileStream(file.At, FileMode.CreateNew)) stream.Write(System.Text.Encoding.UTF8.GetBytes(file.Text));
                    return file.Quiet ? StepResult.Done : file.Text.Length > 0 ? Open(file.At) : Show(file.At, front);
                case Step.WriteFile more:
                    var before = File.ReadAllText(more.At);
                    File.AppendAllText(more.At, (before.Length == 0 || before.EndsWith('\n') ? "" : "\n") + more.Text);
                    return Open(more.At);
                case Step.DeleteFile gone:
                    if (Stays(gone.At, true) is { } why) return StepResult.Failed(why);
                    if (Run.Read("gio", ["trash", "--", gone.At], 20_000) is not { Code: 0 }) return StepResult.Failed("There is no trash for that disk, so I left it.");
                    return Directory.Exists(gone.At) || File.Exists(gone.At) ? StepResult.Failed($"Ubuntu did not let go of {Path.GetFileName(gone.At)}. It may be open somewhere.") : StepResult.Done;
                case Step.MoveFile move:
                    if (!move.Copies && Stays(move.At, false) is { } not) return StepResult.Failed(not);
                    if (move.At == move.To || Directory.Exists(move.To) || File.Exists(move.To)) return StepResult.Failed($"There is already something called {Path.GetFileName(move.To)} there. I left both as they are.");
                    if (Directory.Exists(move.At) && move.To.StartsWith(Path.TrimEndingDirectorySeparator(move.At) + '/', StringComparison.Ordinal)) return StepResult.Failed("A folder can't go into itself.");
                    // By the system's own programs: they take what belongs to a file along, and cross from disk to disk.
                    if (Run.Read(move.Copies ? "cp" : "mv", move.Copies ? ["-a", "--no-clobber", "--", move.At, move.To] : ["--no-clobber", "--", move.At, move.To], 600_000) is not { Code: 0 } || !Directory.Exists(move.To) && !File.Exists(move.To)) return StepResult.Failed("Ubuntu did not allow that there.");
                    return Show(move.To, front);
                case Step.OpenFile open when Directory.Exists(open.At) || File.Exists(open.At) && !Safety.IsProgram(open.At): return Open(open.At);
                default: return StepResult.Failed("It is not there any more.");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return StepResult.Failed("Ubuntu did not allow that there."); }
    }

    private static StepResult Open(string at) => GnomeShell.Here.Open("", [Uri(at)]) ? StepResult.Done : StepResult.Failed("Ubuntu did not open it.");

    internal static string Uri(string at) => at.Contains("://", StringComparison.Ordinal) ? at : new UriBuilder("file", "") { Path = string.Join('/', at.Split('/').Select(System.Uri.EscapeDataString)) }.Uri.AbsoluteUri;

    // The file manager --------------------------------------------------------------------------------

    private const string Manager = "org.freedesktop.FileManager1", ManagerPath = "/org/freedesktop/FileManager1";

    /// <summary>The folder that a window of the file manager shows. With several tabs, the one its title names.</summary>
    public static string? Shown(ShellWindow? window) => FoldersIn(window) is { Count: > 0 } all ? all.Count == 1 ? all[0] : all.FirstOrDefault(a => NameOf(a) == window!.Title || Path.GetFileName(a) == window!.Title) : null;

    private static string NameOf(string folder) => folder == Home ? "Home" : Path.GetFileName(folder);

    internal static List<string> FoldersIn(ShellWindow? window)
    {
        if (window is null || window.Path.Length == 0 || !window.App.Contains("Nautilus", StringComparison.OrdinalIgnoreCase)) return [];
        try
        {
            var all = Bus.Session.Ask(Manager, ManagerPath, "org.freedesktop.DBus.Properties", "Get", (m, _) =>
            {
                var r = m.GetBodyReader();
                return r.ReadVariantValue();
            }, "ss", (ref MessageWriter w) => { w.WriteString(Manager); w.WriteString("OpenWindowsWithLocations"); });
            for (var i = 0; i < all.Count; i++)
            {
                var (key, value) = all.GetDictionaryEntry(i);
                if (key.GetString() == window.Path) return [.. value.GetArray<string>().Select(PathOf).OfType<string>()];
            }
        }
        catch (Exception e) when (e is BusException or InvalidOperationException) { Log.Write("files", e.Message); }
        return [];
    }

    private static string? PathOf(string uri) => System.Uri.TryCreate(uri, UriKind.Absolute, out var at) && at.IsFile ? Path.TrimEndingDirectorySeparator(System.Uri.UnescapeDataString(at.AbsolutePath)) is { Length: > 0 } path ? path : "/" : null;

    /// <summary>The file manager comes to the front with that thing picked in it.</summary>
    /// <summary>Off in tests: no window opens.</summary>
    internal static bool Shows { get; set; } = true;

    private static StepResult Show(string at, WindowInfo? front)
    {
        if (!Shows) return StepResult.Done;
        // The list that is in front shows it by itself.
        if (front is not null && Shown(GnomeShell.Here.Look().Of(front.Handle)) == Path.GetDirectoryName(at)) return StepResult.Done;
        try
        {
            Bus.Session.Tell(Manager, ManagerPath, Manager, "ShowItems", "ass", (ref MessageWriter w) => { w.WriteArray(new[] { Uri(at) }); w.WriteString(""); }, 15_000);
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 3500;)
            {
                var view = GnomeShell.Here.Look();
                if (view.Windows.FirstOrDefault(w => FoldersIn(w).Contains(Path.GetDirectoryName(at)!)) is { } its) { UbuntuDesktop.Activate((nint)its.Id); return StepResult.Done; }
                Thread.Sleep(50);
            }
            return StepResult.Done;
        }
        catch (BusException) { return StepResult.Failed("It is done, but Ubuntu did not show it."); }
    }

    /// <summary>Kept by the desktop for each folder, so the window has to look again.</summary>
    public static StepResult Arrange(Step.Arrange arrange, ShellWindow? window)
    {
        if (Shown(window) is not { } folder) return StepResult.Failed("This window can't be sorted.");
        var by = arrange.By switch { "size" => "size", "type" => "type", "date" => "date_modified", "date created" => "date_created", _ => "name" };
        // The order in which Files puts names is the other way round from what it calls reversed for the rest.
        return Run.Does("gio", "set", folder, "metadata::nautilus-icon-view-sort-by", by) && Run.Does("gio", "set", folder, "metadata::nautilus-icon-view-sort-reversed", arrange.IsDown ? "true" : "false")
            && Run.Does("gio", "set", folder, "metadata::nautilus-list-view-sort-column", by) && Run.Does("gio", "set", folder, "metadata::nautilus-list-view-sort-reversed", arrange.IsDown ? "true" : "false")
            ? StepResult.Done : StepResult.Failed("This window can't be sorted.");
    }

    // The trash ----------------------------------------------------------------------------------------

    public static StepResult EmptyTrash()
    {
        var before = InTrash().Count;
        if (before == 0) return StepResult.Told("The trash is already empty.");
        return Run.Read("gio", ["trash", "--empty"], 120_000) is { Code: 0 } ? StepResult.Told($"Emptied the trash: {before} {(before == 1 ? "item" : "items")}.") : StepResult.Failed("Ubuntu did not empty the trash.");
    }
}
