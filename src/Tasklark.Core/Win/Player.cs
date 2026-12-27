using NAudio.CoreAudioApi;
using global::Windows.Media.Control;

namespace Tasklark.Win;

/// <summary>
/// Whatever plays on this PC, in a browser or an app, through the controls that Windows has for it. It need not be
/// in front, and nothing has to be found on the screen.
/// </summary>
public static class Player
{
    private static GlobalSystemMediaTransportControlsSessionManager? _all;

    private static GlobalSystemMediaTransportControlsSession? Current(bool wantsPlaying)
    {
        _all ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult();
        return (wantsPlaying ? _all.GetSessions().FirstOrDefault(s => s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) : null) ?? _all.GetCurrentSession();
    }

    public static bool IsThere => Is(_ => true);
    public static bool IsPlaying => Is(s => s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);

    private static bool Is(Func<GlobalSystemMediaTransportControlsSession, bool> so)
    {
        try { return Current(true) is { } player && so(player); }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    public static StepResult Do(MediaAct act, double amount, CancellationToken ct)
    {
        if (act is MediaAct.Mute or MediaAct.Unmute or MediaAct.Volume or MediaAct.Louder) return Sound(act, amount);
        // A video that was started a moment ago takes a while to report.
        GlobalSystemMediaTransportControlsSession? player = null;
        for (var i = 0; i < 25 && (player = Current(act != MediaAct.Play)) is null; i++) Task.Delay(160, ct).GetAwaiter().GetResult();
        if (player is null) return StepResult.Failed("Nothing is playing.");
        var can = player.GetPlaybackInfo().Controls;
        var isDone = act switch
        {
            MediaAct.Pause => player.TryPauseAsync().AsTask().GetAwaiter().GetResult(),
            MediaAct.Play => player.TryPlayAsync().AsTask().GetAwaiter().GetResult(),
            MediaAct.Next => can.IsNextEnabled && player.TrySkipNextAsync().AsTask().GetAwaiter().GetResult(),
            MediaAct.Previous => can.IsPreviousEnabled && player.TrySkipPreviousAsync().AsTask().GetAwaiter().GetResult(),
            _ => can.IsPlaybackPositionEnabled && Go(player, act == MediaAct.By ? null : amount, amount),
        };
        return isDone ? StepResult.Done : StepResult.Failed("This player does not do that when it is asked.");
    }

    private static bool Go(GlobalSystemMediaTransportControlsSession player, double? to, double by)
    {
        var time = player.GetTimelineProperties();
        // The place is as old as the last report of the player.
        var since = player.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? DateTimeOffset.Now - time.LastUpdatedTime : TimeSpan.Zero;
        var target = to is { } place ? TimeSpan.FromSeconds(place) : time.Position + (since < TimeSpan.FromHours(6) ? since : TimeSpan.Zero) + TimeSpan.FromSeconds(by);
        if (target < TimeSpan.Zero) target = TimeSpan.Zero;
        if (time.EndTime > TimeSpan.Zero && target > time.EndTime) { if (to is not null) return false; target = time.EndTime - TimeSpan.FromSeconds(1); }
        return player.TryChangePlaybackPositionAsync(target.Ticks).AsTask().GetAwaiter().GetResult();
    }

    private static StepResult Sound(MediaAct act, double amount)
    {
        try
        {
            using var all = new MMDeviceEnumerator();
            using var speaker = all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var volume = speaker.AudioEndpointVolume;
            if (act is MediaAct.Mute or MediaAct.Unmute) { volume.Mute = act == MediaAct.Mute; return StepResult.Told(act == MediaAct.Mute ? "Sound off." : "Sound on."); }
            var level = Math.Clamp(act == MediaAct.Volume ? amount / 100 : volume.MasterVolumeLevelScalar + amount / 100, 0, 1);
            volume.MasterVolumeLevelScalar = (float)level;
            if (level > 0) volume.Mute = false;
            return StepResult.Told($"Volume {Math.Round(level * 100)} %.");
        }
        catch (System.Runtime.InteropServices.COMException) { return StepResult.Failed("This PC has no loudspeaker that I can set."); }
    }
}
