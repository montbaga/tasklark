using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Tasklark.Agents;

namespace Tasklark.Tests;

/// <summary>A company on the network, as far as a test needs one: it keeps what it was sent and answers what the test says.</summary>
internal sealed class PretendAi(Func<HttpRequestMessage, JsonObject?, (int Status, string Body)> answer) : HttpMessageHandler
{
    public List<(string Url, JsonObject? Body, string? Key, string? OtherKey)> Asked { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(ct)) as JsonObject;
        Asked.Add((request.RequestUri!.ToString(), body, request.Headers.TryGetValues("Authorization", out var a) ? a.Single() : null, request.Headers.TryGetValues("x-api-key", out var x) ? x.Single() : null));
        var (status, text) = answer(request, body);
        return new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }

    /// <summary>One answer of a model in each of the three forms: words, or one call of a tool.</summary>
    public static string Says(AiForm form, string text, string? tool = null, string arguments = "{}") => (form switch
    {
        AiForm.Messages => new JsonObject
        {
            ["content"] = tool is null ? new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }) : new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }, new JsonObject { ["type"] = "tool_use", ["id"] = "c1", ["name"] = tool, ["input"] = JsonNode.Parse(arguments) }),
            ["stop_reason"] = tool is null ? "end_turn" : "tool_use",
        },
        AiForm.Responses => new JsonObject
        {
            ["output"] = tool is null ? new JsonArray(new JsonObject { ["type"] = "message", ["content"] = new JsonArray(new JsonObject { ["type"] = "output_text", ["text"] = text }) }) : new JsonArray(new JsonObject { ["type"] = "reasoning", ["encrypted_content"] = "sealed" }, new JsonObject { ["type"] = "function_call", ["call_id"] = "c1", ["name"] = tool, ["arguments"] = arguments }),
        },
        _ => new JsonObject
        {
            ["choices"] = new JsonArray(new JsonObject { ["message"] = tool is null ? new JsonObject { ["role"] = "assistant", ["content"] = text } : new JsonObject { ["role"] = "assistant", ["content"] = text, ["extra"] = "kept", ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool, ["arguments"] = arguments } }) } }),
        },
    }).ToJsonString();

    public static string Wrong(string message) => new JsonObject { ["error"] = new JsonObject { ["message"] = message } }.ToJsonString();
    public static Task NoWait(TimeSpan _, CancellationToken __) => Task.CompletedTask;
}

/// <summary>A big job that Tasklark leads itself.</summary>
public sealed class ChatJobTests
{
    private readonly List<AgentCall> _done = [];
    private readonly List<string> _said = [];

    private Task<AgentReply> Act(AgentCall call, CancellationToken ct)
    {
        _done.Add(call);
        return Task.FromResult(call.Tool switch { "click" => new AgentReply("There is no such id.", true), "screenshot" => new AgentReply("Shop", false, "cGlj"), _ => new AgentReply($"Did {call.Tool}.") });
    }

    private async Task<(Outcome Outcome, PretendAi Ai)> Run(AiForm form, params Func<JsonObject, (int, string)>[] answers)
    {
        var at = 0;
        var ai = new PretendAi((_, body) => answers[Math.Min(at++, answers.Length - 1)](body!));
        var job = new ChatJob(AiTalk.Client(ai), new AiLink("Test AI", "https://ai.invalid/v1", form, "model-1", "secret"), Act) { Wait = PretendAi.NoWait };
        return (await job.RunAsync("The job: find a hat", "Do it.", _said.Add, default), ai);
    }

    private static Func<JsonObject, (int, string)> Ok(string body) => _ => (200, body);
    private static Func<JsonObject, (int, string)> No(int status, string why) => _ => (status, PretendAi.Wrong(why));

    [Theory(Timeout = 30000)]
    [InlineData(AiForm.Chat)]
    [InlineData(AiForm.Responses)]
    [InlineData(AiForm.Messages)]
    public async Task ItWorksInEachOfTheThreeForms(AiForm form)
    {
        var (outcome, ai) = await Run(form, Ok(PretendAi.Says(form, "Opening the shop.", "open", """{"app":"Shop","then":"look"}""")), Ok(PretendAi.Says(form, "**Found** a hat.")));
        Assert.Equal(new Outcome(OutcomeKind.Answered, "Found a hat."), outcome);
        Assert.Equal(("open", "Shop", true), (Assert.Single(_done).Tool, _done[0].App, _done[0].Then));
        if (form != AiForm.Responses) Assert.Equal(["Opening the shop."], _said);
        var (url, second, key, otherKey) = ai.Asked[1];
        Assert.EndsWith(form switch { AiForm.Chat => "/chat/completions", AiForm.Responses => "/responses", _ => "/messages" }, url);
        Assert.Equal(form == AiForm.Messages ? (null, "secret") : ("Bearer secret", null), (key, otherKey));
        // All that was said goes along, with the answer to the call.
        var history = (form == AiForm.Responses ? second!["input"] : second!["messages"])!.ToJsonString();
        Assert.Contains("Did open.", history);
        Assert.Contains("c1", history);
        Assert.DoesNotContain("\"stop\"", second["tools"]!.ToJsonString());
        if (form == AiForm.Responses) Assert.Contains("sealed", history);
        if (form == AiForm.Chat) Assert.Contains("kept", history);
    }

