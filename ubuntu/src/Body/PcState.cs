using System.Globalization;
using Tasklark.Body;
using Tmds.DBus.Protocol;

// Under the name that the shared parts of the app have for it.
namespace Tasklark.Win;

/// <summary>The brightness, the dark mode, the battery and the drives of this PC, and turning it off.</summary>
public static class PcState
{
    private const string Login = "org.freedesktop.login1", Manager = "org.freedesktop.login1.Manager", ManagerPath = "/org/freedesktop/login1";
    private const string Session = "org.gnome.SessionManager", SessionPath = "/org/gnome/SessionManager";

    public static StepResult Do(PcAct act, double amount)
    {
        if (act is PcAct.Brightness or PcAct.Brighter) return Shine(act == PcAct.Brighter, amount);
        const string Look = "org.gnome.desktop.interface";
        var isDark = act != PcAct.Light;
        if (!Run.Set(Look, "color-scheme", isDark ? "prefer-dark" : "default")) return StepResult.Failed("Ubuntu did not let me change that.");
        // Older apps go by the name of the theme. Ubuntu's own comes in both.
        foreach (var which in new[] { "gtk-theme", "icon-theme" })
            if (Run.Setting(Look, which) is { } theme && theme.StartsWith("Yaru", StringComparison.Ordinal) && theme.EndsWith("-dark", StringComparison.Ordinal) != isDark)
                Run.Set(Look, which, isDark ? theme + "-dark" : theme[..^5]);
        return StepResult.Told(isDark ? "Dark mode is on." : "Light mode is on.");
    }

    /// <summary>Only a built-in screen can be set by Ubuntu.</summary>
    private static StepResult Shine(bool isBy, double amount)
    {
        const string Lights = "/sys/class/backlight";
        try
        {
            var isSet = 0.0;
            foreach (var light in Directory.Exists(Lights) ? Directory.GetFileSystemEntries(Lights) : [])
            {
                double Number(string name) => double.Parse(File.ReadAllText(Path.Combine(light, name)).Trim(), CultureInfo.InvariantCulture);
                var most = Number("max_brightness");
                if (most <= 0) continue;
                var level = Math.Clamp(isBy ? Math.Round(Number("brightness") / most * 100) + amount : amount, 0, 100);
                // Not quite dark at 0: somebody has to see how to get it back.
                var value = (uint)Math.Max(1, Math.Round(level / 100 * most));
                Bus.System.Tell(Login, "/org/freedesktop/login1/session/auto", "org.freedesktop.login1.Session", "SetBrightness", "ssu",
                    (ref MessageWriter w) => { w.WriteString("backlight"); w.WriteString(Path.GetFileName(light)); w.WriteUInt32(value); });
                isSet = Math.Max(isSet, level + 1);
            }
            if (isSet > 0) return StepResult.Told($"Brightness {isSet - 1:0} %.");
        }
        catch (Exception e) when (e is BusException or IOException or FormatException or UnauthorizedAccessException) { Log.Write("brightness", e.Message); }
        return StepResult.Failed("This screen can only be set with its own buttons.");
    }

    // Turning it off -----------------------------------------------------------------------------

    /// <summary>An app with unsaved work can still hold Ubuntu up: then Ubuntu's own window shows which one.</summary>
    public static StepResult Power(PowerAct act)
    {
        try
        {
            switch (act)
            {
                case PowerAct.ShutDown or PowerAct.Restart when IsHeld():
                    Bus.Session.Tell(Session, SessionPath, Session, act == PowerAct.ShutDown ? "Shutdown" : "Reboot", ms: 120_000);
                    return StepResult.Done;
                case PowerAct.ShutDown or PowerAct.Restart:
                    Bus.System.Tell(Login, ManagerPath, Manager, act == PowerAct.ShutDown ? "PowerOff" : "Reboot", "b", (ref MessageWriter w) => w.WriteBool(true), 20_000);
                    return StepResult.Done;
                case PowerAct.SignOut:
                    // 0: with a window when somebody has unsaved work. 1: without one.
                    Bus.Session.Tell(Session, SessionPath, Session, "Logout", "u", (ref MessageWriter w) => w.WriteUInt32(IsHeld() ? 0u : 1u), 120_000);
                    return StepResult.Done;
                case PowerAct.Sleep:
                    Bus.System.Tell(Login, ManagerPath, Manager, "Suspend", "b", (ref MessageWriter w) => w.WriteBool(true), 20_000);
                    return StepResult.Done;
                default:
                    return GnomeShell.Here.ScreenOff() ? StepResult.Told("The screen is off. Move the mouse to turn it on.") : StepResult.Failed("Ubuntu did not turn the screen off.");
            }
        }
        catch (BusException e)
        {
            Log.Write("power", e.Message);
            return StepResult.Failed(act == PowerAct.Sleep ? "Ubuntu did not go to sleep." : "Ubuntu did not let me do that.");
        }
    }

