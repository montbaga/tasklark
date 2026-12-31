using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

// The shared `VoiceInput` takes the microphone from a class of this name. On Ubuntu the sound comes from PipeWire,
// through the library that every desktop has for it (libpulse-simple).
namespace NAudio.Wave;

public readonly record struct WaveInCapabilities(string ProductName);

public sealed class WaveInEvent : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] private struct Sample { public int Format; public uint Rate; public byte Channels; }
    [StructLayout(LayoutKind.Sequential)] private struct Buffering { public uint Most, Target, Before, Least, Piece; }

    private const string Library = "libpulse-simple.so.0";
    private const int Record = 2, Signed16 = 3;
    [DllImport(Library)] private static extern nint pa_simple_new([MarshalAs(UnmanagedType.LPUTF8Str)] string? server, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int direction, [MarshalAs(UnmanagedType.LPUTF8Str)] string? device, [MarshalAs(UnmanagedType.LPUTF8Str)] string stream, ref Sample sample, nint map, ref Buffering buffering, out int error);
    [DllImport(Library)] private static extern int pa_simple_read(nint from, byte[] data, nuint bytes, out int error);
    [DllImport(Library)] private static extern void pa_simple_free(nint from);

    private sealed record Source(string Name, string Shown);
    private static List<Source> _sources = [];

    /// <summary>The microphones, without the "monitors" that hear what the PC itself plays.</summary>
    private static List<Source> Sources()
    {
        try
        {
            using var asked = Process.Start(new ProcessStartInfo("pactl", ["-f", "json", "list", "sources"]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var said = asked.StandardOutput.ReadToEndAsync();
            if (!said.Wait(3000)) { asked.Kill(); return []; }
            using var all = JsonDocument.Parse(said.Result);
            return [.. all.RootElement.EnumerateArray()
                .Select(s => new Source(s.GetProperty("name").GetString() ?? "", s.GetProperty("description").GetString() ?? ""))
                .Where(s => s.Name.Length > 0 && !s.Name.EndsWith(".monitor", StringComparison.Ordinal))];
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or JsonException or InvalidOperationException or KeyNotFoundException or AggregateException) { return []; }
    }

    public static int DeviceCount { get { _sources = Sources(); return _sources.Count; } }
    public static WaveInCapabilities GetCapabilities(int index) => new(index >= 0 && index < _sources.Count ? _sources[index].Shown : "");

    /// <summary>-1: the one that the person chose in the settings of Ubuntu.</summary>
    public int DeviceNumber { get; set; } = -1;
    public WaveFormat WaveFormat { get; set; } = new(16000, 16, 1);
    public int BufferMilliseconds { get; set; } = 50;

    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    private volatile bool _runs;
    private Thread? _thread;

    public void StartRecording()
    {
        if (_runs) return;
        var sample = new Sample { Format = Signed16, Rate = (uint)WaveFormat.SampleRate, Channels = (byte)WaveFormat.Channels };
        var piece = WaveFormat.AverageBytesPerSecond * BufferMilliseconds / 1000;
        var any = uint.MaxValue;
        var buffering = new Buffering { Most = any, Target = any, Before = any, Least = any, Piece = (uint)piece };
        string? device = null;
        if (DeviceNumber >= 0)
        {
            if (_sources.Count == 0) _sources = Sources();
            if (DeviceNumber < _sources.Count) device = _sources[DeviceNumber].Name;
        }
        nint from;
        try { from = pa_simple_new(null, "Tasklark", Record, device, "Listening", ref sample, 0, ref buffering, out _); }
        catch (DllNotFoundException) { from = 0; }
        if (from == 0) throw new MmException(MmResult.NotEnabled, "pa_simple_new");
        _runs = true;
        _thread = new Thread(() =>
        {
            Exception? problem = null;
            try
            {
                while (_runs)
                {
                    var data = new byte[piece];
                    if (pa_simple_read(from, data, (nuint)piece, out var error) < 0) { if (_runs) problem = new IOException($"no sound came any more ({error})."); break; }
                    if (_runs) DataAvailable?.Invoke(this, new WaveInEventArgs(data, piece));
                }
            }
            catch (Exception e) { problem = e; }
            finally { pa_simple_free(from); _runs = false; }
            RecordingStopped?.Invoke(this, new StoppedEventArgs(problem));
        }) { IsBackground = true, Name = "Microphone" };
        _thread.Start();
    }

    public void StopRecording() => _runs = false;
    public void Dispose() => _runs = false;
}