    [Fact(Timeout = 30000)]
    public async Task WhatAnOldServerDoesNotKnowIsLeftOut()
    {
        var (outcome, ai) = await Run(AiForm.Messages, body => body.ContainsKey("fallbacks") || body.ContainsKey("output_config") || body["tools"]!.ToJsonString().Contains("web_search") ? (400, PretendAi.Wrong("unknown field")) : (200, PretendAi.Says(AiForm.Messages, "Done it.")));
        Assert.Equal("Done it.", outcome.Message);
        Assert.Equal(4, ai.Asked.Count);
        Assert.Equal("model-1", ai.Asked[^1].Body!["model"]!.ToString());
    }

    [Theory(Timeout = 30000)]
    [InlineData(AiForm.Chat)]
    [InlineData(AiForm.Responses)]
    [InlineData(AiForm.Messages)]
    public async Task AModelWithoutEyesGoesOnWithoutThePicture(AiForm form)
    {
        var (outcome, ai) = await Run(form, body => body.ToJsonString() is var all && all.Contains("cGlj") ? (400, PretendAi.Wrong("image input is not supported")) : (200, all.Contains("Shop") ? PretendAi.Says(form, "I read it.") : PretendAi.Says(form, "", "screenshot")));
        Assert.Equal("I read it.", outcome.Message);
        Assert.Contains("see pictures", ai.Asked[^1].Body!.ToJsonString());
    }

    [Fact(Timeout = 30000)]
    public async Task NothingIsDoneAfterAStepThatFailed()
    {
        var both = """{"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"a","type":"function","function":{"name":"click","arguments":"{\"id\":\"e9\"}"}},{"id":"b","type":"function","function":{"name":"press","arguments":"{\"keys\":\"enter\"}"}}]}}]}""";
        var (_, ai) = await Run(AiForm.Chat, Ok(both), Ok(PretendAi.Says(AiForm.Chat, "It did not work.")));
        Assert.Equal("click", Assert.Single(_done).Tool);
        Assert.Contains("Not done", ai.Asked[1].Body!.ToJsonString());
    }

    [Theory(Timeout = 30000)]
    [InlineData("stop", "{}", "Unknown tool")]
    [InlineData("format_disk", "{}", "Unknown tool")]
    [InlineData("type", "{}", "is missing")]
    [InlineData("press", "{broken", "no valid JSON")]
    [InlineData("scroll", """{"direction":"down","amount":"many"}""", "wrong type")]
    public async Task ACallThatMakesNoSenseIsAnsweredAndNotDone(string tool, string arguments, string words)
    {
        var (outcome, ai) = await Run(AiForm.Chat, Ok(PretendAi.Says(AiForm.Chat, "", tool, arguments)), Ok(PretendAi.Says(AiForm.Chat, "All right.")));
        Assert.Equal("All right.", outcome.Message);
        Assert.Empty(_done);
        Assert.Contains(words, ai.Asked[1].Body!.ToJsonString());
    }

    [Fact(Timeout = 30000)]
    public async Task AnEmptyAnswerIsAskedAboutOnce()
    {
        Assert.Equal("Here.", (await Run(AiForm.Chat, Ok(PretendAi.Says(AiForm.Chat, "")), Ok(PretendAi.Says(AiForm.Chat, "Here.")))).Outcome.Message);
        Assert.Equal(OutcomeKind.Failed, (await Run(AiForm.Chat, Ok(PretendAi.Says(AiForm.Chat, "")))).Outcome.Kind);
    }

