using System.Text.Json;
using System.Text.Json.Serialization;
using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>A window as the desktop knows it. `Box` is what a person sees of it, `Full` has its shadow too.</summary>
public sealed record ShellWindow(uint Id, int Pid, string App, string Cls, string Title, [property: JsonPropertyName("box")] int[] BoxOf, [property: JsonPropertyName("full")] int[] FullOf, string Kind, bool X11,
    bool Min, bool Max, bool Front, bool Hidden, bool Above, bool Here, uint Parent, string Path, int Rest)
{
    [JsonIgnore] public Box Box => ToBox(BoxOf);
    [JsonIgnore] public Box Full => ToBox(FullOf);
    internal static Box ToBox(int[] b) => new(b[0], b[1], b[2], b[3]);
}

public sealed record ShellScreen([property: JsonPropertyName("all")] int[] AllOf, [property: JsonPropertyName("free")] int[] FreeOf, double Scale)
{
    [JsonIgnore] public Box All => ShellWindow.ToBox(AllOf);
    /// <summary>Without the bar at the top and the dock.</summary>
    [JsonIgnore] public Box Free => ShellWindow.ToBox(FreeOf);
}

/// <summary>The whole desktop at one moment; the window on top comes first.</summary>
public sealed record ShellView(IReadOnlyList<ShellWindow> Windows, int[] Mouse, IReadOnlyList<ShellScreen> Screens, string Layout, bool TakesText, bool Overview, bool Locked, bool Menu, bool Asks, IReadOnlyList<int[]> Own, string V = "")
{
    public static readonly ShellView Nothing = new([], [0, 0, 0], [], "", false, false, false, false, false, []);
    public bool IsOwn(int x, int y) => Own.Any(o => ShellWindow.ToBox(o).Contains(x, y));
    public ShellWindow? Of(nint id) => Windows.FirstOrDefault(w => w.Id == id);
}

/// <summary>
/// The part of Tasklark that lives in the desktop itself. On Ubuntu only the desktop knows where windows are, and only
/// it may press keys and move the mouse in them.
/// </summary>
public sealed class GnomeShell
{
    public const string Name = "io.github.montbaga.Tasklark.Shell", Path = "/io/github/montbaga/Tasklark/Shell", Extension = "tasklark@montbaga.github.io";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static GnomeShell Here { get; } = new();

    /// <summary>"key", "took", "escape", "panel" … and what goes with it.</summary>
    public event Action<string, string>? Happened;
    /// <summary>The desktop part came or went.</summary>
    public event Action<bool>? Changed;

    private bool _listens;
    private long _asked;
    private bool _isThere;

    /// <summary>Looked up at most every second.</summary>
    public bool IsThere
    {
        get
        {
            if (Environment.TickCount64 - _asked > 1000 || !_isThere) (_isThere, _asked) = (Bus.Session.Has(Name), Environment.TickCount64);
            return _isThere;
        }
    }

    /// <summary>Hears what is pressed and clicked there. Called again after the desktop part came back.</summary>
    public void Listen()
    {
        if (!_listens)
        {
            _listens = true;
            _ = Bus.Session.Raw.WatchSignalAsync<(string, string)>(null!, Path, Name, "Happened", (m, _) => { var r = m.GetBodyReader(); return (r.ReadString(), r.ReadString()); },
                (Notification<(string What, string Value)> n) => { if (n.HasValue) Happened?.Invoke(n.Value.What, n.Value.Value); }, ObserverFlags.None, false).AsTask();
            _ = Bus.Session.Raw.WatchSignalAsync<(string, string)>("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameOwnerChanged", (m, _) => { var r = m.GetBodyReader(); var name = r.ReadString(); r.ReadString(); return (name, r.ReadString()); },
                (Notification<(string Name, string Owner)> n) => { if (n.HasValue && n.Value.Name == Name) { _asked = 0; Changed?.Invoke(n.Value.Owner.Length > 0); } }, ObserverFlags.None, false).AsTask();
        }
    }

    private static T Ask<T>(string method, MessageValueReader<T> read, string? signature = null, Bus.Fill? fill = null, int ms = 3000) => Bus.Session.Ask(Name, Path, Name, method, read, signature, fill, ms);
    private static bool Yes(string method, string? signature = null, Bus.Fill? fill = null, int ms = 3000) => Ask(method, (m, _) => m.GetBodyReader().ReadBool(), signature, fill, ms);
    private static void Tell(string method, string? signature = null, Bus.Fill? fill = null, int ms = 3000) => Bus.Session.Tell(Name, Path, Name, method, signature, fill, ms);

    /// <summary>What is on the screen now; `Nothing` when the desktop part is not there.</summary>
    public ShellView Look()
    {
        try { return JsonSerializer.Deserialize<ShellView>(Ask("Look", (m, _) => m.GetBodyReader().ReadString()), Json) ?? ShellView.Nothing; }
        catch (BusException) { return ShellView.Nothing; }
    }

