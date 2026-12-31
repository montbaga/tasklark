using Tasklark.Agents;

namespace Tasklark.App.Ui;

/// <summary>The page AI: who does the big jobs. Each AI has a button, and below them stands how to connect the chosen one.</summary>
public sealed partial class SettingsWindow
{
    /// <summary>The AI whose details show; empty: the one in use.</summary>
    private string _ai = "";
    /// <summary>What was typed and is not connected yet. The key is in no other place, and goes when the window does.</summary>
    private string _key = "", _anyKey = "", _address = "", _model = "", _calls = "";
    private (string Id, CancellationTokenSource Stop)? _trying;
    private (string Id, string Text, bool Bad)? _told;
    private List<(string Name, string Address, List<string> Models)>? _here;
    private readonly Dictionary<string, int> _chosen = [];
    private readonly Dictionary<string, List<string>> _models = [];

    /// <summary>From a spoken "connect Gemini".</summary>
    public void ShowAi(string? id)
    {
        if (id is not null) Choose(id);
        Draw();
    }

    private void Choose(string id)
    {
        if (_ai == id) return;
        _ai = id;
        (_key, _address, _model, _calls, _told, _here) = ("", "", "", "", null, null);
    }

    private void AiPage()
    {
        var ai = _host.Ai;
        Title("AI for big jobs", "Short requests are done on this PC. A long one, such as \u201Cbig job: find five hotels in Rome and put them in a table\u201D, needs a stronger AI. Choose the one you have.");
        Note(AiCatalog.Of(S.Ai) is null ? "None is chosen. Press the one you want." : ai.ProblemOf(S.Ai) is { } problem ? problem : $"In use now: {(S.Ai == AiCatalog.Here ? "the AI on this PC" : ai.NameOf(S.Ai))}.", style: "strong");

        // A key is all that is needed: it shows whose it is, and the rest is known.
        if (_trying is null) Add(Field("AnyKey", "Have a key? Paste it here", _anyKey, (what, text) => { _anyKey = text; if (what == "enter") TakeKey(text); }, secret: true, button: "Connect"));

        var chosen = AiCatalog.Of(_ai.Length > 0 ? _ai : S.Ai) ?? AiCatalog.All[0];
        Add(new("cards") { Parts = [.. AiCatalog.All.Where(m => !m.IsMore || m == chosen || ai.IsConnected(m.Id)).Select(m => Card(m, m == chosen))] });

        Head(chosen.Name);
        if (chosen.About.Length > 0) Note(chosen.About);
        if (ai.SetupOf(chosen.Id) is { } setup) Connected(chosen, setup); else NotConnected(chosen);

        Head("When a job is too much for this PC");
        Choice("BigAsk", "big", "Ask me first, unless I say \u201Cbig job\u201D", S.BigJobs == BigJobs.AskFirst, () => S.BigJobs = BigJobs.AskFirst);
        Choice("BigGo", "big", "Go ahead", S.BigJobs == BigJobs.GoAhead, () => S.BigJobs = BigJobs.GoAhead, S.Policy == ActingPolicy.NeverAsk ? "It asks nothing in between. Say \u201Cstop\u201D to end it." : "Sending, deleting, buying and installing are still asked about.");
        Choice("BigOff", "big", "Never use it", S.BigJobs == BigJobs.Off, () => S.BigJobs = BigJobs.Off);
        Head("By voice");
        Note($"\u201C{S.WakeName}, use Gemini for big jobs\u201D changes to another one that is connected. \u201C{S.WakeName}, ask ChatGPT to find a hotel\u201D gives it this one job.");
        Head("What the AI sees");
        Note("It sees the windows it works in, so what they show goes to the company that makes it, unless the AI runs on this PC. Password apps and terminals are closed to it, and of your files it sees only what a window shows.");
    }

    private void TakeKey(string key)
    {
        key = AiRouter.Cleaned(key);
        if (key.Length > 0 && _trying is null) _ = TakeKeyAsync(key);
    }

    private async Task TakeKeyAsync(string key)
    {
        var maker = AiCatalog.WhoseKey(key);
        if (maker is null)
        {
            Choose(AiCatalog.Other);
            (_key, _anyKey) = (key, "");
            await TryAsync(AiCatalog.Other, "", async stop => (maker = await _host.Ai.OwnerAsync(key, stop)) is not null ? null
                : _host.Ai.IsConnected(AiCatalog.Other) ? "I don\u2019t know the company of that key. Disconnect this one, then connect the new one with its address."
                : "I don\u2019t know the company of this key yet. Paste its address below too: it stands where you got the key, often as \u201Cbase URL\u201D.");
            if (maker is null) return;
        }
        Choose(maker.Id);
        (_key, _anyKey) = (key, "");
        Connect(maker, new AiSetup { Way = AiWay.Key });
    }