    [Fact(Timeout = 30000)]
    public async Task ATalkThatGrewTooLongGoesOnFromItsNotes()
    {
        var (outcome, ai) = await Run(AiForm.Chat, Ok(PretendAi.Says(AiForm.Chat, "", "open", """{"app":"Shop"}""")), No(400, "This model's maximum context length is 8192 tokens"), Ok(PretendAi.Says(AiForm.Chat, "Finished.")));
        Assert.Equal("Finished.", outcome.Message);
        var again = ai.Asked[2].Body!["messages"]!.AsArray();
        Assert.Equal(2, again.Count);
        Assert.Contains("The job: find a hat", again[1]!["content"]!.ToString());
        Assert.Contains("Did open.", again[1]!["content"]!.ToString());
        // A job that is too long from the start is told, and not tried for ever.
        Assert.Equal(OutcomeKind.Failed, (await Run(AiForm.Chat, No(400, "maximum context length"))).Outcome.Kind);
    }

    [Theory(Timeout = 30000)]
    [InlineData(401, "bad key", "did not accept the key")]
    [InlineData(400, "API key not valid. Please pass a valid API key.", "did not accept the key")]
    [InlineData(404, "no such model", "model-1")]
    [InlineData(429, "You exceeded your current quota: insufficient_quota", "no credit left")]
    [InlineData(429, "slow down", "is busy")]
    [InlineData(503, "overloaded", "trouble of its own")]
    [InlineData(400, "this model does not support tools", "can only talk")]
    public async Task ItsTroublesAreToldInPlainWords(int status, string why, string words)
    {
        var (outcome, _) = await Run(AiForm.Chat, No(status, why));
        Assert.Equal(OutcomeKind.Failed, outcome.Kind);
        Assert.Contains(words, outcome.Message);
        Assert.DoesNotContain("secret", outcome.Message);
    }

    [Fact(Timeout = 30000)]
    public async Task ItWaitsOutABusyMoment() =>
        Assert.Equal("Here.", (await Run(AiForm.Chat, No(429, "slow down"), No(500, "oops"), Ok(PretendAi.Says(AiForm.Chat, "Here.")))).Outcome.Message);

    [Fact(Timeout = 30000)]
    public async Task WhatIsRefusedIsNotDone()
    {
        var (outcome, _) = await Run(AiForm.Messages, Ok("""{"content":[{"type":"tool_use","id":"x","name":"open","input":{"app":"Shop"}}],"stop_reason":"refusal"}"""));
        Assert.Contains("does not want", outcome.Message);
        Assert.Empty(_done);
    }
}

