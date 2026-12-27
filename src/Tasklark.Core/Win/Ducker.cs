using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace Tasklark.Win;

/// <summary>
/// While somebody talks to Tasklark, the other apps play softer, so that it hears where the sentence ends; a moment
/// after it ended they play as before. Each app's own volume is turned, not the PC's.
/// </summary>
public static class Ducker
{
    private const float Down = 0.3f;
    /// <summary>However things go, the music is back by then.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);
    private static readonly Lock _gate = new();
    private static readonly List<(AudioSessionControl Session, string Id, float Was)> _ducked = [];
    private static bool _wanted;
    private static Timer? _back;

    /// <summary>Windows keeps the volume of each app, so after a crash the next start puts it back from here.</summary>
    public static string File { get; set; } = Path.Combine(Log.Folder, "turned-down.json");

    /// <summary>Turned down, or about to be.</summary>
    public static bool IsDown { get { lock (_gate) return _wanted; } }

    public static void Duck()
    {
        lock (_gate)
        {
            _wanted = true;
            _back?.Dispose();
            _back = new Timer(_ => Release(TimeSpan.Zero), null, Longest, Timeout.InfiniteTimeSpan);
        }
        // Not on the window's thread: the sound objects of Windows are made for others.
        Task.Run(Apply);
    }

    public static void Release(TimeSpan after)
    {
        lock (_gate)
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
        lock (_gate) { _wanted = false; _back?.Dispose(); _back = null; }
        // On a thread like the one that turned it down: the window's thread may not use those objects.
        Task.Run(Apply).Wait(2000);
    }

    /// <summary>Whatever was asked for last is what happens, whichever call came first.</summary>
    private static void Apply()
    {
        lock (_gate)
        {
            try
            {
                if (_wanted && _ducked.Count == 0)
                {
                    using var all = new MMDeviceEnumerator();
                    var sessions = all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).AudioSessionManager.Sessions;
                    for (var i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        if (session.State != AudioSessionState.AudioSessionStateActive || session.IsSystemSoundsSession || session.GetProcessID == (uint)Environment.ProcessId) continue;
                        var was = session.SimpleAudioVolume.Volume;
                        session.SimpleAudioVolume.Volume = was * Down;
                        _ducked.Add((session, session.GetSessionIdentifier, was));
                    }
                    Keep();
                }
                else if (!_wanted && _ducked.Count > 0)
                {
                    foreach (var (session, _, was) in _ducked)
                        try { BackTo(session, was); }
                        catch (COMException) { }
                    _ducked.Clear();
                    Keep();
                }
            }
            catch (COMException e) { Log.Write("duck", e.Message); }
        }
    }

    /// <summary>Only what is still as Tasklark left it: whoever turned it since meant that.</summary>
    private static void BackTo(AudioSessionControl session, float was)
    {
        if (Math.Abs(session.SimpleAudioVolume.Volume - was * Down) < 0.02f) session.SimpleAudioVolume.Volume = was;
    }

    private static void Keep()
    {
        try
        {
            if (_ducked.Count == 0) System.IO.File.Delete(File);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                System.IO.File.WriteAllText(File, JsonSerializer.Serialize(_ducked.Select(d => new Kept(d.Id, d.Was)).ToList()));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private sealed record Kept(string Id, float Was);

    /// <summary>At the start: what Tasklark turned down and could not turn back.</summary>
    public static void Recover()
    {
        if (!System.IO.File.Exists(File)) return;
        Task.Run(() =>
        {
            lock (_gate)
            {
                try
                {
                    var kept = JsonSerializer.Deserialize<List<Kept>>(System.IO.File.ReadAllText(File)) ?? [];
                    using var all = new MMDeviceEnumerator();
                    var sessions = all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).AudioSessionManager.Sessions;
                    for (var i = 0; i < sessions.Count; i++)
                        if (kept.FirstOrDefault(k => k.Id == sessions[i].GetSessionIdentifier) is { } one) BackTo(sessions[i], one.Was);
                    System.IO.File.Delete(File);
                }
                catch (Exception e) when (e is IOException or JsonException or COMException or UnauthorizedAccessException) { Log.Write("duck", e.Message); }
            }
        });
    }
}
