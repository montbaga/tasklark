using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tasklark.Win;

namespace Tasklark.Body;

/// <summary>What an app plays now. `Volume` is from 0 to 1, as the sliders show it.</summary>
public sealed record PulseStream(uint Id, string Key, int Process, double Volume, bool IsMuted, bool IsPaused);

/// <summary>The sound of this PC. PipeWire and PulseAudio both answer `pactl`, on every Ubuntu of the last years.</summary>
public static partial class Pulse
{
    private static (int Code, string Text, string Problem)? Ask(params string[] arguments) => Run.Read("pactl", arguments, 3000);

    /// <summary>The loudspeaker that Ubuntu uses now; null without one.</summary>
    public static (double Volume, bool IsMuted)? Speaker()
    {
        if (Ask("get-sink-volume", "@DEFAULT_SINK@") is not { Code: 0 } volume || Percent().Match(volume.Text) is not { Success: true } found) return null;
        // "Mute: yes" in the language of the person: only the value is looked at.
        var isMuted = Ask("get-sink-mute", "@DEFAULT_SINK@") is { Code: 0 } mute && mute.Text.TrimEnd().EndsWith("yes", StringComparison.Ordinal);
        return (int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture) / 100.0, isMuted);
    }

    [GeneratedRegex(@"(\d+)%")] private static partial Regex Percent();

    private static string Share(double level) => ((int)Math.Round(level * 65536)).ToString(CultureInfo.InvariantCulture);
    public static bool SetVolume(double level) => Ask("set-sink-volume", "@DEFAULT_SINK@", Share(level)) is { Code: 0 };
    public static bool Mute(bool on) => Ask("set-sink-mute", "@DEFAULT_SINK@", on ? "1" : "0") is { Code: 0 };
    public static bool SetVolume(PulseStream stream, double level) => Ask("set-sink-input-volume", stream.Id.ToString(CultureInfo.InvariantCulture), Share(level)) is { Code: 0 };

    /// <summary>All that plays, but not what Tasklark itself says.</summary>
    public static List<PulseStream> Streams()
    {
        if (Ask("-f", "json", "list", "sink-inputs") is not { Code: 0 } said) return [];
        try
        {
            using var all = JsonDocument.Parse(said.Text);
            List<PulseStream> found = [];
            foreach (var one in all.RootElement.EnumerateArray())
            {
                var about = one.GetProperty("properties");
                string Text(string name) => about.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
                var process = int.TryParse(Text("application.process.id"), out var id) ? id : 0;
                if (process == Environment.ProcessId || Text("application.name") == "Tasklark" || Text("media.role") == "event") continue;
                double volume = 0;
                foreach (var side in one.GetProperty("volume").EnumerateObject()) volume = Math.Max(volume, side.Value.GetProperty("value").GetInt64() / 65536.0);
                found.Add(new(one.GetProperty("index").GetUInt32(), Text("application.name") + "/" + Text("application.process.binary") + "/" + Text("media.name"), process, volume, one.GetProperty("mute").GetBoolean(), one.GetProperty("corked").GetBoolean()));
            }
            return found;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { Log.Write("sound", e.GetType().Name); return []; }
    }

    /// <summary>Tells each time that something starts, stops or changes. Runs until it is disposed.</summary>
    public static IDisposable? Follow(Action<string> changed)
    {
        try
        {
            var told = Process.Start(new ProcessStartInfo("pactl", ["subscribe"]) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            if (told is null) return null;
            Native.EndWithUs(told);
            told.OutputDataReceived += (_, e) => { if (e.Data is { } line) changed(line); };
            told.BeginOutputReadLine();
            told.BeginErrorReadLine();
            return new Ending(told);
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    private sealed class Ending(Process process) : IDisposable
    {
        public void Dispose()
        {
            try { process.Kill(); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            process.Dispose();
        }
    }

    // How loud it is -----------------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)] private struct Sample { public int Format; public uint Rate; public byte Channels; }
    [StructLayout(LayoutKind.Sequential)] private struct Buffering { public uint Most, Target, Before, Least, Piece; }
    private const string Library = "libpulse-simple.so.0";
    [DllImport(Library)] private static extern nint pa_simple_new([MarshalAs(UnmanagedType.LPUTF8Str)] string? server, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int direction, [MarshalAs(UnmanagedType.LPUTF8Str)] string? device, [MarshalAs(UnmanagedType.LPUTF8Str)] string stream, ref Sample sample, nint map, ref Buffering buffering, out int error);
    [DllImport(Library)] private static extern unsafe int pa_simple_read(nint from, short* data, nuint bytes, out int error);
    [DllImport(Library)] private static extern void pa_simple_free(nint from);

    /// <summary>Calls back ten times a second with how loud the loudspeakers are, before the volume. Of the sound itself nothing is kept.</summary>
    public static unsafe void Meter(Action<float> loud, CancellationToken ct)
    {
        const int Rate = 8000, Piece = Rate / 10;
        var sample = new Sample { Format = 3, Rate = Rate, Channels = 1 };
        var any = uint.MaxValue;
        var buffering = new Buffering { Most = any, Target = any, Before = any, Least = any, Piece = Piece * 2 };
        nint from;
        try { from = pa_simple_new(null, "Tasklark", 2, "@DEFAULT_MONITOR@", "How loud it is", ref sample, 0, ref buffering, out _); }
        catch (DllNotFoundException) { return; }
        if (from == 0) return;
        try
        {
            var data = stackalloc short[Piece];
            while (!ct.IsCancellationRequested && pa_simple_read(from, data, Piece * 2, out _) >= 0)
            {
                var most = 0;
                for (var i = 0; i < Piece; i++) most = Math.Max(most, Math.Abs((int)data[i]));
                loud(most / 32768f);
            }
        }
        finally { pa_simple_free(from); }
    }
}
