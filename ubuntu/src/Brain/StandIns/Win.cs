using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

// The names are those of the Windows sources, which ask for them.
namespace Tasklark.Win;

/// <summary>A small log, and the folder where Tasklark keeps its things: ~/.local/share/tasklark.</summary>
public static class Log
{
    private static readonly Lock Gate = new();

    public static string Folder { get; set; } = Environment.GetEnvironmentVariable("TASKLARK_HOME") is { Length: > 0 } own ? own
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "tasklark");

    /// <summary>What happened, never what somebody typed or what a window showed.</summary>
    public static void Write(string kind, string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                var path = Path.Combine(Folder, "tasklark.log");
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".old", true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{kind}] {text}\n");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>There is no Store here, so all of it is no or nothing.</summary>
public static class StorePackage
{
    public const string StartTask = "TasklarkStart", Alias = "tasklark";
    public static bool IsHere => false;
    public static string? Command => null;
    public static string? Shipped => null;
    public static bool IsOutOfReach(string path) => false;
}

/// <summary>The few questions about processes.</summary>
public static class Native
{
    [StructLayout(LayoutKind.Sequential)] private struct Credentials { public int Process; public uint User, Group; }
    [DllImport("libc", SetLastError = true)] private static extern int getsockopt(int socket, int level, int option, out Credentials value, ref int size);
    [DllImport("libc")] private static extern uint getuid();
    [DllImport("libc", SetLastError = true)] private static extern int kill(int process, int signal);
    private const int Socket = 1, PeerCredentials = 17;

    public static uint User { get; } = getuid();

    /// <summary>The socket for agents, in the folder that only this person can enter.</summary>
    public static string Door
    {
        get
        {
            var folder = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR") is { Length: > 0 } own && Directory.Exists(own) ? Path.Combine(own, "tasklark") : Path.Combine(Log.Folder, "run");
            Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            // With a data folder of its own, Tasklark has a door of its own too.
            var name = Environment.GetEnvironmentVariable("TASKLARK_HOME") is { Length: > 0 } home ? "agents-" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(home)))[..12] : "agents";
            return Path.Combine(folder, name);
        }
    }

    /// <summary>The process at the other end, as the kernel knows it; 0 when it can't be told, or belongs to somebody else.</summary>
    public static uint ClientOf(SafePipeHandle pipe)
    {
        var size = Marshal.SizeOf<Credentials>();
        return getsockopt((int)pipe.DangerousGetHandle(), Socket, PeerCredentials, out var who, ref size) == 0 && who.Process > 0 && who.User == User ? (uint)who.Process : 0;
    }

    /// <summary>The program of a process, without what is added when it was replaced on the disk.</summary>
    public static string ExeOf(uint process)
    {
        try { return new FileInfo($"/proc/{process}/exe").LinkTarget?.Replace(" (deleted)", "") ?? ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    public static uint ParentOf(uint process)
    {
        try
        {
            // "1234 (a name) S 1 ...": the name may hold anything, brackets too.
            var line = File.ReadAllText($"/proc/{process}/stat");
            return uint.Parse(line[(line.LastIndexOf(')') + 2)..].Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or IndexOutOfRangeException) { return 0; }
    }

    private static bool Is(uint process, uint under)
    {
        for (var hops = 0; process > 1 && hops < 32; hops++, process = ParentOf(process)) if (process == under) return true;
        return false;
    }

    /// <summary>Where programs are that the desktop does not know of: installed for this person alone.</summary>
    public static IEnumerable<string> MoreFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var node = Path.Combine(home, ".nvm", "versions", "node");
        IEnumerable<string> versions = [];
        try { if (Directory.Exists(node)) versions = Directory.GetDirectories(node).OrderDescending().Select(d => Path.Combine(d, "bin")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return [Path.Combine(home, ".local", "bin"), Path.Combine(home, "bin"), Path.Combine(home, ".npm-global", "bin"), Path.Combine(home, ".bun", "bin"), .. versions, "/usr/local/bin", "/usr/bin", "/snap/bin"];
    }

    private static readonly List<Process> Ours = [];

    /// <summary>The model runs only as long as Tasklark does.</summary>
    public static void EndWithUs(Process process)
    {
        lock (Ours)
        {
            if (Ours.Count == 0) AppDomain.CurrentDomain.ProcessExit += (_, _) => { lock (Ours) foreach (var one in Ours) Quit(one); };
            Ours.RemoveAll(p => { try { return p.HasExited; } catch (InvalidOperationException) { return true; } });
            Ours.Add(process);
        }
    }

    private static void Quit(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }

    /// <summary>A program with all that it starts: they end together, and it can be told whether another one belongs to them.</summary>
    public sealed class ProcessGroup : IDisposable
    {
        private readonly List<Process> _roots = [];
        private readonly HashSet<uint> _ids = [];

        public bool Add(Process process)
        {
            lock (_roots) { _roots.Add(process); _ids.Add((uint)process.Id); }
            EndWithUs(process);
            return true;
        }

        public bool Has(uint process) { lock (_roots) return process > 0 && _ids.Any(id => Is(process, id)); }

        public bool HasStarterOf(uint process) => ParentOf(process) is > 1 and var starter && Has(starter);

        public void Dispose()
        {
            lock (_roots)
            {
                // Those they started first: once the first one is gone, nobody knows whose they were.
                foreach (var id in _ids.ToList()) foreach (var child in Under(id)) kill((int)child, 9);
                foreach (var root in _roots) Quit(root);
                _roots.Clear();
                _ids.Clear();
            }
        }

        private static List<uint> Under(uint id)
        {
            var parents = new Dictionary<uint, uint>();
            foreach (var folder in Directory.EnumerateDirectories("/proc"))
                if (uint.TryParse(Path.GetFileName(folder), out var process)) parents[process] = ParentOf(process);
            var found = new List<uint>();
            var next = new Queue<uint>([id]);
            while (next.TryDequeue(out var at)) foreach (var (child, parent) in parents) if (parent == at && !found.Contains(child)) { found.Add(child); next.Enqueue(child); }
            return found;
        }
    }
}
