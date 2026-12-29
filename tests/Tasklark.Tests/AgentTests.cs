using System.IO.Pipelines;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Tasklark.Agents;
using Tasklark.Models;

namespace Tasklark.Tests;

/// <summary>An agent's side of the protocol, through the real relay and the real pipe to a made-up PC.</summary>
public sealed class AgentTests : IDisposable
{
    private readonly Rig _rig;
    private readonly AgentServer _server;
    private readonly Pipe _in = new(), _out = new();
    private readonly string _pipe = "tasklark-test-" + Guid.NewGuid().ToString("n");
    private readonly StreamReader _reader;
    private int _id;

    public AgentTests()
    {
        var notes = new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("document", "Text editor").Add("button", "Next page").Add("button", "Send").Add("edit", "PIN", with: e => e with { IsPassword = true });
        _rig = new Rig(notes, new SimWindow("Terminal", "WindowsTerminal.exe", "Terminal").Add("document", "Prompt"), new SimWindow("Bitwarden", "Bitwarden.exe", "Bitwarden").Add("text", "hunter2"));
        _rig.Settings.AgentsOn = true;
        _server = new AgentServer(_rig.Desktop, _rig.Session, () => Rig.Apps, _rig.Settings, _pipe, _ => "agent.exe");
        _server.Start();
        _ = new McpRelay(_in.Reader.AsStream(), _out.Writer.AsStream(), _pipe).RunAsync(default);
        _reader = new StreamReader(_out.Reader.AsStream());
    }

    public void Dispose() => _server.Dispose();

    private async Task<JsonNode> Ask(string method, JsonObject parameters)
    {
        var line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++_id, ["method"] = method, ["params"] = parameters }.ToJsonString() + "\n";
        await _in.Writer.WriteAsync(Encoding.UTF8.GetBytes(line));
        var answer = JsonNode.Parse((await _reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!)!;
        Assert.Equal(_id, answer["id"]!.GetValue<int>());
        return answer;
    }

    private async Task<(string Text, bool Error)> Call(string tool, JsonObject? arguments = null)
    {
        var result = (await Ask("tools/call", new() { ["name"] = tool, ["arguments"] = arguments ?? [] }))["result"]!;
        return (result["content"]![0]!["text"]!.GetValue<string>(), result["isError"]!.GetValue<bool>());
    }

    private Task Hello() => Ask("initialize", new() { ["protocolVersion"] = "2025-06-18", ["clientInfo"] = new JsonObject { ["name"] = "test-agent" } });

    [Fact(Timeout = 30000)]
    public async Task ItLooksAndWorksStepByStep()
    {
        await Hello();
        Assert.Equal(11, (await Ask("tools/list", []))["result"]!["tools"]!.AsArray().Count);

        var (text, error) = await Call("look");
        Assert.False(error);
        Assert.Contains("App: Notepad", text);
        Assert.Contains("[e1] document \u201CText editor\u201D", text);
        Assert.Contains("(password, not shown)", text);

        Assert.False((await Call("type", new() { ["id"] = "e1", ["text"] = "hello" })).Error);
        Assert.False((await Call("click", new() { ["id"] = "e2" })).Error);
        // One question for reading the app, one for working in it, none for the harmless steps.
        Assert.Equal(["allow Notepad", "allow Notepad"], _rig.Person.Questions);

        Assert.False((await Call("click", new() { ["id"] = "e3" })).Error);
        Assert.Equal("Click \u201CSend\u201D?", _rig.Person.Questions[^1]);
        Assert.Equal(Harm.Reach, _rig.Person.Harms[^1]);
        Assert.Contains("[e2]", (await Call("look", new() { ["find"] = "next" })).Text);
    }

