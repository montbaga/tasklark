namespace Tasklark.Win;

/// <summary>
/// Which browser a person really uses, whatever Windows opens by itself: the one that wrote down a page last. Only the
/// time of that file is read, never what stands in it.
/// </summary>
public static class LastBrowser
{
    private static readonly (string Name, Environment.SpecialFolder Root, string Folder, string File)[] Places =
    [
        ("chrome", Environment.SpecialFolder.LocalApplicationData, @"Google\Chrome\User Data", "History"),
        ("edge", Environment.SpecialFolder.LocalApplicationData, @"Microsoft\Edge\User Data", "History"),
        ("brave", Environment.SpecialFolder.LocalApplicationData, @"BraveSoftware\Brave-Browser\User Data", "History"),
        ("vivaldi", Environment.SpecialFolder.LocalApplicationData, @"Vivaldi\User Data", "History"),
        ("opera", Environment.SpecialFolder.ApplicationData, @"Opera Software\Opera Stable", "History"),
        ("firefox", Environment.SpecialFolder.ApplicationData, @"Mozilla\Firefox\Profiles", "places.sqlite"),
    ];

    public static string? Find() => Find(Places.Select(p => (p.Name, Path.Combine(Environment.GetFolderPath(p.Root), p.Folder), p.File)));

    /// <summary>`places`: each browser with the folder of its profiles, and the file that grows with every page.</summary>
    public static string? Find(IEnumerable<(string Name, string Folder, string File)> places) =>
        places.Select(p => (p.Name, At: Newest(p.Folder, p.File))).Where(p => p.At is not null).OrderByDescending(p => p.At).Select(p => p.Name).FirstOrDefault();

    private static DateTime? Newest(string folder, string file)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
            // Each profile has a folder of its own; Opera's lies in the first one itself.
            var times = Directory.GetDirectories(folder).Prepend(folder).Select(f => Path.Combine(f, file)).Where(File.Exists).Select(File.GetLastWriteTimeUtc).ToList();
            return times.Count == 0 ? null : times.Max();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
