using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>The desktop, or a part of it, did not answer as it should.</summary>
public sealed class BusException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Asks the parts of the desktop for things. They all speak D-Bus, each on one of a few buses.</summary>
public sealed class Bus(Func<string?> address)
{
    public delegate void Fill(ref MessageWriter writer);

    public static Bus Session { get; } = new(() => DBusAddress.Session);
    public static Bus System { get; } = new(() => DBusAddress.System);
    /// <summary>Where apps say what their windows show, for screen readers and for Taski.</summary>
    public static Bus Apps { get; } = new(() => Session.Ask("org.a11y.Bus", "/org/a11y/bus", "org.a11y.Bus", "GetAddress", (m, _) => m.GetBodyReader().ReadString()));

    private readonly Lock _gate = new();
    private DBusConnection? _connection;

    /// <summary>A lost connection is made again with the next question.</summary>
    private DBusConnection Connection()
    {
        lock (_gate)
        {
            if (_connection is not null) return _connection;
            if (address() is not { Length: > 0 } at) throw new BusException("There is no such bus here.");
            var made = new DBusConnection(at);
            try { if (!made.ConnectAsync().AsTask().Wait(4000)) throw new BusException("The bus did not answer."); }
            catch (AggregateException e) { made.Dispose(); throw new BusException("The bus did not let me in.", e.InnerException); }
            _ = made.DisconnectedAsync().ContinueWith(_ => { lock (_gate) if (ReferenceEquals(_connection, made)) _connection = null; }, TaskScheduler.Default);
            return _connection = made;
        }
    }

    /// <summary>For those who offer something on the bus themselves.</summary>
    public DBusConnection Raw => Connection();

    public async Task<T> AskAsync<T>(string to, string path, string face, string method, MessageValueReader<T> read, string? signature = null, Fill? fill = null, int ms = 4000)
    {
        try { return await Send(to, path, face, method, signature, fill, message => Connection().CallMethodAsync(message, read)).WaitAsync(TimeSpan.FromMilliseconds(ms)).ConfigureAwait(false); }
        catch (Exception e) when (IsTrouble(e)) { throw new BusException($"{face}.{method}: {e.Message}", e); }
    }

    public async Task TellAsync(string to, string path, string face, string method, string? signature = null, Fill? fill = null, int ms = 4000)
    {
        try { await Send(to, path, face, method, signature, fill, message => Connection().CallMethodAsync(message)).WaitAsync(TimeSpan.FromMilliseconds(ms)).ConfigureAwait(false); }
        catch (Exception e) when (IsTrouble(e)) { throw new BusException($"{face}.{method}: {e.Message}", e); }
    }

    private T Send<T>(string to, string path, string face, string method, string? signature, Fill? fill, Func<MessageBuffer, T> send)
    {
        var writer = Connection().GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(to, path, face, method, signature);
            fill?.Invoke(ref writer);
            return send(writer.CreateMessage());
        }
        finally { writer.Dispose(); }
    }

    private static bool IsTrouble(Exception e) => e is DBusMessageException or DBusConnectionException or TimeoutException or IOException or ObjectDisposedException or InvalidOperationException or DBusReadException;

    public T Ask<T>(string to, string path, string face, string method, MessageValueReader<T> read, string? signature = null, Fill? fill = null, int ms = 4000) =>
        AskAsync(to, path, face, method, read, signature, fill, ms).GetAwaiter().GetResult();

    public void Tell(string to, string path, string face, string method, string? signature = null, Fill? fill = null, int ms = 4000) =>
        TellAsync(to, path, face, method, signature, fill, ms).GetAwaiter().GetResult();

    private const string Properties = "org.freedesktop.DBus.Properties";

    public Task<VariantValue> GetAsync(string to, string path, string face, string name, int ms = 4000) =>
        AskAsync(to, path, Properties, "Get", (m, _) => m.GetBodyReader().ReadVariantValue(), "ss", (ref MessageWriter w) => { w.WriteString(face); w.WriteString(name); }, ms);

    public VariantValue Get(string to, string path, string face, string name, int ms = 4000) => GetAsync(to, path, face, name, ms).GetAwaiter().GetResult();

    /// <summary>Null when there is no such thing, or nobody who has it.</summary>
    public VariantValue? Find(string to, string path, string face, string name, int ms = 2000)
    {
        try { return Get(to, path, face, name, ms); }
        catch (BusException) { return null; }
    }

    public Dictionary<string, VariantValue> All(string to, string path, string face, int ms = 4000) =>
        Ask(to, path, Properties, "GetAll", (m, _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), "s", (ref MessageWriter w) => w.WriteString(face), ms);

    public void Set(string to, string path, string face, string name, VariantValue value, int ms = 4000) =>
        Tell(to, path, Properties, "Set", "ssv", (ref MessageWriter w) => { w.WriteString(face); w.WriteString(name); w.WriteVariant(value); }, ms);

    public bool Has(string name)
    {
        try { return Ask("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "NameHasOwner", (m, _) => m.GetBodyReader().ReadBool(), "s", (ref MessageWriter w) => w.WriteString(name)); }
        catch (BusException) { return false; }
    }

    public string[] Names()
    {
        try { return Connection().ListServicesAsync().WaitAsync(TimeSpan.FromSeconds(3)).GetAwaiter().GetResult(); }
        catch (Exception e) when (IsTrouble(e) || e is BusException) { return []; }
    }
}
