using System.Text;
using System.Text.Json;
using Tasklark.Agents;
using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>Keys in a file that only this person can read. For a PC without a keyring, and for tests.</summary>
public sealed class FileKeys(string file) : IKeys
{
    private const UnixFileMode Own = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly Lock _gate = new();

    private Dictionary<string, string> Read()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
    }

    public string? Get(string id) { lock (_gate) return Read().GetValueOrDefault(id); }

    public void Set(string id, string? key)
    {
        lock (_gate)
        {
            var all = Read();
            if (string.IsNullOrEmpty(key) ? !all.Remove(id) : false) return;
            if (!string.IsNullOrEmpty(key)) all[id] = key;
            if (all.Count == 0) { File.Delete(file); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var fresh = file + ".new";
            File.Delete(fresh);
            // Closed to others from its first moment on.
            using (var to = new FileStream(fresh, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = Own })) JsonSerializer.Serialize(to, all);
            File.Move(fresh, file, true);
        }
    }
}

/// <summary>
/// The keys of the person in the keyring of Ubuntu ("Passwords and Keys"), which locks them with their password. Without
/// a keyring they go to a file that only this person can read.
/// </summary>
public sealed class DesktopKeys : IKeys
{
    private const string Service = "org.freedesktop.secrets", Path = "/org/freedesktop/secrets", Face = "org.freedesktop.Secret.Service", Item = "org.freedesktop.Secret.Item", Collection = "org.freedesktop.Secret.Collection", Main = "/org/freedesktop/secrets/aliases/default";
    private readonly string _place;
    private readonly FileKeys _file;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string?> _known = [];
    private string? _session;
    private bool _asked;

    public DesktopKeys(string? place = null, string? file = null)
    {
        // With a data folder of its own, Tasklark has keys of its own too.
        _place = place ?? (Environment.GetEnvironmentVariable("TASKLARK_HOME") is { Length: > 0 } own ? own : "main");
        _file = new(file ?? System.IO.Path.Combine(Log.Folder, "keys.json"));
    }

    public string? Get(string id)
    {
        lock (_gate)
        {
            if (_known.TryGetValue(id, out var known)) return known;
            string? key = null;
            try
            {
                if (Find(id) is { } item && Session() is { } session)
                    key = Bus.Session.Ask(Service, item, Item, "GetSecret", (m, _) =>
                    {
                        var r = m.GetBodyReader();
                        r.AlignStruct();
                        r.ReadObjectPath();
                        r.ReadArrayOfByte();
                        return Encoding.UTF8.GetString(r.ReadArrayOfByte());
                    }, "o", (ref MessageWriter w) => w.WriteObjectPath(session));
            }
            catch (BusException e) { Log.Write("keys", e.Message); }
            key ??= _file.Get(id);
            return _known[id] = key;
        }
    }

    public void Set(string id, string? key)
    {
        lock (_gate)
        {
            _known[id] = string.IsNullOrEmpty(key) ? null : key;
            if (string.IsNullOrEmpty(key))
            {
                try { while (Find(id) is { } item) if (!Finish(Bus.Session.Ask(Service, item, Item, "Delete", (m, _) => m.GetBodyReader().ReadObjectPath().ToString()))) break; }
                catch (BusException e) { Log.Write("keys", e.Message); }
                _file.Set(id, null);
                return;
            }
            if (Keep(id, key)) _file.Set(id, null);
            else _file.Set(id, key);
        }
    }

    private Dictionary<string, string> Marks(string id) => new() { ["app"] = "tasklark", ["place"] = _place, ["ai"] = id };

    private static void Write(ref MessageWriter w, Dictionary<string, string> marks)
    {
        var all = w.WriteDictionaryStart();
        foreach (var (name, value) in marks)
        {
            w.WriteDictionaryEntryStart();
            w.WriteString(name);
            w.WriteString(value);
        }
        w.WriteDictionaryEnd(all);
    }

