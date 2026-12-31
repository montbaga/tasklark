using Tasklark.Body;
using Tasklark.Win;

// Under the names that the shared parts of the app have for them.
namespace Tasklark.Voice
{
    /// <summary>Whether the PC itself is playing something. Only how loud it is gets measured; nothing of the sound is kept.</summary>
    public static class PcSound
    {
        private static readonly Lock Gate = new();
        private static long _heard = -10_000;
        private static IDisposable? _following;
        private static CancellationTokenSource? _meter;
        private static volatile float _level;
        /// <summary>What the volume makes of it, from 0 to 1.</summary>
        private static volatile float _volume = 1;
        private static int _asks;

        /// <summary>Within the last three seconds: a film is not quiet between two sentences for longer.</summary>
        public static bool PlayedJustNow => Environment.TickCount64 - Interlocked.Read(ref _heard) < 3000;

        /// <summary>How loud the loudspeakers play right now, from 0 to 1, with the volume turned in; 0 without one.</summary>
        public static float Level() => _level * _volume;

        public static void Watch(bool on)
        {
            lock (Gate)
            {
                if (on == _following is not null) return;
                if (!on)
                {
                    _following!.Dispose();
                    _following = null;
                    Measure(false);
                    return;
                }
                _following = Pulse.Follow(line => { if (line.Contains("sink", StringComparison.Ordinal) || line.Contains("server", StringComparison.Ordinal)) Ask(); });
            }
            Ask();
        }

        /// <summary>Many things may change at once: one look is enough for all of them.</summary>
        private static void Ask()
        {
            if (Interlocked.Increment(ref _asks) > 1) return;
            Task.Run(async () =>
            {
                do
                {
                    Volatile.Write(ref _asks, 1);
                    await Task.Delay(60);
                    // The slider is not even: the ear hears it so, the wave is the third power of it.
                    if (Pulse.Speaker() is { } speaker) _volume = speaker.IsMuted ? 0 : (float)Math.Pow(speaker.Volume, 3);
                    var plays = Pulse.Streams().Any(s => !s.IsPaused && !s.IsMuted);
                    lock (Gate) Measure(plays && _following is not null);
                }
                while (Interlocked.Decrement(ref _asks) > 0);
            });
        }

        /// <summary>Only while something plays: listening to a loudspeaker keeps it awake.</summary>
        private static void Measure(bool on)
        {
            if (on == _meter is not null) return;
            if (!on)
            {
                _meter!.Cancel();
                (_meter, _level) = (null, 0);
                return;
            }
            var stop = _meter = new CancellationTokenSource();
            new Thread(() =>
            {
                Pulse.Meter(loud =>
                {
                    if (stop.IsCancellationRequested) return;
                    _level = loud;
                    if (loud > 0.01f && _volume > 0) Interlocked.Exchange(ref _heard, Environment.TickCount64);
                }, stop.Token);
                lock (Gate) if (ReferenceEquals(_meter, stop)) (_meter, _level) = (null, 0);
            }) { IsBackground = true, Name = "How loud it is" }.Start();
        }
    }
}

namespace Tasklark.Win
{
    using System.Text.Json;

    /// <summary>
    /// While somebody talks to Tasklark, the other apps play softer, so that it hears where the sentence ends; a moment
    /// after it ended they play as before. Each app's own volume is turned, not the PC's.
    /// </summary>
    public static class Ducker
    {
        /// <summary>As loud as three tenths of it, on a slider that is not even.</summary>
        private static readonly double Down = Math.Cbrt(0.3);
        /// <summary>However things go, the music is back by then.</summary>
        private static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);
        private static readonly Lock Gate = new();
        private static readonly List<PulseStream> Ducked = [];
        private static bool _wanted;
        private static Timer? _back;

        /// <summary>The sound keeps the volume of each app, so after a crash the next start puts it back from here.</summary>
        public static string File { get; set; } = Path.Combine(Log.Folder, "turned-down.json");

        /// <summary>Turned down, or about to be.</summary>
        public static bool IsDown { get { lock (Gate) return _wanted; } }

        public static void Duck()
        {
            lock (Gate)
            {
                _wanted = true;
                _back?.Dispose();
                _back = new Timer(_ => Release(TimeSpan.Zero), null, Longest, Timeout.InfiniteTimeSpan);
            }
            Task.Run(Apply);
        }

        public static void Release(TimeSpan after)
        {
            lock (Gate)
            {
                _back?.Dispose();
                _back = null;
                if (after > TimeSpan.Zero) { _back = new Timer(_ => Release(TimeSpan.Zero), null, after, Timeout.InfiniteTimeSpan); return; }
                _wanted = false;
            }
            Task.Run(Apply);
        }

        /// <summary>When Tasklark ends: at once, not on another thread that may not get to run.</summary>
        public static void RestoreNow()
        {
            lock (Gate) { _wanted = false; _back?.Dispose(); _back = null; }
            Task.Run(Apply).Wait(2000);
        }

        /// <summary>Whatever was asked for last is what happens, whichever call came first.</summary>
        private static void Apply()
        {
            lock (Gate)
            {
                if (_wanted && Ducked.Count == 0)
                {
                    foreach (var stream in Pulse.Streams().Where(s => !s.IsPaused && !s.IsMuted && s.Volume > 0))
                        if (Pulse.SetVolume(stream, stream.Volume * Down)) Ducked.Add(stream);
                    Keep();
                }
                else if (!_wanted && Ducked.Count > 0)
                {
                    var now = Pulse.Streams();
                    foreach (var was in Ducked) if (now.FirstOrDefault(s => s.Id == was.Id) is { } stream) BackTo(stream, was.Volume);
                    Ducked.Clear();
                    Keep();
                }
            }
        }

        /// <summary>Only what is still as Tasklark left it: whoever turned it since meant that.</summary>
        private static void BackTo(PulseStream stream, double was)
        {
            if (Math.Abs(stream.Volume - was * Down) < 0.02) Pulse.SetVolume(stream, was);
        }

        private sealed record Kept(string Key, double Was);

        private static void Keep()
        {
            try
            {
                if (Ducked.Count == 0) System.IO.File.Delete(File);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                    System.IO.File.WriteAllText(File, JsonSerializer.Serialize(Ducked.Select(d => new Kept(d.Key, d.Volume)).ToList()));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>At the start: what Tasklark turned down and could not turn back.</summary>
        public static void Recover()
        {
            if (!System.IO.File.Exists(File)) return;
            Task.Run(() =>
            {
                lock (Gate)
                {
                    try
                    {
                        var kept = JsonSerializer.Deserialize<List<Kept>>(System.IO.File.ReadAllText(File)) ?? [];
                        foreach (var stream in Pulse.Streams()) if (kept.FirstOrDefault(k => k.Key == stream.Key) is { } one) BackTo(stream, one.Was);
                        System.IO.File.Delete(File);
                    }
                    catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { Log.Write("duck", e.Message); }
                }
            });
        }
    }
}
