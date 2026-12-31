using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>What the menu at the top right and the settings switch, done the way they do it: no window opens, and no switch has to be found.</summary>
public static class Switches
{
    private const string Nm = "org.freedesktop.NetworkManager", NmPath = "/org/freedesktop/NetworkManager";
    private const string Kill = "org.gnome.SettingsDaemon.Rfkill", KillPath = "/org/gnome/SettingsDaemon/Rfkill";
    private const string Profiles = "org.freedesktop.UPower.PowerProfiles", ProfilesPath = "/org/freedesktop/UPower/PowerProfiles";
    private const uint IsWifi = 2;

    /// <summary>Those that are a setting of the desktop. "Do not disturb" is on when the other one is off.</summary>
    private static readonly Dictionary<string, (string Schema, string Key, bool WhenOn)> Settings = new()
    {
        ["Night Light"] = ("org.gnome.settings-daemon.plugins.color", "night-light-enabled", true),
        ["Do Not Disturb"] = ("org.gnome.desktop.notifications", "show-banners", false),
        ["Notifications"] = ("org.gnome.desktop.notifications", "show-banners", true),
        ["Magnifier"] = ("org.gnome.desktop.a11y.applications", "screen-magnifier-enabled", true),
        ["Mouse Keys"] = ("org.gnome.desktop.a11y.keyboard", "mousekeys-enable", true),
        ["Location"] = ("org.gnome.system.location", "enabled", true),
    };

    public static bool Has(string kind) => IsOn(kind) is not null;

    /// <summary>Null when this PC has none.</summary>
    private static bool? IsOn(string kind)
    {
        if (Settings.TryGetValue(kind, out var its)) return Run.Setting(its.Schema, its.Key) is { } value ? value == "true" == its.WhenOn : null;
        switch (kind)
        {
            case "Bluetooth": return Truth("BluetoothHasAirplaneMode") is true && Truth("BluetoothAirplaneMode") is { } off ? !off : null;
            case "Airplane Mode": return Truth("HasAirplaneMode") is true ? Truth("AirplaneMode") : null;
            case "Power Saver": return Bus.System.Find(Profiles, ProfilesPath, Profiles, "ActiveProfile") is { Type: VariantValueType.String } now ? now.GetString() == "power-saver" : null;
        }
        if (Bus.System.Find(Nm, NmPath, Nm, "WirelessEnabled") is not { Type: VariantValueType.Bool } wifi) return null;
        try
        {
            var devices = Bus.System.Ask(Nm, NmPath, Nm, "GetDevices", (m, _) => m.GetBodyReader().ReadArrayOfObjectPath());
            return devices.Any(d => Bus.System.Find(Nm, d.ToString(), Nm + ".Device", "DeviceType") is { Type: VariantValueType.UInt32 } type && type.GetUInt32() == IsWifi) ? wifi.GetBool() : null;
        }
        catch (BusException) { return null; }

        static bool? Truth(string name) => Bus.Session.Find(Kill, KillPath, Kill, name) is { Type: VariantValueType.Bool } value ? value.GetBool() : null;
    }

    public static StepResult Set(string kind, bool on)
    {
        var word = on ? "on" : "off";
        if (IsOn(kind) is not { } now) return StepResult.Failed($"This PC has no {kind}.");
        if (now == on) return StepResult.Told($"{kind} is already {word}.");
        try
        {
            if (Settings.TryGetValue(kind, out var its)) Run.Set(its.Schema, its.Key, on == its.WhenOn ? "true" : "false");
            else if (kind == "Bluetooth") Bus.Session.Set(Kill, KillPath, Kill, "BluetoothAirplaneMode", VariantValue.Bool(!on), 8000);
            else if (kind == "Airplane Mode") Bus.Session.Set(Kill, KillPath, Kill, "AirplaneMode", VariantValue.Bool(on), 8000);
            else if (kind == "Power Saver") Bus.System.Set(Profiles, ProfilesPath, Profiles, "ActiveProfile", VariantValue.String(on ? "power-saver" : "balanced"), 8000);
            else Bus.System.Set(Nm, NmPath, Nm, "WirelessEnabled", VariantValue.Bool(on), 8000);
            // It takes a moment. Airplane mode, or a switch on the PC itself, may hold a radio back.
            for (var i = 0; i < 25; i++, Thread.Sleep(120)) if (IsOn(kind) == on) return StepResult.Told($"{kind} is {word}.");
        }
        catch (BusException e) { Log.Write("switch", e.Message); }
        return StepResult.Failed($"Ubuntu did not turn {kind} {word}.{(kind is "Bluetooth" or "Wi-Fi" ? " Airplane mode may be on." : "")}");
    }
}