    /// <summary>"plain": the key goes over the bus of this person, which nobody else can hear.</summary>
    private string? Session()
    {
        if (_session is not null && Bus.Session.Has(Service)) return _session;
        return _session = Bus.Session.Ask(Service, Path, Face, "OpenSession", (m, _) => { var r = m.GetBodyReader(); r.ReadVariantValue(); return r.ReadObjectPath().ToString(); }, "sv",
            (ref MessageWriter w) => { w.WriteString("plain"); w.WriteVariant(VariantValue.String("")); });
    }

    private string? Find(string id)
    {
        var (open, locked) = Bus.Session.Ask(Service, Path, Face, "SearchItems", (m, _) => { var r = m.GetBodyReader(); return (r.ReadArrayOfObjectPath(), r.ReadArrayOfObjectPath()); }, "a{ss}",
            (ref MessageWriter w) => Write(ref w, Marks(id)));
        if (open.Length > 0) return open[0].ToString();
        return locked.Length > 0 && Unlock(locked[0].ToString()) ? locked[0].ToString() : null;
    }

    /// <summary>A PC that signs in without a password has a locked keyring: Ubuntu asks for its password, once.</summary>
    private bool Unlock(string what)
    {
        if (_asked) return false;
        _asked = true;
        return Finish(Bus.Session.Ask(Service, Path, Face, "Unlock", (m, _) => { var r = m.GetBodyReader(); r.ReadArrayOfObjectPath(); return r.ReadObjectPath().ToString(); }, "ao",
            (ref MessageWriter w) => w.WriteArray(new ObjectPath[] { new(what) })));
    }

    private bool Keep(string id, string key)
    {
        try
        {
            if (Session() is not { } session) return false;
            if (Bus.Session.Find(Service, Main, Collection, "Locked") is not { Type: VariantValueType.Bool } locked || locked.GetBool() && !Unlock(Main)) return false;
            return Finish(Bus.Session.Ask(Service, Main, Collection, "CreateItem", (m, _) => { var r = m.GetBodyReader(); r.ReadObjectPath(); return r.ReadObjectPath().ToString(); }, "a{sv}(oayays)b", (ref MessageWriter w) =>
            {
                var all = w.WriteDictionaryStart();
                w.WriteDictionaryEntryStart();
                w.WriteString("org.freedesktop.Secret.Item.Label");
                w.WriteVariant(VariantValue.String($"Tasklark: key for {id}"));
                w.WriteDictionaryEntryStart();
                w.WriteString("org.freedesktop.Secret.Item.Attributes");
                w.WriteVariant(new Dict<string, string>(Marks(id)));
                w.WriteDictionaryEnd(all);
                w.WriteStructureStart();
                w.WriteObjectPath(session);
                w.WriteArray(Array.Empty<byte>());
                w.WriteArray(Encoding.UTF8.GetBytes(key));
                w.WriteString("text/plain; charset=utf8");
                w.WriteBool(true);
            }));
        }
        catch (BusException e) { Log.Write("keys", e.Message); return false; }
    }

    /// <summary>Some answers wait for the person: then this shows Ubuntu's window, and waits for a while.</summary>
    private static bool Finish(string prompt)
    {
        if (prompt == "/") return true;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = Bus.Session.Raw.WatchSignalAsync<bool>(Service, prompt, "org.freedesktop.Secret.Prompt", "Completed", (m, _) => m.GetBodyReader().ReadBool(), (Notification<bool> n) => { if (n.HasValue) done.TrySetResult(!n.Value); }, ObserverFlags.None, false).AsTask().GetAwaiter().GetResult();
        Bus.Session.Tell(Service, prompt, "org.freedesktop.Secret.Prompt", "Prompt", "s", (ref MessageWriter w) => w.WriteString(""));
        return done.Task.Wait(TimeSpan.FromSeconds(45)) && done.Task.Result;
    }
}
