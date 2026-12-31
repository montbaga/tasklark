using Tasklark.Win;
using Tmds.DBus.Protocol;

namespace Tasklark.Body;

/// <summary>
/// Whatever plays on this PC, in a browser or an app, through the controls that every Linux player offers for it (MPRIS).
/// It need not be in front, and nothing has to be found on the screen.
/// </summary>
public static class Player
{
    private const string Start = "org.mpris.MediaPlayer2.", Path = "/org/mpris/MediaPlayer2", Face = "org.mpris.MediaPlayer2.Player";

    private sealed record Playing(string Name, Dictionary<string, VariantValue> About)
    {
        public bool Runs => Text("PlaybackStatus") == "Playing";
        public bool IsStopped => Text("PlaybackStatus") is null or "Stopped";
        public string? Text(string name) => About.TryGetValue(name, out var value) && value.Type == VariantValueType.String ? value.GetString() : null;
        public bool Can(string name) => About.TryGetValue(name, out var value) && value.Type == VariantValueType.Bool && value.GetBool();
    }

    /// <summary>The one that plays; else one that waits in the middle of something; else any.</summary>
    private static Playing? Current()
    {
        List<Playing> all = [];
        foreach (var name in Bus.Session.Names().Where(n => n.StartsWith(Start, StringComparison.Ordinal)))
        {
            try { all.Add(new(name, Bus.Session.All(name, Path, Face, 1500))); }
            catch (BusException) { }
        }
        return all.FirstOrDefault(p => p.Runs) ?? all.FirstOrDefault(p => !p.IsStopped) ?? all.FirstOrDefault();
    }

    public static bool IsThere => Current() is not null;
    public static bool IsPlaying => Current() is { Runs: true };

    public static StepResult Do(MediaAct act, double amount, CancellationToken ct)
    {
        if (act is MediaAct.Mute or MediaAct.Unmute or MediaAct.Volume or MediaAct.Louder) return Sound(act, amount);
        // A video that was started a moment ago takes a while to report.
        Playing? player = null;
        for (var i = 0; i < 25 && (player = Current()) is null; i++) Task.Delay(160, ct).GetAwaiter().GetResult();
        if (player is null) return StepResult.Failed("Nothing is playing.");
        try
        {
            var isDone = act switch
            {
                MediaAct.Pause => player.Can("CanPause") && Tell(player, "Pause"),
                MediaAct.Play => player.Can("CanPlay") && Tell(player, "Play"),
                MediaAct.Next => player.Can("CanGoNext") && Tell(player, "Next"),
                MediaAct.Previous => player.Can("CanGoPrevious") && Tell(player, "Previous"),
                _ => player.Can("CanSeek") && Go(player, act == MediaAct.By ? null : amount, amount),
            };
            return isDone ? StepResult.Done : StepResult.Failed("This player does not do that when it is asked.");
        }
        catch (BusException e)
        {
            Log.Write("player", e.Message);
            return StepResult.Failed("This player does not do that when it is asked.");
        }
    }

    private static bool Tell(Playing player, string what)
    {
        Bus.Session.Tell(player.Name, Path, Face, what);
        return true;
    }

    private static bool Go(Playing player, double? to, double by)
    {
        if (to is not { } place)
        {
            Bus.Session.Tell(player.Name, Path, Face, "Seek", "x", (ref MessageWriter w) => w.WriteInt64((long)(by * 1e6)));
            return true;
        }
        var target = (long)(Math.Max(0, place) * 1e6);
        var (track, length) = Track(player);
        if (length > 0 && target > length) return false;
        if (track is not null)
        {
            Bus.Session.Tell(player.Name, Path, Face, "SetPosition", "ox", (ref MessageWriter w) => { w.WriteObjectPath(track); w.WriteInt64(target); });
            return true;
        }
        // Without a name for what plays there is only the way there from here.
        if (Bus.Session.Find(player.Name, Path, Face, "Position") is not { Type: VariantValueType.Int64 } now) return false;
        Bus.Session.Tell(player.Name, Path, Face, "Seek", "x", (ref MessageWriter w) => w.WriteInt64(target - now.GetInt64()));
        return true;
    }

    private static (string? Track, long Length) Track(Playing player)
    {
        if (!player.About.TryGetValue("Metadata", out var about) || about.Type != VariantValueType.Dictionary) return default;
        var (track, length) = ((string?)null, 0L);
        for (var i = 0; i < about.Count; i++)
        {
            var (key, value) = about.GetDictionaryEntry(i);
            if (value.Type == VariantValueType.Variant) value = value.GetVariantValue();
            if (key.GetString() == "mpris:trackid") track = value.Type switch { VariantValueType.ObjectPath => value.GetObjectPathAsString(), VariantValueType.String when value.GetString().StartsWith('/') => value.GetString(), _ => null };
            if (key.GetString() == "mpris:length") length = value.Type switch { VariantValueType.Int64 => value.GetInt64(), VariantValueType.UInt64 => (long)value.GetUInt64(), VariantValueType.Int32 => value.GetInt32(), VariantValueType.Double => (long)value.GetDouble(), _ => 0 };
        }
        return (track, length);
    }

    private static StepResult Sound(MediaAct act, double amount)
    {
        if (Pulse.Speaker() is not { } speaker) return StepResult.Failed("This PC has no loudspeaker that I can set.");
        if (act is MediaAct.Mute or MediaAct.Unmute)
            return Pulse.Mute(act == MediaAct.Mute) ? StepResult.Told(act == MediaAct.Mute ? "Sound off." : "Sound on.") : StepResult.Failed("Ubuntu did not turn the sound " + (act == MediaAct.Mute ? "off." : "on."));
        var level = Math.Round(Math.Clamp(act == MediaAct.Volume ? amount : speaker.Volume * 100 + amount, 0, 100));
        if (!Pulse.SetVolume(level / 100)) return StepResult.Failed("Ubuntu did not change the volume.");
        if (level > 0 && speaker.IsMuted) Pulse.Mute(false);
        return StepResult.Told($"Volume {level} %.");
    }
}
