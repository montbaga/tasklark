using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Tasklark.Agents;

namespace Tasklark.App.Ui;

/// <summary>The page AI: who does the big jobs. Each AI has a button, and below them stands how to connect the chosen one.</summary>
public sealed partial class SettingsWindow
{
    /// <summary>The AI whose details show; empty: the one in use.</summary>
    private string _ai = "";
    /// <summary>What was typed and is not connected yet. The key is in no other place, and goes when the window does.</summary>
    private string _key = "", _anyKey = "", _address = "", _model = "", _calls = "";
    /// <summary>The key at the top does not show whose it is, so the person is asked.</summary>
    private bool _asksWhose;
    private (string Id, CancellationTokenSource Stop)? _trying;
    private (string Id, string Text, bool Bad)? _told;
    private List<(string Name, string Address, List<string> Models)>? _here;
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
        Title_("AI for big jobs", "Short requests are done on this PC. A long one, such as \u201Cbig job: find five hotels in Rome and put them in a table\u201D, needs a stronger AI. Choose the one you have.");
        var state = Note(AiCatalog.Of(S.Ai) is null ? "None is chosen. Press the one you want." : ai.ProblemOf(S.Ai) is { } problem ? problem : $"In use now: {(S.Ai == AiCatalog.Here ? "the AI on this PC" : ai.NameOf(S.Ai))}.", 10);
        state.FontWeight = FontWeights.SemiBold;
        AutomationProperties.SetLiveSetting(state, AutomationLiveSetting.Polite);

        AnyKey();

        var chosen = AiCatalog.Of(_ai.Length > 0 ? _ai : S.Ai) ?? AiCatalog.All[0];
        var cards = Add(new WrapPanel(), 14);
        foreach (var maker in AiCatalog.All.Where(m => !m.IsMore || m == chosen || ai.IsConnected(m.Id))) cards.Children.Add(Card(maker, maker == chosen));

        Head(chosen.Name);
        if (chosen.About.Length > 0) Note(chosen.About, 6);
        if (ai.SetupOf(chosen.Id) is { } setup) Connected(chosen, setup); else NotConnected(chosen);