/// <summary>Connecting, using and disconnecting an AI, with made-up companies and keys.</summary>
public sealed class AiRouterTests : IDisposable
{
    private sealed class Pocket : IKeys
    {
        public Dictionary<string, string> All { get; } = [];
        public string? Get(string id) => All.GetValueOrDefault(id);
        public void Set(string id, string? key) { if (key is null) All.Remove(id); else All[id] = key; }
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("tasklark-ai-").FullName;
    private readonly Pocket _keys = new();
    private readonly Settings _settings;
    private readonly Rig _rig = new(new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("document", "Text editor").Add("button", "Send"));
    private readonly AgentServer _server;
    public AiRouterTests()
    {
        _settings = Settings.Load(Path.Combine(_folder, "settings.json"));
        _server = new AgentServer(_rig.Desktop, _rig.Session, () => Rig.Apps, _rig.Settings, "tasklark-test-" + Guid.NewGuid().ToString("n"));
    }
    public void Dispose() { _server.Dispose(); try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private AiRouter Make(HttpMessageHandler? ai = null, Func<string, (string, string[])?>? find = null)
    {
        var router = new AiRouter(@"C:\Apps\Tasklark.exe", _folder, _settings, _keys, _server.Lend, ai ?? new PretendAi((_, _) => (500, "")), find ?? (_ => null)) { Wait = PretendAi.NoWait };
        _server.OwnName = () => router.Name;
        return router;
    }

    /// <summary>One that lists two models and answers the test.</summary>
    private static PretendAi Good(AiForm form = AiForm.Chat, string path = "/v1") => new((request, body) =>
        !request.RequestUri!.AbsolutePath.StartsWith(path, StringComparison.Ordinal) ? (404, "<html>")
        : request.Method == HttpMethod.Get ? (200, """{"data":[{"id":"small-1"},{"id":"embed-2"}]}""")
        : request.RequestUri.AbsolutePath.EndsWith(form switch { AiForm.Chat => "/chat/completions", AiForm.Responses => "/responses", _ => "/messages" }, StringComparison.Ordinal) ? (200, PretendAi.Says(form, "", "ready", """{"word":"yes"}""")) : (404, PretendAi.Wrong("no such page")));

    [Fact(Timeout = 30000)]
    public async Task AKeyIsTriedThenKeptByWindowsOnly()
    {
        var ai = new PretendAi((request, _) => request.Method == HttpMethod.Get ? (200, """{"data":[{"id":"models/gemini-3-pro"},{"id":"models/gemini-3.5-flash"},{"id":"models/gemini-3.10-flash"},{"id":"models/gemini-embedding-9"}]}""") : (200, PretendAi.Says(AiForm.Chat, "", "ready", """{"word":"yes"}""")));
        var router = Make(ai);
        Assert.False(router.IsThere);
        Assert.Null(await router.ConnectAsync("gemini", new AiSetup { Way = AiWay.Key }, "  \"key-123\" ", default));
        Assert.True(router.IsThere && router.IsConnected("gemini"));
        Assert.Equal(("gemini", "Gemini"), (_settings.Ai, router.Name));
        Assert.Equal("gemini-3.10-flash", _settings.Ais["gemini"].Model);
        Assert.Equal("key-123", _keys.All["gemini"]);
        Assert.All(ai.Asked, a => Assert.StartsWith("https://generativelanguage.googleapis.com/", a.Url));
        Assert.DoesNotContain("key-123", File.ReadAllText(Path.Combine(_folder, "settings.json")));
        // Another start finds it again.
        Assert.Equal(AiWay.Key, Settings.Load(Path.Combine(_folder, "settings.json")).Ais["gemini"].Way);
    }

    /// <summary>The line to a company is opened ahead, for whichever AI is chosen: no key and no word goes over it.</summary>
    [Theory(Timeout = 30000)]
    [InlineData("gemini", "https://generativelanguage.googleapis.com/")]
    [InlineData("grok", "https://api.x.ai/")]
    [InlineData("groq", "https://api.groq.com/")]
    public async Task TheLineIsOpenedAheadWithoutTheKey(string id, string address)
    {
        var heads = new List<HttpRequestMessage>();
        var ai = new PretendAi((request, _) => { lock (heads) heads.Add(request); return (404, ""); });
        var router = Make(ai);
        router.Prepare(id, false);
        await Task.Delay(100);
        Assert.Empty(heads);
        (_settings.Ais[id], _settings.Ai, _keys.All[id]) = (new AiSetup { Way = AiWay.Key, Model = "m" }, id, "key-1");
        router.Prepare(id, false);
        router.Prepare(id, false);
        for (var i = 0; i < 50 && heads.Count == 0; i++) await Task.Delay(50);
        var one = Assert.Single(heads);
        Assert.Equal((HttpMethod.Head, address), (one.Method, one.RequestUri!.ToString()));
        Assert.True(one.Content is null && !one.Headers.Any());
    }

    [Fact(Timeout = 30000)]
    public async Task DisconnectedMeansTheKeyIsGoneAndNobodyTakesItsPlace()
    {
        var router = Make(Good(AiForm.Responses));
        Assert.Null(await router.ConnectAsync("chatgpt", new AiSetup { Way = AiWay.Key }, "key-1", default));
        Assert.Null(await router.ConnectAsync("grok", new AiSetup { Way = AiWay.Key }, "key-2", default));
        router.Disconnect("grok");
        Assert.Equal(["chatgpt"], _keys.All.Keys);
        Assert.False(router.IsConnected("grok") || router.IsThere);
        Assert.Contains("No AI is chosen", router.ProblemOf(_settings.Ai));
        router.Use("chatgpt");
        Assert.True(router.IsThere);
    }

    [Fact(Timeout = 30000)]
    public async Task ClaudeNeedsNoSetupAndCanBeDisconnectedToo()
    {
        var router = Make(find: id => id == "claude" ? ("claude.exe", []) : null);
        Assert.True(router.IsThere);
        Assert.Equal("Claude", router.Name);
        router.Disconnect("claude");
        Assert.False(router.IsConnected("claude") || router.IsThere);
        Assert.Contains("not connected", (await router.RunAsync("claude", "x", true, _ => { }, default)).Message);
        // Without Claude Code the person is told where to get it, or that another one will do.
        Assert.Contains("Claude Code", new AiRouter("x", _folder, new Settings(), _keys, _server.Lend, null, _ => null).ProblemOf("claude"));
    }

    [Theory(Timeout = 30000)]
    [InlineData("", "Paste the key")]
    [InlineData("my key", "no key")]
    [InlineData("wrong", "did not accept")]
    public async Task AWrongKeyChangesNothing(string key, string words)
    {
        var router = Make(new PretendAi((_, _) => (401, PretendAi.Wrong("bad key wrong"))));
        Assert.Contains(words, await router.ConnectAsync("mistral", new AiSetup { Way = AiWay.Key }, key, default));
        Assert.Empty(_keys.All);
        Assert.Empty(_settings.Ais);
        Assert.Equal("claude", _settings.Ai);
    }

    [Fact(Timeout = 30000)]
    public async Task OneThatOnlyTalksIsNotConnected()
    {
        var router = Make(new PretendAi((request, _) => request.Method == HttpMethod.Get ? (200, """{"data":[{"id":"old-1"}]}""") : (200, PretendAi.Says(AiForm.Chat, "Yes, I am ready!"))));
        Assert.Contains("did not use a tool", await router.ConnectAsync("deepseek", new AiSetup { Way = AiWay.Key }, "k", default));
        Assert.Empty(_settings.Ais);
    }

    [Theory(Timeout = 30000)]
    [InlineData(AiForm.Chat, "https://ai.example/v1/chat/completions", "https://ai.example/v1")]
    [InlineData(AiForm.Chat, "https://ai.example", "https://ai.example/v1")]
    [InlineData(AiForm.Responses, "ai.example/v1/", "https://ai.example/v1")]
    [InlineData(AiForm.Messages, "https://ai.example/v1/messages", "https://ai.example/v1")]
    public async Task AnyOtherIsFoundByItsAddress(AiForm form, string address, string found)
    {
        var router = Make(Good(form));
        Assert.Null(await router.ConnectAsync("other", new AiSetup { Way = AiWay.Key, Address = address }, "k", default));
        var setup = _settings.Ais["other"];
        Assert.Equal((found, form, "small-1", "ai.example"), (setup.Address, setup.Form, setup.Model, router.Name));
        Assert.False(router.IsHere("other"));
    }

    [Theory(Timeout = 30000)]
    [InlineData("http://ai.example/v1", "not safe")]
    [InlineData("ftp://ai.example", "no web address")]
    [InlineData("", "no web address")]
    [InlineData("https://ai.example/v2", "speaks a form that I know")]
    public async Task AnAddressHasToBeSafeAndRight(string address, string words)
    {
        var ai = Good();
        Assert.Contains(words, await Make(ai).ConnectAsync("other", new AiSetup { Way = AiWay.Key, Address = address, Model = "m" }, "k", default));
        if (address.StartsWith("http:", StringComparison.Ordinal)) Assert.Empty(ai.Asked);
    }

    [Fact(Timeout = 30000)]
    public async Task OneOnThisPcIsFoundAndNeedsNoKey()
    {
        var ai = new PretendAi((request, _) => request.RequestUri!.Port != 11434 ? (404, "") : request.Method == HttpMethod.Get ? (200, """{"data":[{"id":"qwen"}]}""") : (200, PretendAi.Says(AiForm.Chat, "", "ready", """{"word":"yes"}""")));
        var router = Make(ai);
        var (name, address, models) = Assert.Single(await router.FindHereAsync(default));
        Assert.Equal(("Ollama", "qwen"), (name, Assert.Single(models)));
        Assert.Null(await router.ConnectAsync("here", new AiSetup { Way = AiWay.Here, Address = address, Name = name, Model = models[0] }, "", default));
        Assert.True(router.IsHere("here"));
        Assert.Equal("your own AI", router.Name);
        Assert.Empty(_keys.All);
        Assert.All(ai.Asked, a => Assert.Null(a.Key));
    }

    [Fact(Timeout = 30000)]
    public async Task ItsStepsGoThroughTheSameDoorAsAnyAgents()
    {
        var turn = 0;
        var ai = new PretendAi((_, body) => (200, turn++ switch
        {
            0 => PretendAi.Says(AiForm.Chat, "", "look", """{"app":"Notepad"}"""),
            1 => PretendAi.Says(AiForm.Chat, "", "click", $$"""{"id":"{{System.Text.RegularExpressions.Regex.Match(body!["messages"]!.ToJsonString(), @"\[(e\d+)\] button").Groups[1].Value}}"}"""),
            _ => PretendAi.Says(AiForm.Chat, "Sent."),
        }));
        _settings.Ais["gemini"] = new AiSetup { Way = AiWay.Key, Model = "m" };
        _keys.Set("gemini", "k");
        var router = Make(ai);
        var outcome = await _rig.Session.JobAsync("send it", stop => router.RunAsync("gemini", "send it", true, _ => { }, stop), default, "Gemini");
        Assert.Equal("Sent.", outcome.Message);
        // The person is asked, under the name of the one who wants it; the chosen one stays another.
        Assert.Equal(["allow Notepad", "Click \u201CSend\u201D?"], _rig.Person.Questions);
        Assert.All(_rig.History.Read(), e => Assert.Equal("Gemini", e.Agent));
        Assert.Equal("claude", _settings.Ai);
        Assert.Empty(_server.Connected);
    }

    [Fact]
    public void WindowsKeepsAKeyAndLetsItGo()
    {
        var keys = new WindowsKeys($"Tasklark test {Guid.NewGuid():n}: ");
        Assert.Null(keys.Get("x"));
        try
        {
            keys.Set("x", "k\u00E9y-1");
            keys.Set("x", "key-2");
            Assert.Equal("key-2", keys.Get("x"));
        }
        finally { keys.Set("x", null); }
        Assert.Null(keys.Get("x"));
    }

    [Theory]
    [InlineData("sk-ant-api03-abc", "claude")]
    [InlineData("sk-proj-abc", "chatgpt")]
    [InlineData("T3BlbkFJ", "chatgpt")]
    [InlineData("AIzaSyabc", "gemini")]
    [InlineData("AQ.abc", "gemini")]
    [InlineData("xai-abc", "grok")]
    [InlineData("sk-or-v1-abc", "openrouter")]
    [InlineData("gsk_abc", "groq")]
    [InlineData("nvapi-abc", "nvidia")]
    [InlineData("0123456789abcdef0123456789abcdef.AbCdEfGhIjKlMnOp", "glm")]
    [InlineData("otk_v1_abc", "otari")]
    [InlineData("otk_v1_eu_abc", "otarieu")]
    public void AKeyTellsWhoseItIs(string key, string id)
    {
        Assert.Equal(id, AiCatalog.WhoseKey(key)?.Id);
        Assert.Single(AiCatalog.All, m => m.KeyForm.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(key, m.KeyForm));
        Assert.Empty(AiCatalog.MayOwn(key));
    }

    [Theory(Timeout = 30000)]
    [InlineData("sk-0123456789abcdef0123456789abcdef", "api.deepseek.com", "deepseek", 1)]
    [InlineData("sk-0123456789abcdef0123456789abcdef", "dashscope-intl.aliyuncs.com", "qwen", 2)]
    [InlineData("sk-0123456789abcdef0123456789abcdef", "nobody", null, 2)]
    [InlineData("AbCdEfGhIjKlMnOpQrStUvWxYz012345", "api.mistral.ai", "mistral", 1)]
    [InlineData("brand-new-company-1234", "nobody", null, 0)]
    public async Task AKeyWithoutAMarkIsShownOnlyToThoseItLooksLike(string key, string takes, string? id, int asked)
    {
        var ai = new PretendAi((request, _) => request.RequestUri!.Host == takes ? (200, """{"data":[{"id":"small-1"}]}""") : (401, PretendAi.Wrong("bad key")));
        Assert.Equal(id, (await Make(ai).OwnerAsync($" {key} ", default))?.Id);
        Assert.Equal(asked, ai.Asked.Count);
    }

    [Fact(Timeout = 30000)]
    public async Task ABusyOrSlowModelGivesWayToTheNext()
    {
        var waits = 0;
        var ai = new PretendAi((request, body) => request.Method == HttpMethod.Get ? (200, """{"data":[{"id":"models/gemini-4-hydrogen"},{"id":"models/gemini-3.8-flash"},{"id":"models/gemini-3.5-flash-lite"}]}""")
            : body!["model"]!.ToString() == "gemini-3.8-flash" ? (429, PretendAi.Wrong("slow down")) : (200, PretendAi.Says(AiForm.Chat, "", "ready", """{"word":"yes"}""")));
        var router = new AiRouter("x", _folder, _settings, _keys, _server.Lend, ai, _ => null) { Wait = (_, _) => { waits++; return Task.CompletedTask; } };
        Assert.Null(await router.ConnectAsync("gemini", new AiSetup { Way = AiWay.Key }, "AIzaX", default));
        Assert.Equal(("gemini-3.5-flash-lite", 0, 3), (_settings.Ais["gemini"].Model, waits, ai.Asked.Count));
        Assert.All(ai.Asked.Skip(1), a => Assert.Equal("low", a.Body!["reasoning_effort"]?.ToString()));
    }

    [Fact(Timeout = 30000)]
    public async Task EveryRequestSaysWhichProgramItIs()
    {
        var names = new List<string>();
        var router = Make(new PretendAi((request, _) =>
        {
            names.Add(request.Headers.UserAgent.ToString());
            return request.Method == HttpMethod.Get ? (200, """{"data":[{"id":"alibaba/qwen3.8-flash"},{"id":"a-1"}]}""") : (200, PretendAi.Says(AiForm.Chat, "", "ready", """{"word":"yes"}"""));
        }));
        Assert.Null(await router.ConnectAsync("otari", new AiSetup { Way = AiWay.Key }, "otk_v1_abc", default));
        Assert.Equal("alibaba/qwen3.8-flash", _settings.Ais["otari"].Model);
        Assert.Equal(["Tasklark"], names.Distinct());
        Assert.True(names.Count >= 2);
    }

    [Fact(Timeout = 30000)]
    public async Task AKeyIsSentToNobodyButItsOwner()
    {
        var ai = Good();
        Assert.Contains("from Gemini, not from Mistral", await Make(ai).ConnectAsync("mistral", new AiSetup { Way = AiWay.Key }, "AIzaSyabc", default));
        Assert.Empty(ai.Asked);
        Assert.Empty(_keys.All);
    }

    [Fact(Timeout = 30000)]
    public async Task AModelThatCannotDoItIsPassedOver()
    {
        var ai = new PretendAi((request, body) => request.Method == HttpMethod.Get ? (200, """{"data":[{"id":"a-1"},{"id":"zai-org/GLM-5.4"},{"id":"openai/gpt-oss-120b"}]}""")
            : body?["model"]?.ToString() == "zai-org/GLM-5.4" ? (403, PretendAi.Wrong("not in your plan")) : (200, PretendAi.Says(AiForm.Chat, "", "ready", """{"word":"yes"}""")));
        var router = Make(ai);
        Assert.Null(await router.ConnectAsync("groq", new AiSetup { Way = AiWay.Key }, "gsk_abc", default));
        Assert.Equal(("openai/gpt-oss-120b", "Groq"), (_settings.Ais["groq"].Model, router.Name));
        Assert.All(ai.Asked, a => Assert.StartsWith("https://api.groq.com/openai/v1/", a.Url));
    }

    [Fact]
    public void TheListIsInOrder()
    {
        Assert.Equal(AiCatalog.All.Length, AiCatalog.All.Select(m => m.Id).Distinct().Count());
        Assert.All(AiCatalog.All, m =>
        {
            // Its button is named after it, and such a name takes letters only.
            Assert.All(m.Id, c => Assert.True(char.IsAsciiLetterLower(c)));
            Assert.True(m.HasApp || m.TakesKey || m.Id == AiCatalog.Here);
            Assert.True(!m.HasApp || m.AppName.Length > 0 && m.SignIn.Length > 0 && m.AppPage.StartsWith("https://", StringComparison.Ordinal));
            Assert.True(m.Address.Length == 0 || m.Address.StartsWith("https://", StringComparison.Ordinal) && m.KeyPage.StartsWith("https://", StringComparison.Ordinal));
        });
        Assert.Equal("claude-opus-5-10", AiCatalog.Pick(AiCatalog.Of("claude")!, ["claude-opus-5-6", "claude-sonnet-9", "claude-opus-5-10", "claude-opus-4-20250514"]));
    }
}

/// <summary>The other apps that do big jobs with the person's account.</summary>
public sealed class HelperAppsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tasklark-helper-").FullName;
    private readonly List<string> _said = [];
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    [Theory]
    [InlineData("chatgpt", "codex")]
    [InlineData("codex", "codex")]
    [InlineData("grok", "grok")]
    [InlineData("kiro", "kiro-cli")]
    public void TheProgramItselfIsFound(string id, string file)
    {
        Assert.Null(HelperApps.Find(id, [_folder]));
        File.WriteAllText(Path.Combine(_folder, file + ".exe"), "");
        Assert.Equal(Path.Combine(_folder, file + ".exe"), HelperApps.Find(id, [_folder])?.Program);
    }

