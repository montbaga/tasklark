using System.Net.Sockets;
using System.Text;
using Tasklark.App.Ui;
using Tasklark.Body;
using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.App;

/// <summary>Where Tasklark is on this PC. The package of Ubuntu puts it there and takes it away again.</summary>
public static class Install
{
    public const string Home = "/usr/lib/tasklark";
    /// <summary>How the app is started when it took the place of an older one.</summary>
    public const string Updated = "--updated";

    public static bool IsHome => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) == Home;
    /// <summary>What an AI starts to get Tasklark's tools, and what Ubuntu starts.</summary>
    public static string ForAgents => IsHome ? "/usr/bin/tasklark" : Environment.ProcessPath!;

    private static string Config => Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } own ? own : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
    internal static string Autostart => Path.Combine(Config, "autostart", "io.github.montbaga.Tasklark.desktop");

    /// <summary>What it made in the person's own folders, before the package is taken away. Settings, history and models stay.</summary>
    public static int Remove()
    {
        Pages.Apply(false);
        Startup.IsOn = false;
        return 0;
    }
}

/// <summary>"Start with Ubuntu", for this person only.</summary>
public static class Startup
{
    public static bool IsOn
    {
        get => File.Exists(Install.Autostart);
        set
        {
            try
            {
                if (!value) { File.Delete(Install.Autostart); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(Install.Autostart)!);
                File.WriteAllText(Install.Autostart, $"[Desktop Entry]\nType=Application\nName=Tasklark\nTryExec={Install.ForAgents}\nExec={Install.ForAgents} --quiet\nIcon=io.github.montbaga.Tasklark\nX-GNOME-Autostart-enabled=true\nNoDisplay=true\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("startup", e.Message); }
        }
    }
}

/// <summary>Where the mouse is and whether a shortcut is still held, which only the desktop knows.</summary>
internal static class Native
{
    public struct Pt { public int X, Y; }

    /// <summary>The keys of ours that are down now. The desktop tells when they go up.</summary>
    internal static readonly HashSet<ushort> Down = [];

    public static bool GetCursorPos(out Pt at)
    {
        var view = GnomeShell.Here.Look();
        at = new() { X = view.Mouse[0], Y = view.Mouse[1] };
        return view != ShellView.Nothing && !view.IsOwn(at.X, at.Y);
    }

    public static int GetAsyncKeyState(ushort key) { lock (Down) return Down.Contains(key) ? 0x8000 : 0; }
}

/// <summary>Shortcuts that work in every app.</summary>
public sealed class HotKeys : IDisposable
{
    private readonly System.Windows.Threading.Dispatcher _ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, (ushort Key, Action Act)> _actions = [];
    private readonly List<string> _taken = [];
    private List<string> _set = [];
    private long _pressed = -10_000;
    private bool _rests;

    /// <summary>While the person presses new keys in the settings, the ones they have must not do their work.</summary>
    internal static void Rest(bool on) => Rests?.Invoke(on);
    private static event Action<bool>? Rests;

    public IReadOnlyCollection<string> Taken => _taken;
    public bool PressedJustNow => Environment.TickCount64 - Interlocked.Read(ref _pressed) < 400;

    public HotKeys()
    {
        GnomeShell.Here.Happened += Hear;
        GnomeShell.Here.Changed += Again;
        Rests += Pause;
    }

    private void Pause(bool on) => _ui.BeginInvoke(() =>
    {
        if (_rests == on) return;
        if (_rests = on) GnomeShell.Here.Grab([]); else Grab();
    });

    private void Hear(string what, string value)
    {
        if (what is not ("key" or "release") || !_actions.TryGetValue(value, out var its)) return;
        lock (Native.Down) { if (what == "key") Native.Down.Add(its.Key); else Native.Down.Remove(its.Key); }
        if (what != "key") return;
        Interlocked.Exchange(ref _pressed, Environment.TickCount64);
        _ui.BeginInvoke(its.Act);
    }

    /// <summary>The part in the desktop was started anew, and knows nothing of them.</summary>
    private void Again(bool isThere) { if (isThere) _ui.BeginInvoke(Grab); }

    public void Set(IReadOnlyList<(string Keys, Action Act)> all)
    {
        if (_set.SequenceEqual(all.Select(a => a.Keys))) return;
        _set = [.. all.Select(a => a.Keys)];
        _actions.Clear();
        foreach (var (text, act) in all)
            if (KeyCombo.Parse(text) is { HasModifiers: true } keys && Accelerator(keys) is { } name) _actions[name] = (keys.VirtualKey, act);
        Grab();
    }

    private void Grab()
    {
        if (_rests) return;
        _taken.Clear();
        foreach (var name in GnomeShell.Here.Grab([.. _actions.Keys]))
            if (_set.FirstOrDefault(s => KeyCombo.Parse(s) is { } keys && Accelerator(keys) == name) is { } text) { _taken.Add(text); Log.Write("keys", $"{text} is taken"); }
    }

    /// <summary>"ctrl+alt+space" as GNOME writes it: "&lt;Control&gt;&lt;Alt&gt;space".</summary>
    internal static string? Accelerator(KeyCombo keys)
    {
        var name = keys.Key switch
        {
            "enter" => "Return", "escape" => "Escape", "tab" => "Tab", "space" => "space", "backspace" => "BackSpace", "delete" => "Delete", "insert" => "Insert", "home" => "Home", "end" => "End",
            "pageup" => "Page_Up", "pagedown" => "Page_Down", "left" => "Left", "up" => "Up", "right" => "Right", "down" => "Down", "printscreen" => "Print", "plus" => "plus", "minus" => "minus", "menu" => "Menu",
            ['f', _, ..] f => f.ToUpperInvariant(), [var one] when char.IsAsciiLetterOrDigit(one) => keys.Key, _ => null,
        };
        return name is null ? null : (keys.Ctrl ? "<Control>" : "") + (keys.Alt ? "<Alt>" : "") + (keys.Shift ? "<Shift>" : "") + (keys.Win ? "<Super>" : "") + name;
    }

    public void Dispose()
    {
        GnomeShell.Here.Happened -= Hear;
        GnomeShell.Here.Changed -= Again;
        Rests -= Pause;
        GnomeShell.Here.Grab([]);
    }
}

/// <summary>The small bird in the bar at the top, and Ubuntu's own notices. The panel draws the first with the rest.</summary>
public sealed class Tray(Host host) : IDisposable
{
    public Host Host => host;
    public void ShowUpdate(string? version) { }
    public void Show(string text) => Notice(text);

    public static void Notice(string text)
    {
        try
        {
            Bus.Session.Ask("org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.Notifications", "Notify", (m, _) => m.GetBodyReader().ReadUInt32(), "susssasa{sv}i", (ref MessageWriter w) =>
            {
                w.WriteString("Tasklark");
                w.WriteUInt32(0);
                w.WriteString("io.github.montbaga.Tasklark");
                w.WriteString("Tasklark");
                w.WriteString(text);
                w.WriteArray(Array.Empty<string>());
                w.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = VariantValue.String("io.github.montbaga.Tasklark") });
                w.WriteInt32(10_000);
            });
        }
        catch (BusException e) { Log.Write("notice", e.Message); }
    }

