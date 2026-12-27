using System.Diagnostics;
using System.Runtime.CompilerServices;
using Tasklark.Models;
using Tasklark.Voice;
using Tasklark.Win;

namespace Tasklark.Tests;

internal static class Setup
{
    /// <summary>Tests keep out of the person's own Tasklark folder.</summary>
    [ModuleInitializer]
    public static void Start()
    {
        Environment.SetEnvironmentVariable("TASKLARK_HOME", Path.Combine(Path.GetTempPath(), "tasklark-tests", "home"));
        // As the app's manifest does: real pixels, on every screen.
        SetProcessDpiAwarenessContext(-4);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(nint context);
}

/// <summary>
/// The real reader, mouse, keyboard and text recognition, on the window of Tasklark.Fixture. They move the
/// mouse and bring that window to the front, so they run only when TASKLARK_LIVE is 1.
/// </summary>
public sealed class LiveFact : FactAttribute
{
    public LiveFact() { if (Environment.GetEnvironmentVariable("TASKLARK_LIVE") != "1") Skip = "Set TASKLARK_LIVE=1 and leave the mouse alone."; }
}

public sealed class Fixture : IDisposable
{
    private readonly Process _process;
    public WindowsDesktop Desktop { get; }
    public WindowInfo Window { get; }

    public Fixture()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "Tasklark.slnx"))) folder = folder.Parent!;
        var dll = Directory.EnumerateFiles(Path.Combine(folder.FullName, "tests", "Tasklark.Fixture", "bin"), "Tasklark.Fixture.dll", SearchOption.AllDirectories).MaxBy(File.GetLastWriteTime)!;
        // The tests run in a host of their own, so .NET is found from where its libraries are.
        var dotnet = Path.GetFullPath(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet.exe"));
        _process = Process.Start(new ProcessStartInfo(dotnet, $"\"{dll}\"") { UseShellExecute = false })!;
        WindowInfo? window = null;
        for (var i = 0; i < 100 && window is null; i++)
        {
            Thread.Sleep(100);
            window = AppCatalog.Windows().FirstOrDefault(w => w.ProcessId == _process.Id && w.Title == "Tasklark Fixture");
        }
        Window = (window ?? throw new InvalidOperationException("The fixture window did not open.")) with { AppName = "Fixture", Exe = "fixture.exe" };
        Desktop = new WindowsDesktop();
        Thread.Sleep(300);
    }

    public void Dispose()
    {
        Desktop.Dispose();
        _process.Kill();
        _process.Dispose();
    }
}

/// <summary>The real PC, but with the fixture always in front: no other window is ever read or touched.</summary>
public sealed class Pinned(Fixture fixture) : IDesktop
{
    private WindowInfo Named(WindowInfo w) => w with { AppName = "Fixture", Exe = "fixture.exe" };
    public WindowInfo? FrontWindow() => fixture.Window;
    public WindowInfo? WindowOf(string app) => fixture.Window;
    public ScreenState Read(WindowInfo window) => fixture.Desktop.Read(fixture.Window) is var s ? s with { Window = Named(s.Window) } : null!;
    public Task<IReadOnlyList<TextLine>> ReadPictureAsync(WindowInfo window) => fixture.Desktop.ReadPictureAsync(fixture.Window);
    public byte[]? Picture(WindowInfo window, int maxWidth, IReadOnlyList<Mark>? marks) => fixture.Desktop.Picture(fixture.Window, maxWidth, marks);
    public IReadOnlyList<WindowInfo> Windows() => [fixture.Window];
    public IReadOnlyList<MenuCommand> Menus(WindowInfo window) => fixture.Desktop.Menus(fixture.Window);
    public (int X, int Y) Pointer() => fixture.Desktop.Pointer();
    public bool IsSystemPromptShowing() => fixture.Desktop.IsSystemPromptShowing();
    public bool IsStill(Element element) => fixture.Desktop.IsStill(element);
    public Task<StepResult> PerformAsync(Step step, ScreenState screen, CancellationToken ct) => fixture.Desktop.PerformAsync(step, screen, ct);
    public async Task<WindowInfo?> SettleAsync(WindowInfo before, Step step, CancellationToken ct) { await Task.Delay(250, ct); return fixture.Window; }
}

