using System.Runtime.InteropServices;
using System.Text;

namespace Tasklark.Win;

/// <summary>
/// The Tasklark that came from the Microsoft Store. Windows installs, updates and removes that one, keeps what it writes
/// to the registry and to new files in AppData to itself, and starts it by a short name instead of a path that changes
/// with every version. Everything here is null or false for the Tasklark from GitHub.
/// </summary>
public static class StorePackage
{
    /// <summary>The names in store\AppxManifest.xml.</summary>
    public const string StartTask = "TasklarkStart", Alias = "tasklark.exe";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref uint length, StringBuilder? name);

    private static readonly string? Family = Read();

    private static string? Read()
    {
        uint length = 0;
        // 122: the buffer is too small, so there is a name.
        if (GetCurrentPackageFamilyName(ref length, null) != 122) return null;
        var name = new StringBuilder((int)length);
        return GetCurrentPackageFamilyName(ref length, name) == 0 ? name.ToString() : null;
    }

    public static bool IsHere => Family is not null;

    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>What Tasklark keeps, in the one place that other programs find under the same path. Windows deletes it with the app.</summary>
    public static string? Data => Family is { } family ? Path.Combine(Local, "Packages", family, "LocalState") : null;

    /// <summary>What other programs start Tasklark with.</summary>
    public static string? Command => IsHere ? Path.Combine(Local, "Microsoft", "WindowsApps", Alias) : null;

    /// <summary>What came along in the package, and is only read.</summary>
    public static string? Shipped => IsHere ? AppContext.BaseDirectory : null;

    /// <summary>A new file there would be seen by nobody but Tasklark.</summary>
    public static bool IsOutOfReach(string path) => IsHere && !File.Exists(path)
        && new[] { Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData }.Any(f => path.StartsWith(Environment.GetFolderPath(f) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
}