    public bool Activate(nint window) => Try(() => Yes("Activate", "t", (ref MessageWriter w) => w.WriteUInt64((ulong)window)));
    /// <summary>Starts an app as a click in the app grid does, or opens addresses with it; without an app, with the one that is meant for them.</summary>
    public bool Open(string app, IReadOnlyList<string> uris) => Try(() => Yes("Open", "sas", (ref MessageWriter w) => { w.WriteString(app); w.WriteArray(uris.ToArray()); }, 8000));
    public bool Close(nint window) => Try(() => Yes("Close", "t", (ref MessageWriter w) => w.WriteUInt64((ulong)window)));
    public bool Place(nint window, string how, Box to = default) => Try(() => Yes("Place", "tsiiii", (ref MessageWriter w) => { w.WriteUInt64((ulong)window); w.WriteString(how); w.WriteInt32(to.X); w.WriteInt32(to.Y); w.WriteInt32(to.Width); w.WriteInt32(to.Height); }));

    /// <summary>All at once, as in Ctrl and T.</summary>
    public bool Keys(IReadOnlyList<uint> codes) => Try(() => { Tell("Keys", "au", (ref MessageWriter w) => w.WriteArray(codes.ToArray())); return true; });
    /// <summary>Held down until it is let go, for a click with Ctrl.</summary>
    public bool Hold(uint code, bool down) => Try(() => { Tell("Hold", "ub", (ref MessageWriter w) => { w.WriteUInt32(code); w.WriteBool(down); }); return true; });
    /// <summary>One after the other, each with what is held for it.</summary>
    public bool Write(IReadOnlyList<uint> keys) => Try(() => { Tell("Write", "au", (ref MessageWriter w) => w.WriteArray(keys.ToArray()), 5000 + keys.Count * 10); return true; });
    /// <summary>False when the field in front takes no text that way.</summary>
    public bool Say(string text) => Try(() => Yes("Say", "s", (ref MessageWriter w) => w.WriteString(text)));
    public bool Mouse(string what, double x = 0, double y = 0) => Try(() => { Tell("Mouse", "sdd", (ref MessageWriter w) => { w.WriteString(what); w.WriteDouble(x); w.WriteDouble(y); }); return true; });
    public string Copied() { try { return Ask("Copied", (m, _) => m.GetBodyReader().ReadString()); } catch (BusException) { return ""; } }
    public bool Copy(string text) => Try(() => { Tell("Copy", "s", (ref MessageWriter w) => w.WriteString(text)); return true; });
    public void Aside(bool on) => Try(() => { Tell("Aside", "b", (ref MessageWriter w) => w.WriteBool(on)); return true; });
    public void Watch(bool on) => Try(() => { Tell("Watch", "b", (ref MessageWriter w) => w.WriteBool(on)); return true; });
    public void Rings(string all, uint ms) => Try(() => { Tell("Rings", "su", (ref MessageWriter w) => { w.WriteString(all); w.WriteUInt32(ms); }); return true; });
    /// <summary>Off until somebody touches the mouse or a key.</summary>
    public bool ScreenOff() => Try(() => Yes("ScreenOff"));
    /// <summary>How loud it hears the person now. Nobody waits for the answer.</summary>
    public void Level(double level) { if (IsThere) _ = Bus.Session.TellAsync(Name, Path, Name, "Level", "d", (ref MessageWriter w) => w.WriteDouble(level)).ContinueWith(t => _ = t.Exception, TaskScheduler.Default); }
    /// <summary>What the bird and the panel show.</summary>
    public bool Show(string state) => Try(() => { Tell("Show", "s", (ref MessageWriter w) => w.WriteString(state)); return true; });
    /// <summary>The shortcuts that somebody else has already.</summary>
    public string[] Grab(IReadOnlyList<string> shortcuts) { try { return Ask("Grab", (m, _) => m.GetBodyReader().ReadArrayOfString(), "as", (ref MessageWriter w) => w.WriteArray(shortcuts.ToArray())); } catch (BusException) { return []; } }

    /// <summary>What the window shows, as a PNG; also when others lie over it. Null when it can't be had.</summary>
    public byte[]? Shot(nint window)
    {
        // In a folder that only this person can enter, and that is only in the memory.
        var file = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Native.Door)!, $"shot-{Guid.NewGuid():N}.png");
        try { return Yes("Shot", "ts", (ref MessageWriter w) => { w.WriteUInt64((ulong)window); w.WriteString(file); }, 5000) ? File.ReadAllBytes(file) : null; }
        catch (Exception e) when (e is BusException or IOException) { Log.Write("shot", e.Message); return null; }
        finally { try { File.Delete(file); } catch (IOException) { } }
    }

    private static bool Try(Func<bool> what)
    {
        try { return what(); }
        catch (BusException e) { Log.Write("shell", e.Message); return false; }
    }
}