public sealed class LiveTests(Fixture fixture) : IClassFixture<Fixture>
{
    private readonly Pinned _desktop = new(fixture);
    private readonly FakePerson _person = new();
    private readonly FakeModel _model = new();

    private async Task<Outcome> Run(string request)
    {
        var folder = Path.Combine(Path.GetTempPath(), "tasklark-tests", Guid.NewGuid().ToString("n"));
        var settings = Settings.Load(Path.Combine(folder, "settings.json"));
        var session = new Session(_desktop, _model, () => Rig.Apps, Keymap.Default, settings, _person, new History(settings, Path.Combine(folder, "h.jsonl")));
        return await session.RunAsync(request, new CancellationTokenSource(20000).Token);
    }

    private ScreenState Screen => _desktop.Read(fixture.Window);
    private string Status => Screen.Items.First(i => i.Label.StartsWith("Status:", StringComparison.Ordinal)).Label;
    private Element The(string role, string label) => Screen.Items.First(i => i.Role == role && i.Label == label);

    /// <summary>What Claude clicks at x and y on a picture has to be what stands there on the screen.</summary>
    [LiveFact]
    public void APlaceOnThePictureIsTheSamePlaceInTheWindow()
    {
        WindowsDesktop.Activate(fixture.Window.Handle);
        Thread.Sleep(400);
        var bounds = fixture.Desktop.Read(fixture.Window).Window.Bounds;
        using var picture = new System.Drawing.Bitmap(new MemoryStream(fixture.Desktop.Picture(fixture.Window, 100_000)!));
        Assert.Equal((bounds.Width, bounds.Height), (picture.Width, picture.Height));
        using var screen = new System.Drawing.Bitmap(bounds.Width, bounds.Height);
        using (var g = System.Drawing.Graphics.FromImage(screen)) g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, screen.Size);
        int same = 0, all = 0;
        for (var y = 12; y < bounds.Height - 12; y += 7)
            for (var x = 12; x < bounds.Width - 12; x += 7, all++)
                if (picture.GetPixel(x, y) is var a && screen.GetPixel(x, y) is var b && Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 60) same++;
        Assert.InRange(same / (double)all, 0.97, 1);
    }

    [LiveFact]
    public void ReadsTheWindow()
    {
        var clock = Stopwatch.StartNew();
        var screen = Screen;
        Assert.InRange(clock.ElapsedMilliseconds, 0, 1500);
        Assert.Contains(screen.Items, i => i is { Role: "button", Label: "Save" });
        Assert.Contains(screen.Items, i => i is { Role: "check box", Label: "Dark mode", On: not null });
        Assert.Contains(screen.Items, i => i is { Role: "list item", Label: "Place 1" });
        Assert.True(screen.Partial);
        var secret = The("edit", "Password");
        Assert.True(secret.IsPassword);
        Assert.Null(secret.Value);
        Assert.DoesNotContain(screen.Items, i => i.Label.Contains("hunter2") || i.Value?.Contains("hunter2") == true);
    }

    [LiveFact]
    public async Task Clicks()
    {
        Assert.Equal(OutcomeKind.Done, (await Run("click save")).Kind);
        Assert.Equal("Status: saved", Status);
        await Run("click edit for the green teapot");
        Assert.Equal("Status: edit green teapot", Status);
    }

    [LiveFact]
    public async Task AsksBeforeDeleting()
    {
        _person.Confirms = false;
        await Run("click delete");
        Assert.NotEqual("Status: deleted", Status);
        _person.Confirms = true;
        await Run("click delete");
        Assert.Equal("Status: deleted", Status);
    }

    [LiveFact]
    public async Task Types()
    {
        await Run("type Riga, L\u0101\u010Dpl\u0113\u0161a 12 into the city field");
        Assert.Equal("Riga, L\u0101\u010Dpl\u0113\u0161a 12", The("edit", "City").Value);
        var notes = Screen.Items.First(i => i is { IsField: true, Label: "Notes" });
        Assert.True((await _desktop.PerformAsync(new Step.Type("first line\nsecond line", notes), Screen, default)).Ok);
        await Task.Delay(200);
        Assert.Equal("first line second line", string.Join(' ', (Screen.Items.First(i => i is { IsField: true, Label: "Notes" }).Value ?? "").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)));
        Assert.Contains("secret", (await Run("type hello into the password field")).Message);
    }

    [LiveFact]
    public async Task Switches()
    {
        await Run("turn on dark mode");
        Assert.Equal("Status: dark", Status);
        Assert.Equal("Dark mode is already on.", (await Run("turn on dark mode")).Message);
        await Run("turn off dark mode");
        Assert.Equal("Status: light", Status);
    }

    [LiveFact]
    public async Task ScrollsAndFindsARowFurtherDown()
    {
        _model.Picks["choose place 40"] = (null, 0.9);
        var outcome = await Run("choose place 40");
        Assert.Equal(OutcomeKind.Done, outcome.Kind);
        Assert.Equal("Status: chose Place 40", Status);
    }

    [LiveFact]
    public async Task ReadsTextOffThePicture()
    {
        _model.Picks["click start game"] = (null, 0.9);
        await Run("click start game");
        Assert.Equal(Harm.Unknown, Assert.Single(_person.Harms));
        Assert.Equal("Status: game started", Status);
    }
}

