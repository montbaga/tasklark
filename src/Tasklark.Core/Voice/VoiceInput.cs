using System.Text.RegularExpressions;
using NAudio.Wave;
using SherpaOnnx;
using Tasklark.Models;
using Tasklark.Win;

namespace Tasklark.Voice;

/// <summary>
/// Speech to text on this PC: Silero hears when somebody speaks, Parakeet writes down what. The sound is
/// kept in memory for the sentence at hand and never stored or sent.
/// </summary>
public sealed class VoiceInput : IDisposable
{
    public const int Rate = 16000;
    /// <summary>
    /// Quiet, in seconds. In a still room it shows at once in how loud it is; in noise Silero knows after
    /// `Hangover`. After `Peek` the sentence so far is written down, while listening goes on, and
    /// `QuietAfter` says from the words how long to wait for more of them.
    /// </summary>
    private const float Hangover = 0.064f, Peek = 0.05f, LazyPeek = 0.16f, FarPeek = 0.2f, Longest = 1.6f, ForOthers = 0.7f;
    /// <summary>The sound kept from before the sentence: Silero notices speech a little late.</summary>
    private const int Lead = Rate * 3 / 10;

    /// <summary>
    /// In a room with a television or other people Silero hears speech without end. The one who speaks to the PC is
    /// nearer and so louder: a voice `Nearer` times as loud as all before it starts a sentence of its own, and one that
    /// falls below `Farther` of the loudest is somebody else's.
    /// </summary>
    private const float Nearer = 2.5f, Farther = 0.25f;

    private readonly OfflineRecognizer _recognizer;
    /// <summary>For Hindi, which the other one doesn't know. It hears each sentence too, at the same time.</summary>
    private readonly OfflineRecognizer? _hindi;
    /// <summary>Which of the two is right: what the first one wrote, and the Hindi one.</summary>
    public Func<string, string, string> Choose { get; set; } = (first, _) => first;
    /// <summary>Whether a sentence should be heard once more by a slower ear, and that ear: it is given the sound, the text so far, and whether an answer is still wanted.</summary>
    public Func<string, bool> IsUnclear { get; set; } = _ => false;
    public Func<float[], string, Func<bool>, Task<string?>>? Again { get; set; }
    private readonly VoiceActivityDetector _detector;
    private readonly Lock _gate = new();
    private readonly List<float> _heard = [];
    private readonly Queue<float> _before = new();
    private WaveInEvent? _microphone;
    private bool _speaking;
    private int _quiet, _low;
    /// <summary>How loud the voice is, at its loudest of late.</summary>
    private float _voice;
    /// <summary>How loud the nearest voice of this sentence is, how loud every piece of it was, and for how long there were only farther ones.</summary>
    private float _near;
    private readonly List<float> _loudness = [];
    private int _far;
    private bool _isForOthers;
    /// <summary>The last draft of this sentence, also when the sentence went on since.</summary>
    private Task<(string Text, float Quiet)>? _glance;
    /// <summary>Several sentences may be written down side by side, but none while the recognizer goes.</summary>
    private readonly ReaderWriterLockSlim _use = new();
    private Task<(string Text, float Quiet)>? _draft;
    /// <summary>What the slower ear makes of the draft; without text when the draft is fine.</summary>
    private Task<(string Text, float Quiet)>? _again;
    /// <summary>What was said until now, at the first short pause: it may go on, or be heard better.</summary>
    public event Action<string>? Drafted;
    /// <summary>Set once the person has gone on speaking, and the draft is of no more use.</summary>
    private CancellationTokenSource? _dropped;
    private bool _disposed;

    /// <summary>How long to wait, in seconds, for these words to go on.</summary>
    public Func<string, float> QuietAfter { get; set; } = _ => Longest;

    /// <summary>
    /// Whether a sentence that starts like this may be for Tasklark. One that is not is written down only once more, when
    /// it is over: a television would keep the processor busy all evening.
    /// </summary>
    public Func<string, bool> Matters { get; set; } = _ => true;
    /// <summary>Whether this is nothing but the name: "Hey Taski".</summary>
    public Func<string, bool> IsCall { get; set; } = _ => false;
    /// <summary>Whether somebody is expected to say something now. If not, people may be talking to each other, and not every breath of theirs is looked at.</summary>
    public Func<bool> IsKeen { get; set; } = () => true;
    /// <summary>How loud the PC itself plays now, from 0 to 1. Without it a song keeps a sentence open: it sounds like talking.</summary>
    public Func<float>? Speaker { get; set; }
    private readonly Echo _echo = new();

