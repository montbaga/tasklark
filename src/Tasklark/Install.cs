using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Tasklark.Voice;
using Tasklark.Win;

namespace Tasklark.App;

/// <summary>
/// Where Tasklark lives once it was started: in the person's own programs folder, in the Start menu, on the desktop,
/// in Installed apps, and started with Windows. Nobody has to find the exe in a folder again, and a new zip is an
/// update: its exe puts itself in the place of the old one. Settings, history and models stay where they are.
/// </summary>
public static class Install
{
    private static readonly string? Other = Environment.GetEnvironmentVariable("TASKLARK_INSTALL") is { Length: > 0 } other ? Path.GetFullPath(other) : null;

    /// <summary>TASKLARK_INSTALL names another home, for trying things out. That one keeps to itself: it runs beside the real one, and leaves its shortcuts and its start with Windows alone.</summary>
    public static string Home { get; } = Other ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Tasklark");

    /// <summary>What sets the names of another home apart.</summary>
    public static string Mark { get; } = Other is null ? "" : "." + WakeName.Sound(Other);
    private static readonly string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Tasklark" + Mark;
    public static string Quit { get; } = @"Local\Tasklark.Quit" + Mark;

    private static string Exe => Path.Combine(Home, "Tasklark.exe");
    /// <summary>What Windows starts: the one at home, once there is one.</summary>
    public static string Target => File.Exists(Exe) ? Exe : Environment.ProcessPath!;
    /// <summary>What an AI starts to get Tasklark's tools.</summary>
    public static string ForAgents => StorePackage.Command ?? Environment.ProcessPath!;
    private static string Here => Path.GetFullPath(AppContext.BaseDirectory);

