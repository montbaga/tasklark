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
                if (File.Exists(target))
                {
                    if (IsSame(file, target)) continue;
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

    /// <summary>By what is in them: two files can have one length and one time, and not be the same.</summary>
    private static bool IsSame(string one, string other)
    {
        if (new FileInfo(one).Length != new FileInfo(other).Length) return false;
        try
        {
            using var a = Open(one);
            using var b = Open(other);
            var (x, y) = (new byte[1 << 16], new byte[1 << 16]);
            for (int n; (n = a.ReadAtLeast(x, x.Length, false)) > 0;)
                if (b.ReadAtLeast(y, y.Length, false) != n || !x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n))) return false;
            return true;
        }
        // One that can't be read is replaced, and that says what is wrong with it.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

        static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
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