    /// <summary>A sentence, once it is over.</summary>
    public event Action<string>? Said;
    /// <summary>While `Said` runs: the seconds of quiet between this sentence and the one before, and whether the same voice may have said both.</summary>
    public float Gap { get; private set; } = float.MaxValue;
    public bool IsSameVoice { get; private set; }
    /// <summary>When the sentence began. What was understood late still counts for that moment.</summary>
    public DateTime Began { get; private set; }
    private readonly Lock _telling = new();
    /// <summary>In samples since the start: now, where the sentence at hand began, and where the last one ended. And how loud that one was.</summary>
    private long _clock, _began, _ended = long.MinValue / 2;
    private float _lastNear;
    public event Action<bool>? Speaking;
    /// <summary>The person has paused, and may have ended.</summary>
    public event Action? Paused;
    /// <summary>How loud it is, from 0 to 1.</summary>
    public event Action<float>? Level;
    public event Action<string>? Failed;

    public VoiceInput(ModelStore store, int? threads = null, bool hindi = false)
    {
        var config = new OfflineRecognizerConfig();
        config.ModelConfig.Transducer.Encoder = store.PathOfId("parakeet-encoder");
        config.ModelConfig.Transducer.Decoder = store.PathOfId("parakeet-decoder");
        config.ModelConfig.Transducer.Joiner = store.PathOfId("parakeet-joiner");
        config.ModelConfig.Tokens = store.PathOfId("parakeet-tokens");
        config.ModelConfig.ModelType = "nemo_transducer";
        // With two it takes 0.1 s less for a command and five times the processor: the threads wait for each other by spinning.
        config.ModelConfig.NumThreads = threads ?? 1;
        config.DecodingMethod = "greedy_search";
        _recognizer = new OfflineRecognizer(config);
        if (hindi)
        {
            var second = new OfflineRecognizerConfig();
            second.ModelConfig.NeMoCtc.Model = store.PathOfId("hindi-ctc");
            second.ModelConfig.Tokens = store.PathOfId("hindi-tokens");
            second.ModelConfig.NumThreads = 1;
            second.DecodingMethod = "greedy_search";
            _hindi = new OfflineRecognizer(second);
        }

        var vad = new VadModelConfig();
        vad.SileroVad.Model = store.PathOfId("silero-vad");
        vad.SileroVad.Threshold = 0.4f;
        vad.SileroVad.MinSilenceDuration = Hangover;
        vad.SileroVad.MinSpeechDuration = 0.1f;
        vad.SileroVad.WindowSize = 512;
        vad.SampleRate = Rate;
        _detector = new VoiceActivityDetector(vad, 30);
    }

    public static List<string> Microphones() => [.. Enumerable.Range(0, WaveInEvent.DeviceCount).Select(i => WaveInEvent.GetCapabilities(i).ProductName)];

    public bool IsListening => _microphone is not null;

