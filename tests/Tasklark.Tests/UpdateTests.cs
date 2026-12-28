using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Tasklark.Models;
using Tasklark.Setup;
using Tasklark.Voice;
using Tasklark.Win;

namespace Tasklark.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Files = Updates.Project + "/releases/download/";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tasklark-tests", Guid.NewGuid().ToString("n"));

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    /// <summary>GitHub, as far as Tasklark knows it.</summary>
    private sealed class GitHub(byte[] setup) : HttpMessageHandler
    {
        public string Tag = "v9.1.0", Digest = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(setup)), Place = Files + "v9.1.0/Tasklark-Setup.exe";
        public bool IsGone;
        public int BreakAt;
        public List<string> Asked { get; } = [];

        public string Answer => JsonSerializer.Serialize(new
        {
            tag_name = Tag, draft = false, prerelease = false,
            assets = new object[] { new { name = "Tasklark-win-x64.zip", size = 5, digest = "sha256:" + new string('1', 64), browser_download_url = Files + "x.zip" }, new { name = "Tasklark-Setup.exe", size = setup.Length, digest = Digest, browser_download_url = Place } },
        });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            Asked.Add($"{request.RequestUri} {request.Headers.UserAgent}");
            if (IsGone) throw new HttpRequestException("no such host");
            if (request.RequestUri!.Host == "api.github.com") return new(HttpStatusCode.OK) { Content = new StringContent(Answer) };
            var from = (int)(request.Headers.Range?.Ranges.First().From ?? 0);
            var body = setup[from..];
            if (BreakAt > 0) (body, BreakAt) = (body[..BreakAt], 0);
            return new(from == 0 ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body) };
        }
    }

    private (Updates, GitHub, byte[]) Make(byte[]? setup = null, string now = "0.4.0")
    {
        setup ??= RandomNumberGenerator.GetBytes(300_000);
        var github = new GitHub(setup);
        return (new Updates(Version.Parse(now), _folder, github), github, setup);
    }

    [Fact]
    public async Task ItFindsAndGetsTheNewVersion()
    {
        var (updates, github, setup) = Make();
        github.BreakAt = 100_000;
        var states = new List<UpdateState>();
        updates.Changed += () => states.Add(updates.State);
        await updates.AskAsync();
        Assert.Equal(("9.1.0", "https://github.com/montbaga/tasklark/releases/tag/v9.1.0"), (updates.New!.Name, updates.New.Page));
        var file = await updates.GetAsync();
        Assert.Equal(setup, File.ReadAllBytes(file!));
        Assert.Equal([UpdateState.Asking, UpdateState.There, UpdateState.Getting, UpdateState.There], states);
        Assert.Equal(1, updates.Share);
        // The number of the version, and nothing about the person or the PC.
        Assert.Equal("https://api.github.com/repos/montbaga/tasklark/releases/latest Tasklark", github.Asked[0]);
    }

    [Theory]
    [InlineData("0.4.0", "v0.4.0", UpdateState.Newest)]
    [InlineData("0.4.0", "v0.3.9", UpdateState.Newest)]
    [InlineData("0.4.0", "v0.4.1", UpdateState.There)]
    [InlineData("0.9.0", "v0.10.0", UpdateState.There)]
    [InlineData("0.4.0.0", "0.4.0", UpdateState.Newest)]
    public async Task OnlyAHigherNumberIsNew(string now, string tag, UpdateState then)
    {
        var (updates, github, _) = Make(now: now);
        github.Tag = tag;
        await updates.AskAsync();
        Assert.Equal(then, updates.State);
    }

    [Fact]
    public async Task WithoutTheInternetItSaysSo()
    {
        var (updates, github, _) = Make();
        github.IsGone = true;
        await updates.AskAsync();
        Assert.Equal((UpdateState.Failed, "I can't reach GitHub now. Try again later."), (updates.State, updates.Problem));
        // What it knew already stays.
        github.IsGone = false;
        await updates.AskAsync();
        github.IsGone = true;
        await updates.AskAsync();
        Assert.Equal((UpdateState.There, "9.1.0"), (updates.State, updates.New!.Name));
    }

    [Theory]
    [InlineData("\"draft\":false", "\"draft\":true")]
    [InlineData("\"prerelease\":false", "\"prerelease\":true")]
    [InlineData("v9.1.0\",\"draft", "v9.1.0-beta\",\"draft")]
    [InlineData("v9.1.0\",\"draft", "nightly\",\"draft")]
    [InlineData("Tasklark-Setup.exe\",\"size", "Other-Setup.exe\",\"size")]
    [InlineData("github.com/montbaga/tasklark/releases/download/v9.1.0", "github.com/somebody/tasklark/releases/download/v9.1.0")]
    [InlineData("github.com/montbaga/tasklark/releases/download/v9.1.0", "example.invalid/montbaga/tasklark/releases/download/v9.1.0")]
    [InlineData("\"digest\":\"sha256:", "\"digest\":\"md5:")]
    [InlineData("\"assets\"", "\"other\"")]
    public void WhatCannotBeCheckedIsNoUpdate(string from, string to)
    {
        var json = new GitHub([1, 2, 3]).Answer;
        Assert.NotNull(Updates.Read(json));
        Assert.Contains(from, json);
        Assert.Null(Updates.Read(json.Replace(from, to)));
    }

    [Fact]
    public async Task AWrongFileIsThrownAway()
    {
        var (updates, github, _) = Make();
        github.Digest = "sha256:" + new string('0', 64);
        await updates.AskAsync();
        Assert.Null(await updates.GetAsync());
        Assert.Contains("did not arrive as expected", updates.Problem);
        Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "updates")));
        Assert.Equal(UpdateState.There, updates.State);
    }

    [Fact]
    public async Task AStoppedDownloadIsNoProblem()
    {
        var (updates, _, _) = Make();
        await updates.AskAsync();
        updates.Changed += () => { if (updates.State == UpdateState.Getting) updates.Stop(); };
        Assert.Null(await updates.GetAsync());
        Assert.Equal((UpdateState.There, null), (updates.State, updates.Problem));
    }

    [Fact]
    public async Task ASetupThatWasSwappedDoesNotRun()
    {
        var (updates, _, _) = Make();
        await updates.AskAsync();
        var file = await updates.GetAsync();
        File.WriteAllBytes(file!, [1, 2, 3]);
        await updates.PlaceAsync(file!);
        Assert.Contains("thrown away", updates.Problem);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task ASetupThatLeavesTheOldOneRunningSaysSo()
    {
        // Any small program that ends by itself will do.
        var (updates, _, _) = Make(File.ReadAllBytes(Path.Combine(Environment.SystemDirectory, "where.exe")));
        await updates.AskAsync();
        var file = await updates.GetAsync();
        await updates.PlaceAsync(file!);
        Assert.Equal((UpdateState.There, "The new version could not be put in place. This one goes on."), (updates.State, updates.Problem));
    }

    [Fact]
    public void WhatIsOverIsTidied()
    {
        var place = Directory.CreateDirectory(Path.Combine(_folder, "updates")).FullName;
        foreach (var name in (string[])["Tasklark-Setup-0.3.0.exe", "Tasklark-Setup-0.4.0.exe.part", "Tasklark-Setup-0.5.0.exe.part"]) File.WriteAllText(Path.Combine(place, name), "x");
        Make().Item1.Tidy();
        Assert.Equal("Tasklark-Setup-0.5.0.exe.part", Path.GetFileName(Assert.Single(Directory.GetFiles(place))));
        Make(now: "0.5.0").Item1.Tidy();
        Assert.False(Directory.Exists(place));
    }

    // What is said ------------------------------------------------------------------------------

    [Theory]
    [InlineData("update yourself", UpdateAsk.Update)]
    [InlineData("Please update yourself now.", UpdateAsk.Update)]
    [InlineData("update Taski", UpdateAsk.Update)]
    [InlineData("update Tasklark to the latest version", UpdateAsk.Update)]
    [InlineData("can you upgrade yourself?", UpdateAsk.Update)]
    [InlineData("install the new version of yourself", UpdateAsk.Update)]
    [InlineData("download the latest version of Tasklark", UpdateAsk.Update)]
    [InlineData("install your update", UpdateAsk.Update)]
    [InlineData("is there a new version of you?", UpdateAsk.Look)]
    [InlineData("are you up to date?", UpdateAsk.Look)]
    [InlineData("is Tasklark up to date", UpdateAsk.Look)]
    [InlineData("check for updates for yourself", UpdateAsk.Look)]
    [InlineData("check yourself for updates", UpdateAsk.Look)]
    [InlineData("do you have an update", UpdateAsk.Look)]
    [InlineData("which version are you?", UpdateAsk.Which)]
    [InlineData("what version are you on", UpdateAsk.Which)]
    [InlineData("what's your version?", UpdateAsk.Which)]
    // About something else.
    [InlineData("check for updates", null)]
    [InlineData("update Windows", null)]
    [InlineData("update Chrome", null)]
    [InlineData("update all apps", null)]
    [InlineData("update the title to Plan", null)]
    [InlineData("update the table", null)]
    [InlineData("download the latest version", null)]
    [InlineData("install the new version", null)]
    [InlineData("what version of Python is this", null)]
    [InlineData("which version of Windows do I have", null)]
    [InlineData("is there a new version of this file", null)]
    [InlineData("open the updates page", null)]
    [InlineData("type update yourself", null)]
    [InlineData("search for update yourself", null)]
    public void OnlyItsOwnVersionIsMeant(string said, UpdateAsk? then) => Assert.Equal(then, UpdateWords.Asked(said, new WakeName("Taski")));

    [Theory]
    [InlineData("update Mithu", "Mithu", UpdateAsk.Update)]
    [InlineData("update Taski", "Mithu", null)]
    public void ItGoesByItsName(string said, string name, UpdateAsk? then) => Assert.Equal(then, UpdateWords.Asked(said, new WakeName(name)));

    [Theory]
    [InlineData("खुद को अपडेट करो", UpdateAsk.Update)]
    [InlineData("अपडेट हो जाओ", UpdateAsk.Update)]
    [InlineData("तुम्हारा वर्जन क्या है", UpdateAsk.Which)]
    public void InHindiToo(string said, UpdateAsk then) => Assert.Equal(then, UpdateWords.Asked(Hindi.InEnglish(said, new AppIndex([])) ?? "", new WakeName("Taski")));

    // All of it, or nothing ------------------------------------------------------------------------

    private (string From, string To) Two()
    {
        var (from, to) = (Path.Combine(_folder, "new"), Path.Combine(_folder, "home"));
        foreach (var (folder, text) in new[] { (from, "new"), (to, "old") })
        {
            Directory.CreateDirectory(Path.Combine(folder, "sub"));
            foreach (var name in (string[])["a.txt", "b.txt", @"sub\c.txt"]) File.WriteAllText(Path.Combine(folder, name), text + name);
        }
        File.WriteAllText(Path.Combine(from, "z.txt"), "only new");
        return (from, to);
    }

    private static string[] All(string folder) => [.. Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order().Select(f => Path.GetRelativePath(folder, f) + ": " + File.ReadAllText(f))];

    [Fact]
    public void NewFilesTakeThePlaceOfOldOnes()
    {
        var (from, to) = Two();
        Overlay.Copy(from, to);
        Assert.Equal(All(from), All(to));
    }

    [Fact]
    public void AFileOfTheSameSizeAndTimeIsStillLookedInto()
    {
        var (from, to) = Two();
        var time = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories).Concat(Directory.GetFiles(to, "*", SearchOption.AllDirectories))) File.SetLastWriteTimeUtc(file, time);
        Overlay.Copy(from, to);
        Assert.Equal(All(from), All(to));
    }

    [Fact]
    public void AFileInUseIsReplacedToo()
    {
        var (from, to) = Two();
        // Windows holds a running program like this: it may be renamed, not written to.
        using (new FileStream(Path.Combine(to, "b.txt"), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            Overlay.Copy(from, to);
            Assert.Equal("newb.txt", File.ReadAllText(Path.Combine(to, "b.txt")));
        }
        Overlay.Tidy(to);
        Assert.Equal(All(from), All(to));
    }

    [Fact]
    public void WhenOneFileFailsAllStaysAsItWas()
    {
        var (from, to) = Two();
        var before = All(to);
        // Nobody may move this one: the last of them, so the others were done by then.
        File.WriteAllText(Path.Combine(to, "z.txt"), "old z");
        using (new FileStream(Path.Combine(to, "z.txt"), FileMode.Open, FileAccess.Read, FileShare.Read)) Assert.ThrowsAny<IOException>(() => Overlay.Copy(from, to));
        Assert.Equal([.. before, "z.txt: old z"], All(to).Order().ToArray());
    }

    // The setup finds what is in it -------------------------------------------------------------------

    /// <summary>A program with nothing but what is looked at: where its table of signatures is.</summary>
    private static byte[] Program(byte[] zip, int gap = 0, byte[]? signature = null)
    {
        var head = new byte[0x400];
        "MZ"u8.CopyTo(head);
        BitConverter.TryWriteBytes(head.AsSpan(0x3C), 0x80);
        "PE"u8.CopyTo(head.AsSpan(0x80));
        BitConverter.TryWriteBytes(head.AsSpan(0x80 + 24), (ushort)0x20B);
        byte[] all = [.. head, .. zip, .. BitConverter.GetBytes((long)zip.Length), .. "TLSETUP1"u8, .. new byte[gap]];
        if (signature is null) return all;
        BitConverter.TryWriteBytes(all.AsSpan(0x80 + 24 + 144), all.Length);
        BitConverter.TryWriteBytes(all.AsSpan(0x80 + 24 + 148), signature.Length);
        return [.. all, .. signature];
    }

    private byte[] Inside(byte[] program)
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "setup.exe");
        File.WriteAllBytes(path, program);
        using var file = File.OpenRead(path);
        using var found = Payload.In(file);
        var all = new byte[found.Length];
        found.ReadExactly(all);
        return all;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(7)]
    public void TheAppIsFoundWithAndWithoutASignature(int gap)
    {
        var zip = Encoding.ASCII.GetBytes("not really a zip");
        Assert.Equal(zip, Inside(Program(zip)));
        Assert.Equal(zip, Inside(Program(zip, gap, RandomNumberGenerator.GetBytes(4096))));
    }

    [Fact]
    public void HalfADownloadIsNoSetup()
    {
        var whole = Program(new byte[500]);
        Assert.Throws<InvalidDataException>(() => Inside(whole[..^100]));
        Assert.Throws<InvalidDataException>(() => Inside([1, 2, 3]));
    }
}
