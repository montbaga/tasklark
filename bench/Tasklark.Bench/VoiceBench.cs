using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Tasklark;
using Tasklark.Models;
using Tasklark.Voice;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;

/// <summary>
/// Has the voices of Windows say each line and gives the sound to the same code that hears the microphone:
/// `accuracy` as fast as it goes, `time` in real time, from the last sound of the speaker to the words.
/// </summary>
internal static class VoiceBench
{
    private const int Rate = VoiceInput.Rate;
    private sealed record Clip(string Line, string Voice, double Speed, string Noise, float[] Samples, int End);

    public static async Task<int> RunAsync(string[] file, string mode, int each)
    {
        var lines = file.Where(l => l.Trim().Length > 0 && l[0] != '#').Select(l => l.Split('\t') is { Length: > 1 } parts ? parts[1] : l.Trim()).Where((_, i) => i % each == 0).ToList();
        using var voice = new VoiceInput(new ModelStore(), int.TryParse(Environment.GetEnvironmentVariable("TASKLARK_THREADS"), out var threads) ? threads : null, Environment.GetEnvironmentVariable("TASKLARK_HINDI") == "1");
        // Without apps of its own a request to open one would never count as whole.
        var apps = new AppIndex(new[] { "Notepad", "Calculator", "Settings", "File Explorer", "Microsoft Edge", "Mail", "Safari", "Notes" }.Select(a => new AppRef(a, a)), new AppRef("Microsoft Edge", "Microsoft Edge"));
        voice.Choose = (other, hindi) => Hindi.Choose(other, hindi, new WakeName(WakeName.Default), apps);
        voice.QuietAfter = text => SpeechGate.QuietAfter(text, apps, new WakeName(WakeName.Default));
        voice.Transcribe(new float[Rate]);
        if (mode is "" or "accuracy") await AccuracyAsync(voice, lines);
        if (mode is "" or "time") await TimeAsync(voice, lines);
        if (mode.StartsWith("name", StringComparison.Ordinal)) await NameAsync(voice, lines, mode.Split(':') is { Length: > 1 } chosen ? chosen[1] : WakeName.Default);
        return 0;
    }

    private static async Task AccuracyAsync(VoiceInput voice, List<string> lines)
    {
        var results = new List<(string Noise, int Errors, int Words, bool Same)>();
        var times = new List<double>();
        foreach (var clip in await ClipsAsync(lines, 1.0, 1.3))
        {
            var clock = Stopwatch.StartNew();
            var heard = voice.Transcribe(clip.Samples);
            times.Add(clock.Elapsed.TotalMilliseconds);
            var (said, got) = (Spoken(clip.Line), Spoken(heard));
            var errors = Distance(said, got);
            results.Add((clip.Noise, errors, said.Count, errors == 0));
            if (errors > 0) Console.WriteLine($"   {clip.Noise,-5} {clip.Voice} x{clip.Speed}: {clip.Line} -> {heard}");
        }
        foreach (var set in results.GroupBy(r => r.Noise).Append(results.GroupBy(_ => "all").Single()))
            Console.WriteLine($"{set.Key,-6} {set.Count()} clips: word error rate {(double)set.Sum(r => r.Errors) / set.Sum(r => r.Words):0.000}, {100.0 * set.Count(r => r.Same) / set.Count():0.0} % without a mistake");
        times.Sort();
        Console.WriteLine($"writing one clip down: median {times[times.Count / 2]:0} ms, 9 of 10 within {times[times.Count * 9 / 10]:0} ms");
    }

    /// <summary>`name:Taski`: how often a sentence with the name in front is taken, and one without it is not.</summary>
    private static async Task NameAsync(VoiceInput voice, List<string> lines, string chosen)
    {
        var name = new WakeName(chosen);
        int called = 0, taken = 0, others = 0, wrong = 0;
        foreach (var clip in await ClipsAsync([.. lines.Select((line, i) => (i % 3 == 0 ? "" : i % 3 == 1 ? "Hey " : "Okay ") + $"{name.Name}, {line}")], 1.0))
        {
            var heard = voice.Transcribe(clip.Samples);
            called++;
            if (name.After(heard) is { Length: > 0 }) taken++;
            else Console.WriteLine($"   missed {clip.Noise,-5} {clip.Line} -> {heard}");
        }
        foreach (var clip in await ClipsAsync(lines, 1.0))
        {
            var heard = voice.Transcribe(clip.Samples);
            others++;
            if (name.After(heard) is null) continue;
            wrong++;
            Console.WriteLine($"   wrong  {clip.Noise,-5} {clip.Line} -> {heard}");
        }
        Console.WriteLine($"{name.Name}: heard in {taken} of {called} clips ({100.0 * taken / called:0} %), and in {wrong} of {others} without it");
    }

