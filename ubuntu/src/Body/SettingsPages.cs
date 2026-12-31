namespace Tasklark.Body;

/// <summary>The pages of Ubuntu's own settings, by the names that the shared parts have for them.</summary>
public static class SettingsPages
{
    private static readonly Dictionary<string, string> Pages = new()
    {
        ["bluetooth"] = "bluetooth", ["network-wifi"] = "wifi", ["network-airplanemode"] = "wifi", ["network-mobilehotspot"] = "wifi", ["nightlight"] = "display", ["quiethours"] = "notifications", ["notifications"] = "notifications",
        ["batterysaver"] = "power", ["privacy-location"] = "privacy location", ["storagesense"] = "info-overview", ["remotedesktop"] = "system remote-desktop", ["easeofaccess-mousekeys"] = "universal-access", ["easeofaccess-magnifier"] = "universal-access",
        ["easeofaccess-closedcaptioning"] = "universal-access", ["easeofaccess-colorfilter"] = "universal-access", ["display"] = "display", ["sound"] = "sound", ["network"] = "network", ["network-vpn"] = "network", ["personalization-background"] = "background",
        ["colors"] = "background", ["themes"] = "background", ["lockscreen"] = "privacy screen", ["taskbar"] = "ubuntu", ["personalization-start"] = "search", ["appsfeatures"] = "applications", ["defaultapps"] = "applications", ["startupapps"] = "applications",
        ["dateandtime"] = "system datetime", ["regionlanguage"] = "system region", ["typing"] = "keyboard", ["mousetouchpad"] = "mouse", ["devices-touchpad"] = "mouse", ["printers"] = "printers", ["powersleep"] = "power", ["yourinfo"] = "system users",
        ["signinoptions"] = "system users", ["privacy-microphone"] = "privacy microphone", ["privacy-webcam"] = "privacy camera", ["privacy"] = "privacy", ["easeofaccess"] = "universal-access", ["about"] = "system about", ["multitasking"] = "multitasking",
    };

    public static bool Open(string page)
    {
        // Software comes and goes with a program of its own.
        if (page == "windowsupdate") return AppCatalog.Apps.FirstOrDefault(a => a.Id is "update-manager.desktop" or "snap-store_snap-store.desktop" or "org.gnome.Software.desktop") is { } updater ? GnomeShell.Here.Open(updater.Id, []) : Open("about");
        var arguments = Pages.TryGetValue(page, out var known) ? known.Split(' ') : [];
        // Told to the settings that run already, or started with it.
        try
        {
            Bus.Session.Tell("org.gnome.Settings", "/org/gnome/Settings", "org.freedesktop.Application", arguments.Length == 0 ? "Activate" : "ActivateAction", arguments.Length == 0 ? "a{sv}" : "sava{sv}", (ref Tmds.DBus.Protocol.MessageWriter w) =>
            {
                if (arguments.Length > 0)
                {
                    w.WriteString("launch-panel");
                    var all = w.WriteArrayStart(Tmds.DBus.Protocol.DBusType.Variant);
                    w.WriteVariant(Tmds.DBus.Protocol.VariantValue.Struct(Tmds.DBus.Protocol.VariantValue.String(arguments[0]), Tmds.DBus.Protocol.VariantValue.ArrayOfVariant(arguments.Skip(1).Select(a => Tmds.DBus.Protocol.VariantValue.String(a)).ToArray())));
                    w.WriteArrayEnd(all);
                }
                w.WriteDictionary(new Dictionary<string, Tmds.DBus.Protocol.VariantValue>());
            }, 10_000);
            return true;
        }
        catch (BusException e) { Win.Log.Write("settings", e.Message); return false; }
    }
}
