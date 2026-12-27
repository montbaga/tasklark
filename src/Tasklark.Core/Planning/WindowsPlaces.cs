namespace Tasklark;

/// <summary>Folders and pages of Windows that people open by name, though no app is called so.</summary>
public static class WindowsPlaces
{
    public const string WindowPrefix = "window:";

    private static readonly Dictionary<string, string> Folders = new()
    {
        ["downloads"] = "Downloads", ["documents"] = "Personal", ["pictures"] = "My Pictures", ["music folder"] = "My Music", ["videos"] = "My Video", ["desktop folder"] = "Desktop",
        ["recycle bin"] = "RecycleBinFolder", ["trash"] = "RecycleBinFolder", ["startup"] = "Startup", ["this pc"] = "MyComputerFolder", ["my computer"] = "MyComputerFolder", ["this computer"] = "MyComputerFolder", ["computer"] = "MyComputerFolder", ["pc"] = "MyComputerFolder", ["home folder"] = "Profile",
    };

    /// <summary>Names of a page of the settings, its address, and whether that page turns on or off what the name says.</summary>
    private static readonly (string[] Names, string Page, bool HasSwitch)[] Pages =
    [
        (["bluetooth", "bluetooth and devices"], "bluetooth", true), (["wifi", "wi fi", "wireless", "wlan"], "network-wifi", true), (["airplane mode", "flight mode", "aeroplane mode"], "network-airplanemode", true),
        (["mobile hotspot", "hotspot"], "network-mobilehotspot", true), (["night light"], "nightlight", true), (["do not disturb", "focus assist"], "quiethours", true), (["notifications", "notification"], "notifications", true),
        (["battery saver", "energy saver", "battery"], "batterysaver", true), (["location", "location services"], "privacy-location", true), (["clipboard history", "clipboard"], "clipboard", true),
        (["game mode"], "gaming-gamemode", true), (["storage sense", "storage"], "storagesense", true), (["remote desktop"], "remotedesktop", true), (["mouse keys"], "easeofaccess-mousekeys", true),
        (["magnifier"], "easeofaccess-magnifier", true), (["live captions", "captions"], "easeofaccess-closedcaptioning", true), (["color filters", "colour filters"], "easeofaccess-colorfilter", true),
        (["display", "screen", "resolution", "brightness"], "display", false), (["sound", "audio", "volume"], "sound", false), (["network", "internet"], "network", false), (["vpn"], "network-vpn", false),
        (["background", "wallpaper"], "personalization-background", false), (["dark mode", "light mode"], "colors", true), (["colors", "colours", "accent color", "accent colour"], "colors", false), (["themes", "theme"], "themes", false), (["lock screen"], "lockscreen", false),
        (["taskbar"], "taskbar", false), (["start menu"], "personalization-start", false), (["installed apps", "apps", "apps and features"], "appsfeatures", false), (["default apps"], "defaultapps", false),
        (["startup apps"], "startupapps", false), (["date and time", "time", "clock and time zone", "time zone"], "dateandtime", false), (["language", "languages", "region"], "regionlanguage", false),
        (["keyboard", "typing"], "typing", false), (["mouse"], "mousetouchpad", false), (["touchpad"], "devices-touchpad", false), (["printers", "printer", "printers and scanners"], "printers", false),
        (["power", "power and battery", "sleep"], "powersleep", false), (["update", "updates", "windows update"], "windowsupdate", false), (["account", "accounts", "my account"], "yourinfo", false),
        (["sign in", "sign in options"], "signinoptions", false), (["microphone"], "privacy-microphone", false), (["camera"], "privacy-webcam", false), (["privacy"], "privacy", false), (["accessibility"], "easeofaccess", false),
        (["about", "system info", "about this pc"], "about", false), (["multitasking"], "multitasking", false), (["troubleshoot"], "troubleshoot", false), (["recovery"], "recovery", false),
    ];

    /// <summary>"Downloads", "the documents folder", "bluetooth settings".</summary>
    public static AppRef? Find(string name)
    {
        var words = Text.Words(name);
        while (words.Count > 1 && words[0] is "the" or "my" or "windows") words.RemoveAt(0);
        var said = string.Join(' ', words);
        if (FileWords.Drive(said) is { } drive) return new AppRef($"Drive {drive[0]}", drive);
        if (words.Count > 1 && words[^1] is "settings" or "setting" or "preferences") return Page(string.Join(' ', words[..^1]), false);
        if (words.Count > 2 && words[0] is "settings" && words[1] is "for") return Page(string.Join(' ', words[2..]), false);
        var folder = Folders.TryGetValue(said, out var id) ? id : words.Count > 1 && words[^1] == "folder" && Folders.TryGetValue(string.Join(' ', words[..^1]), out id) ? id : null;
        return folder is null ? null : new AppRef(char.ToUpperInvariant(said[0]) + said[1..], "shell:" + folder);
    }

    public static AppRef? PageWithSwitch(string name) => Page(Text.Normalized(name), true);

    /// <summary>"Bluetooth", "the wifi", "wireless": the radio that Windows switches by itself. Null for others.</summary>
    public static string? RadioOf(string name) => Text.Normalized(System.Text.RegularExpressions.Regex.Replace(name, "^(?:the|my) ", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) switch
    {
        "bluetooth" => "Bluetooth",
        "wifi" or "wi fi" or "wireless" or "wlan" or "wireless network" or "wifi network" => "Wi-Fi",
        _ => null,
    };

    private static readonly System.Text.RegularExpressions.Regex Toggle = new(
        $@"^(?:the |my )?(?<what>{string.Join('|', Pages.Where(p => p.HasSwitch).SelectMany(p => p.Names).Concat(["wi-fi", "wifi"]).OrderByDescending(n => n.Length).Select(System.Text.RegularExpressions.Regex.Escape))}) (?<on>on|off)$"
        + "|^(?:go into|enter|switch to|put it in|put the pc in) (?<what>airplane mode|flight mode|aeroplane mode)$|^(?<off>leave|exit|get out of|turn off) (?<what>airplane mode|flight mode|aeroplane mode)$"
        + "|^(?<on>start|stop) (?:the )?(?<what>night light|hotspot|mobile hotspot|do not disturb|focus assist|battery saver|energy saver)$"
        + "|^(?<off>disconnect)(?: from)? (?:the |my )?(?<what>bluetooth|wi-fi|wifi)$",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>"Bluetooth off", "night light on", "go into airplane mode": Windows switches in fewer words than "turn on".</summary>
    public static SwitchTo? Toggled(string said)
    {
        if (Toggle.Match(said.Trim()) is not { Success: true } match) return null;
        var on = match.Groups["off"].Success ? false : match.Groups["on"].Success ? match.Groups["on"].Value.ToLowerInvariant() is "on" or "start" : true;
        return new(match.Groups["what"].Value, on);
    }

    private static AppRef? Page(string name, bool withSwitch)
    {
        foreach (var (names, page, hasSwitch) in Pages)
            if (names.Contains(name) && (hasSwitch || !withSwitch)) return new AppRef("Settings", "ms-settings:" + page);
        return null;
    }
}