    public void Start(int device)
    {
        if (_microphone is not null || _disposed) return;
        if (WaveInEvent.DeviceCount == 0) { Failed?.Invoke("There is no microphone."); return; }
        var microphone = new WaveInEvent { DeviceNumber = device < WaveInEvent.DeviceCount ? device : -1, WaveFormat = new WaveFormat(Rate, 16, 1), BufferMilliseconds = 32 };
        microphone.DataAvailable += (_, e) =>
        {
            var samples = new float[e.BytesRecorded / 2];
            for (var i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
            Feed(samples);
        };
        microphone.RecordingStopped += (_, e) => { if (e.Exception is { } problem) Failed?.Invoke("The microphone stopped: " + problem.Message); };
        try { microphone.StartRecording(); }
        catch (NAudio.MmException)
        {
            microphone.Dispose();
            Failed?.Invoke("Windows does not let Tasklark use the microphone. Allow it under Settings, Privacy & security, Microphone.");
            return;
        }
        _microphone = microphone;
    }

    /// <summary>`finish`: write down what was said so far instead of dropping it.</summary>
    public void Stop(bool finish)
    {
        _microphone?.StopRecording();
        _microphone?.Dispose();
        _microphone = null;
        float[]? rest = null;
        lock (_gate)
        {
            if (finish && _heard.Count > Rate / 4) rest = [.. _heard];
            Reset();
            _echo.Forget();
        }
        if (rest is not null) Task.Run(() => Finish(rest));
        Level?.Invoke(0);
    }

    private void Reset()
    {
        _heard.Clear();
        _before.Clear();
        _quiet = _low = _far = 0;
        _voice = _near = 0;
        _isForOthers = false;
        _glance = null;
        _loudness.Clear();
        _draft = _again = null;
        _dropped = null;
        if (_speaking) { _speaking = false; Speaking?.Invoke(false); }
        _detector.Reset();
    }

    /// <summary>Public for the tests, which have no microphone.</summary>
    public void Feed(float[] samples)
    {
        float[]? sentence = null, others = null;
        var (gap, isSame) = (float.MaxValue, false);
        var began = DateTime.Now;
        Task<(string Text, float Quiet)>? draft = null, again = null;
        lock (_gate)
        {
            if (_disposed) return;
            _clock += samples.Length;
            _detector.AcceptWaveform(samples);
            // Only whether somebody speaks is of use; the pieces it cuts are dropped.
            while (!_detector.IsEmpty()) _detector.Pop();
            var loud = samples.Length == 0 ? 0 : MathF.Sqrt(samples.Sum(s => s * s) / samples.Length);
            if (Speaker is { } speaker) _echo.Hear(speaker(), loud);
            // Silero hears a voice in every sung line. What is no louder than the PC itself is only the PC, and only
            // what is clearly louder starts a sentence.
            var speech = _detector.IsSpeechDetected() && !_echo.IsOnlyThePc(loud);
            if (speech && !_speaking && (_echo.Expected == 0 || _echo.IsVoice(loud)))
            {
                _speaking = true;
                _began = _clock - samples.Length;
                _heard.AddRange(_before);
                _before.Clear();
                Speaking?.Invoke(true);
            }
            if (_speaking)
            {
                _heard.AddRange(samples);
                if (IsNearer(loud))
                {
                    // Whoever spoke until now was farther off. "Hey Taski" said softly may be the end of it.
                    var from = Math.Max(0, _heard.Count - samples.Length * 2 - Rate / 8);
                    others = [.. _heard.Skip(Math.Max(0, from - Rate * 3)).Take(Math.Min(from, Rate * 3))];
                    _heard.RemoveRange(0, from);
                    _loudness.Clear();
                    (_voice, _near, _quiet, _low, _far, _draft, _again, _glance, _isForOthers) = (0, 0, 0, 0, 0, null, null, null, false);
                }
                _loudness.Add(loud);
                _near = Math.Max(loud, _near * 0.998f);
                _far = loud < _near * Farther ? _far + samples.Length : Math.Max(0, _far - samples.Length * 3);
                _voice = Math.Max(loud, _voice * 0.98f);
                _low = loud < _voice * 0.04f ? _low + samples.Length : 0;
                _quiet = speech ? 0 : _quiet == 0 ? Math.Max(_low, (int)(Hangover * Rate)) : _quiet + samples.Length;
                // Not from half a name.
                if (_glance is { IsCompletedSuccessfully: true, Result.Text: { Length: > 0 } start } && start.AsSpan().Count(' ') >= 3 && !Matters(start)) _isForOthers = true;
                var isKeen = IsKeen();
                var isAlone = _far >= FarPeek * Rate;
                // Over music a sentence is heard worse as a whole than in parts: a name said on its own counts at once,
                // and what follows is a sentence of its own.
                var isCall = speech && _low == 0 && !isAlone && _echo.Expected > 0 && _draft is { IsCompletedSuccessfully: true } called && IsCall(called.Result.Text);
                if (isCall) { }
                else if (speech && _low == 0 && !isAlone) { _dropped?.Cancel(); _draft = _again = null; }
                else if (_draft is null && !_isForOthers && (isAlone || Math.Max(_quiet, _low) >= (isKeen ? Peek : LazyPeek) * Rate) && (isKeen || _glance is null or { IsCompleted: true }))
                {
                    float[] soFar = [.. _heard];
                    Paused?.Invoke();
                    var written = _glance = _draft = Task.Run(() => { var text = Transcribe(soFar); Drafted?.Invoke(text); return (text, QuietAfter(text)); });
                    var dropped = _dropped = new CancellationTokenSource();
                    if (Again is not null) _again = Task.Run(async () => await AgainAsync(soFar, (await written).Text, () => !dropped.IsCancellationRequested) is { Length: > 0 } text ? (text, QuietAfter(text)) : ("", 0f));
                }
                var isOver = Math.Max(_quiet, _far) >= (_again is { IsCompletedSuccessfully: true, Result: { Text.Length: > 0, Quiet: var enough } } ? enough : _draft is { IsCompletedSuccessfully: true } done ? done.Result.Quiet : _isForOthers ? ForOthers : Longest) * Rate;
                if (isOver || isCall || _heard.Count > Rate * 30)
                {
                    // Of what is for others only the end counts: somebody may have called at last.
                    sentence = [.. _heard.Skip(_isForOthers ? _heard.Count - Rate * 8 : 0)];
                    draft = _isForOthers ? null : _draft;
                    again = _isForOthers ? null : _again;
                    gap = Math.Max(0, _began - _ended) / (float)Rate;
                    began = DateTime.Now.AddSeconds((_began - _clock) / (double)Rate);
                    isSame = _near > _lastNear * 0.4f && _near < _lastNear * 2.5f;
                    (_ended, _lastNear) = (_clock - Math.Max(_quiet, _far), _near);
                    // Who goes on at once keeps the first letter, and voices in the background stay known as that.
                    float[] tail = [.. _heard.TakeLast(Rate / 6)], room = speech && _far > 0 ? [.. _loudness.TakeLast(_far / Math.Max(1, samples.Length)).TakeLast(14)] : [];
                    Reset();
                    foreach (var one in tail) _before.Enqueue(one);
                    _loudness.AddRange(room);
                }
            }
            else
            {
                foreach (var s in samples) _before.Enqueue(s);
                while (_before.Count > Lead) _before.Dequeue();
            }
        }
        Level?.Invoke(Math.Min(1, samples.Length == 0 ? 0 : samples.Max(Math.Abs) * 2));
        if (others is not null) Task.Run(() => Finish(others));
        if (sentence is not null) Task.Run(() => Finish(sentence, draft, gap, isSame, again, began));
    }

    private bool IsNearer(float loud)
    {
        // Two pieces in a row, so that a knock on the desk is none.
        if (_loudness.Count < 14) return false;
        var before = _loudness.Take(_loudness.Count - 1).Order().ToList();
        return Math.Min(loud, _loudness[^1]) > Nearer * before[before.Count * 9 / 10];
    }

    private void Finish(float[] samples, Task<(string Text, float Quiet)>? draft = null, float gap = float.MaxValue, bool isSame = false, Task<(string Text, float Quiet)>? again = null, DateTime? began = null)
    {
        try
        {
            // What came after the draft is only quiet.
            var text = draft?.GetAwaiter().GetResult().Text ?? Transcribe(samples);
            if (Again is not null && (again is not null ? again.GetAwaiter().GetResult().Text : AgainAsync(samples, text, () => true).GetAwaiter().GetResult()) is { Length: > 0 } better) text = better;
            if (text.Length == 0) return;
            lock (_telling)
            {
                (Gap, IsSameVoice, Began) = (gap, isSame, began ?? DateTime.Now);
                Said?.Invoke(text);
            }
        }
        catch (Exception e) { Log.Write("voice", e.GetType().Name + ": " + e.Message); }
    }

    /// <summary>Only for what may be for Tasklark: the graphics chip has better things to do than to listen to a television.</summary>
    private async Task<string?> AgainAsync(float[] samples, string text, Func<bool> isWanted)
    {
        if (Again is not { } again || !Matters(text) || !IsUnclear(text)) return null;
        try { return await again(samples, text, isWanted); }
        catch (Exception e) { Log.Write("voice", e.GetType().Name + ": " + e.Message); return null; }
    }

    public string Transcribe(float[] samples)
    {
        _use.EnterReadLock();
        try
        {
            if (_disposed) return "";
            var other = _hindi is { } hindi ? Task.Run(() => Decoded(samples, hindi)) : null;
            var text = Decoded(samples, _recognizer);
            if (other is not null) text = Choose(text, other.GetAwaiter().GetResult());
            if (text.Length > 0 || samples.Length > Rate * 7 / 2) return text;
            // A lone "stop" in a noisy room can come back empty; without the rumble it is heard.
            var filter = NAudio.Dsp.BiQuadFilter.HighPassFilter(Rate, 120, 0.7f);
            var clear = Array.ConvertAll(samples, s => filter.Transform(s));
            return Decoded([.. new float[Rate / 4], .. clear, .. new float[Rate / 4]], _recognizer);
        }
        finally { _use.ExitReadLock(); }
    }

    private static string Decoded(float[] samples, OfflineRecognizer recognizer)
    {
        using var stream = recognizer.CreateStream();
        stream.AcceptWaveform(Rate, samples);
        recognizer.Decode(stream);
        return stream.Result.Text.Trim();
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop(finish: false);
        _use.EnterWriteLock();
        try
        {
            _disposed = true;
            lock (_gate) _detector.Dispose();
            _recognizer.Dispose();
            _hindi?.Dispose();
        }
        finally { _use.ExitWriteLock(); }
    }
}

/// <summary>Sorts what was heard: a request, an answer, a call to stop, or noise.</summary>
public static class SpeechGate
{
    private const float ForABigJob = 1.6f;

