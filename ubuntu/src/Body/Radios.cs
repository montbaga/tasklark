using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>Bluetooth and Wi-Fi, switched the way the menu at the top right does it: no settings window, no switch to find.</summary>
public static class Radios
{
    private const string Nm = "org.freedesktop.NetworkManager", NmPath = "/org/freedesktop/NetworkManager";
    private const string Kill = "org.gnome.SettingsDaemon.Rfkill", KillPath = "/org/gnome/SettingsDaemon/Rfkill";
    private const uint IsWifi = 2;

    public static bool Has(string kind) => IsOn(kind) is not null;

    /// <summary>Null when this PC has none.</summary>
    private static bool? IsOn(string kind)
    {
        if (kind != "Bluetooth")
        {
            if (Bus.System.Find(Nm, NmPath, Nm, "WirelessEnabled") is not { Type: VariantValueType.Bool } wifi) return null;
            try
            {
                var devices = Bus.System.Ask(Nm, NmPath, Nm, "GetAllDevices", (m, _) => m.GetBodyReader().ReadArrayOfObjectPath());
                return devices.Any(d => Bus.System.Find(Nm, d.ToString(), Nm + ".Device", "DeviceType") is { Type: VariantValueType.UInt32 } type && type.GetUInt32() == IsWifi) ? wifi.GetBool() : null;
            }
            catch (BusException) { return null; }
        }
        if (Bus.Session.Find(Kill, KillPath, Kill, "BluetoothHasAirplaneMode") is not { Type: VariantValueType.Bool } has || !has.GetBool()) return null;
        return Bus.Session.Find(Kill, KillPath, Kill, "BluetoothAirplaneMode") is { Type: VariantValueType.Bool } off && !off.GetBool();
    }

    public static StepResult Set(string kind, bool on)
    {
        var word = on ? "on" : "off";
        if (IsOn(kind) is not { } now) return StepResult.Failed($"This PC has no {kind}.");
        if (now == on) return StepResult.Told($"{kind} is already {word}.");
        try
        {
            if (kind != "Bluetooth") Bus.System.Set(Nm, NmPath, Nm, "WirelessEnabled", VariantValue.Bool(on), 8000);
            else Bus.Session.Set(Kill, KillPath, Kill, "BluetoothAirplaneMode", VariantValue.Bool(!on), 8000);
            // It takes a moment. Airplane mode, or a switch on the PC itself, may hold it back.
            for (var i = 0; i < 25; i++, Thread.Sleep(120)) if (IsOn(kind) == on) return StepResult.Told($"{kind} is {word}.");
        }
        catch (BusException e) { Log.Write("radio", e.Message); }
        return StepResult.Failed($"Ubuntu did not turn {kind} {word}. Airplane mode may be on.");
    }
}