    [Fact(Timeout = 30000)]
    public async Task ItIsHeldBack()
    {
        await Hello();
        await Call("look");
        _rig.Person.App = AppAnswer.No;
        var (text, error) = await Call("click", new() { ["id"] = "e2" });
        Assert.True(error);
        Assert.Contains("said no", text);
        Assert.True((await Call("look", new() { ["app"] = "Bitwarden" })).Error);
        Assert.True((await Call("screenshot")).Error);
        Assert.True((await Call("click", new() { ["id"] = "e99" })).Error);
        Assert.True((await Call("open", new() { ["url"] = "file:///c:/" })).Error);

        Assert.Contains("does not let you read", (await Call("look", new() { ["app"] = "Terminal" })).Text);
        _rig.Person.App = AppAnswer.Once;
        await Call("look", new() { ["app"] = "Terminal" });
        Assert.Contains("terminal", (await Call("press", new() { ["keys"] = "enter" })).Text);

        _rig.Settings.AgentLimits["test-agent (agent.exe)"] = new AgentLimits { OnlyRead = true };
        await Call("look", new() { ["app"] = "Notepad" });
        Assert.Contains("read, not act", (await Call("click", new() { ["id"] = "e2" })).Text);
        _rig.Settings.AgentsOn = false;
        Assert.Contains("switched off", (await Call("look")).Text);
        Assert.Empty(_rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task TheSecondOpinionCanOnlyHaveThePersonAsked()
    {
        await Hello();
        await Call("look");
        _rig.Model.YesShare = 0.9;
        _rig.Person.Confirms = false;
        Assert.True((await Call("click", new() { ["id"] = "e2" })).Error);
        _rig.Model.IsMissing = true;
        Assert.True((await Call("click", new() { ["id"] = "e2" })).Error);
        Assert.Empty(_rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task BrokenMessagesGetAnError()
    {
        await _in.Writer.WriteAsync("not json\n"u8.ToArray());
        Assert.Contains("-32700", await _reader.ReadLineAsync());
        Assert.Equal(-32601, (await Ask("nope", []))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await Ask("tools/call", new() { ["name"] = "type", ["arguments"] = new JsonObject() }))["error"]!["code"]!.GetValue<int>());
    }

    [Fact(Timeout = 30000)]
    public async Task SeveralStepsGoInOneCall()
    {
        await Hello();
        await Call("look");
        var (text, error) = await Call("steps", new()
        {
            ["steps"] = new JsonArray(new JsonObject { ["do"] = "type", ["id"] = "e1", ["text"] = "one" }, new JsonObject { ["do"] = "type", ["id"] = "e1", ["text"] = "two", ["replace"] = true }, new JsonObject { ["do"] = "click", ["id"] = "e2" }),
            ["then"] = "look",
        });
        Assert.False(error, text);
        Assert.Equal("two", _rig.Desktop.Windows[0].ValueOf("Text editor"));
        Assert.Contains("App: Notepad", text);
        // The next field need not wait for the window to come to rest, but what comes after a button does.
        Assert.Equal([true, true, false], _rig.Desktop.Waited.Select(s => s is Step.Type { Flows: true } or Step.Click { Flows: true }));

        (text, error) = await Call("steps", new() { ["steps"] = new JsonArray(new JsonObject { ["do"] = "click", ["id"] = "e99" }, new JsonObject { ["do"] = "click", ["id"] = "e2" }) });
        Assert.True(error);
        Assert.Contains("were not done", text);
    }

    [Fact(Timeout = 30000)]
    public async Task LimitsHoldForOneAgent()
    {
        await Hello();
        _rig.Settings.AgentLimits["test-agent (agent.exe)"] = new AgentLimits { OnlyApps = ["Notepad"] };
        Assert.False((await Call("look")).Error);
        Assert.Contains("use only Notepad", (await Call("look", new() { ["app"] = "Terminal" })).Text);
        _rig.Settings.AgentLimits["test-agent (agent.exe)"] = new AgentLimits { Until = DateTime.Now.AddMinutes(-1) };
        Assert.True((await Call("click", new() { ["id"] = "e2" })).Error);
        Assert.Empty(_rig.Did);
    }
}

/// <summary>The steps of a big job: the same door as for any agent, with the person's own rules for apps.</summary>
public sealed class OwnJobTests : IDisposable
{
    private readonly Rig _rig;
    private readonly AgentServer _server;
    private readonly Pipe _in = new(), _out = new();
    private readonly string _pipe = "tasklark-test-" + Guid.NewGuid().ToString("n");
    private readonly StreamReader _reader;
    private readonly List<SessionEvent> _events = [];
    private bool _own = true;
    private int _id;

    public OwnJobTests()
    {
        var shop = new SimWindow("Shop", "shop.exe", "Shop").Add("button", "Next page").Add("button", "Buy now").Add("edit", "Search").Add("edit", "PIN", with: e => e with { IsPassword = true });
        var settings = new SimWindow("Settings", "SystemSettings.exe", "Settings").Add("list item", "Bluetooth").Add("button", "Dark mode", with: e => e with { On = false });
        var files = new SimWindow("File Explorer", "explorer.exe", "Downloads").Add("list item", "letter.docx").Add("list item", "setup.exe").Add("edit", "Address bar");
        _rig = new Rig(shop, settings, files, new SimWindow("Game", "game.exe", "Game"), new SimWindow("Terminal", "WindowsTerminal.exe", "Terminal").Add("document", "Prompt"), new SimWindow("Bitwarden", "Bitwarden.exe", "Bitwarden").Add("text", "hunter2"));
        _rig.Session.Happened += _events.Add;
        _server = new AgentServer(_rig.Desktop, _rig.Session, () => Rig.Apps, _rig.Settings, _pipe, _ => "other.exe") { IsOwn = _ => _own };
        _server.Start();
        _ = new McpRelay(_in.Reader.AsStream(), _out.Writer.AsStream(), _pipe).RunAsync(default);
        _reader = new StreamReader(_out.Reader.AsStream());
    }

    public void Dispose() => _server.Dispose();

    private async Task<(string Text, bool Error)> Call(string tool, JsonObject? arguments = null)
    {
        var line = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = ++_id, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments ?? [] } }.ToJsonString() + "\n";
        await _in.Writer.WriteAsync(Encoding.UTF8.GetBytes(line));
        var result = JsonNode.Parse((await _reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!)!["result"]!;
        return (result["content"]![0]!["text"]!.GetValue<string>(), result["isError"]!.GetValue<bool>());
    }

    /// <summary>The session turns what goes wrong in a job into words, so a failed check is kept and thrown here.</summary>
    private async Task<Outcome> Job(Func<Task> work, CancellationToken ct = default)
    {
        Exception? wrong = null;
        var outcome = await _rig.Session.JobAsync("find a hat and compare prices", async _ =>
        {
            try { await work(); }
            catch (Exception e) when (e is not OperationCanceledException) { wrong = e; }
            return new(OutcomeKind.Answered, "Found.");
        }, ct);
        return wrong is null ? outcome : throw new InvalidOperationException(wrong.Message, wrong);
    }

    private async Task<string> IdOf(string app, string label)
    {
        var line = (await Call("look", new() { ["app"] = app })).Text.Split('\n').First(l => l.Contains(label));
        return line[(line.IndexOf('[') + 1)..line.IndexOf(']')];
    }

    [Fact(Timeout = 30000)]
    public async Task OneCardAndOneQuestionForEachApp()
    {
        // Agents are switched off, and it works all the same: the person asked for the job.
        Assert.False(_rig.Settings.AgentsOn);
        var outcome = await Job(async () =>
        {
            Assert.False((await Call("click", new() { ["id"] = await IdOf("Shop", "Next page") })).Error);
            Assert.False((await Call("type", new() { ["id"] = await IdOf("Shop", "Search"), ["text"] = "hat" })).Error);
            Assert.True(_rig.Session.IsRunning && _rig.Session.IsJob);
        });
        Assert.Equal("Found.", outcome.Message);
        Assert.Equal(["allow Shop"], _rig.Person.Questions);
        Assert.Single(_events.OfType<SessionEvent.Started>());
        Assert.Single(_events.OfType<SessionEvent.Ended>());
        Assert.Equal(2, _events.OfType<SessionEvent.StepDone>().Count(e => e.Ok));
        Assert.False(_rig.Session.IsRunning || _rig.Session.IsJob || _rig.Session.CanUndo);
        Assert.Empty(_server.Connected);
        Assert.All(_rig.History.Read(), e => Assert.Equal("Claude", e.Agent));
    }

    /// <summary>With the window told along, the first call of the AI is the step itself, through the relay as well as inside Tasklark.</summary>
    [Theory(Timeout = 30000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatIsInFrontIsToldAheadAndItsIdsAreGood(bool inside)
    {
        _rig.Settings.Policy = ActingPolicy.NeverAsk;
        await Job(async () =>
        {
            var told = _server.Begin(sees: true)!;
            Assert.Contains("App: Shop", told);
            Assert.Contains("(password, not shown)", told);
            var id = told.Split('\n').First(l => l.Contains("Next page"))[3..].Split(']')[0];
            if (!inside) { Assert.False((await Call("click", new() { ["id"] = id })).Error); return; }
            using var hands = _server.Lend();
            Assert.False((await hands.DoAsync(new("click", "", "") { Id = id }, default)).IsError);
            // The one after it has to look for itself.
            using var others = _server.Lend();
            Assert.True((await others.DoAsync(new("click", "", "") { Id = id }, default)).IsError);
        });
        Assert.Equal(["click Next page"], _rig.Did);
    }

    [Fact]
    public void NothingIsToldAheadThatWouldTakeAQuestionOrThatIsSecret()
    {
        Assert.Null(_server.Begin(sees: true));
        _rig.Settings.Policy = ActingPolicy.NeverAsk;
        Assert.Null(_server.Begin(sees: false));
        Assert.NotNull(_server.Begin(sees: true));
        _rig.Desktop.Front = _rig.Desktop.Windows.First(w => w.Info.AppName == "Bitwarden");
        Assert.Null(_server.Begin(sees: true));
        Assert.Empty(_rig.Person.Questions);
        Assert.Empty(_rig.History.Read());
    }

    [Fact(Timeout = 30000)]
    public async Task WhoOpensSomethingSeesItAtOnce()
    {
        _rig.Settings.Policy = ActingPolicy.NeverAsk;
        await Job(async () =>
        {
            Assert.Contains("App: Notepad", (await Call("open", new() { ["app"] = "Notepad" })).Text);
            Assert.Contains("App: Paint", (await Call("steps", new() { ["steps"] = new JsonArray(new JsonObject { ["do"] = "open", ["app"] = "Paint" }) })).Text);
            Assert.DoesNotContain("App:", (await Call("press", new() { ["keys"] = "down" })).Text);
        });
    }

    [Fact(Timeout = 30000)]
    public async Task ItAsksBeforeItBuysInEveryApp()
    {
        _rig.Settings.Policy = ActingPolicy.AllApps;
        _rig.Person.Confirms = false;
        await Job(async () =>
        {
            Assert.Contains("said no", (await Call("click", new() { ["id"] = await IdOf("Shop", "Buy now") })).Text);
            Assert.True((await Call("type", new() { ["id"] = await IdOf("Shop", "PIN"), ["text"] = "1234" })).Error);
        });
        Assert.Equal([Harm.Money], _rig.Person.Harms);
        Assert.Empty(_rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task NeverAskMeansNoQuestionInABigJobEither()
    {
        _rig.Settings.Policy = ActingPolicy.NeverAsk;
        await Job(async () =>
        {
            Assert.False((await Call("click", new() { ["id"] = await IdOf("Shop", "Buy now") })).Error);
            // What is secret stays theirs to type, asked or not.
            Assert.True((await Call("type", new() { ["id"] = await IdOf("Shop", "PIN"), ["text"] = "1234" })).Error);
        });
        Assert.Empty(_rig.Person.Questions);
        Assert.Equal(["click Buy now"], _rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task AlwaysHoldsForTheNextJobToo()
    {
        _rig.Person.App = AppAnswer.Always;
        await Job(() => Call("look", new() { ["app"] = "Shop" }));
        await Job(() => Call("look", new() { ["app"] = "Shop" }));
        Assert.Equal(["allow Shop"], _rig.Person.Questions);
    }

    [Fact(Timeout = 30000)]
    public async Task TheSettingsOfWindowsAreOpenButEachChangeIsAsked()
    {
        _rig.Desktop.Front = _rig.Desktop.Windows[1];
        await Job(async () =>
        {
            Assert.False((await Call("click", new() { ["id"] = await IdOf("Settings", "Bluetooth") })).Error);
            Assert.Empty(_rig.Person.Harms);
            Assert.False((await Call("click", new() { ["id"] = await IdOf("Settings", "Dark mode") })).Error);
            Assert.Equal([Harm.Access], _rig.Person.Harms);
            await Call("look", new() { ["app"] = "Terminal" });
            Assert.Contains("is a terminal", (await Call("press", new() { ["keys"] = "a" })).Text);
            Assert.Contains("passwords", (await Call("look", new() { ["app"] = "Bitwarden" })).Text);
        });
    }

    [Fact(Timeout = 30000)]
    public async Task StartingAProgramIsAsked()
    {
        await Job(async () =>
        {
            await Call("click", new() { ["id"] = await IdOf("File Explorer", "letter.docx") });
            Assert.Empty(_rig.Person.Harms);
            await Call("click", new() { ["id"] = await IdOf("File Explorer", "setup.exe") });
            Assert.Equal([Harm.Runs], _rig.Person.Harms);
            _rig.Desktop.Front = _rig.Desktop.Windows[2];
            await Call("type", new() { ["id"] = await IdOf("File Explorer", "Address bar"), ["text"] = @"C:\Users", ["replace"] = true, ["submit"] = true });
            Assert.Single(_rig.Person.Harms);
            await Call("type", new() { ["id"] = await IdOf("File Explorer", "Address bar"), ["text"] = "calc /x", ["replace"] = true, ["submit"] = true });
            Assert.Equal([Harm.Runs, Harm.Runs], _rig.Person.Harms);
            // The list hides ".exe"; the folder does not.
            _rig.Desktop.Programs.Add("letter.docx");
            await Call("click", new() { ["id"] = await IdOf("File Explorer", "letter.docx") });
            Assert.Equal(3, _rig.Person.Harms.Count);
        });
    }

    [Fact(Timeout = 30000)]
    public async Task SeveralFilesArePickedTogetherAndNoneOpens()
    {
        await Job(async () =>
        {
            string letter = await IdOf("File Explorer", "letter.docx"), setup = await IdOf("File Explorer", "setup.exe");
            _rig.Desktop.Front = _rig.Desktop.Windows[2];
            Assert.False((await Call("click", new() { ["ids"] = new JsonArray(letter, setup) })).Error);
            Assert.False((await Call("press", new() { ["keys"] = "ctrl+x" })).Error);
            Assert.Empty(_rig.Person.Harms);
            // Enter opens all of them, the program too, though the letter has the keyboard.
            await Call("press", new() { ["keys"] = "enter" });
            Assert.Equal([Harm.Runs], _rig.Person.Harms);
            Assert.True((await Call("click", new() { ["ids"] = new JsonArray(letter, "e999") })).Error);
        });
        Assert.Equal("pick letter.docx, setup.exe", _rig.Did[0]);
    }

    [Fact(Timeout = 30000)]
    public async Task WithNoIdItTypesWhereTheKeyboardIs()
    {
        await Job(async () =>
        {
            var id = await IdOf("File Explorer", "Address bar");
            _rig.Desktop.Front = _rig.Desktop.Windows[2];
            await Call("click", new() { ["id"] = id });
            Assert.False((await Call("type", new() { ["text"] = "Photos" })).Error);
            Assert.Empty(_rig.Person.Harms);
            // The address bar takes commands, named or not.
            await Call("type", new() { ["text"] = "calc /x\n", ["replace"] = true });
            Assert.Equal([Harm.Runs], _rig.Person.Harms);
        });
    }

    [Fact(Timeout = 30000)]
    public async Task APlaceOnThePictureIsAControlOrItsWords()
    {
        _rig.Desktop.Picture.AddRange([new("Play", new Box(100, 300, 60, 20)), new("Delete save", new Box(100, 400, 90, 20))]);
        await Job(async () =>
        {
            Assert.Contains("screenshot", (await Call("look", new() { ["app"] = "Game" })).Text);
            Assert.Contains("first", (await Call("click", new() { ["x"] = 120, ["y"] = 310 })).Text);
            Assert.False((await Call("screenshot", new() { ["app"] = "Game" })).Error);
            _rig.Desktop.Front = _rig.Desktop.Windows[3];
            Assert.False((await Call("click", new() { ["x"] = 120, ["y"] = 310 })).Error);
            Assert.False((await Call("click", new() { ["x"] = 700, ["y"] = 700, ["name"] = "the tree" })).Error);
            // Nobody is asked about a harmless place, but about words that do harm.
            Assert.Empty(_rig.Person.Harms);
            Assert.False((await Call("click", new() { ["x"] = 120, ["y"] = 410, ["name"] = "Play" })).Error);
            Assert.Equal([Harm.Loss], _rig.Person.Harms);
            _rig.Model.YesShare = 0.9;
            Assert.False((await Call("click", new() { ["x"] = 700, ["y"] = 700, ["name"] = "a strange sign" })).Error);
            Assert.Equal([Harm.Loss, Harm.Unknown], _rig.Person.Harms);
            _rig.Model.YesShare = 0;

            await Call("screenshot", new() { ["app"] = "Shop" });
            _rig.Desktop.Front = _rig.Desktop.Windows[0];
            await Call("click", new() { ["x"] = 20, ["y"] = 40, ["name"] = "a picture" });
            Assert.Equal(Harm.Money, _rig.Person.Harms[^1]);
        });
        Assert.Equal(["click Play", "click the tree", "click Delete save", "click a strange sign", "click Buy now"], _rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task AnAreaOfThePictureCanBeDrawnIn()
    {
        JsonArray Line() => new(new JsonArray(new JsonArray(0.0, 0.0), new JsonArray(1.0, 1.0)));
        await Job(async () =>
        {
            Assert.Contains("screenshot", (await Call("look", new() { ["app"] = "Game" })).Text);
            Assert.Contains("first", (await Call("drag", new() { ["area"] = new JsonArray(100, 100, 200, 200), ["lines"] = Line() })).Text);
            await Call("screenshot", new() { ["app"] = "Game" });
            _rig.Desktop.Front = _rig.Desktop.Windows[3];
            Assert.False((await Call("drag", new() { ["area"] = new JsonArray(100, 100, 200, 200), ["lines"] = Line() })).Error);
            Assert.True((await Call("drag", new() { ["area"] = new JsonArray(100, 100, 90000, 200), ["lines"] = Line() })).Error);
            Assert.False((await Call("drag", new() { ["area"] = new JsonArray(100, 100, 400, 200), ["circles"] = new JsonArray(new JsonArray(0.5, 0.5, 0.4)) })).Error);
            Assert.True((await Call("drag", new() { ["area"] = new JsonArray(100, 100, 400, 200), ["circles"] = new JsonArray(new JsonArray(0.5, 0.5)) })).Error);
            Assert.True((await Call("drag", new() { ["area"] = new JsonArray(100, 100, 400, 200) })).Error);
        });
        Assert.Empty(_rig.Person.Harms);
        Assert.Equal(["draw in the drawing area", "draw in the drawing area"], _rig.Did);
    }

    [Fact]
    public void ACircleIsRoundWhateverTheShapeOfTheArea()
    {
        var circle = AgentServer.Round([0.5, 0.5, 0.4], new Box(0, 0, 800, 200));
        Assert.Equal(circle[0].X, circle[^1].X, 6);
        Assert.All(circle, p => Assert.Equal(80, Math.Sqrt(Math.Pow((p.X - 0.5) * 800, 2) + Math.Pow((p.Y - 0.5) * 200, 2)), 3));
        Assert.All(AgentServer.Round([0, 0, 1], new Box(0, 0, 100, 100)), p => Assert.True(p is { X: >= 0 and <= 1, Y: >= 0 and <= 1 }));
    }

    [Fact(Timeout = 30000)]
    public async Task AClickThatChangesNothingIsToldAndCanBeDoneWithTheMouse()
    {
        await Job(async () =>
        {
            var id = await IdOf("Shop", "Next page");
            Assert.Contains("nothing in Shop changed", (await Call("click", new() { ["id"] = id })).Text);
            Assert.DoesNotContain("changed", (await Call("click", new() { ["id"] = id, ["mouse"] = true })).Text);
        });
        Assert.Equal([false, true], _rig.Desktop.Steps.OfType<Step.Click>().Select(c => c.ByMouse));
    }

    [Fact(Timeout = 30000)]
    public async Task NothingIsDoneOnceItIsOver()
    {
        var id = "";
        await Job(async () => id = await IdOf("Shop", "Next page"));
        Assert.Contains("over", (await Call("click", new() { ["id"] = id })).Text);
        Assert.Empty(_rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task StopReachesAStepThatWaits()
    {
        using var stop = new CancellationTokenSource();
        var outcome = await Job(async () =>
        {
            var id = await IdOf("Shop", "Next page");
            _rig.Session.Pause();
            var step = Call("click", new() { ["id"] = id });
            await Task.Delay(200, CancellationToken.None);
            Assert.False(step.IsCompleted);
            stop.Cancel();
            Assert.Contains("stopped", (await step).Text);
            stop.Token.ThrowIfCancellationRequested();
        }, stop.Token);
        Assert.Equal(OutcomeKind.Stopped, outcome.Kind);
        Assert.False(_rig.Session.IsPaused);
        Assert.Empty(_rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task APauseHoldsTheNextStepUntilGoOn()
    {
        await Job(async () =>
        {
            var id = await IdOf("Shop", "Next page");
            _rig.Session.Pause();
            var step = Call("click", new() { ["id"] = id });
            await Task.Delay(200);
            Assert.Empty(_rig.Did);
            _rig.Session.Resume();
            Assert.False((await step).Error);
        });
        Assert.Equal(["click Next page"], _rig.Did);
    }

    [Fact(Timeout = 30000)]
    public async Task AnotherProgramIsNoPartOfTheJob()
    {
        _own = false;
        await Job(async () => Assert.Contains("switched off", (await Call("look")).Text));
        Assert.Empty(_rig.Person.Questions);
    }

    [Fact(Timeout = 30000)]
    public async Task WithoutTheLocalModelTheRulesDecide()
    {
        _rig.Model.IsMissing = true;
        await Job(async () => Assert.False((await Call("click", new() { ["id"] = await IdOf("Shop", "Next page") })).Error));
        Assert.Empty(_rig.Person.Harms);
    }
}

/// <summary>Putting Tasklark on an agent's own list, in a home folder of the test.</summary>
public sealed class AgentClientsTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("tasklark-home-").FullName;
    public void Dispose() => Directory.Delete(_home, true);

    [Fact]
    public async Task CursorKeepsWhatItHas()
    {
        Directory.CreateDirectory(Path.Combine(_home, ".cursor"));
        var file = Path.Combine(_home, ".cursor", "mcp.json");
        File.WriteAllText(file, """{"mcpServers":{"other":{"command":"x"}},"more":1}""");
        var clients = new AgentClients(_home, "", @"C:\Apps\Tasklark.exe");
        Assert.False(Assert.Single(clients.Found()).IsConnected);
        Assert.Null(await clients.ConnectAsync("Cursor"));
        Assert.True(Assert.Single(clients.Found()).IsConnected);
        var all = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal("x", all["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.Equal(@"C:\Apps\Tasklark.exe", all["mcpServers"]!["tasklark"]!["command"]!.GetValue<string>());
        Assert.Equal(1, all["more"]!.GetValue<int>());
        Assert.True(File.Exists(file + ".before-tasklark"));
    }

    [Fact]
    public async Task AFileItCannotReadStaysAsItIs()
    {
        Directory.CreateDirectory(Path.Combine(_home, ".cursor"));
        var file = Path.Combine(_home, ".cursor", "mcp.json");
        File.WriteAllText(file, "{ // my notes");
        Assert.NotNull(await new AgentClients(_home, "", "Tasklark.exe").ConnectAsync("Cursor"));
        Assert.Equal("{ // my notes", File.ReadAllText(file));
    }

    [Fact]
    public async Task TheOthersAreAskedThroughTheirOwnCommand()
    {
        var tools = Directory.CreateDirectory(Path.Combine(_home, "bin")).FullName;
        File.WriteAllText(Path.Combine(tools, "claude.cmd"), "@echo %* > \"%~dp0said.txt\"\r\n");
        var clients = new AgentClients(_home, tools, "Tasklark.exe");
        Assert.Equal("Claude Code", Assert.Single(clients.Found()).Name);
        Assert.Null(await clients.ConnectAsync("Claude Code"));
        Assert.Equal("mcp add tasklark --scope user -- Tasklark.exe --mcp", File.ReadAllText(Path.Combine(tools, "said.txt")).Trim());
        Assert.Null(await clients.DisconnectAsync("Claude Code"));
        Assert.Equal("mcp remove tasklark --scope user", File.ReadAllText(Path.Combine(tools, "said.txt")).Trim());
    }

    [Theory]
    [InlineData("Claude Desktop", "AppData/Roaming/Claude/claude_desktop_config.json", "mcpServers")]
    [InlineData("VS Code", "AppData/Roaming/Code/User/mcp.json", "servers")]
    [InlineData("Antigravity", ".gemini/config/mcp_config.json", "mcpServers")]
    [InlineData("Kiro", ".kiro/settings/mcp.json", "mcpServers")]
    [InlineData("Cursor", ".cursor/mcp.json", "mcpServers")]
    public async Task EachIsConnectedAndDisconnected(string name, string at, string list)
    {
        var file = Path.Combine(_home, at);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var clients = new AgentClients(_home, "", @"C:\Apps\Tasklark.exe");
        Assert.False(Assert.Single(clients.Found(), c => c.Name == name).IsConnected);
        Assert.Null(await clients.ConnectAsync(name));
        Assert.True(clients.Found().Single(c => c.Name == name).IsConnected);
        Assert.Equal(@"C:\Apps\Tasklark.exe", JsonNode.Parse(File.ReadAllText(file))![list]!["tasklark"]!["command"]!.GetValue<string>());
        // What came on the list since then stays when Tasklark goes.
        var all = JsonNode.Parse(File.ReadAllText(file))!;
        all[list]!["other"] = new JsonObject { ["command"] = "x" };
        File.WriteAllText(file, all.ToJsonString());
        Assert.Null(await clients.DisconnectAsync(name));
        Assert.False(clients.Found().Single(c => c.Name == name).IsConnected);
        Assert.Equal("""{"other":{"command":"x"}}""", JsonNode.Parse(File.ReadAllText(file))![list]!.ToJsonString());
    }

    [Fact]
    public void AllThatItKnowsAreListed()
    {
        var clients = new AgentClients(_home, "", @"C:\Apps\Tasklark.exe");
        Assert.Empty(clients.Found());
        Assert.Contains("Codex", clients.Everyone().Select(c => c.Name));
        Assert.Equal(@"C:\Apps\Tasklark.exe", JsonNode.Parse(clients.Entry)!["mcpServers"]!["tasklark"]!["command"]!.GetValue<string>());
    }
}

public class ModelStoreTests
{
    private sealed class Host(byte[] data, int breakAt = -1) : HttpMessageHandler
    {
        public List<long?> From { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var from = request.Headers.Range?.Ranges.First().From;
            From.Add(from);
            var body = data[(int)(from ?? 0)..];
            if (From.Count == 1 && breakAt > 0) body = body[..breakAt];
            return Task.FromResult(new HttpResponseMessage(from is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent) { Content = new ByteArrayContent(body) });
        }
    }

    private static (ModelStore Store, byte[] Data) Make(string? hash = null)
    {
        var data = RandomNumberGenerator.GetBytes(300_000);
        var file = new ModelFile("x", "g", "X", "https://example.invalid/x", hash ?? Convert.ToHexStringLower(SHA256.HashData(data)), data.Length, "models/x.bin", "MIT", null, null);
        return (new ModelStore(Path.Combine(Path.GetTempPath(), "tasklark-tests", Guid.NewGuid().ToString("n")), [file]), data);
    }

    [Fact]
    public async Task ABrokenDownloadGoesOn()
    {
        var (store, data) = Make();
        var host = new Host(data, breakAt: 100_000);
        await store.DownloadAsync("g", null, default, host);
        Assert.True(store.HasGroup("g"));
        Assert.Equal([null, 100_000], host.From);
        Assert.Equal(data, File.ReadAllBytes(store.PathOfId("x")));
        store.Remove("g");
        Assert.False(store.HasGroup("g"));
    }

    [Fact]
    public async Task AWrongFileIsThrownAway()
    {
        var (store, data) = Make(new string('0', 64));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.DownloadAsync("g", null, default, new Host(data)));
        Assert.False(store.HasGroup("g"));
        Assert.False(File.Exists(store.PathOfId("x") + ".part"));
    }

    [Fact]
    public void EverythingIsPinned() => Assert.All(new ModelStore().Files, f =>
    {
        Assert.StartsWith("https://", f.Url);
        Assert.Equal(64, f.Sha256.Length);
        Assert.True(f.Bytes > 0);
    });
}
