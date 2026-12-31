using Tasklark.Body;

// Under the name that the shared parts of the app have for it.
namespace Tasklark.Win;

/// <summary>
/// Tells the person's own mouse and keys from those that Tasklark sends. While a request runs, their input pauses it and
/// Esc stops it; and only a real click or key answers a question about a risky step. The part in the desktop notices it,
/// and says only that there was something: never which key.
/// </summary>
public sealed class InputWatch : IDisposable
{
    private long _lastRealPress = -10_000;
    private bool _runs;

    /// <summary>A click, a turn of the wheel or a key.</summary>
    public event Action? TookOver;
    public event Action? Escaped;

    /// <summary>The clicks on Tasklark itself count at any time: an AI app asks before a request of its own runs.</summary>
    public InputWatch() => GnomeShell.Here.Happened += Hear;

    public void Start()
    {
        if (_runs) return;
        _runs = true;
        GnomeShell.Here.Watch(true);
    }

    public void Stop()
    {
        if (!_runs) return;
        _runs = false;
        GnomeShell.Here.Watch(false);
    }

    public void Dispose()
    {
        Stop();
        GnomeShell.Here.Happened -= Hear;
    }

    /// <summary>
    /// True when the person just now clicked on Tasklark, or pressed a key with Tasklark in front. A click elsewhere does
    /// not count, or another program could wait for one and then press Confirm.
    /// </summary>
    public bool AnsweredJustNow => Environment.TickCount64 - Interlocked.Read(ref _lastRealPress) < 700;

    private void Hear(string what, string value)
    {
        switch (what)
        {
            case "took": TookOver?.Invoke(); break;
            case "escape": Escaped?.Invoke(); break;
            case "hand": Interlocked.Exchange(ref _lastRealPress, Environment.TickCount64); break;
        }
    }
}