    [Theory]
    [InlineData("chatgpt", "features.shell_tool=false", "--ignore-user-config")]
    [InlineData("grok", "MCPTool(tasklark__*)", "--prompt-file")]
    [InlineData("kiro", "--trust-tools=@tasklark", "--no-interactive")]
    public void EachIsHeldToTheToolsOfTasklark(string id, string one, string two)
    {
        var start = HelperApps.Start(id, ("app.exe", []), @"C:\My Apps\Tasklark.exe", Path.Combine(_folder, id), "The job: \"x\"", "", "Do it.");
        Assert.Contains(one, start.ArgumentList);
        Assert.Contains(two, start.ArgumentList);
        Assert.DoesNotContain("-m", start.ArgumentList);
        Assert.Contains("some-model", HelperApps.Start(id, ("app.exe", []), "x", Path.Combine(_folder, id), "j", "some-model", "Do it.").ArgumentList);
        // Where Tasklark is stands in a file or in the call, with its backslashes doubled.
        var all = string.Join('\n', start.ArgumentList.Concat(Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Select(File.ReadAllText)));
        Assert.Contains("--mcp", all);
        if (id == "chatgpt") Assert.Contains(@"C:\\My Apps\\Tasklark.exe", all);
    }

    [Fact]
    public void WhatCodexReportsIsUnderstood()
    {
        var report = new HelperApps.Report(AiCatalog.Of("chatgpt")!);
        Assert.Null(report.Read("""{"type":"item.completed","item":{"type":"agent_message","text":"Looking."}}""", _said.Add));
        Assert.Null(report.Read("""{"type":"item.completed","item":{"type":"web_search","query":"hats"}}""", _said.Add));
        Assert.Null(report.Read("""{"type":"item.completed","item":{"type":"error","message":"a warning"}}""", _said.Add));
        Assert.Null(report.Read("no json", _said.Add));
        Assert.Null(report.Read("""{"type":"item.completed","item":{"type":"agent_message","text":"**Two** hats."}}""", _said.Add));
        Assert.Equal(new Outcome(OutcomeKind.Answered, "Two hats."), report.Read("""{"type":"turn.completed","usage":{}}""", _said.Add));
        Assert.Equal(["Looking.", "Searching the web: hats", "Two hats."], _said);
        Assert.Contains("codex login", report.Read("""{"type":"turn.failed","error":{"message":"unexpected status 401 Unauthorized"}}""", _said.Add)!.Message);
    }