    public static bool IsHome => Same(Here, Home);
    private static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Shortcuts =>
    [
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Tasklark.lnk"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Tasklark.lnk"),
    ];

    /// <summary>How Tasklark-Setup.exe starts the app it unpacked into the temp folder.</summary>
    public const string BySetup = "--setup";
    /// <summary>How the app is started when it took the place of an older one.</summary>
    public const string Updated = "--updated";
    /// <summary>How the older one is started again when that went wrong.</summary>
    public const string NotUpdated = "--not-updated";

    /// <summary>
    /// Started from anywhere else, such as the folder of the zip or the setup: copies itself home and starts from there.
    /// The exit code when this one has nothing more to do, null when it runs here. A build of one's own runs where it is.
    /// </summary>
    public static int? FromElsewhere(string[] args)
    {
#if DEBUG
        return null;
#else
        // Windows put that one where it is, and takes care of it.
        if (StorePackage.IsHere) return null;
        if (IsHome) { Overlay.Tidy(Home); return null; }
        bool isFirst;
        using (var before = Registry.CurrentUser.OpenSubKey(Uninstall)) isFirst = before is null;
        try
        {
            CloseOthers();
            Overlay.Copy(Here, Home);
            Register();
            if (Other is not null) { }
            else if (isFirst)
            {
                foreach (var link in Shortcuts)
                    // Without a shortcut it still runs, and the Start menu finds it by its entry in Installed apps.
                    try { MakeShortcut(link); }
                    catch (Exception e) when (e is COMException or TargetInvocationException or IOException or UnauthorizedAccessException) { Log.Write("install", e.Message); }
                Startup.IsOn = true;
            }
            // The old place is gone with the zip: Windows starts this one now.
            else if (Startup.IsOn) Startup.IsOn = true;
            StartHome(isFirst ? args : [.. args, Updated]);
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or COMException or TargetInvocationException or System.ComponentModel.Win32Exception)
        {
            Log.Write("install", e.ToString());
            // From a folder it still works where it is. The setup's folder is deleted in a moment.
            if (!args.Contains(BySetup)) return null;
            var goesOn = "";
            // The one from before is whole again, and was closed for this.
            if (!isFirst && File.Exists(Exe))
                try
                {
                    StartHome(["--quiet", NotUpdated]);
                    // It asked for this update itself, and says how it went.
                    if (args.Contains("--quiet")) return 1;
                    goesOn = "\n\nThe version you had goes on.";
                }
                catch (System.ComponentModel.Win32Exception f) { Log.Write("install", f.Message); }
            System.Windows.MessageBox.Show($"Tasklark could not be put in {Home}.\n\n{e.Message}{goesOn}", "Tasklark", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return 1;
        }
#endif
    }

    private static void StartHome(IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(Exe) { UseShellExecute = false, WorkingDirectory = Home };
        foreach (var arg in args.Where(a => a != BySetup)) start.ArgumentList.Add(arg);
        using var started = Process.Start(start);
    }

    /// <summary>Asks the Tasklark that runs to end, and ends one that is too old to be asked. The relays of coding agents stay.</summary>
    private static void CloseOthers()
    {
        using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, Quit)) quit.Set();
        var others = Running().ToList();
        var until = Environment.TickCount64 + 5000;
        while (others.Count > 0 && Environment.TickCount64 < until)
        {
            Thread.Sleep(200);
            others.RemoveAll(p => { p.Refresh(); return p.HasExited; });
        }
        foreach (var other in others)
            try { other.Kill(); other.WaitForExit(3000); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    /// <summary>Every other Tasklark.exe that is no relay started with --mcp.</summary>
    private static IEnumerable<Process> Running()
    {
        var me = Environment.ProcessId;
        object? wmi = null;
        try { wmi = Call(Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!)!, "ConnectServer", ".", @"root\cimv2"); }
        catch (Exception e) when (e is COMException or TargetInvocationException) { }
        foreach (var process in Process.GetProcessesByName("Tasklark"))
        {
            if (process.Id == me || (Other is not null && !IsIn(Other, process))) continue;
            var line = "";
            if (wmi is not null)
                try
                {
                    foreach (var found in ((System.Collections.IEnumerable)Call(wmi, "ExecQuery", $"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {process.Id}")!).Cast<object>())
                        line = found.GetType().InvokeMember("CommandLine", BindingFlags.GetProperty, null, found, null) as string ?? "";
                }
                catch (Exception e) when (e is COMException or TargetInvocationException) { }
            if (!line.Contains("--mcp", StringComparison.Ordinal)) yield return process;
        }
    }

    private static bool IsIn(string folder, Process process)
    {
        try { return process.MainModule?.FileName is { } exe && Same(Path.GetDirectoryName(exe)!, folder); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static object? Call(object on, string method, params object[] with) => on.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, on, with);

    /// <summary>In Installed apps, with its size and an Uninstall button.</summary>
    private static void Register()
    {
        using var key = Registry.CurrentUser.CreateSubKey(Uninstall);
        key.SetValue("DisplayName", "Tasklark");
        key.SetValue("DisplayVersion", typeof(Install).Assembly.GetName().Version?.ToString(3) ?? "");
        key.SetValue("Publisher", "Tasklark");
        key.SetValue("DisplayIcon", Exe);
        key.SetValue("InstallLocation", Home);
        key.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
        key.SetValue("URLInfoAbout", "https://github.com/montbaga/tasklark");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) / 1024), RegistryValueKind.DWord);
    }

    /// <summary>Not by `dynamic`: the shell's own object, asked by name.</summary>
    private static void MakeShortcut(string path)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell")!;
        var shell = Activator.CreateInstance(type)!;
        try
        {
            var link = Call(shell, "CreateShortcut", path)!;
            void Set(string name, string value) => link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, [value]);
            Set("TargetPath", Exe);
            Set("WorkingDirectory", Home);
            Set("Description", "Tell your PC what to do");
            Set("IconLocation", Exe + ",0");
            Call(link, "Save");
            Marshal.FinalReleaseComObject(link);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }

    /// <summary>From Installed apps. What was set up goes; settings, history and models go only if the person says so.</summary>
    public static int Remove()
    {
        if (StorePackage.IsHere) return 0;
        CloseOthers();
        if (Other is null)
        {
            foreach (var link in Shortcuts)
                try { File.Delete(link); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            Startup.IsOn = false;
        }
        Registry.CurrentUser.DeleteSubKeyTree(Uninstall, false);
        var data = Log.Folder;
        if (Directory.Exists(data) && !Same(data, Home))
        {
            var size = Directory.EnumerateFiles(data, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            var answer = System.Windows.MessageBox.Show($"Delete your settings, history, AI keys and downloaded models too? They take {size / (double)(1L << 30):0.#} GB.\n\nChoose No to keep them for when you put Tasklark back.", "Tasklark", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No);
            if (answer == System.Windows.MessageBoxResult.Yes)
            {
                var keys = Agents.WindowsKeys.Here();
                foreach (var maker in Agents.AiCatalog.All) keys.Set(maker.Id, null);
                try { Directory.Delete(data, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        // The program itself, once this one has ended.
        if (IsHome)
            using (Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & rd /s /q \"{Home}\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })) { }
        else if (Directory.Exists(Home))
            try { Directory.Delete(Home, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return 0;
    }
}