        Head("When a job is too much for this PC");
        Choice("BigAsk", "big", "Ask me first, unless I say \u201Cbig job\u201D", S.BigJobs == BigJobs.AskFirst, () => S.BigJobs = BigJobs.AskFirst);
        Choice("BigGo", "big", "Go ahead", S.BigJobs == BigJobs.GoAhead, () => S.BigJobs = BigJobs.GoAhead, S.Policy == ActingPolicy.NeverAsk ? "It asks nothing in between. Say \u201Cstop\u201D to end it." : "Sending, deleting, buying and installing are still asked about.");
        Choice("BigOff", "big", "Never use it", S.BigJobs == BigJobs.Off, () => S.BigJobs = BigJobs.Off);
        Head("By voice");
        Note($"\u201C{S.WakeName}, use Gemini for big jobs\u201D changes to another one that is connected. \u201C{S.WakeName}, ask ChatGPT to find a hotel\u201D gives it this one job.", 6);
        Head("What the AI sees");
        Note("It sees the windows it works in, so what they show goes to the company that makes it, unless the AI runs on this PC. Password apps and terminals are closed to it, and of your files it sees only what a window shows.", 6);
    }

    /// <summary>A key is all that is needed: it shows whose it is, and the rest is known.</summary>
    private void AnyKey()
    {
        Row("Have a key? Paste it", out var row);
        row.IsEnabled = _trying is null;
        var box = new PasswordBox { Name = "AnyKey", Password = _anyKey, Width = 320, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(box, "Have a key? Paste it here");
        box.PasswordChanged += (_, _) => _anyKey = box.Password;
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) TakeKey(_anyKey); };
        row.Children.Add(box);
        Press("Connect", () => TakeKey(_anyKey), 0, row).Name = "ConnectAnyKey";
        if (!_asksWhose) return;
        Part("Which company is this key from?");
        Note("The key does not show it. Tasklark sends it only to the one you press.", 4);
        var companies = Add(new WrapPanel(), 8);
        foreach (var maker in AiCatalog.Unmarked.Append(AiCatalog.Of(AiCatalog.Other)!))
        {
            var isOther = maker.Id == AiCatalog.Other;
            var one = Press(isOther ? "None of these" : maker.Name, () => HasKey(maker, _anyKey, isOther), 0, companies);
            one.Name = "From_" + maker.Id;
            one.Margin = new Thickness(0, 0, 8, 8);
        }
    }

    private void TakeKey(string key)
    {
        _anyKey = AiRouter.Cleaned(key);
        if (_anyKey.Length == 0 || _trying is not null) return;
        if (AiCatalog.WhoseKey(_anyKey) is { } maker) { HasKey(maker, _anyKey, false); return; }
        _asksWhose = true;
        Draw();
        _view.ScrollToTop();
    }

    private void HasKey(AiMaker maker, string key, bool needsAddress)
    {
        Choose(maker.Id);
        (_key, _anyKey, _asksWhose) = (key, "", false);
        if (!needsAddress) { Connect(maker, new AiSetup { Way = AiWay.Key }); return; }
        _told = (maker.Id, _host.Ai.IsConnected(maker.Id) ? "Disconnect this one first. Then there is room for the new one." : "I don\u2019t know this company yet, so I need its address too. It stands where you got the key, often as \u201Cbase URL\u201D.", false);
        Draw();
    }

    private Button Card(AiMaker maker, bool isChosen)
    {
        var state = S.Ai == maker.Id && _host.Ai.ProblemOf(maker.Id) is null ? "In use" : _host.Ai.IsConnected(maker.Id) ? "Connected" : "";
        var name = new TextBlock { Text = maker.Name, FontWeight = FontWeights.SemiBold, FontSize = 14 };
        var below = new TextBlock { Text = state.Length > 0 ? "\u2713  " + state : maker.Id switch { AiCatalog.Here => "Free, private", AiCatalog.Other => "New or old", "codex" => "Your ChatGPT plan", "openrouter" => "Many models", _ => maker.Company == maker.Name ? "With a key" : maker.Company }, FontSize = 12.5, Margin = new Thickness(0, 2, 0, 0) };
        below.SetResourceReference(TextBlock.ForegroundProperty, state.Length > 0 ? "Good" : "InkSoft");
        var card = new Button
        {
            Name = "Ai_" + maker.Id, Width = 136, Height = 58, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 4, 5), HorizontalContentAlignment = HorizontalAlignment.Left,
            Content = new StackPanel { Children = { name, below } }, BorderThickness = new Thickness(isChosen ? 2 : 1),
        };
        if (isChosen) card.SetResourceReference(BorderBrushProperty, "Accent");
        AutomationProperties.SetName(card, maker.Name + (state.Length > 0 ? ", " + state : ""));
        AutomationProperties.SetItemStatus(card, isChosen ? "Shown below" : "");
        card.Click += (_, _) => { Choose(maker.Id); Draw(); };
        return card;
    }

    private void Connected(AiMaker maker, AiSetup setup)
    {
        var ai = _host.Ai;
        Note(setup.Way switch
        {
            AiWay.App => $"Connected with your own account, through {maker.AppName}. It counts against your plan there.",
            AiWay.Key => ai.IsHere(maker.Id) ? $"Connected: {setup.Name}, on this PC." : $"Connected{(maker.Id == AiCatalog.Other ? $": {setup.Name}" : "")}, with your key. The company counts what you use.",
            _ => $"Connected: {setup.Name}, on this PC. It costs nothing, and nothing leaves this PC.",
        }, 8);
        if (ai.ProblemOf(maker.Id) is { } problem) { Note(problem, 6, bad: true); GetApp(maker); }
        if (maker.Id == AiCatalog.Claude && setup.Way == AiWay.App)
        {
            Choice("Opus", "claude", "Claude Opus 5.6: the best at long jobs", S.BigJobModel == "claude-opus-5-6", () => S.BigJobModel = "claude-opus-5-6");
            Choice("Sonnet", "claude", "Claude Sonnet 5.6: uses less of your account", S.BigJobModel == "claude-sonnet-5-6", () => S.BigJobModel = "claude-sonnet-5-6");
        }
        else ModelField(maker, setup);
        if (Testing(maker)) return;
        var row = Add(new StackPanel { Orientation = Orientation.Horizontal }, 14);
        if (S.Ai != maker.Id) Press("Use this one", () => { _told = null; ai.Use(maker.Id); Draw(); }, 0, row, main: true).Margin = new Thickness(0, 0, 8, 0);
        Press("Try it", () => _ = TryAsync(maker.Id, $"It works: {Tasklark.Text.Capital(ai.NameOf(maker.Id))} is ready.", stop => ai.TryAsync(maker.Id, stop)), 0, row).Margin = new Thickness(0, 0, 8, 0);
        var off = Press("Disconnect", () =>
        {
            if (ai.Current == maker.Id && _host.Session.IsJob) _host.Stop();
            var name = Tasklark.Text.Capital(ai.NameOf(maker.Id));
            _models.Remove(maker.Id);
            ai.Disconnect(maker.Id);
            _told = (maker.Id, setup.Way == AiWay.Key ? $"{name} is disconnected, and its key is deleted from this PC." : $"{name} is disconnected.", false);
            Draw();
        }, 0, row);
        off.Name = "Disconnect";
        AutomationProperties.SetName(off, $"Disconnect {maker.Name}");
        Told(maker);
    }

    /// <summary>What the company has, with room to write one that is so new or old that it is not on the list.</summary>
    private void ModelField(AiMaker maker, AiSetup setup)
    {
        Note(setup.Way == AiWay.App ? $"Model. Leave it empty for the one that {maker.AppName} uses." : "Model", 12);
        var box = Add(new ComboBox { Name = "Model", IsEditable = true, IsTextSearchEnabled = false, Text = setup.Model, Width = 340, HorizontalAlignment = HorizontalAlignment.Left }, 4);
        AutomationProperties.SetName(box, "Model");
        void Keep(string model)
        {
            model = model.Trim();
            if (model == setup.Model || model.Length == 0 && setup.Way != AiWay.App) return;
            Change(() => setup.Model = model);
        }
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is string model) Keep(model); };
        box.LostKeyboardFocus += (_, _) => { if (!box.IsKeyboardFocusWithin) Keep(box.Text); };
        if (setup.Way == AiWay.App) return;
        if (_models.TryGetValue(maker.Id, out var known)) Fill(known); else _ = FillAsync();

        void Fill(List<string> models)
        {
            foreach (var model in models) box.Items.Add(model);
            box.Text = setup.Model;
        }

        async Task FillAsync()
        {
            var models = await _host.Ai.ModelsAsync(maker.Id, CancellationToken.None);
            if (models.Count == 0) return;
            _models[maker.Id] = models;
            if (box.Items.Count == 0 && !box.IsKeyboardFocusWithin) Fill(models);
        }
    }

    private void NotConnected(AiMaker maker)
    {
        if (Testing(maker)) return;
        Told(maker);
        if (maker.Id == AiCatalog.Here) { OnThisPc(maker); return; }
        if (maker.HasApp)
        {
            if (maker.TakesKey) Part("With your account");
            Note($"For a plan that you pay by the month. It works through {maker.AppName}, {maker.Company}'s own app.", 4);
            if (_host.Ai.HasProgram(maker.Id)) Press($"Connect my {maker.Name} account", () => Connect(maker, new AiSetup { Way = AiWay.App }), 10, main: true).Name = "ConnectApp";
            else GetApp(maker);
        }
        if (!maker.TakesKey) return;
        if (maker.HasApp) Part("Or with a key");
        if (maker.Id != AiCatalog.Other) Note("A key is a long password for programs. You pay for what you use, apart from a monthly plan.", 4);
        Row("Key", out var row);
        var key = new PasswordBox { Name = "Key", Password = _key, Width = 340, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(key, "Key");
        key.PasswordChanged += (_, _) => _key = key.Password;
        void Go()
        {
            if (maker.Id == AiCatalog.Other && _address.Trim().Length == 0) TakeKey(_key);
            else Connect(maker, new AiSetup { Way = AiWay.Key, Address = _address, Model = _model, Name = _calls });
        }
        key.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); };
        row.Children.Add(key);
        var buttons = Add(new StackPanel { Orientation = Orientation.Horizontal }, 12);
        var connect = Press("Connect", Go, 0, buttons, main: true);
        connect.Name = "ConnectKey";
        connect.Margin = new Thickness(0, 0, 8, 0);
        if (maker.KeyPage.Length > 0) Press("Get a key", () => OpenPage(maker.KeyPage), 0, buttons);
        Note("Windows keeps the key for you, locked to your account on this PC.", 8);
        if (maker.Id == AiCatalog.Other)
        {
            Part("Only if Tasklark asks for it");
            Field("Address", "Address (optional)", _address, text => _address = text, "https://api.example.com/v1");
            Field("FirstModel", "Model (optional)", _model, text => _model = text);
            Field("Calls", "Name (optional)", _calls, text => _calls = text);
        }
    }

    private void OnThisPc(AiMaker maker)
    {
        if (_here is null)
        {
            Note("Start Ollama, LM Studio or the like, and then:", 10);
            Press("Find it", () => _ = TryAsync(maker.Id, "", async stop => (_here = await _host.Ai.FindHereAsync(stop)).Count == 0 ? "I found none. Start the program, and see that it has a model and that its server is on." : null), 10, main: true).Name = "FindHere";
        }
        foreach (var (name, address, models) in _here ?? [])
        {
            Row(name, out var row);
            var box = new ComboBox { Width = 340, ItemsSource = models, SelectedIndex = 0 };
            AutomationProperties.SetName(box, $"Model in {name}");
            row.Children.Add(box);
            var connect = Press("Connect", () => Connect(maker, new AiSetup { Way = AiWay.Here, Address = address, Name = name, Model = (string)box.SelectedItem }), 0, row, main: true);
            connect.Margin = new Thickness(8, 0, 0, 0);
            AutomationProperties.SetName(connect, $"Connect {name}");
        }
        if (_here is not null) Press("Look again", () => { (_here, _told) = (null, null); Draw(); }, 12);
        Note("Give the model room for 32,000 tokens or more. In Ollama that is \u201CContext length\u201D in its settings.", 10);
    }

    private void GetApp(AiMaker maker)
    {
        Note($"1. Get {maker.AppName} and install it.", 10);
        Press($"Get {maker.AppName}", () => OpenPage(maker.AppPage), 6).Name = "GetApp";
        Note("2. Open a terminal, type this, and sign in:", 12);
        Command(maker.SignIn);
        Note("3. Come back here.", 12);
        Press("I have it now", () => { _told = _host.Ai.HasProgram(maker.Id) ? null : (maker.Id, $"I don't see {maker.AppName} on this PC yet.", true); Draw(); }, 6);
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
        Keyboard.ClearFocus();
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
        var note = Note(now.Id == maker.Id ? "One moment, I am trying it\u2026" : "One moment, I am still trying another one\u2026", 12);
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Polite);
        var bar = Add(new ProgressBar { IsIndeterminate = true, Height = 6 }, 10);
        AutomationProperties.SetName(bar, "Trying it");
        Press("Stop", now.Stop.Cancel, 10);
        return true;
    }

    private void Told(AiMaker maker)
    {
        if (_told is not { } told || told.Id != maker.Id) return;
        var note = Note(told.Text, 12, told.Bad);
        if (!told.Bad) note.SetResourceReference(TextBlock.ForegroundProperty, "Good");
        AutomationProperties.SetLiveSetting(note, AutomationLiveSetting.Assertive);
    }

    private void Part(string text) => AutomationProperties.SetHeadingLevel(Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold }, 16), AutomationHeadingLevel.Level3);

    private void Row(string label, out StackPanel row)
    {
        row = Add(new StackPanel { Orientation = Orientation.Horizontal }, 10);
        row.Children.Add(new TextBlock { Text = label, Width = 150, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
    }

    private void Field(string id, string label, string value, Action<string> set, string hint = "")
    {
        Row(label, out var row);
        var field = new TextBox { Name = id, Text = value, Width = 340 };
        AutomationProperties.SetName(field, label);
        if (hint.Length > 0) field.ToolTip = $"For example {hint}";
        field.TextChanged += (_, _) => set(field.Text);
        row.Children.Add(field);
    }

    private static void OpenPage(string address) { using var page = Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
}
