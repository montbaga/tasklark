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

    private static void Measure()
    {
        try
        {
            _speaker ??= new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            // What plays with the sound off is measured all the same, but nobody hears it.
            if (_speaker.AudioMeterInformation.MasterPeakValue > 0.01f && !_speaker.AudioEndpointVolume.Mute) Interlocked.Exchange(ref _heard, Environment.TickCount64);
        }
        // No loudspeaker, or another one now.
        catch (System.Runtime.InteropServices.COMException) { _speaker = null; }
    }
}
