namespace Tasklark.Voice;

/// <summary>
/// What the microphone hears of the PC's own loudspeakers. A song has a voice in it, so to the speech detector it
/// never ends, and neither does the sentence of the person who talks over it. But how loud the PC plays is known,
/// and so is how loud that comes back through the microphone: a voice is what is clearly louder than that, and
/// what is no louder is only the PC.
/// </summary>
public sealed class Echo
{
    /// <summary>Pieces of 32 ms: the room and the sound card hold the sound back a little.</summary>
    private const int Held = 6;
    /// <summary>How many pieces it learns from, about 10 s, and how many it needs first.</summary>
    private const int Kept = 300, Needed = 20;
    /// <summary>Below this, the PC plays nothing that the microphone would hear.</summary>
    private const float Silent = 0.01f;
    /// <summary>Louder than the PC alone by this much is a voice; no louder than this is the PC alone.</summary>
    public const float VoiceAbove = 1.8f, EchoBelow = 1.3f;

    private readonly Queue<float> _played = new();
    private readonly float[] _ratios = new float[Kept];
    private int _count, _next;
    /// <summary>How loud the microphone hears the PC for each unit that it plays.</summary>
    private float _coupling;

    /// <summary>What the microphone would hear of the PC alone; 0 while it plays nothing, or before that is known.</summary>
    public float Expected { get; private set; }

    /// <summary>`played`: how loud the PC plays now, from 0 to 1. `loud`: what the microphone hears.</summary>
    public void Hear(float played, float loud)
    {
        _played.Enqueue(played);
        while (_played.Count > Held) _played.Dequeue();
        var most = _played.Max();
        if (most < Silent) { Expected = 0; return; }
        // It learns from what is no voice: most of the time nobody talks over the music.
        if (_count < Needed || loud < VoiceAbove * Expected) Learn(loud / most);
        Expected = _count >= Needed ? _coupling * most : 0;
    }

    public bool IsVoice(float loud) => Expected > 0 && loud > VoiceAbove * Expected;
    public bool IsOnlyThePc(float loud) => Expected > 0 && loud < EchoBelow * Expected;

    private void Learn(float ratio)
    {
        _ratios[_next] = ratio;
        _next = (_next + 1) % Kept;
        _count = Math.Min(Kept, _count + 1);
        if (_count < Needed) return;
        // Three in four pieces of the PC alone are no louder: the loud beats of a song are no voice.
        var sorted = _ratios[.._count];
        Array.Sort(sorted);
        _coupling = sorted[_count * 3 / 4];
    }

    /// <summary>Another loudspeaker, or the microphone stopped: all is learnt anew.</summary>
    public void Forget()
    {
        _played.Clear();
        (_count, _next, _coupling, Expected) = (0, 0, 0, 0);
    }
}
