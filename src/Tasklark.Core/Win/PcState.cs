using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Tasklark.Win;

/// <summary>The brightness, the dark mode and the battery of this PC.</summary>
public static class PcState
{
    private const string Theme = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static StepResult Do(PcAct act, double amount)
    {
        if (act is PcAct.Brightness or PcAct.Brighter) return Shine(act == PcAct.Brighter, amount);
        // What the one from the Store writes there reaches nobody, and the Store wants the person to choose it in Settings.
        if (StorePackage.IsHere)
        {
            using var page = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:colors") { UseShellExecute = true });
            return StepResult.Told($"Windows wants you to do that yourself: under \u201CChoose your mode\u201D, take {(act == PcAct.Light ? "Light" : "Dark")}.");
        }
        using var theme = Registry.CurrentUser.CreateSubKey(Theme);
        foreach (var which in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }) theme.SetValue(which, act == PcAct.Light ? 1 : 0, RegistryValueKind.DWord);
        // Every window looks again at what it is to be like.
        Native.TellAll("ImmersiveColorSet");
        return StepResult.Told(act == PcAct.Light ? "Light mode is on." : "Dark mode is on.");
    }

    /// <summary>Only a built-in screen can be set by Windows.</summary>
    private static StepResult Shine(bool isBy, double amount)
    {
        try
        {
            var wmi = Call(Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!)!, "ConnectServer", ".", @"root\wmi")!;
            double now = 50;
            if (isBy) foreach (var screen in Found(wmi, "WmiMonitorBrightness")) now = Convert.ToDouble(screen.GetType().InvokeMember("CurrentBrightness", BindingFlags.GetProperty, null, screen, null));
            var level = (int)Math.Clamp(isBy ? now + amount : amount, 0, 100);
            var isSet = false;
            foreach (var screen in Found(wmi, "WmiMonitorBrightnessMethods"))
            {
                Call(screen, "WmiSetBrightness", 0, level);
                isSet = true;
            }
            if (isSet) return StepResult.Told($"Brightness {level} %.");
        }
        catch (Exception e) when (e is COMException or TargetInvocationException) { }
        return StepResult.Failed("This screen can only be set with its own buttons.");
    }

    // Shutting down and the like ---------------------------------------------------------------

    [DllImport("powrprof.dll")] private static extern bool SetSuspendState(bool hibernate, bool force, bool wakeupEventsOff);

    /// <summary>Without force: an app with unsaved work can still hold Windows up and ask.</summary>
    public static StepResult Power(PowerAct act)
    {
        switch (act)
        {
            case PowerAct.ShutDown: return Shutdown("/s /t 0");
            case PowerAct.Restart: return Shutdown("/r /t 0");
            case PowerAct.SignOut: return Shutdown("/l");
            case PowerAct.Sleep: return SetSuspendState(false, false, false) ? StepResult.Done : StepResult.Failed("Windows did not go to sleep.");
            default:
                // SC_MONITORPOWER, 2: off. A touch of the mouse or a key turns the screen on again.
                Native.PostMessageW(0xFFFF, 0x0112, 0xF170, 2);
                return StepResult.Told("The screen is off. Move the mouse to turn it on.");
        }
    }

    private static StepResult Shutdown(string arguments)
    {
        try
        {
            using var run = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), arguments) { CreateNoWindow = true, UseShellExecute = false });
            return StepResult.Done;
        }
        catch (System.ComponentModel.Win32Exception) { return StepResult.Failed("Windows did not let me do that."); }
    }

    // The recycle bin ------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct BinInfo { public int Size; public long Bytes; public long Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHQueryRecycleBinW(string? root, ref BinInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHEmptyRecycleBinW(nint window, string? root, uint flags);

    /// <summary>Everything in it is gone for good: no question from Windows, no progress window, no sound.</summary>
    public static StepResult EmptyBin()
    {
        var info = new BinInfo { Size = Marshal.SizeOf<BinInfo>() };
        if (SHQueryRecycleBinW(null, ref info) == 0 && info.Items == 0) return StepResult.Told("The recycle bin is already empty.");
        var result = SHEmptyRecycleBinW(0, null, 1 | 2 | 4);
        // E_UNEXPECTED is what an empty bin may answer.
        if (result != 0 && result != unchecked((int)0x8000FFFF)) return StepResult.Failed("Windows did not empty the recycle bin.");
        return StepResult.Told(info.Items > 0 ? $"Emptied the recycle bin: {info.Items} {(info.Items == 1 ? "item" : "items")}, {Size(info.Bytes)}." : "Emptied the recycle bin.");
    }

    private static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    /// <summary>"How much space is left?": what is free on each drive of this PC. Null for other questions.</summary>
    public static string? Storage(string request)
    {
        if (!PcWords.IsAboutStorage(request)) return null;
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).ToList();
        if (drives.Count == 0) return "Windows tells me nothing about its drives.";
        return string.Join(" ", drives.Select(d => $"{d.Name.TrimEnd('\\')} {Size(d.AvailableFreeSpace)} free of {Size(d.TotalSize)}."));
    }

    // Not by `dynamic`: with that the first call works, and each one after it fails.
    private static object? Call(object on, string method, params object[] with) => on.GetType().InvokeMember(method, BindingFlags.InvokeMethod, null, on, with);
    private static IEnumerable<object> Found(object wmi, string what) => ((System.Collections.IEnumerable)Call(wmi, "ExecQuery", $"SELECT * FROM {what} WHERE Active = TRUE")!).Cast<object>();

    /// <summary>"How much battery is left?" Null for everything else.</summary>
    public static string? Answer(string request)
    {
        if (!PcWords.IsAboutBattery(request) || !Native.GetSystemPowerStatus(out var power)) return null;
        // 128 is "there is none", 255 "not known".
        if ((power.BatteryFlag & 128) != 0 || power.BatteryLifePercent > 100) return "This PC runs without a battery.";
        var left = power.BatteryLifeTime > 0 ? $", enough for about {Lasting(TimeSpan.FromSeconds(power.BatteryLifeTime))}" : "";
        return $"The battery is at {power.BatteryLifePercent} %{(power.ACLineStatus == 1 ? power.BatteryLifePercent == 100 ? " and plugged in" : " and charging" : left)}.";
    }

    private static string Lasting(TimeSpan time) => time.TotalMinutes < 90 ? $"{time.TotalMinutes:0} minutes" : $"{(int)time.TotalHours} hours{(time.Minutes >= 5 ? $" {time.Minutes} minutes" : "")}";
}
