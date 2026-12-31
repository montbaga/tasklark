using System.Media;
using System.Windows.Threading;
using Tasklark.Voice;
using Tasklark.Win;
using global::Windows.Media.SpeechSynthesis;

namespace Tasklark.App;

/// <summary>When the microphone is on, and what becomes of a sentence.</summary>
public sealed class VoiceControl(Host host) : IDisposable
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    /// <summary>One pair, or none when voice is off.</summary>
    private readonly Kept<Ears> _ears = new();
    private DispatcherTimer? _held;
    private bool _oneSentence, _forAnswer, _byVoice;
    private DateTime _calledAt, _awakeUntil;
    private readonly DispatcherTimer _sleep = new();
    private SpeechSynthesizer? _voice;
    private SoundPlayer? _player;
    private DateTime _speakingUntil;

    private bool _bigNext;
    private WakeName _name = new(host.Settings.WakeName);

    private static readonly TimeSpan AfterCall = TimeSpan.FromSeconds(8), AfterBigJob = TimeSpan.FromSeconds(20);
    /// <summary>So long it takes the next request without its name.</summary>
    private static readonly TimeSpan Awake = TimeSpan.FromSeconds(30);

    /// <summary>What the person calls Tasklark.</summary>
    public WakeName Name => _name;

    public bool IsListening => _ears.Now?.Input.IsListening == true;
    /// <summary>What is said now is for Tasklark, whatever it is.</summary>
    public bool WaitsForWords => _held is not null || (_oneSentence && !_forAnswer) || DateTime.Now - _calledAt < (_bigNext ? AfterBigJob : AfterCall);
    /// <summary>It was called not long ago: a command needs no name now.</summary>
    public bool IsAwake => DateTime.Now < _awakeUntil;
    private bool Follows => host.Settings is { VoiceOn: true, Listening: not ListeningMode.WhileHeld } && host.Store.HasGroup("voice");

    public void Apply()
    {
        if (_name.Name != host.Settings.WakeName) _name = new(host.Settings.WakeName);
        PcSound.Watch(Follows);
        // Another language: it takes other files, and so a new start.
        if (_ears.IsWanted && (_hasHindi != WantsHindi || _hasLanguage != WantsLanguage) && _held is null && !_oneSentence) { _ears.Now?.Input.Stop(finish: false); _ears.Drop(); }
        if (Follows) _ = ListenAsync(false);
        else if (IsListening && _held is null && (!_oneSentence || !host.Settings.VoiceOn)) End(finish: false);
        if (!host.Settings.VoiceOn && _held is null) _ears.Drop();
    }

    private bool WantsHindi => host.Settings.Hindi && host.Store.HasGroup("hindi");
    private bool _hasHindi;
    /// <summary>What Whisper listens for. Without a language it is not loaded: it takes much memory, and Hindi has a model of its own.</summary>
    private string WantsLanguage => !host.Store.HasGroup("whisper") ? "" : host.Settings.Language;
    private string _hasLanguage = "";

    private sealed class Ears(VoiceInput input) : IDisposable
    {
        public VoiceInput Input => input;
        public WhisperEar? Whisper { get; set; }
        public void Dispose() { input.Dispose(); Whisper?.Dispose(); }
    }

    private Task<Ears?> LoadAsync()
    {
        if (!_ears.IsWanted) (_hasHindi, _hasLanguage) = (WantsHindi, WantsLanguage);
        return _ears.GetAsync(() =>
        {
            try
            {
                var input = new VoiceInput(host.Store, hindi: _hasHindi);
                var ears = new Ears(input);
                input.Choose = (other, hindi) => Hindi.Choose(other, hindi, _name, host.Apps, HasTabs);
                input.QuietAfter = text => SpeechGate.QuietAfter(text, host.Apps, _name);
                input.IsKeen = () => WaitsForWords || IsAwake || _forAnswer || host.Bar.IsAsking || host.Session.IsRunning || host.Settings.Listening == ListeningMode.Always;
                input.Matters = text => input.IsKeen() || _name.After(text) is not null;
                input.Speaker = PcSound.Level;
                input.IsCall = text => IsCall(_name.After(text));
                if (_hasLanguage.Length > 0) AddSecondEar(ears, _hasLanguage);
                input.Said += text => { var (gap, isSame, began) = (input.Gap, input.IsSameVoice, input.Began); _ui.BeginInvoke(() => OnSaid(text, isSame ? gap : float.MaxValue, began)); };
                // Over loud music it hears the end of a sentence only once the music is softer.
                input.Drafted += text => { if (TurnsDown && _name.After(text) is not null) Ducker.Duck(); };
                input.Speaking += on =>
                {
                    if (!TurnsDown) return;
                    if (!on) Ducker.Release(TimeSpan.FromSeconds(1.5));
                    else if (Ducker.IsDown || IsAwake || WaitsForWords) Ducker.Duck();
                };
                input.Drafted += text => { var isUnclear = input.Again is not null && input.Matters(text) && input.IsUnclear(text); _ui.BeginInvoke(() => OnDraft(text, isUnclear)); };
                input.Level += level => _ui.BeginInvoke(() => host.Bar.ShowLevel(level), DispatcherPriority.Background);
                // A sentence that is for Tasklark, as far as one can tell before it is over.
                input.Paused += () => { if (_held is not null || _oneSentence || host.Settings.Listening == ListeningMode.Always) host.Session.ReadAhead(); };
                input.Failed += problem => _ui.BeginInvoke(() => host.Bar.Say(problem));
                return ears;
            }
            catch (Exception e)
            {
                Log.Write("voice", e.ToString());
                return null;
            }
        });
    }

    private void AddSecondEar(Ears ears, string language)
    {
        var input = ears.Input;
        var whisper = ears.Whisper = new WhisperEar(host.Store.PathOfId("whisper-turbo"), host.Settings.UseGpu);
        _ = Task.Run(whisper.LoadAsync);
        var ear = new SecondEar(whisper.HearAsync, host.Model, language);
        var matters = input.Matters;
        input.Matters = text => matters(text) || ear.MayBeCalled(text, _name);
        input.IsUnclear = text => whisper.IsReady && ear.Wants(text, _name, host.Apps);
        input.Again = (samples, text, isWanted) => ear.HearAsync(samples, text, _name, host.Apps, HasTabs, isWanted);
    }

    private bool TurnsDown => host.Settings.TurnDownSound && PcSound.PlayedJustNow;

    private bool HasTabs() => host.Desktop.FrontWindow() is { } front && Keymap.Default.IsBrowser(front.Exe);

    /// <summary>After each request it stays awake for a while, so that a talk needs the name only once.</summary>
    public void StayAwake()
    {
        if (!_byVoice || host.Settings.Listening != ListeningMode.WakePhrase || !IsListening) return;
        _awakeUntil = DateTime.Now + Awake;
        _sleep.Stop();
        _sleep.Interval = Awake + TimeSpan.FromMilliseconds(100);
        _sleep.Tick -= OnSleep;
        _sleep.Tick += OnSleep;
        _sleep.Start();
        host.Bar.ShowAwake();
    }

    private void OnSleep(object? sender, EventArgs e) { _sleep.Stop(); host.Bar.ShowAwake(); }

    /// <summary>A question to somebody who speaks is answered by speaking, also when the microphone was off.</summary>
    public async void ListenForAnswer(bool on)
    {
        PcSound.Watch(on || Follows);
        if (on && _byVoice && !IsListening) { _forAnswer = true; await ListenAsync(true); }
        else if (!on && _forAnswer) { _forAnswer = false; if (_oneSentence) End(finish: false); }
    }

    private async Task<bool> ListenAsync(bool oneSentence)
    {
        if (!host.Settings.VoiceOn || !host.Store.HasGroup("voice"))
        {
            host.Bar.Say("Voice is off. Turn it on in Settings, under Voice.");
            return false;
        }
        _oneSentence = oneSentence;
        if (_ears.Now is null) host.Bar.Say("Getting ready to listen\u2026");
        if (await LoadAsync() is not { Input: var input })
        {
            if (_ears.HasFailed) host.Bar.Say("Voice did not start. tasklark.log in the Tasklark folder says why.");
            return false;
        }
        // It takes seconds, and by then nobody may want it any more.
        if (oneSentence ? !_oneSentence : !Follows && _held is null) return false;
        input.Start(host.Settings.Microphone);
        host.Bar.ShowListening(input.IsListening);
        return input.IsListening;
    }

    private void End(bool finish)
    {
        _oneSentence = false;
        _ears.Now?.Input.Stop(finish);
        host.Bar.ShowListening(false);
        if (Follows && _ears.Now is { Input: var input }) { input.Start(host.Settings.Microphone); host.Bar.ShowListening(true); }
    }

    /// <summary>The microphone button: one sentence, or stop listening.</summary>
    public async void Toggle()
    {
        if (IsListening && (!Follows || _oneSentence)) { End(finish: true); return; }
        Quiet();
        _calledAt = DateTime.Now;
        await ListenAsync(true);
        host.Warm();
    }

    /// <summary>Listens for as long as the keys are down.</summary>
    public async void HoldToTalk(string keys)
    {
        if (_held is not null || KeyCombo.Parse(keys) is not { } combo) return;
        Quiet();
        host.Warm();
        var timer = _held = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        var isReady = false;
        timer.Tick += (_, _) =>
        {
            if ((Native.GetAsyncKeyState(combo.VirtualKey) & 0x8000) != 0) return;
            timer.Stop();
            _held = null;
            _calledAt = DateTime.Now;
            if (isReady) End(finish: true);
        };
        timer.Start();
        isReady = await ListenAsync(false);
        // Let go before the voice was there: nothing was heard yet.
        if (isReady && _held is null && !Follows) End(finish: true);
    }

    private bool IsCommand(string text) => SpeechGate.IsCommand(text) || host.Session.FillsTabs(text);
    /// <summary>The name and nothing else, or nothing but a word of the song that plays.</summary>
    private static bool IsCall(string? rest) => rest is { Length: 0 } || rest is not null && PcSound.PlayedJustNow && SpeechGate.IsStray(rest);

    private static bool IsForPlayer(string text) => Grammar.Parse(text) is { Count: > 0 } all && all.All(c => c is Command.Media or Command.Pc);

    /// <summary>Shows at once what it heard, when that is for Tasklark.</summary>
    private void OnDraft(string text, bool isUnclear)
    {
        if (DateTime.Now < _speakingUntil) return;
        // What the quick ears made of it would only puzzle.
        if (isUnclear) { if (WaitsForWords || IsAwake || _name.After(text) is not null) host.Bar.ShowThinking(); return; }
        if (_name.After(text) is { } rest) { if (rest.Length > 0) host.Bar.ShowHeard(rest); else host.Bar.ShowCalled(); }
        else if (text.Length > 1 && (WaitsForWords || IsAwake && IsCommand(text))) host.Bar.ShowHeard(text);
    }

    /// <summary>The last few sentences and what became of them. Only in memory: they are gone when Tasklark ends.</summary>
    private readonly List<(string Text, string Fate)> _lately = [];
    private string _fate = "";

    public string Lately => _lately.Count == 0 ? "I have heard nothing yet."
        : string.Join('\n', _lately.Select(l => $"\u201C{Text.OneLine(l.Text, 70)}\u201D {l.Fate}"));

    /// <summary>The seconds within which the same voice goes on with what it said, and does not start something new.</summary>
    private const float SameBreath = 2.4f;
    /// <summary>The request that the sentence before was, or began.</summary>
    private string? _begun;

    /// <summary>`gap`: the seconds of quiet before it, when the same voice spoke before.</summary>
    private void OnSaid(string text, float gap = float.MaxValue, DateTime? began = null)
    {
        if (DateTime.Now < _speakingUntil) return;
        // Whether it was called or awake counts for when the sentence began, however long it took to say and to understand.
        var (called, awake, late) = (_calledAt, _awakeUntil, DateTime.Now - (began ?? DateTime.Now));
        (_calledAt, _awakeUntil) = (called + late, awake + late);
        var wasCalled = WaitsForWords;
        _fate = "\u2713";
        var begun = gap < SameBreath ? _begun : null;
        _begun = null;
        if (!TakeMore(text, begun)) Take(text);
        if (_calledAt == called + late) _calledAt = called;
        if (_awakeUntil == awake + late) _awakeUntil = awake;
        host.Bar.StopThinking(wasCalled);
        _lately.Add((text, _fate));
        if (_lately.Count > 6) _lately.RemoveAt(0);
    }

    /// <summary>
    /// "Fill in this form." and, in the same breath, "My name is John": one request in two sentences. "Open Notepad."
    /// and "Write a list" are two, one after the other.
    /// </summary>
    private bool TakeMore(string text, string? begun)
    {
        if (begun is null || host.Bar.IsAsking || _name.After(text) is not null || PcSound.PlayedJustNow) return false;
        if (SpeechGate.IsFiller(text) || SpeechGate.IsStop(text) || SpeechGate.IsGoodbye(text) || SpeechGate.Answer(text) is not null) return false;
        // Of a small one the first half may be done by now, and what is a command of its own comes after it.
        if (BigWork.Named(begun) is null && !BigWork.Looks(begun) && (Grammar.Parse(begun) is not null || SpeechGate.IsCommand(text) || SpeechGate.GoesOn(text) is not null)) return false;
        _begun = $"{begun.TrimEnd('.')}{(begun.EndsWith('?') ? "" : ".")} {text}";
        host.Instead(_begun);
        return true;
    }

    private void Take(string text)
    {
        var called = WaitsForWords;
        var isBig = _bigNext && called;
        var rest = _name.After(text);
        if (rest is { Length: > 0 } && IsCall(rest)) rest = "";
        // Its own bell plays, so this comes before everything that ignores what is said while sound plays.
        if (IsRinging && SpeechGate.IsStop(rest ?? text)) { Quiet(); _fate = "\u2014 the bell stopped"; return; }

        if (host.Bar.IsAsking)
        {
            var answer = rest is { Length: > 0 } ? rest : text;
            // A film that says "yes" is not the person. With the name in front it is.
            if (PcSound.PlayedJustNow && (host.AsksForAgent || (rest is null && !called)))
            {
                if (SpeechGate.Answer(answer) is not null) host.Bar.Refuse(host.AsksForAgent ? "Something is playing on this PC. Turn that off and say it again, or click." : $"Something is playing on this PC. Say \u201C{_name.Name}, yes\u201D.");
                return;
            }
            if (!host.Bar.AnswerByVoice(answer) && rest is { Length: > 0 } && !SpeechGate.IsFiller(rest)) host.Instead(rest);
            return;
        }
        if (_oneSentence) End(finish: false);
        _bigNext = false;
        if (SpeechGate.IsGoodbye(rest ?? text) && (rest is not null || called || IsAwake))
        {
            _calledAt = _awakeUntil = default;
            host.Bar.Say("Bye.");
            return;
        }
        if (host.Session.IsRunning)
        {
            if (SpeechGate.IsStop(rest ?? text)) host.Stop();
            // "Taski, no…": it stops, and what comes next is what to do instead.
            else if ((rest is not null || called) && SpeechGate.Answer(rest ?? text) == false) { _calledAt = DateTime.Now; host.No(); }
            // "Taski, no, the other one": what is new takes the place of what it does now.
            else if ((rest is { Length: > 0 } || (called && rest is null)) && !SpeechGate.IsFiller(rest ?? text)) { _calledAt = default; host.Instead((rest ?? text).TrimEnd('.')); }
            // "Open Notepad" and, after a breath, "and then write a list".
            else if (rest is null && _byVoice && !PcSound.PlayedJustNow && (SpeechGate.GoesOn(text) ?? (IsCommand(text) ? text.TrimEnd('.') : null)) is { } more) host.Then(more);
            else if (rest is null) _fate = "\u2014 I was busy, so I left it";
            return;
        }
        var mode = host.Settings.Listening;
        var isSure = called || rest is not null;
        // A video that talks is nobody who asks for something. But whoever just spoke to it and hears music wants it louder,
        // softer or stopped, and the music is what it hears then.
        if (!isSure && host.Settings.IgnoreOwnSound && PcSound.PlayedJustNow && !(IsAwake && IsForPlayer(text)))
        {
            _fate = $"\u2014 sound was playing, so say \u201C{_name.Name}\u201D first";
            if (IsAwake && IsCommand(text)) host.Bar.Say($"Say \u201C{_name.Name}\u201D first.");
            return;
        }
        if (!isSure && mode != ListeningMode.Always && !(IsAwake && IsCommand(text)))
        {
            _fate = $"\u2014 without \u201C{_name.Name}\u201D, so I left it";
            // It was a command, and nothing would happen: whoever said it should know why.
            if (Grammar.Parse(text) is { Count: > 0 }) host.Bar.Say($"Say \u201C{_name.Name}\u201D first.");
            return;
        }
        _byVoice = true;
        if (rest is { Length: 0 }) { _calledAt = DateTime.Now; host.Warm(); host.Bar.Say("Yes?"); return; }
        var request = rest ?? text;
        // Only a new version that is on its way could be meant.
        if (SpeechGate.IsStop(request)) { host.Stop(); return; }
        if (SpeechGate.IsFiller(request)) return;
        _calledAt = default;
        request = request.TrimEnd('.');
        if (Text.Normalized(request) is "what did you hear" or "what have you heard" or "what did i say") { host.Bar.Tell(Lately); return; }
        if (Foreign.Asked(request) is { } language) { ListenFor(language); return; }
        // "Hey Taski, big job", and then a moment to think: the next sentence is the job.
        if (host.NeedsTheJob(request))
        {
            (_calledAt, _bigNext) = (DateTime.Now, true);
            host.Bar.Say("What is the big job?");
            return;
        }
        _begun = request;
        // While it is awake a command is for it, whether the name was said again or not: it may be a big job then too.
        host.Run(isBig && BigWork.Named(request) is null ? "big job: " + request : request, isSure || IsAwake);
    }

    /// <summary>"I speak Tamil".</summary>
    private void ListenFor(string language)
    {
        if (language.Length > 0 && !host.Store.HasGroup("whisper")) { host.OpenSettings("Voice"); host.Bar.Say("Get Whisper first, under Voice."); return; }
        host.Settings.Language = language;
        host.Settings.Save();
        host.Bar.Say(language.Length == 0 ? "I listen for English." : $"I listen for {Foreign.NameOf(language)} too.");
    }

    // Spoken replies: a voice of Windows, on this PC -------------------------------------------

    public async void Speak(Outcome outcome)
    {
        if (!host.Settings.SpeakReplies || outcome.Kind is OutcomeKind.Stopped or OutcomeKind.Declined || outcome.Message.Length == 0) return;
        try
        {
            // For work that is simply done, two short notes say as much as the word.
            if (outcome is { Kind: OutcomeKind.Done } and ({ Message: "Done." } or { IsBrief: true })) { Play(new MemoryStream(Chime.Value), 0.3); return; }
            _voice ??= new SpeechSynthesizer();
            var inHindi = Hindi.Has(outcome.Message);
            var voices = SpeechSynthesizer.AllVoices;
            // An English voice makes nothing of Hindi letters.
            if (inHindi && !voices.Any(v => v.Language.StartsWith("hi", StringComparison.OrdinalIgnoreCase))) { Play(new MemoryStream(Chime.Value), 0.3); return; }
            _voice.Voice = inHindi ? voices.First(v => v.Language.StartsWith("hi", StringComparison.OrdinalIgnoreCase)) : SpeechSynthesizer.DefaultVoice;
            using var speech = await _voice.SynthesizeTextToStreamAsync(Text.OneLine(outcome.Message, 600));
            var sound = new MemoryStream();
            await speech.AsStreamForRead().CopyToAsync(sound);
            sound.Position = 0;
            // 32000 bytes are one second, or less for better voices.
            Play(sound, sound.Length / 32000.0);
        }
        catch (Exception e) { Log.Write("speech", e.GetType().Name + ": " + e.Message); }
    }

    private void Play(Stream sound, double seconds)
    {
        Quiet();
        _player = new SoundPlayer(sound);
        _player.Load();
        // Its own voice is not a request.
        _speakingUntil = DateTime.Now + TimeSpan.FromSeconds(Math.Min(60, seconds + 0.4));
        _player.Play();
    }

    private static readonly Lazy<byte[]> Chime = new(() =>
    {
        const int rate = 22050;
        var samples = new short[rate / 4];
        for (var i = 0; i < samples.Length; i++)
        {
            var t = i / (double)rate;
            var (note, since) = t < 0.09 ? (1174.7, t) : (1568.0, t - 0.09);
            samples[i] = (short)(5200 * Math.Sin(2 * Math.PI * note * t) * Math.Min(1, since * 250) * Math.Exp(-since * 22));
        }
        var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write("RIFF"u8); w.Write(36 + samples.Length * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(samples.Length * 2);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return file.ToArray();
    });

    public void Quiet()
    {
        _player?.Stop();
        _player?.Dispose();
        _player = null;
        _speakingUntil = default;
        _ringing?.Stop();
        _ringing = null;
    }

    private DispatcherTimer? _ringing;
    public bool IsRinging => _ringing is not null;

    /// <summary>A timer is up. What is heard meanwhile is not ignored as its own voice: "stop" has to get through.</summary>
    public void Ring()
    {
        Quiet();
        _player = new SoundPlayer(new MemoryStream(Bell.Value));
        _player.Load();
        _player.PlayLooping();
        _ringing = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _ringing.Tick += (_, _) => Quiet();
        _ringing.Start();
    }

    /// <summary>The chime three times, then a breath.</summary>
    private static readonly Lazy<byte[]> Bell = new(() =>
    {
        var chime = Chime.Value;
        const int header = 44;
        var notes = chime.Length - header;
        var (gap, rest) = (22050 / 10 * 2, 22050 * 2 * 7 / 10);
        var sound = new byte[(notes + gap) * 3 + rest];
        for (var i = 0; i < 3; i++) Array.Copy(chime, header, sound, i * (notes + gap), notes);
        var file = new MemoryStream();
        using var w = new BinaryWriter(file);
        w.Write(chime, 0, header - 8);
        w.Write("data"u8); w.Write(sound.Length);
        w.Write(sound);
        w.Flush();
        var all = file.ToArray();
        BitConverter.TryWriteBytes(all.AsSpan(4), all.Length - 8);
        return all;
    });

    public void Dispose()
    {
        _held?.Stop();
        Quiet();
        _voice?.Dispose();
        _ears.Dispose();
    }
}