    /// <summary>Only a sentence that is nothing but a yes or a no is an answer.</summary>
    public static bool? Answer(string text)
    {
        var said = Text.Normalized(text);
        return Lexicon.All.Any(l => l.No.Contains(said)) ? false : Lexicon.All.Any(l => l.Yes.Contains(said)) ? true : null;
    }

    /// <summary>
    /// The quiet, in seconds, that ends a sentence. Nobody waits after "scroll down"; after "click the" or
    /// "type see you" the person may be looking for a word.
    /// </summary>
    public static float QuietAfter(string text, AppIndex apps, WakeName name)
    {
        if (IsWhole(text, apps, name)) return 0.2f;
        var request = name.After(text) is { Length: > 0 } rest ? rest : text;
        // A big job is told in more than one breath.
        if (BigWork.Named(request) is not null || BigWork.Looks(request)) return ForABigJob;
        // "Message Monty": a name may have a second word, but nothing else is missing.
        if (Job.IsChat(request)) return 0.45f;
        var words = Text.Words(request);
        var goesOn = words.Count < 2 || words.Any(w => Lexicon.All.Any(l => l.TypingWords.Contains(w))) || Lexicon.IsSmall(words[^1]) || Lexicon.IsVerb(words[^1]);
        return goesOn ? 1 : Lexicon.IsVerb(words[0]) ? 0.6f : 0.7f;
    }

