using System.Diagnostics;
using System.Text.RegularExpressions;
using Tasklark.Win;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Tasklark.Voice;

/// <summary>
/// Whisper on this PC: some hundred languages, slower than the recognizers that hear every sentence. So it is asked only
/// for a sentence that they made nothing of, and it is told the language: finding that out takes it five times as long,
/// and for a few words it is often wrong.
/// </summary>
public sealed class WhisperEar(string path, bool useGpu) : IDisposable
{
    private const int Rate = VoiceInput.Rate;
    /// <summary>Longer than that for one second of sound, and nobody would wait for it.</summary>
    private static readonly TimeSpan TooSlow = TimeSpan.FromSeconds(3);

    private readonly SemaphoreSlim _one = new(1, 1);
    private WhisperFactory? _factory;
    private bool _disposed;

    /// <summary>Loaded, and quick enough on this PC.</summary>
    public bool IsReady { get; private set; }

    public async Task LoadAsync()
    {
        await _one.WaitAsync();
        try
        {
            if (_disposed || _factory is not null) return;
            RuntimeOptions.RuntimeLibraryOrder = useGpu ? [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu] : [RuntimeLibrary.Cpu];
            _factory = WhisperFactory.FromPath(path, new WhisperFactoryOptions { UseGpu = useGpu, UseFlashAttention = true });
            await WriteAsync(_factory, new float[Rate], "en", SecondEar.Quick);
            // The first time the graphics chip builds its programs.
            var clock = Stopwatch.StartNew();
            await WriteAsync(_factory, new float[Rate], "en", SecondEar.Quick);
            IsReady = clock.Elapsed < TooSlow;
            Log.Write("whisper", $"{RuntimeOptions.LoadedLibrary}, {clock.ElapsedMilliseconds} ms for a second of sound{(IsReady ? "" : ": too slow, not used")}");
        }
        catch (Exception e) { Log.Write("whisper", e.GetType().Name + ": " + e.Message); }
        finally { _one.Release(); }
    }

    /// <summary>`isWanted`: whether the answer is still of use once its turn comes; the person may have gone on speaking.</summary>
    public async Task<string> HearAsync(float[] samples, string language, int seconds, Func<bool> isWanted)
    {
        if (!IsReady) return "";
        await _one.WaitAsync();
        try { return _disposed || _factory is null || !isWanted() ? "" : Once(await WriteAsync(_factory, samples, language, seconds)); }
        finally { _one.Release(); }
    }

    private static async Task<string> WriteAsync(WhisperFactory factory, float[] samples, string language, int seconds)
    {
        // Less than a second it takes for nothing.
        var sound = samples.Length < Rate * 11 / 10 ? [.. samples, .. new float[Rate * 11 / 10 - samples.Length]] : samples;
        // It looks at half a minute whatever there is. With ten seconds it is done in a third of the time, but mishears more.
        var window = Math.Clamp(sound.Length / 320 + 64, seconds * 50, 1500);
        await using var writer = factory.CreateBuilder().WithThreads(4).WithNoContext().WithSingleSegment().WithTemperature(0).WithTemperatureInc(0)
            .WithAudioContextSize(window).WithMaxTokensPerSegment(24 + sound.Length * 24 / Rate).WithLanguage(language).Build();
        var text = "";
        await foreach (var part in writer.ProcessAsync(sound)) text += part.Text;
        return text;
    }

    private static readonly Regex Aside = new(@"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|[♪♫]", RegexOptions.CultureInvariant);

    /// <summary>
    /// With so short a sound it may get stuck: "close it. close it. close it." was said once, and "stopppppp" was "stop".
    /// Not every language has spaces, so letters are compared and not words.
    /// </summary>
    public static string Once(string text)
    {
        // "(music)" and "[applause]" were not said.
        text = string.Join(' ', Aside.Replace(text, " ").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var wasStuck = false;
        for (var from = 0; from < text.Length - 3; from++)
            for (var unit = 1; unit <= Math.Min(80, text.Length - from - 1); unit++)
            {
                // A space or a full stop between two of the same is part of the unit, but may be missing after the last one.
                var same = 0;
                while (from + unit + same < text.Length && char.ToLowerInvariant(text[from + unit + same]) == char.ToLowerInvariant(text[from + same])) same++;
                var toTheEnd = from + unit + same >= text.Length - 1;
                // "ha ha" and "bye bye" are said; the same four times is not, nor is a whole sentence twice.
                if (same < unit * 3 && !(toTheEnd && (unit >= 8 && same >= Math.Max(8, unit / 2) || unit >= 5 && same >= unit * 3 / 2))) continue;
                if (text.AsSpan(from, unit).IndexOfAnyExceptInRange('0', '9') < 0) continue;
                wasStuck = true;
                text = text[..(from + unit)] + (toTheEnd ? "" : text[(from + unit + same)..]);
                break;
            }
        text = text.Trim();
        // Stuck from the start: that was no word.
        return text.Count(char.IsLetterOrDigit) < (wasStuck && !text.Any(c => c is >= '\u3040' and <= '\uD7AF') ? 3 : 2) ? "" : text;
    }

    public void Dispose()
    {
        _one.Wait();
        try { (_disposed, IsReady) = (true, false); _factory?.Dispose(); }
        finally { _one.Release(); }
    }
}