    /// <summary>Whether an app asked not to be ended now.</summary>
    private static bool IsHeld()
    {
        try { return Bus.Session.Ask(Session, SessionPath, Session, "IsInhibited", (m, _) => m.GetBodyReader().ReadBool(), "u", (ref MessageWriter w) => w.WriteUInt32(1)); }
        catch (BusException) { return true; }
    }

    // What is asked ------------------------------------------------------------------------------

    private static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB" : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0} MB" : $"{Math.Max(1, bytes / 1024)} KB";

    /// <summary>"How much space is left?": what is free on this PC and on what is plugged in. Null for other questions.</summary>
    public static string? Storage(string request)
    {
        if (!PcWords.IsAboutStorage(request)) return null;
        List<string> said = [];
        HashSet<long> seen = [];
        foreach (var drive in DriveInfo.GetDrives().OrderBy(d => d.Name.Length))
        {
            var name = drive.Name;
            var isPlugged = name.StartsWith("/media/", StringComparison.Ordinal) || name.StartsWith("/run/media/", StringComparison.Ordinal) || name.StartsWith("/mnt/", StringComparison.Ordinal);
            if (name != "/" && name != "/home" && !isPlugged) continue;
            try
            {
                // Under /mnt there is also what is no drive at all. Two names for one drive say the same.
                if (drive.DriveType == DriveType.Ram || drive.DriveFormat is "overlay" or "overlayfs" or "tmpfs" or "squashfs" || !drive.IsReady || drive.TotalSize == 0 || !seen.Add(HashCode.Combine(drive.TotalSize, drive.TotalFreeSpace))) continue;
                said.Add($"{(name == "/" ? "This PC" : name == "/home" ? "Your files" : Path.GetFileName(name.TrimEnd('/')))}: {Size(drive.AvailableFreeSpace)} free of {Size(drive.TotalSize)}.");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return said.Count == 0 ? "Ubuntu tells me nothing about its drives." : string.Join(" ", said);
    }

    /// <summary>"How much battery is left?" Null for everything else.</summary>
    public static string? Answer(string request)
    {
        if (!PcWords.IsAboutBattery(request)) return null;
        Dictionary<string, VariantValue> power;
        try { power = Bus.System.All("org.freedesktop.UPower", "/org/freedesktop/UPower/devices/DisplayDevice", "org.freedesktop.UPower.Device"); }
        catch (BusException) { return null; }
        if (!power.TryGetValue("IsPresent", out var there) || !there.GetBool()) return "This PC runs without a battery.";
        var percent = (int)Math.Round(power["Percentage"].GetDouble());
        // 1 charging, 4 full, 5 waits to be charged: all of them with the cable in.
        var isPlugged = power["State"].GetUInt32() is 1 or 4 or 5;
        var left = power.TryGetValue("TimeToEmpty", out var time) && time.GetInt64() > 0 ? $", enough for about {Lasting(TimeSpan.FromSeconds(time.GetInt64()))}" : "";
        return $"The battery is at {percent} %{(isPlugged ? percent >= 100 ? " and plugged in" : power["State"].GetUInt32() == 1 ? " and charging" : " and plugged in" : left)}.";
    }

    private static string Lasting(TimeSpan time) => time.TotalMinutes < 90 ? $"{time.TotalMinutes:0} minutes" : $"{(int)time.TotalHours} hours{(time.Minutes >= 5 ? $" {time.Minutes} minutes" : "")}";
}