    /// <summary>
    /// Whether nothing is missing: an answer, or a plain command that is complete. "Open visual" is none on
    /// a PC with Visual Studio Code on it, and what is dictated may always go on.
    /// </summary>
    public static bool IsWhole(string text, AppIndex apps, WakeName name)
    {
        text = text.Trim().TrimEnd('.', '!');
        if (name.After(text) is { Length: > 0 } rest) text = rest;
        if (Answer(text) is not null || IsStop(text)) return true;
        // "Bluetooth off", "turn on night light": a switch of Windows that is known by name.
        if (SwitchTo.In(text) is { } wanted && (WindowsPlaces.RadioOf(wanted.Name) is not null || WindowsPlaces.PageWithSwitch(wanted.Name) is not null)) return true;
        return Grammar.Parse(text) is { Count: > 0 } all && all.All(c => c switch
        {
            Command.Scroll or Command.ToPage or Command.ToLine or Command.Press or Command.Place or Command.Repeat or Command.Shortcut or Command.UnderMouse or Command.CloseWindow { AppName: null } => true,
            // "Turn it up", "pause", "mute": nobody goes on after them. A lone "play" may still get its song.
            Command.Media media => media.Act != MediaAct.Play || Text.Words(text).Count > 1,
            Command.Pc or Command.Power or Command.CancelAlarms or Command.EmptyBin or Command.SettingsPage => true,
            // A timer is whole with its length; a reminder may go on with what it is about.
            Command.Alarm alarm => alarm.Text.Length == 0,
            Command.Open open => open.Names.All(n => apps.Named(n) is { } app && !apps.Apps.Any(a => a != app && Text.Normalized(a.Name).StartsWith(Text.Normalized(n) + " ", StringComparison.Ordinal))),
            Command.Quit quit => quit.Name.Length > 0 && apps.Named(quit.Name) is not null,
            _ => false,
        });
    }