    [Fact(Timeout = 60000)]
    public async Task WhatKiroWritesIsItsAnswer()
    {
        var file = Path.Combine(_folder, "kiro.ps1");
        File.WriteAllText(file, "$e = [char]27\n\"$e[35m> $e[0mLooking.\"\n''\n\"$e[1mTwo hats.$e[0m\"\n");
        var job = new BigJob("x", _folder, () => (Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", file]), "kiro");
        Assert.Equal(new Outcome(OutcomeKind.Answered, "Two hats."), await job.RunAsync("x", "", "low", 1, _said.Add, default));
        Assert.Equal(["Looking.", "Two hats."], _said);
    }
}

/// <summary>What the person says about the AIs.</summary>
public class AiWordsTests
{
    [Theory]
    [InlineData("use Gemini for big jobs", "gemini")]
    [InlineData("please use chat gpt from now on", "chatgpt")]
    [InlineData("Use Codex.", "codex")]
    [InlineData("switch the AI to Grok", "grok")]
    [InlineData("change my AI to Claude", "claude")]
    [InlineData("switch to deep seek for big jobs", "deepseek")]
    [InlineData("use my own AI for everything", "here")]
    public void AnotherOneIsChosen(string said, string id) => Assert.Equal(new AiAsk.Use(AiCatalog.Of(id)!), AiWords.Asked(said));

    [Theory]
    [InlineData("connect Gemini", "gemini")]
    [InlineData("disconnect ChatGPT please", "chatgpt")]
    [InlineData("add another AI", null)]
    [InlineData("open AI settings", null)]
    [InlineData("open big jobs settings", null)]
    public void ThePageIsShown(string said, string? id) => Assert.Equal(new AiAsk.Show(id is null ? null : AiCatalog.Of(id)), AiWords.Asked(said));

    [Theory]
    [InlineData("which AI are you using?")]
    [InlineData("what AI do you use")]
    [InlineData("who does the big jobs")]
    public void ItTellsWhichOne(string said) => Assert.IsType<AiAsk.Which>(AiWords.Asked(said));

    [Theory]
    [InlineData("switch to gemini")]
    [InlineData("open chatgpt")]
    [InlineData("go to the grok tab")]
    [InlineData("use the pen")]
    [InlineData("connect to the wifi")]
    [InlineData("search for claude")]
    [InlineData("what is AI")]
    [InlineData("use gemini to find a hotel")]
    public void OtherWordsAreNotAboutIt(string said) => Assert.Null(AiWords.Asked(said));

    [Theory]
    [InlineData("ask Gemini to find a hotel", "gemini", "find a hotel")]
    [InlineData("let Chat GPT find a hotel", "chatgpt", "find a hotel")]
    [InlineData("use grok to find a hotel", "grok", "find a hotel")]
    [InlineData("Gemini, find a hotel", "gemini", "find a hotel")]
    [InlineData("ask Claude to find a hotel", "claude", "find a hotel")]
    public void OneJobCanGoToAnother(string said, string id, string job) => Assert.Equal((id, job), (BigWork.Who(said)?.Id, BigWork.Named(said)));

    [Theory]
    [InlineData("tell Kimi I am late")]
    [InlineData("open Gemini")]
    [InlineData("ask Gemini")]
    [InlineData("search Mistral on YouTube")]
    public void ANameAloneIsNoJob(string said) => Assert.Null(BigWork.Named(said));

    [Fact]
    public void ABigJobIsForTheChosenOne() => Assert.Null(BigWork.Who("big job: ask around for hats"));
}