    private Part Card(AiMaker maker, bool isChosen)
    {
        var state = S.Ai == maker.Id && _host.Ai.ProblemOf(maker.Id) is null ? "In use" : _host.Ai.IsConnected(maker.Id) ? "Connected" : "";
        return new("card")
        {
            Id = "Ai_" + maker.Id, Text = maker.Name, On = isChosen, Style = state.Length > 0 ? "good" : null,
            About = state.Length > 0 ? "\u2713  " + state : maker.Id switch { AiCatalog.Here => "Free, private", AiCatalog.Other => "New or old", "codex" => "Your ChatGPT plan", "openrouter" => "Many models", _ => maker.Company == maker.Name ? "With a key" : maker.Company },
            Does = (_, _) => { Choose(maker.Id); Draw(); },
        };
    }

    private void Connected(AiMaker maker, AiSetup setup)
    {
        var ai = _host.Ai;
        Note(setup.Way switch
        {
            AiWay.App => $"Connected with your own account, through {maker.AppName}. It counts against your plan there.",
            AiWay.Key => ai.IsHere(maker.Id) ? $"Connected: {setup.Name}, on this PC." : $"Connected{(maker.Id == AiCatalog.Other ? $": {setup.Name}" : "")}, with your key. The company counts what you use.",
            _ => $"Connected: {setup.Name}, on this PC. It costs nothing, and nothing leaves this PC.",
        });
        if (ai.ProblemOf(maker.Id) is { } problem) { Note(problem, bad: true); GetApp(maker); }
        if (maker.Id == AiCatalog.Claude && setup.Way == AiWay.App)
        {
            Choice("Opus", "claude", "Claude Opus 5.6: the best at long jobs", S.BigJobModel == "claude-opus-5-6", () => S.BigJobModel = "claude-opus-5-6");
            Choice("Sonnet", "claude", "Claude Sonnet 5.6: uses less of your account", S.BigJobModel == "claude-sonnet-5-6", () => S.BigJobModel = "claude-sonnet-5-6");
        }
        else ModelField(maker, setup);
        if (Testing(maker)) return;
        List<Part> row = [];
        if (S.Ai != maker.Id) row.Add(Button("Use this one", () => { _told = null; ai.Use(maker.Id); Draw(); }, main: true, id: "UseThis"));
        row.Add(Button("Try it", () => _ = TryAsync(maker.Id, $"It works: {Tasklark.Text.Capital(ai.NameOf(maker.Id))} is ready.", stop => ai.TryAsync(maker.Id, stop)), id: "TryIt"));
        row.Add(Button("Disconnect", () =>
        {
            if (ai.Current == maker.Id && _host.Session.IsJob) _host.Stop();
            var name = Tasklark.Text.Capital(ai.NameOf(maker.Id));
            _models.Remove(maker.Id);
            ai.Disconnect(maker.Id);
            _told = (maker.Id, setup.Way == AiWay.Key ? $"{name} is disconnected, and its key is deleted from this PC." : $"{name} is disconnected.", false);
            Draw();
        }, id: "Disconnect", name: $"Disconnect {maker.Name}"));
        Row([.. row]);
        Told(maker);
    }

    /// <summary>What the company has, with room to write one that is so new or old that it is not on the list.</summary>
    private void ModelField(AiMaker maker, AiSetup setup)
    {
        void Keep(string model)
        {
            model = model.Trim();
            if (model == setup.Model || model.Length == 0 && setup.Way != AiWay.App) return;
            Change(() => setup.Model = model);
        }
        var known = setup.Way == AiWay.App ? [] : _models.GetValueOrDefault(maker.Id);
        Add(new("field")
        {
            Id = "Model", Text = setup.Way == AiWay.App ? $"Model. Leave it empty for the one that {maker.AppName} uses" : "Model", Value = setup.Model, Style = "pick", Items = known,
            Does = (what, text) => { if (what is "enter" or "leave") Keep(text); },
        });
        if (known is not null) return;
        _models[maker.Id] = [];
        _ = FillAsync();

        async Task FillAsync()
        {
            var models = await _host.Ai.ModelsAsync(maker.Id, CancellationToken.None);
            if (models.Count == 0) return;
            _models[maker.Id] = models;
            Draw(force: false);
        }
    }