    /// <summary>What was chosen in words: "always", "yes, go ahead", "no". Null when it was no answer.</summary>
    public static string? Choose(string text, IReadOnlyList<(string Label, string Value)> choices)
    {
        var said = Text.Normalized(text);
        if (said.Length == 0 || choices.Count == 0) return null;
        foreach (var (label, value) in choices)
            if (said == Text.Normalized(label) || said == value) return value;
        // "Yes, always", "always allow it": the word itself stands for the choice, and a "not" would turn it round.
        var words = said.Split(' ');
        if (words.Length <= 4 && words.Contains("always") && !words.Any(w => w is "not" or "don" or "never" or "no") && choices.Any(c => c.Value == "always")) return "always";
        if ((Answer(text) ?? OfParts(text)) is { } yes) return yes ? choices[0].Value : "no";
        return IsStop(text) ? "no" : null;
    }

    /// <summary>"Yes, do it": a yes in each of its parts. A no at the front is a no, whatever comes after it.</summary>
    private static bool? OfParts(string text)
    {
        var parts = text.Split([',', '.', ';', '!'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Answer).ToList();
        return parts.Count < 2 ? null : parts[0] == false ? false : parts.All(p => p == true) ? true : null;
    }

    /// <summary>
    /// Whether a sentence without the name is a request, while Tasklark is awake anyway: a command, no talk
    /// among people. "Why, what are you making?" is none.
    /// </summary>
    public static bool IsCommand(string text)
    {
        if (BigWork.Named(text) is not null || Grammar.Parse(text) is { Count: > 0 } || Arithmetic.Keys(text) is not null || Arithmetic.Next(text) is not null || Hindi.IsRequest(text) || Job.IsChat(text)) return true;
        // "Can you turn it on?" asks for the same as "turn it on".
        var isAsked = Regex.IsMatch(text, @"^\W*(?:(?:and|now|so|then|okay|ok)\W+)*(?:can|could|would|will) you\b", RegexOptions.IgnoreCase);
        return (isAsked || !text.TrimEnd().EndsWith('?')) && Text.Words(Phrasing.WithoutOpening(text)) is [var first, _, ..] && Lexicon.IsVerb(first);
    }

    /// <summary>"Go to sleep", "stop listening": from here on only its name wakes it.</summary>
    public static bool IsGoodbye(string text) => Text.Normalized(text) is "go to sleep" or "sleep" or "stop listening" or "that s all" or "that is all" or "goodbye" or "bye";

    public static bool IsStop(string text) => Lexicon.Understand(Phrasing.WithoutEnding(Phrasing.WithoutOpening(text))) is { Intent: "stop" };

    /// <summary>"And then write a list", said after a pause: the command in it. Null when the sentence goes on with nothing.</summary>
    public static string? GoesOn(string text)
    {
        foreach (var word in Lexicon.All.SelectMany(l => l.Connectors).OrderByDescending(w => w.Length))
            if (text.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase) || text.StartsWith(word + ", ", StringComparison.OrdinalIgnoreCase))
                return text[word.Length..].TrimStart(',', ' ').TrimEnd('.') is { Length: > 0 } rest && IsCommand(rest) ? rest : null;
        return null;
    }

    /// <summary>
    /// "Hey Taski, but": while the PC plays, the next word of a song can stick to the name. One word that asks for
    /// nothing is that, and the name was said alone.
    /// </summary>
    public static bool IsStray(string rest) => Text.Words(rest) is [var one] && one.Length > 0 && Grammar.Parse(rest) is null && Answer(rest) is null && !IsStop(rest) && !IsGoodbye(rest) && !IsCommand(rest);

    /// <summary>"Um, okay": somebody made a sound, and asked for nothing.</summary>
    public static bool IsFiller(string text) => Text.Words(text).All(w => Lexicon.All.Any(l => l.Filler.Contains(w)));
}