    public void Dispose() { }
}

/// <summary>Only one Tasklark runs for each person. Whoever starts it again reaches the one that is here.</summary>
public sealed class OnlyOne : IDisposable
{
    private readonly FileStream _held;
    private readonly Socket _door;
    private static string Name(string end) => Win.Native.Door + end;

    /// <summary>What another start wants of this one: "ask", "settings", "stop", "quit" …</summary>
    public event Action<string>? Asked;

    private OnlyOne(FileStream held)
    {
        _held = held;
        File.Delete(Name(".front"));
        _door = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _door.Bind(new UnixDomainSocketEndPoint(Name(".front")));
        _door.Listen(8);
    }

    /// <summary>Null when one runs already.</summary>
    public static OnlyOne? Take()
    {
        try { return new(new FileStream(Name(".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
        catch (IOException) { return null; }
    }

    /// <summary>The old one is on its way out, or this one is too early.</summary>
    public static OnlyOne? Wait(int ms)
    {
        for (var until = Environment.TickCount64 + ms; ; Thread.Sleep(100))
            if (Take() is { } one) return one;
            else if (Environment.TickCount64 > until) return null;
    }

    public void Listen() => Task.Run(async () =>
    {
        while (true)
        {
            try
            {
                using var from = await _door.AcceptAsync();
                using var stop = new CancellationTokenSource(1000);
                var data = new byte[4096];
                var length = await from.ReceiveAsync(data, stop.Token);
                Asked?.Invoke(Encoding.UTF8.GetString(data, 0, length));
            }
            catch (ObjectDisposedException) { return; }
            catch (Exception e) when (e is SocketException or OperationCanceledException) { if (_held.SafeFileHandle.IsClosed) return; }
        }
    });

    public static bool Tell(string what)
    {
        try
        {
            using var to = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            to.Connect(new UnixDomainSocketEndPoint(Name(".front")));
            to.Send(Encoding.UTF8.GetBytes(what));
            return true;
        }
        catch (SocketException) { return false; }
    }

    public void Dispose()
    {
        _held.Dispose();
        _door.Dispose();
        try { File.Delete(Name(".front")); }
        catch (IOException) { }
    }
}

/// <summary>The part of Tasklark in the desktop: whether it runs, and how it gets there.</summary>
public static class DesktopPart
{
    private const string Settings = "org.gnome.shell";

    public static bool IsGnome => (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Contains("GNOME", StringComparison.OrdinalIgnoreCase);
    public static bool IsThere => GnomeShell.Here.IsThere;

    /// <summary>What the person has to do, in words; null when all is well.</summary>
    public static string? Missing =>
        IsThere ? GnomeShell.Here.Look().V is { Length: > 0 } its && its != Version ? "The new version is here. Sign out of Ubuntu and in again, and all of it is." : null
        : !IsGnome ? "Tasklark needs the desktop that Ubuntu comes with (GNOME)."
        : "One more step: sign out of Ubuntu and in again. Then the bird is here.";

    public static string Version => typeof(DesktopPart).Assembly.GetName().Version!.ToString(3);

    /// <summary>Switches it on. A desktop that started before the package came knows it only after the next sign-in.</summary>
    public static async Task<bool> StartAsync()
    {
        if (IsThere) return true;
        if (!IsGnome) return false;
        // Written down first, so that it is on after the next sign-in whatever happens now.
        var on = Run.Setting(Settings, "enabled-extensions") ?? "";
        if (!on.Contains(GnomeShell.Extension, StringComparison.Ordinal))
        {
            var names = System.Text.RegularExpressions.Regex.Matches(on, "'([^']+)'|\"([^\"]+)\"").Select(m => m.Groups[1].Value + m.Groups[2].Value).Append(GnomeShell.Extension);
            Run.Set(Settings, "enabled-extensions", $"[{string.Join(", ", names.Select(n => $"'{n}'"))}]");
        }
        try { Bus.Session.Ask("org.gnome.Shell.Extensions", "/org/gnome/Shell/Extensions", "org.gnome.Shell.Extensions", "EnableExtension", (m, _) => m.GetBodyReader().ReadBool(), "s", (ref MessageWriter w) => w.WriteString(GnomeShell.Extension)); }
        catch (BusException e) { Log.Write("shell", e.Message); }
        for (var i = 0; i < 25 && !IsThere; i++) await Task.Delay(120);
        return IsThere;
    }
}
