using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Tasklark.Voice;

/// <summary>Whether the PC itself is playing something. Only how loud it is gets read, not the sound.</summary>
public static class PcSound
{
    private static long _heard = -10_000;
    private static Timer? _timer;
    private static MMDevice? _speaker;

    /// <summary>Within the last three seconds: a film is not quiet between two sentences for longer.</summary>
    public static bool PlayedJustNow => Environment.TickCount64 - Interlocked.Read(ref _heard) < 3000;

    public static void Watch(bool on)
    {
        if (!on) { _timer?.Dispose(); (_timer, _speaker) = (null, null); return; }
        _timer ??= new Timer(_ => Measure(), null, 0, 200);
    }

    /// <summary>How loud the loudspeakers play right now, from 0 to 1, with the volume turned in; 0 without one.</summary>
    public static float Level()
    {
        try
        {
            var speaker = _speaker ??= Default();
            var volume = speaker.AudioEndpointVolume;
            // The meter measures before the volume, which is in decibels.
            return volume.Mute ? 0 : speaker.AudioMeterInformation.MasterPeakValue * MathF.Pow(10, volume.MasterVolumeLevel / 20);
        }
        catch (COMException) { _speaker = null; return 0; }
    }

    private static MMDevice Default() => new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

    private static void Measure()
    {
        try
        {
            var speaker = _speaker ??= Default();
            // What plays with the sound off is measured all the same, but nobody hears it.
            if (speaker.AudioMeterInformation.MasterPeakValue > 0.01f && !speaker.AudioEndpointVolume.Mute) Interlocked.Exchange(ref _heard, Environment.TickCount64);
        }
        // No loudspeaker, or another one now.
        catch (COMException) { _speaker = null; }
    }
}