    private static async Task TimeAsync(VoiceInput voice, List<string> lines)
    {
        var results = new List<(string Noise, double Ms, bool Whole)>();
        var said = new TaskCompletionSource<string>();
        voice.Said += text => said.TrySetResult(text);
        var clips = (await ClipsAsync(lines, 1.0)).Where((c, i) => c.Noise != "hum" && (i / 3) % 3 == lines.IndexOf(c.Line) % 3).ToList();
        foreach (var clip in clips)
        {
            said = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var clock = Stopwatch.StartNew();
            const int Piece = 512;
            for (var at = 0; !said.Task.IsCompleted && at < clip.End + Rate * 3; at += Piece)
            {
                // As a microphone does it: a piece arrives once it has been spoken.
                var wait = (at + Piece) * 1000.0 / Rate - clock.Elapsed.TotalMilliseconds;
                if (wait > 1) await Task.WhenAny(said.Task, Task.Delay((int)wait));
                var piece = new float[Piece];
                if (at < clip.Samples.Length) Array.Copy(clip.Samples, at, piece, 0, Math.Min(Piece, clip.Samples.Length - at));
                voice.Feed(piece);
            }
            var heard = await Task.WhenAny(said.Task, Task.Delay(2000)) == said.Task ? said.Task.Result : "";
            var ms = clock.Elapsed.TotalMilliseconds - clip.End * 1000.0 / Rate;
            var good = Distance(Spoken(clip.Line), Spoken(heard)) == 0;
            results.Add((clip.Noise, ms, good));
            Console.WriteLine($"{(good ? "ok   " : "WRONG")} {ms,5:0} ms {clip.Noise,-5} {clip.Line}{(good ? "" : " -> " + heard)}");
        }
        foreach (var set in results.GroupBy(r => r.Noise))
        {
            var times = set.Select(r => r.Ms).Order().ToList();
            Console.WriteLine($"{set.Key,-6} {times.Count} clips in real time: from the last sound to the words, median {times[times.Count / 2]:0} ms, 9 of 10 within {times[times.Count * 9 / 10]:0} ms; {set.Count(r => r.Whole)} without a mistake");
        }
    }

    private static async Task<List<Clip>> ClipsAsync(List<string> lines, params double[] speeds)
    {
        var clips = new List<Clip>();
        foreach (var line in lines)
            foreach (var voice in SpeechSynthesizer.AllVoices.Where(v => v.Language.StartsWith("en", StringComparison.Ordinal)))
                foreach (var speed in speeds)
                {
                    var clean = await SayAsync(line, voice, speed);
                    var end = Array.FindLastIndex(clean, s => Math.Abs(s) > 0.01f) + 1;
                    clips.Add(new(line, voice.DisplayName, speed, "clean", clean, end));
                    foreach (var noise in new[] { "pink", "hum" }) clips.Add(new(line, voice.DisplayName, speed, noise, WithNoise(clean, end, noise), end));
                }
        return clips;
    }

    private static async Task<float[]> SayAsync(string line, VoiceInformation voice, double speed)
    {
        using var speaker = new SpeechSynthesizer { Voice = voice };
        speaker.Options.SpeakingRate = speed;
        using var stream = await speaker.SynthesizeTextToStreamAsync(line);
        var buffer = new Windows.Storage.Streams.Buffer((uint)stream.Size);
        await stream.ReadAsync(buffer, (uint)stream.Size, InputStreamOptions.None);
        using var wave = new NAudio.Wave.WaveFileReader(new MemoryStream(buffer.ToArray()));
        var samples = new List<float>();
        while (wave.ReadNextSampleFrame() is { } frame) samples.Add(frame[0]);
        // Half a second of quiet in front, as before somebody speaks; straight lines between samples will do at these rates.
        var step = (double)wave.WaveFormat.SampleRate / Rate;
        var result = new float[Rate / 2 + (int)(samples.Count / step)];
        for (var i = Rate / 2; i < result.Length; i++)
        {
            var at = (i - Rate / 2) * step;
            var j = Math.Min((int)at, samples.Count - 2);
            result[i] = (float)(samples[j] + (samples[j + 1] - samples[j]) * (at - j));
        }
        return result;
    }

    /// <summary>10 dB below the voice, the same noise each time.</summary>
    private static float[] WithNoise(float[] clean, int end, string kind)
    {
        var random = new Random(7);
        var noise = new double[clean.Length + Rate];
        double a = 0, b = 0, c = 0;
        for (var i = 0; i < noise.Length; i++)
        {
            var white = random.NextDouble() * 2 - 1;
            (a, b, c) = (0.99765 * a + white * 0.0990460, 0.96300 * b + white * 0.2965164, 0.57000 * c + white * 1.0526913);
            noise[i] = kind == "pink" ? a + b + c + white * 0.1848 : Math.Sin(2 * Math.PI * 50 * i / Rate) + 0.5 * Math.Sin(2 * Math.PI * 150 * i / Rate) + 0.2 * white;
        }
        static double Power(IEnumerable<double> s) => s.Average(x => x * x);
        var gain = Math.Sqrt(Power(clean.Take(end).Skip(Rate / 2).Select(x => (double)x)) / Power(noise) / 10);
        return [.. noise.Select((n, i) => (float)Math.Clamp(n * gain + (i < clean.Length ? clean[i] : 0), -1, 1))];
    }

    /// <summary>The words, whatever way they are written: "F5" and "F 5", "press 7" and "press seven".</summary>
    private static List<string> Spoken(string text)
    {
        string[] digits = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine"];
        var spaced = System.Text.RegularExpressions.Regex.Replace(text, @"(?<=\p{L})(?=\d)|(?<=\d)(?=\p{L})", " ");
        return [.. Text.Words(spaced).Select(w => w.Length == 1 && char.IsDigit(w[0]) ? digits[w[0] - '0'] : w)];
    }

    private static int Distance(List<string> a, List<string> b)
    {
        var row = Enumerable.Range(0, b.Count + 1).ToArray();
        for (var i = 1; i <= a.Count; i++)
        {
            var corner = row[0]++;
            for (var j = 1; j <= b.Count; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                corner = above;
            }
        }
        return row[b.Count];
    }
}
