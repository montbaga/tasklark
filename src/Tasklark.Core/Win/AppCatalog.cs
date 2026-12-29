using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Tasklark.Win;

/// <summary>The apps in the Start menu, and the windows they have open.</summary>
public static class AppCatalog
{
    private static readonly string[] Unwanted = ["uninstall", "readme", "release notes", "help", "documentation", "website", "license", "manual", "faq"];

    /// <summary>Must run on an STA thread: the shell's own objects need one.</summary>
    private static List<AppRef> Read()
    {
        var apps = new List<AppRef>();
        var type = Type.GetTypeFromProgID("Shell.Application");
        if (type is null) return apps;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic? folder = shell.NameSpace("shell:AppsFolder");
        if (folder is null) return apps;
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name, id = item.Path;
            if (string.IsNullOrWhiteSpace(name) || id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            if (Unwanted.Any(u => Text.HasPhrase(name, u))) continue;
            apps.Add(new AppRef(name, id));
        }
        return apps;
    }

    public static AppIndex Load()
    {
        List<AppRef> apps = [];
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { apps = Read(); }
            catch (Exception e) when (e is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join(15000);
        if (failure is not null) Log.Write("apps", failure.Message);
        // Names said most are there even when the shell does not answer.
        foreach (var (name, id) in new[] { ("File Explorer", "Microsoft.Windows.Explorer"), ("Notepad", "notepad.exe"), ("Settings", "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel") })
            if (!apps.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) apps.Add(new AppRef(name, id));
        return new AppIndex(apps, DefaultBrowser(apps));
    }

    private static AppRef? DefaultBrowser(List<AppRef> apps)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
        var program = key?.GetValue("ProgId") as string ?? "";
        var name = program switch
        {
            _ when program.StartsWith("Chrome", StringComparison.OrdinalIgnoreCase) => "Google Chrome",
            _ when program.StartsWith("Firefox", StringComparison.OrdinalIgnoreCase) => "Firefox",
            _ when program.StartsWith("Brave", StringComparison.OrdinalIgnoreCase) => "Brave",
            _ when program.StartsWith("Opera", StringComparison.OrdinalIgnoreCase) => "Opera",
            _ when program.StartsWith("Vivaldi", StringComparison.OrdinalIgnoreCase) => "Vivaldi",
            _ => "Microsoft Edge",
        };
        return apps.FirstOrDefault(a => a.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly Dictionary<string, string> Names = [];

    /// <summary>What a person calls the program behind a window: "Google Chrome", not "chrome.exe".</summary>
    public static string NameOf(string exe, string title)
    {
        if (exe.Length == 0) return title;
        lock (Names)
        {
            if (Names.TryGetValue(exe, out var known)) return known;
            var name = Path.GetFileNameWithoutExtension(exe);
            try
            {
                var version = FileVersionInfo.GetVersionInfo(exe);
                if (!string.IsNullOrWhiteSpace(version.FileDescription)) name = version.FileDescription.Trim();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            name = name switch { "Windows Explorer" => "File Explorer", "Notepad.exe" => "Notepad", "WindowsTerminal.exe" or "Windows Terminal Host" => "Terminal", _ => name };
            return Names[exe] = name;
        }
    }

    public static WindowInfo? Describe(nint handle)
    {
        if (handle == 0 || !Native.IsWindow(handle)) return null;
        Native.GetWindowThreadProcessId(handle, out var process);
        var title = Native.TitleOf(handle);
        var exe = Native.ExeOf(process);
        var name = "";
        if (Native.ClassOf(handle) == "ApplicationFrameWindow")
        {
            // A Store app draws in a frame of another process; its own window is a child.
            foreach (var child in Native.ChildWindows(handle))
            {
                Native.GetWindowThreadProcessId(child, out var inner);
                if (inner == process) continue;
                exe = Native.ExeOf(inner);
                name = title;
                break;
            }
        }
        if (name.Length == 0) name = NameOf(exe, title);
        return new WindowInfo(handle, (int)process, title, exe, name)
        {
            Bounds = Native.BoundsOf(handle),
            IsElevated = Native.IsElevated(process) is true && !Environment.IsPrivilegedProcess,
        };
    }

    public static List<WindowInfo> Windows() =>
        [.. Native.TopWindows().Where(Native.IsAppWindow).Select(Describe).OfType<WindowInfo>().Where(w => w.ProcessId != Environment.ProcessId)];

    /// <summary>The window of an app, the one used last first.</summary>
    public static WindowInfo? WindowOf(string app)
    {
        var wanted = Text.Normalized(app);
        var windows = Windows();
        return windows.FirstOrDefault(w => Text.Normalized(w.AppName) == wanted)
            ?? windows.FirstOrDefault(w => Text.Normalized(Path.GetFileNameWithoutExtension(w.Exe)) == wanted)
            ?? windows.FirstOrDefault(w => Text.HasPhrase(w.AppName, wanted) || Text.HasPhrase(wanted, w.AppName))
            ?? windows.FirstOrDefault(w => (" " + Text.Normalized(w.Title)).EndsWith(" " + wanted, StringComparison.Ordinal));
    }
}

/// <summary>What went on, for finding faults. Never what is on the screen, said or typed.</summary>
public static class Log
{
    private static readonly Lock Gate = new();
    /// <summary>Everything Tasklark keeps is in here; TASKLARK_HOME names another place.</summary>
    public static string Folder { get; } = Environment.GetEnvironmentVariable("TASKLARK_HOME") is { Length: > 0 } other ? other : StorePackage.Data ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tasklark");

    public static void Write(string area, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                var path = Path.Combine(Folder, "tasklark.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".old", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {area}: {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
