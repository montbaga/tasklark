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
        using var theme = Registry.CurrentUser.CreateSubKey(Theme);
        foreach (var which in new[] { "AppsUseLightTheme", "SystemUsesLightTheme" }) theme.SetValue(which, act == PcAct.Light ? 1 : 0, RegistryValueKind.DWord);
        // Every window looks again at what it is to be like.
        Native.TellAll("ImmersiveColorSet");
        return StepResult.Done;
    }

    /// <summary>Only a built-in screen can be set by Windows.</summary>
    private static StepResult Shine(bool isBy, double amount)
    {
        try
        {
            var wmi = Call(Activator.CreateInstance(Type.GetTypeFromProgID("WbemScripting.SWbemLocator")!)!, "ConnectServer", ".", @"root\wmi")!;
            double now = 50;
            if (isBy) foreach (var screen in Found(wmi, "WmiMonitorBrightness")) now = Convert.ToDouble(screen.GetType().InvokeMember("CurrentBrightness", BindingFlags.GetProperty, null, screen, null));
            var isSet = false;
            foreach (var screen in Found(wmi, "WmiMonitorBrightnessMethods"))
            {
                Call(screen, "WmiSetBrightness", 0, (int)Math.Clamp(isBy ? now + amount : amount, 0, 100));
                isSet = true;
            }
            if (isSet) return StepResult.Done;
        }
        catch (Exception e) when (e is COMException or TargetInvocationException) { }
        return StepResult.Failed("This screen can only be set with its own buttons.");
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