/// <summary>The real models, when they are downloaded: TASKLARK_MODELS names the folder they are in.</summary>
public sealed class ModelFact : FactAttribute
{
    public static string? Folder => Environment.GetEnvironmentVariable("TASKLARK_MODELS");
    public ModelFact() { if (Folder is null) Skip = "Set TASKLARK_MODELS to the folder of the downloaded models."; }
}

public class RealModelTests
{
    [ModelFact]
    public async Task GemmaPicksAndAnswers()
    {
        using var model = new LlamaModel(new ModelStore(ModelFact.Folder), () => new Settings());
        var controls = new[] { "New mail", "Archive", "Reply", "Forward", "Dana Whitfield, Invoice 2231" }.Select(l => new Element("button", l)).ToList();
        var pick = await model.DecideAsync(controls, "answer this message", default);
        Assert.Equal(2, pick.Index);
        Assert.InRange(pick.P, 0.3, 1.001);

        var screen = new ScreenState(new WindowInfo(1, 1, "Boarding pass", "a.exe", "Travel"), [new Element("text", "Flight BT 641 to Oslo"), new Element("text", "Gate B7, boarding at 14:25")]);
        var pieces = 0;
        var answer = await model.GenerateAsync(Prompts.AnswerInstructions(screen), "when do I have to be at the gate?", 60, _ => pieces++, default);
        Assert.Contains("14:25", answer);
        Assert.True(pieces > 1);
    }

