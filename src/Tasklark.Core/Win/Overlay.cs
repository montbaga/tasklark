using System.Runtime.InteropServices;

namespace Tasklark.Win;

/// <summary>Puts the files of one folder over those of another: all of them, or none when one of them fails.</summary>
public static class Overlay
{
    private const string Old = ".old";

    /// <summary>
    /// What did not change is left alone. A file that is replaced is renamed first, which Windows allows for a program
    /// that runs, and comes back if anything goes wrong.
    /// </summary>
    public static void Copy(string from, string to)
    {
        var back = new Stack<Action>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var source = new FileInfo(file);
                if (File.Exists(target))
                {
                    if (new FileInfo(target) is var known && known.Length == source.Length && known.LastWriteTimeUtc == source.LastWriteTimeUtc) continue;
                    var aside = $"{target}.{Guid.NewGuid():N}{Old}";
                    Patiently(() => File.Move(target, aside));
                    back.Push(() => File.Move(aside, target, true));
                }
                else back.Push(() => File.Delete(target));
                Patiently(() => File.Copy(file, target, true));
                // From a zip of the internet: Windows would ask at every start whether to run it.
                DeleteFileW(target + ":Zone.Identifier");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var undo in back)
                try { Patiently(undo); }
                catch (Exception f) when (f is IOException or UnauthorizedAccessException) { Log.Write("install", "not put back: " + f.Message); }
            throw;
        }
        Tidy(to);
    }

    /// <summary>What was replaced while it was in use, as soon as that is over.</summary>
    public static void Tidy(string folder)
    {
        try
        {
            foreach (var old in Directory.EnumerateFiles(folder, "*" + Old, SearchOption.AllDirectories))
                try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A virus scanner looks at each new file, and holds it for a moment.</summary>
    private static void Patiently(Action act)
    {
        for (var i = 0; ; i++)
            try { act(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 6) { Thread.Sleep(150 * (i + 1)); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool DeleteFileW(string path);
}