    private void NotConnected(AiMaker maker)
    {
        if (Testing(maker)) return;
        Told(maker);
        if (maker.Id == AiCatalog.Here) { OnThisPc(maker); return; }
        if (maker.HasApp)
        {
            if (maker.TakesKey) Sub("With your account");
            Note($"For a plan that you pay by the month. It works through {maker.AppName}, {maker.Company}'s own app.");
            if (_host.Ai.HasProgram(maker.Id)) Press($"Connect my {maker.Name} account", () => Connect(maker, new AiSetup { Way = AiWay.App }), main: true, id: "ConnectApp");
            else GetApp(maker);
        }
        if (!maker.TakesKey) return;
        if (maker.HasApp) Sub("Or with a key");
        if (maker.Id != AiCatalog.Other) Note("A key is a long password for programs. You pay for what you use, apart from a monthly plan.");
        void Go()
        {
            // A key that shows another company goes there, wherever it is pasted.
            if (maker.Id == AiCatalog.Other ? _address.Trim().Length == 0 : AiCatalog.WhoseKey(AiRouter.Cleaned(_key)) is { } owner && owner != maker) TakeKey(_key);
            else Connect(maker, new AiSetup { Way = AiWay.Key, Address = _address, Model = _model, Name = _calls });
        }
        Add(Field("Key", "Key", _key, (what, text) => { _key = text; if (what == "enter") Go(); }, secret: true, button: "Connect"));
        if (maker.KeyPage.Length > 0) Press("Get a key", () => OpenPage(maker.KeyPage), id: "GetKey");
        Note("Ubuntu keeps the key for you, in the keyring that your password opens.");
        if (maker.Id == AiCatalog.Other)
        {
            Sub("Only if Tasklark asks for it");
            Add(Field("Address", "Address (optional)", _address, (what, text) => { _address = text; if (what == "enter") Go(); }, "For example https://api.example.com/v1"));
            Add(Field("FirstModel", "Model (optional)", _model, (what, text) => { _model = text; if (what == "enter") Go(); }));
            Add(Field("Calls", "Name (optional)", _calls, (what, text) => { _calls = text; if (what == "enter") Go(); }));
        }
    }

    private void OnThisPc(AiMaker maker)
    {
        if (_here is null)
        {
            Note("Start Ollama, LM Studio or the like, and then:");
            Press("Find it", () => _ = TryAsync(maker.Id, "", async stop => (_here = await _host.Ai.FindHereAsync(stop)).Count == 0 ? "I found none. Start the program, and see that it has a model and that its server is on." : null), main: true, id: "FindHere");
        }
        foreach (var (name, address, models) in _here ?? [])
        {
            var at = Math.Clamp(_chosen.GetValueOrDefault(address), 0, Math.Max(0, models.Count - 1));
            Add(List("Here_" + address, name, models, at, now => _chosen[address] = now));
            Press($"Connect {name}", () => Connect(maker, new AiSetup { Way = AiWay.Here, Address = address, Name = name, Model = models[Math.Clamp(_chosen.GetValueOrDefault(address), 0, models.Count - 1)] }), main: true);
        }
        if (_here is not null) Press("Look again", () => { (_here, _told) = (null, null); Draw(); });
        Note("Give the model room for 32,000 tokens or more. In Ollama that is \u201CContext length\u201D in its settings.");
    }

    private void GetApp(AiMaker maker)
    {
        Note($"1. Get {maker.AppName} and install it.");
        Press($"Get {maker.AppName}", () => OpenPage(maker.AppPage), id: "GetApp");
        Note("2. Open a terminal, type this, and sign in:");
        Add(new("copy") { Text = maker.SignIn });
        Note("3. Come back here.");
        Press("I have it now", () => { _told = _host.Ai.HasProgram(maker.Id) ? null : (maker.Id, $"I don't see {maker.AppName} on this PC yet.", true); Draw(); }, id: "HaveIt");
    }

    private void Connect(AiMaker maker, AiSetup wanted)
    {
        var key = _key;
        _ = TryAsync(maker.Id, $"Connected. {(maker.Id == AiCatalog.Here ? "It" : maker.Id == AiCatalog.Other ? "This AI" : maker.Name)} does the big jobs from now on.", async stop =>
        {
            if (await _host.Ai.ConnectAsync(maker.Id, wanted, key, stop) is { } why) return why;
            _models.Remove(maker.Id);
            (_key, _address, _model, _calls) = ("", "", "", "");
            return null;
        });
    }

    /// <summary>Does something that takes a while, and tells what came of it.</summary>
    private async Task TryAsync(string id, string good, Func<CancellationToken, Task<string?>> work)
    {
        if (_trying is not null) return;
        using var stop = new CancellationTokenSource();
        (_trying, _told) = ((id, stop), null);
        Draw();
        try { _told = await work(stop.Token) is { } why ? (id, why, true) : good.Length > 0 ? (id, good, false) : null; }
        catch (OperationCanceledException) { _told = (id, "Stopped.", false); }
        catch (Exception e)
        {
            Win.Log.Write("ai", e.GetType().Name + ": " + e.Message);
            _told = (id, "That did not work. tasklark.log says more.", true);
        }
        _trying = null;
        Draw();
    }

    /// <summary>True while one is being tried: then there is nothing else to press.</summary>
    private bool Testing(AiMaker maker)
    {
        if (_trying is not { } now) return false;
        Note(now.Id == maker.Id ? "One moment, I am trying it\u2026" : "One moment, I am still trying another one\u2026");
        Add(new("bar") { Id = "Trying", Text = "Trying it" });
        Press("Stop", now.Stop.Cancel, id: "StopTrying");
        return true;
    }

    private void Told(AiMaker maker) { if (_told is { } told && told.Id == maker.Id) Note(told.Text, told.Bad, told.Bad ? null : "good"); }
}