    private static async Task<float[]> SpokenAsync(string text)
    {
        using var voice = new global::Windows.Media.SpeechSynthesis.SpeechSynthesizer();
        var english = global::Windows.Media.SpeechSynthesis.SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.StartsWith("en", StringComparison.Ordinal));
        if (english is not null) voice.Voice = english;
        using var speech = await voice.SynthesizeTextToStreamAsync(text);
        var sound = new MemoryStream();
        await System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(speech).CopyToAsync(sound);
        sound.Position = 0;
        using var reader = new NAudio.Wave.WaveFileReader(sound);
        var samples = new List<float>();
        while (reader.ReadNextSampleFrame() is { } frame) samples.Add(frame[0]);
        var rate = reader.WaveFormat.SampleRate;
        // To 16000 a second, between the two nearest.
        return [.. Enumerable.Range(0, (int)(samples.Count * 16000L / rate) - 1).Select(i =>
        {
            var x = i * (double)rate / 16000;
            return (float)(samples[(int)x] * (1 - x % 1) + samples[Math.Min(samples.Count - 1, (int)x + 1)] * (x % 1));
        })];
    }

    /// <summary>A television in the room never falls silent. The one who speaks to the PC is heard all the same, and the end of it too.</summary>
    [ModelFact]
    public async Task ACommandIsHeardOverATelevision()
    {
        var television = await SpokenAsync("The council met again on Thursday evening to talk about the new bridge across the river, and most people who live nearby said that they would rather have a quiet street than a faster way into town, while the mayor promised that nothing will be decided before the summer and that everyone can still write a letter.");
        var command = await SpokenAsync("Hey Taski, open the calculator.");
        var room = Array.ConvertAll(television, s => s * 0.1f);
        for (var i = 0; i < command.Length; i++) room[16000 * 6 + i] += command[i];

        using var input = new VoiceInput(new ModelStore(ModelFact.Folder)) { Matters = text => new WakeName(null).After(text) is not null };
        var said = new TaskCompletionSource<(string Text, int At)>();
        var at = 0;
        input.Said += text => { if (new WakeName(null).After(text) is { } rest) said.TrySetResult((rest, at)); };
        // As fast as a person speaks, since the end of it is what counts.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var piece in room.Chunk(512))
        {
            at += piece.Length;
            if (at / 16.0 - clock.ElapsedMilliseconds is > 1 and var early) await Task.Delay((int)early);
            input.Feed(piece);
            if (said.Task.IsCompleted) break;
        }
        var heard = await said.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("open the calculator", Text.Normalized(heard.Text));
        Assert.InRange((heard.At - 16000 * 6 - command.Length) / 16000.0, -0.5, 2);
    }

    /// <summary>
    /// A song with a voice in it, from the PC's own loudspeakers, half as loud as the person. Silero hears speech in all
    /// of it; how loud the PC plays tells the song from the person.
    /// </summary>
    [ModelFact]
    public async Task ACommandIsHeardOverMusic()
    {
        const int rate = 16000;
        var song = await SpokenAsync("Turn the lights down low, we can dance until the morning, hold me close and never let me go, the city sleeps but we are wide awake, oh oh oh, under the stars tonight.");
        var command = await SpokenAsync("Hey Taski, turn it up.");
        var music = new float[rate * 16];
        for (var i = 0; i < music.Length; i++)
        {
            var t = i / (double)rate;
            var beat = t % 0.5;
            music[i] = (float)((Math.Sin(2 * Math.PI * 220 * t) + Math.Sin(2 * Math.PI * 329.63 * t)) * 0.2 + Math.Sin(2 * Math.PI * 55 * beat) * Math.Exp(-beat * 6) * 0.5 + song[i % song.Length]);
        }
        static double Loud(IEnumerable<float> sound) => Math.Sqrt(sound.Where(s => Math.Abs(s) > 0.01).Average(s => (double)s * s));
        var scale = (float)(0.5 * Loud(command) / Loud(music));
        var (start, end) = (rate * 6, rate * 6 + Array.FindLastIndex(command, s => Math.Abs(s) > 0.01f));
        var name = new WakeName(null);
        var played = 0f;
        using var input = new VoiceInput(new ModelStore(ModelFact.Folder))
        {
            Matters = text => name.After(text) is not null,
            QuietAfter = text => SpeechGate.QuietAfter(text, Rig.Apps, name),
            IsCall = text => name.After(text) is { Length: 0 },
            Speaker = () => played,
        };
        var (said, at, calledAt) = (new TaskCompletionSource<(string Text, int At)>(), 0, -rate * 100);
        // As the app does: the name alone, and the next sentence is the request.
        input.Said += text =>
        {
            if (name.After(text) is { Length: 0 }) calledAt = at;
            else if ((name.After(text) ?? (at - calledAt < rate * 8 ? text : null)) is { } rest && at > start) said.TrySetResult((rest, at));
        };
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < music.Length && !said.Task.IsCompleted; i += 512)
        {
            var piece = new float[512];
            for (var j = 0; j < 512; j++) piece[j] = music[i + j] * scale + (i + j >= start && i + j - start < command.Length ? command[i + j - start] : 0);
            // The loudspeaker at half volume: how loud the microphone hears it is learnt.
            played = music.AsSpan(i, 512).ToArray().Max(Math.Abs) * 0.5f;
            at = i + 512;
            if (at / 16.0 - clock.ElapsedMilliseconds is > 1 and var early) await Task.Delay((int)early);
            input.Feed(piece);
        }
        var heard = await said.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("turn it up", Text.Normalized(heard.Text));
        Assert.InRange((heard.At - end) / (double)rate, -0.5, 1.2);
    }

    [ModelFact]
    public async Task ParakeetHearsAWindowsVoice()
    {
        var at16k = await SpokenAsync("Hey Taski, open the calculator.");
        using var input = new VoiceInput(new ModelStore(ModelFact.Folder));
        var said = new TaskCompletionSource<string>();
        input.Said += said.SetResult;
        // As the microphone would, with quiet before and after.
        foreach (var piece in new float[16000].Concat(at16k).Concat(new float[16000 * 2]).Chunk(512)) input.Feed(piece);
        var text = await said.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Contains("open the calculator", new WakeName(null).After(text) ?? "(no wake phrase in: " + text + ")", StringComparison.OrdinalIgnoreCase);
    }
}
