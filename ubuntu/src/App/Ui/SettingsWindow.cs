using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;
using Tasklark.Agents;
using Tasklark.Body;
using Tasklark.Models;
using Tasklark.Voice;

namespace Tasklark.App.Ui;

/// <summary>One thing on a page: what the window draws, and what happens when somebody uses it.</summary>
internal sealed class Part(string kind)
{
    public string Kind { get; } = kind;
    public string? Id { get; set; }
    public string? Text { get; init; }
    public string? About { get; set; }
    /// <summary>"main", "bad", "good", "strong", "secret" …</summary>
    public string? Style { get; init; }
    public string? Value { get; init; }
    public bool On { get; init; }
    public bool Off { get; init; }
    public double? Share { get; set; }
    public IReadOnlyList<string>? Items { get; init; }
    public int? Index { get; init; }
    /// <summary>Asked before it happens.</summary>
    public string? Sure { get; init; }
    public List<Part>? Parts { get; init; }
    /// <summary>What was done with it: "press", "change", "enter" or "leave", and what it holds now.</summary>
    [JsonIgnore] public Action<string, string>? Does { get; init; }
}

/// <summary>
/// The settings. The window itself is a small program of its own (window.js) that only draws the pages it is given;
/// what they say and do is here. Every page is made anew from the settings, so nothing in it can be out of date.
/// </summary>
public sealed partial class SettingsWindow
{
    private static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly string[] Pages = ["Welcome", "General", "Actions", "AI", "Voice", "Models", "Agents", "History"];

    private readonly Host _host;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly Dictionary<string, (CancellationTokenSource Stop, string Text, double Share)> _downloads = [];
    private readonly Dictionary<string, string> _problems = [], _news = [];
    private readonly Dictionary<string, Part> _known = [];
    private Process? _window;
    private string _page = "General", _sent = "";
    private List<Part> _to = [];
    private bool _isHidden, _isDue, _force;

    private Settings S => _host.Settings;
    /// <summary>A model is on its way here.</summary>
    public bool Gets => _downloads.Count > 0;
    public event EventHandler? Closed;

    public SettingsWindow(Host host)
    {
        _host = host;
        _host.Updater.Updates.Moved += OnArriving;
    }

    // The window -----------------------------------------------------------------------------

    private static string Script => Path.Combine(AppContext.BaseDirectory, "window", "window.js");

    public void Open(string page)
    {
        _search = "";
        _page = page;
        if (_window is null && !Begin()) return;
        _isHidden = false;
        Draw();
        Write(new { show = true });
        // A program that was not clicked may not come to the front by itself.
        var process = _window!.Id;
        Task.Run(async () =>
        {
            for (var i = 0; i < 40; i++, await Task.Delay(100))
                if (GnomeShell.Here.Look().Windows.FirstOrDefault(w => w.Pid == process) is { } its) { if (!its.Front) GnomeShell.Here.Activate((nint)its.Id); return; }
        });
    }

    private bool Begin()
    {
        try
        {
            var window = Process.Start(new ProcessStartInfo("gjs", ["-m", Script]) { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false })!;
            Win.Native.EndWithUs(window);
            window.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) _ui.BeginInvoke(() => Hear(line)); };
            window.EnableRaisingEvents = true;
            window.Exited += (_, _) => _ui.BeginInvoke(() => End(window));
            window.BeginOutputReadLine();
            _window = window;
            return true;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            Win.Log.Write("settings", e.Message);
            _host.Bar.Say("The settings did not open. Install the package gjs.");
            return false;
        }
    }

    private void End(Process window)
    {
        if (!ReferenceEquals(_window, window)) return;
        _window = null;
        _sent = "";
        _host.Updater.Updates.Moved -= OnArriving;
        foreach (var d in _downloads.Values) d.Stop.Cancel();
        _trying?.Stop.Cancel();
        HotKeys.Rest(false);
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Close() => Write(new { quit = true });
    public void Hide() { _isHidden = true; Write(new { hide = true }); }

    private void Write(object what)
    {
        try
        {
            if (_window is not { } window) return;
            window.StandardInput.WriteLine(JsonSerializer.Serialize(what, Json));
            window.StandardInput.Flush();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
    }

    private sealed record Said(string? Page, string? Id, string? What, string? Value);

    private void Hear(string line)
    {
        Said? said;
        try { said = JsonSerializer.Deserialize<Said>(line, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return; }
        if (said?.Page is { } page && Pages.Contains(page)) { (_page, _search) = (page, ""); Draw(); }
        else if (said is { Id: { } id, What: { } what } && _known.TryGetValue(id, out var part) && !part.Off) part.Does?.Invoke(what, said.Value ?? "");
    }

    /// <summary>Something outside of this window changed. Not under the person's hands: the window keeps a field that is typed in.</summary>
    public void Refresh() { if (_window is not null && !_isHidden) Draw(force: false); }

    /// <summary>Drawn once for all that changes together.</summary>
    private void Draw(bool force = true)
    {
        _force |= force;
        if (_isDue || _window is null) return;
        _isDue = true;
        _ui.BeginInvoke(Make, DispatcherPriority.Background);
    }

    private void Make()
    {
        _isDue = false;
        if (_window is null) return;
        _to = [];
        switch (_page)
        {
            case "Welcome": Welcome(); break;
            case "General": General(); break;
            case "Actions": Actions(); break;
            case "AI": AiPage(); break;
            case "Voice": VoicePage(); break;
            case "Models": Models(); break;
            case "Agents": AgentsPage(); break;
            case "History": HistoryPage(); break;
        }
        _known.Clear();
        var count = 0;
        void Name(IEnumerable<Part> parts)
        {
            foreach (var part in parts)
            {
                if (part.Does is not null) { part.Id ??= $"n{count++}"; _known[part.Id] = part; }
                if (part.Parts is not null) Name(part.Parts);
            }
        }
        Name(_to);
        var made = JsonSerializer.Serialize(new { page = _page, pages = Pages.Select(p => new[] { p, p switch { "Agents" => "Agents (MCP)", "AI" => "Big jobs", _ => p } }), parts = _to, force = _force }, Json);
        _force = false;
        if (made == _sent) return;
        _sent = made;
        try { _window.StandardInput.WriteLine(made); _window.StandardInput.Flush(); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
    }

    // Pieces ---------------------------------------------------------------------------------

    private Part Add(Part part) { _to.Add(part); return part; }
    private void Title(string text, string? about = null) => Add(new("title") { Text = text, About = about });
    private void Head(string text) => Add(new("head") { Text = text });
    private void Sub(string text) => Add(new("sub") { Text = text });
    private void Note(string text, bool bad = false, string? style = null) => Add(new("note") { Text = text, Style = bad ? "bad" : style });

    private void Toggle(string id, string label, bool on, Action<bool> set, string? about = null, bool enabled = true) =>
        Add(new("toggle") { Id = id, Text = label, About = about, On = on, Off = !enabled, Does = (_, value) => { Change(() => set(value == "1")); Draw(); } });

    private void Choice(string id, string group, string label, bool on, Action set, string? about = null) =>
        Add(new("choice") { Id = id, Value = group, Text = label, About = about, On = on, Does = (_, value) => { if (value == "1") { Change(set); Draw(); } } });

    private static Part Button(string label, Action act, bool main = false, string? id = null, string? sure = null, string? name = null) =>
        new("button") { Id = id, Text = label, About = name, Style = main ? "main" : null, Sure = sure, Does = (_, _) => act() };

    private void Press(string label, Action act, bool main = false, string? id = null) => Row(Button(label, act, main, id));
    private void Row(params Part[] parts) => Add(new("row") { Parts = [.. parts] });

    /// <summary>`act` gets what was done, "change", "enter" or "leave", and the text.</summary>
    private static Part Field(string id, string label, string value, Action<string, string> act, string hint = "", bool secret = false, string? button = null) =>
        new("field") { Id = id, Text = label, Value = value, About = hint.Length > 0 ? hint : null, Style = secret ? "secret" : null, Items = button is null ? null : [button], Does = act };

    private static Part List(string id, string label, IReadOnlyList<string> items, int index, Action<int> set) =>
        new("list") { Id = id, Text = label, Items = items, Index = index, Does = (_, value) => { if (int.TryParse(value, out var at)) set(at); } };

    private void Change(Action change)
    {
        change();
        S.Save();
    }

    private void KeyField(string id, string label, string value, Action<string> set)
    {
        Add(new("keys")
        {
            Id = id, Text = label, Value = KeyCombo.Parse(value)?.Display ?? value,
            Does = (what, said) =>
            {
                HotKeys.Rest(what == "listen");
                if (what != "change") return;
                if (KeyCombo.Parse(said) is not { } keys || !keys.Ctrl && !keys.Alt || HotKeys.Accelerator(keys) is null) { _problems[id] = "With Ctrl or Alt, please."; Draw(); return; }
                _problems.Remove(id);
                Change(() => set(said));
                Draw();
            },
        });
        if (_problems.TryGetValue(id, out var problem)) Note(problem, bad: true);
        else if (_host.TakenHotKeys.Contains(value)) Note("Something else already uses these keys. Choose others.", bad: true);
    }

    private static void OpenPage(string address)
    {
        if (GnomeShell.Here.Open("", [address])) return;
        Run.Does("xdg-open", address);
    }

    private static string Keys(string combo) => KeyCombo.Parse(combo)?.Display ?? combo;

    // Pages -----------------------------------------------------------------------------------

    private void OneMoreStep() { if (DesktopPart.Missing is { } missing) Note(missing, style: "strong"); }

    private void Welcome()
    {
        Title("Tell your PC what to do",
            "Tasklark reads the window in front of you and works it as you would: it opens, clicks, types and answers questions about what is there. The model runs on this PC, and what is on your screen stays here. Only a big job goes to a stronger AI, if you let it: Claude, ChatGPT, Gemini or another one that you choose under Big jobs.");
        OneMoreStep();
        if (Install.IsHome) Note("Tasklark is among your apps now, and starts with Ubuntu. Once a day it asks GitHub whether there is a new version. You can turn off both under General. The package you downloaded can go.");
        Head("1. Get the model");
        Download("model", "Gemma 4 E2B understands requests that are no plain command. Without it, \u201Copen Files\u201D, \u201Cscroll down\u201D or \u201Cclick Save\u201D still work.");
        Head("2. Speak, if you like");
        Download("voice", "Parakeet writes down what you say, on this PC too.");
        var canSpeak = false;
        if (_host.Store.HasGroup("voice"))
        {
            Toggle("VoiceOn", "Let me speak to Tasklark", S.VoiceOn, on => S.VoiceOn = on, $"Hold {Keys(S.TalkHotKey)} while you speak.");
            canSpeak = S.VoiceOn;
        }
        var follows = canSpeak && S.Listening != ListeningMode.WhileHeld;
        if (canSpeak) Toggle("Follows", $"Listen for \u201CHey {S.WakeName}\u201D", follows, on => S.Listening = on ? ListeningMode.WakePhrase : ListeningMode.WhileHeld, "Then you need no keys. The microphone stays on, and what is not meant for it is dropped at once. Without this it is on only while you hold the keys.");
        Head("3. Let it see web pages");
        SeePages();
        Head("4. Try it");
        if (canSpeak) Note($"{(follows ? "Say" : $"Hold {Keys(S.TalkHotKey)} and say")} \u201C{(follows ? $"Hey {S.WakeName}, o" : "O")}pen Calculator\u201D, then \u201Ctwelve plus thirty\u201D, then \u201Cclose it\u201D.");
        Note($"{(canSpeak ? "Or press" : "Press")} {Keys(S.AskHotKey)}, then type, for example:\n\u2022  open calculator and add 12 and 30\n\u2022  what is this window about?\n\u2022  scroll down\n\u2022  turn on dark mode");
        Note("Before it sends, deletes, buys or installs anything, Tasklark asks, and a spoken yes is enough. Esc stops it, and it pauses when you use the mouse or keyboard yourself.");
        Press("Start", () => { Change(() => S.SetupDone = true); Close(); if (follows) _host.Bar.Say($"Say \u201CHey {S.WakeName}, open Calculator\u201D."); else _host.Ask(); }, main: true, id: "Start");
    }

    private void SeePages() =>
        Toggle("Pages", "See what is on pages in Chrome", Sight.IsOn, on => Sight.IsOn = on, "Chrome, Edge and apps made like them, such as Slack or VS Code, tell what they show only when they are started for it. Tasklark puts a starter for that into your own folder. Close such an app once, and open it again.");

    private void General()
    {
        Title("General");
        OneMoreStep();
        Head("Shortcuts");
        KeyField("AskKeys", "Type a request", S.AskHotKey, k => S.AskHotKey = k);
        KeyField("TalkKeys", "Hold to speak", S.TalkHotKey, k => S.TalkHotKey = k);
        KeyField("StopKeys", "Stop at once", S.StopHotKey, k => S.StopHotKey = k);
        Head("The bird");
        Toggle("Steps", "Show each step while it works", S.ShowSteps, on => S.ShowSteps = on, "Otherwise the panel has one line that says what it does now.");
        Toggle("Hide", "Hide the bird when I don't use it", S.HideWhenIdle, on => S.HideWhenIdle = on, "The shortcuts and the small bird in the bar at the top bring it back.");
        Toggle("AutoStart", "Start with Ubuntu", Startup.IsOn, on => Startup.IsOn = on);
        Head("Web pages");
        SeePages();
        Head("Updates");
        ShowUpdates();
        Toggle("LookForUpdates", "Look for a new version once a day", S.LookForUpdates, on => S.LookForUpdates = on, "It asks GitHub for the number of the newest version, and tells nothing about you or this PC. GitHub sees your internet address, as every website does. A new version is put in place only when you say so.");
        Head("Help");
        Note("Something went wrong, or an AI gave you an answer that is false or harmful? Tell me on GitHub. Nothing is sent by itself: you see and write all of it.");
        Press("Report a problem", () => OpenPage("https://github.com/montbaga/tasklark/issues/new"), id: "Report");
    }

    private void ShowUpdates()
    {
        var (updater, updates) = (_host.Updater, _host.Updater.Updates);
        var now = updates.Now.ToString(3);
        Note(updates.State switch
        {
            UpdateState.Asking => "Looking for a new version\u2026",
            UpdateState.Newest => $"This is version {now}, the newest one.",
            UpdateState.Placing => $"Changing to {updates.New?.Name}. Ubuntu may ask for your password.",
            _ when updater.Waits => $"Version {updates.New?.Name} starts as soon as nothing else runs.",
            UpdateState.Getting => $"Getting version {updates.New?.Name}. You can go on working.",
            _ when updates.New is { } news => $"Version {news.Name} is here. This is version {now}.",
            _ => $"This is version {now}.",
        });
        if (updates.State == UpdateState.Getting) Add(new("bar") { Id = "UpdateBar", Text = "Download of the new version", Share = updates.Share });
        if (updater.IsBusy)
        {
            if (updates.State is UpdateState.Getting || updater.Waits && updates.State != UpdateState.Placing) Press("Stop", updater.Stop, id: "StopUpdate");
            return;
        }
        if (updates.Problem is { } problem) Note(problem, bad: true);
        if (updates.New is { } release)
            Row(Button($"Update to {release.Name}, {release.Bytes / 1e6:0} MB", () => _ = updater.UpdateAsync(), main: true, id: "UpdateNow"), Button("What is new", () => OpenPage(release.Page)));
        else Press("Look for a new version", () => _ = updater.LookAsync(), id: "LookNow");
    }

    private long _movedAt;

    /// <summary>Only the bar moves.</summary>
    private void OnArriving()
    {
        if (Environment.TickCount64 - Interlocked.Exchange(ref _movedAt, Environment.TickCount64) < 100) return;
        _ui.BeginInvoke(() => Write(new { move = "UpdateBar", share = _host.Updater.Updates.Share }));
    }

    private void Actions()
    {
        Title("Actions", "Ubuntu's own questions for a password are always yours to answer, and so are password fields.");
        Head("When I ask for something");
        Choice("AllApps", "policy", "Work in every app", S.Policy == ActingPolicy.AllApps, () => S.Policy = ActingPolicy.AllApps, "Asks only before it sends, deletes, buys or installs something, or closes several programs at once. A spoken yes is enough.");
        Choice("AskEach", "policy", "Ask once for each app", S.Policy == ActingPolicy.AskEachApp, () => S.Policy = ActingPolicy.AskEachApp);
        Choice("ShowOnly", "policy", "Only show me where to click", S.Policy == ActingPolicy.ShowOnly, () => S.Policy = ActingPolicy.ShowOnly);
        Choice("Never", "policy", "Never ask", S.Policy == ActingPolicy.NeverAsk, () => S.Policy = ActingPolicy.NeverAsk, "It goes on until I say \u201Cstop\u201D. It does not ask before it deletes, sends or buys either, so a misheard word can do harm. Other coding agents are still asked about.");
        Toggle("Opening", "Ask before opening an app or a website", S.AskBeforeOpening, on => S.AskBeforeOpening = on);
        Head("Apps where it need not ask");
        AppList(S.AllowedApps, "None yet. Choose \u201CAlways\u201D when Tasklark asks.");
        Head("Apps it must leave alone");
        AppList(S.BlockedApps, "None.");
        Add(Field("Block", "Name of an app to leave alone", _block, (what, text) =>
        {
            _block = text;
            if (what is not "enter") return;
            var app = text.Trim();
            _block = "";
            if (app.Length > 0 && !S.IsBlocked(app)) Change(() => S.BlockedApps.Add(app));
            Draw();
        }, button: "Add"));
    }

    private string _block = "";

    private void AppList(List<string> apps, string none)
    {
        if (apps.Count == 0) { Note(none); return; }
        foreach (var app in apps.ToList()) Add(new("line") { Text = app, Parts = [Button("Remove", () => { Change(() => apps.Remove(app)); Draw(); }, name: $"Remove {app}")] });
    }

    private void VoicePage()
    {
        Title("Voice", "What you say is turned into text on this PC and then forgotten: no recording is kept or sent.");
        Head("Speech to text");
        Download("voice", "Parakeet TDT 0.6B v3 and Silero. It knows 25 languages; plain commands work in nine of them, and English works best.");
        var has = _host.Store.HasGroup("voice");
        Toggle("VoiceOn", "Let me speak to Tasklark", S.VoiceOn, on => S.VoiceOn = on, has ? null : "Download the files first.", has);
        if (has)
        {
            Head("Hindi");
            Download("hindi", "A second, small speech model for Hindi, and for Hindi mixed with English: \u201C\u0915\u094D\u0930\u094B\u092E \u092E\u0947\u0902 \u0926\u0938 \u091F\u0948\u092C \u0916\u094B\u0932\u094B\u201D. It takes about 0.2 GB of memory while it listens.");
            var hindi = _host.Store.HasGroup("hindi");
            Toggle("Hindi", "I also speak Hindi", S.Hindi, on => S.Hindi = on, hindi ? "English goes on working as before." : "Download the file first.", hindi);
            Head("More languages");
            Download("whisper", "Whisper large-v3-turbo, a slower and more patient listener. It hears again what the fast ones did not understand, in one more language of yours. It is loaded only when you choose a language below, and then takes about 0.8 GB of memory.");
            if (_host.Store.HasGroup("whisper"))
            {
                Add(List("Language", "I also speak", ["No other language", .. Foreign.Languages.Select(l => l.Name)], Foreign.Languages.Select(l => l.Code).ToList().IndexOf(S.Language) + 1,
                    at => { Change(() => S.Language = at < 1 ? "" : Foreign.Languages[at - 1].Code); Draw(); }));
                Note($"Or say \u201C{S.WakeName}, I speak Tamil\u201D. English goes on working. A sentence in the other language takes a few seconds, and it may be misheard: Arabic, Turkish and Urdu go best, Bengali and Tamil least. Say the name first, wait for \u201CI'm listening\u201D, and then speak.");
            }
        }
        if (S.VoiceOn && has)
        {
            Head("What you call it");
            NameField();
            Head("When it listens");
            Choice("Held", "listen", $"While I hold {Keys(S.TalkHotKey)}, or after the microphone button", S.Listening == ListeningMode.WhileHeld, () => S.Listening = ListeningMode.WhileHeld);
            Choice("Wake", "listen", $"When I say \u201CHey {S.WakeName}\u201D", S.Listening == ListeningMode.WakePhrase, () => S.Listening = ListeningMode.WakePhrase, "Say the name once, then just go on: for half a minute after each request it needs no name. \u201CGo to sleep\u201D ends that. The microphone stays on, and everything else you say is dropped at once.");
            Choice("Always", "listen", "Always: every sentence is a request", S.Listening == ListeningMode.Always, () => S.Listening = ListeningMode.Always, "For working without hands. Other people in the room will be heard as well.");
            if (S.Listening == ListeningMode.Always) Toggle("OwnSound", "Ignore what this PC plays", S.IgnoreOwnSound, on => S.IgnoreOwnSound = on, $"While a video or music plays, only sentences that start with \u201CHey {S.WakeName}\u201D count.");
            Toggle("TurnDown", "Turn music down while I speak to it", S.TurnDownSound, on => S.TurnDownSound = on, "Once it hears its name, other sound plays softer until you are done. It comes back by itself.");
            Head("Microphone");
            var all = VoiceInput.Microphones().ToList();
            Add(List("Microphone", "Microphone", ["The one Ubuntu uses", .. all], S.Microphone < all.Count ? S.Microphone + 1 : 0, at => Change(() => S.Microphone = at - 1)));
        }
        Head("Replies");
        Toggle("Speak", "Read replies aloud", S.SpeakReplies, on => S.SpeakReplies = on, "With the voice that Ubuntu has, on this PC. For work that is simply done you hear two short notes.");
    }

    /// <summary>The name is saved with Enter, the button, or by leaving the field.</summary>
    private void NameField()
    {
        Note("Start with it when you speak. Choose what is easy for you to say, and write it the way it sounds.");
        Add(Field("CallName", "What you call it", S.WakeName, (what, text) =>
        {
            if (what is not ("enter" or "leave")) return;
            var name = WakeName.Clean(text);
            // Emptied: back to the first one.
            if (name.Length == 0) name = WakeName.Default;
            _problems.Remove("CallName");
            if (WakeName.Problem(name) is { } problem) { if (name != S.WakeName) _problems["CallName"] = problem; }
            else if (name != S.WakeName) Change(() => S.WakeName = name);
            else if (what == "leave") return;
            Draw();
        }, button: "Save"));
        if (_problems.TryGetValue("CallName", out var why)) Note(why, bad: true);
        else Note($"Say \u201CHey {S.WakeName}, open Files\u201D, or only \u201C{S.WakeName}, open Files\u201D.");
    }

    private void Models()
    {
        Title("Models", $"Each file comes from one fixed address and is used only when its fingerprint is right. They are kept in {_host.Store.Root}.");
        Head("Understanding");
        Download("model", "Gemma 4 E2B and llama.cpp. It picks what to click and answers questions.");
        if (_host.Model.IsInstalled) Note(_host.Model.IsLoaded ? _host.Model.IsOnGpu ? "Loaded, on the graphics chip." : "Loaded, on the processor." : "Not loaded. It loads with your next request.");
        Toggle("Gpu", "Use the graphics chip", S.UseGpu, on => { S.UseGpu = on; _host.Model.Unload(); }, "Faster on most PCs. When it fails, the processor takes over.");
        Toggle("Keep", "Keep it loaded", S.KeepModelLoaded, on => S.KeepModelLoaded = on, "Takes about 3 GB of memory. When off, it is unloaded five minutes after your last request and needs some seconds to come back.");
        Head("Speech");
        Download("voice", "Parakeet TDT 0.6B v3 and Silero.");
    }

    private void Download(string group, string about)
    {
        Note(about);
        var store = _host.Store;
        var size = $"{store.BytesOf(group) / 1e9:0.0#} GB";
        if (_downloads.TryGetValue(group, out var now))
        {
            Add(new("bar") { Id = "Bar_" + group, Text = "Download", About = now.Text, Share = now.Share });
            Press("Stop", now.Stop.Cancel);
            return;
        }
        if (_problems.TryGetValue(group, out var problem)) Note(problem, bad: true);
        if (store.HasGroup(group))
            Add(new("line") { Text = $"\u2713  On this PC, {size}", Style = "good", Parts = [Button("Remove", () => RemoveFiles(group), id: "Remove_" + group, sure: $"Remove these files, {size}? You can download them again.")] });
        else Press(store.MissingBytes(group) is var bytes && bytes < 1e8 ? $"Download, {Math.Max(1, bytes / 1e6):0} MB" : $"Download, {bytes / 1e9:0.0#} GB", () => _ = GetAsync(group), main: true, id: "Get_" + group);
    }

    private void RemoveFiles(string group)
    {
        if (group == "model") _host.Model.Unload();
        else if (group == "hindi") Change(() => S.Hindi = false);
        else if (group == "whisper") Change(() => S.Language = "");
        else Change(() => S.VoiceOn = false);
        try { _host.Store.Remove(group); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _problems[group] = "Some files are still in use. Quit Tasklark, start it again and try once more."; }
        if (group == "whisper") _host.Voice.Apply();
        Draw();
    }

    private async Task GetAsync(string group)
    {
        if (_downloads.ContainsKey(group)) return;
        using var stop = new CancellationTokenSource();
        _problems.Remove(group);
        _downloads[group] = (stop, "Starting\u2026", 0);
        Draw();
        var last = 0L;
        var progress = new Progress<DownloadProgress>(p =>
        {
            if (!_downloads.ContainsKey(group)) return;
            var (text, share) = ($"{p.Name}: {p.Done / 1e9:0.00} of {p.Total / 1e9:0.00} GB", (double)p.Done / Math.Max(1, p.Total));
            _downloads[group] = (stop, text, share);
            if (Environment.TickCount64 - last < 100) return;
            last = Environment.TickCount64;
            // Only the bar moves: drawing all of it anew would take the focus away.
            Write(new { move = "Bar_" + group, share, text });
        });
        try { await Task.Run(() => _host.Store.DownloadAsync(group, progress, stop.Token)); }
        catch (OperationCanceledException) { _problems[group] = "Stopped. It goes on where it was when you start it again."; }
        catch (Exception e)
        {
            Win.Log.Write("download", e.GetType().Name + ": " + e.Message);
            _problems[group] = e is IOException or InvalidDataException ? e.Message : "The download failed. Check the connection and try again; it goes on where it was.";
        }
        _downloads.Remove(group);
        // Whoever downloads it wants to use it.
        if (group == "voice" && _host.Store.HasGroup(group)) Change(() => S.VoiceOn = true);
        if (group == "hindi" && _host.Store.HasGroup(group)) Change(() => S.Hindi = true);
        if (group == "whisper") _host.Voice.Apply();
        _host.Bar.ShowModel();
        Draw();
    }

    private void AgentsPage()
    {
        Title("Agents (MCP)", "This is the other way round: an AI app that you use already, such as Claude Code or Cursor, can work the apps of this PC through Tasklark. MCP is the plug between the two.");
        Note("You let each of them into each app, and every risky step waits for your own yes. They never get into password managers, terminals or the settings of Ubuntu.");
        Toggle("AgentsOn", "Let AI apps use Tasklark", S.AgentsOn, on => S.AgentsOn = on);
        Head("Your AI apps");
        var clients = AgentClients.Here();
        var all = clients.Everyone();
        if (!all.Any(c => c.IsHere)) Note("I found none that I know on this PC.");
        foreach (var client in all.Where(c => c.IsHere)) AgentApp(clients, client);
        if (all.Where(c => !c.IsHere).Select(c => c.Name).ToList() is { Count: > 0 } others) Note($"These show up here too, once they are on this PC: {string.Join(", ", others)}.");
        Head("Any other app");
        Note("1. Open the settings of that app and look for \u201CMCP servers\u201D.\n2. Add this text to its list and save.\n3. Close the app and open it again.");
        Add(new("copy") { Text = clients.Entry });
        Note("If it asks for single fields instead: the name is tasklark, the argument is --mcp, and the command is");
        Add(new("copy") { Text = Install.ForAgents });

        Head("Working here now");
        var agents = _host.Agents.Connected;
        if (agents.Count == 0) Note("None. An agent shows up here with its first look or step.");
        foreach (var agent in agents.Union(S.AgentLimits.Keys).Order())
        {
            var limits = S.AgentLimits.GetValueOrDefault(agent) ?? new AgentLimits();
            void Limit(Action<AgentLimits> set)
            {
                set(limits);
                if (limits is { OnlyRead: false, OnlyApps.Count: 0, Until: null }) S.AgentLimits.Remove(agent);
                else S.AgentLimits[agent] = limits;
            }
            Sub(agent + (agents.Contains(agent) ? "" : " (not connected)"));
            Toggle("Read_" + agent, "May only read", limits.OnlyRead, on => Limit(l => l.OnlyRead = on));
            Add(Field("Apps_" + agent, "Only in these apps, with commas between them", string.Join(", ", limits.OnlyApps), (what, text) =>
            {
                if (what is not ("enter" or "leave")) return;
                List<string> now = [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
                if (!now.SequenceEqual(limits.OnlyApps)) Change(() => Limit(l => l.OnlyApps = now));
            }, "Empty: every app you allow"));
            List<string> ends = ["Until I change it", "For one hour from now", "Until midnight"];
            if (limits.Until is { } end) ends.Add(limits.IsOver ? "Its time is over" : "Until " + end.ToString("g"));
            Add(List("Until_" + agent, $"How long {agent} may work", ends, limits.Until is null ? 0 : 3, at =>
            {
                if (at < 3) Change(() => Limit(l => l.Until = at switch { 1 => DateTime.Now.AddHours(1), 2 => DateTime.Today.AddDays(1), _ => null }));
                Draw();
            }));
        }

        Head("More");
        Toggle("AskRead", "Ask before an agent reads an app", S.AgentsAskToRead, on => S.AgentsAskToRead = on, "What it reads goes to the company that runs the agent.");
        Toggle("Second", "Have the local model look at each step too", S.SecondOpinion, on => S.SecondOpinion = on, "When it doubts a step that the rules let through, you are asked.");
        Toggle("Pictures", "Let agents take pictures of windows", S.AgentPictures, on => S.AgentPictures = on, "A picture goes to the agent, and from there to the company that runs it. Without it, they get names and text only, which go there too.");
        Toggle("MyApps", "Don't ask again for apps I always allow", S.AgentsUseMyApps, on => S.AgentsUseMyApps = on);
    }

    private string _connecting = "";

    /// <summary>One app, and the button that puts Tasklark on its list or takes it off.</summary>
    private void AgentApp(AgentClients clients, AgentClients.Client client)
    {
        var isBusy = _connecting == client.Name;
        var word = client.IsConnected ? "Disconnect" : "Connect";
        async Task Switch()
        {
            if (_connecting.Length > 0) return;
            _connecting = client.Name;
            Draw();
            var why = client.IsConnected ? await clients.DisconnectAsync(client.Name) : await clients.ConnectAsync(client.Name);
            _connecting = "";
            _problems.Remove(client.Name);
            _news.Remove(client.Name);
            if (why is not null) _problems[client.Name] = why;
            else _news[client.Name] = client.IsConnected ? $"Disconnected. {client.Name} forgets it when you open it anew." : $"Close {client.Name} and open it again. Then ask it, for example: \u201CUse Tasklark to open Calculator\u201D.";
            if (!client.IsConnected && !S.AgentsOn && why is null) Change(() => S.AgentsOn = true);
            Draw();
        }
        Add(new("line")
        {
            Text = client.Name, About = isBusy ? "One moment\u2026" : client.IsConnected ? "\u2713  Connected" : "Not connected", Style = client.IsConnected ? "goodabout" : null,
            Parts = [Button(word, () => _ = Switch(), id: "Agent_" + client.Name.Replace(" ", ""), name: $"{word} {client.Name}")],
        });
        if (_problems.TryGetValue(client.Name, out var problem)) Note(problem, bad: true);
        else if (_news.TryGetValue(client.Name, out var news)) Note(news);
    }

    /// <summary>What was typed into the search of the history. Drawing the page anew keeps it.</summary>
    private string _search = "";
    /// <summary>More rows than anybody reads, and each letter of a search draws them anew.</summary>
    private const int Rows = 150;

    private void HistoryPage()
    {
        Title("History", "What Tasklark did, kept on this PC only. Text it typed is not kept.");
        Toggle("KeepHistory", "Keep a history", S.KeepHistory, on => S.KeepHistory = on, $"For {S.HistoryDays} days.");
        Toggle("KeepRequests", "Keep what I asked for too", S.KeepRequests, on => S.KeepRequests = on, "In your own words, with what came of it. Then you can search for them here and run them again.");
        var all = _host.History.Read();
        if (all.Count == 0) { Note("Nothing yet."); return; }
        Press("Clear the history", () => { _host.History.Clear(); Draw(); });
        Add(new("search") { Id = "SearchHistory", Text = "Search, for example \u201CChrome\u201D or \u201Cundone\u201D", Value = _search, Does = (_, text) => { if (_search == text) return; _search = text; Draw(); } });
        var found = all.Where(e => e.Has(_search)).ToList();
        if (found.Count == 0) Note("Nothing like that here.");
        foreach (var day in found.Take(Rows).GroupBy(e => e.Time.Date))
        {
            Head(day.Key == DateTime.Today ? "Today" : day.Key == DateTime.Today.AddDays(-1) ? "Yesterday" : day.Key.ToString("D"));
            foreach (var entry in day) Line(entry);
        }
        if (found.Count > Rows) Note($"These are the newest {Rows} of {found.Count}. Search for the others.");
    }

    /// <summary>One line of the history: when, what, and what became of it.</summary>
    private void Line(HistoryEntry entry)
    {
        var style = entry.Fate == Fate.Failed ? "badvalue" : null;
        if (entry.Said is not { } said)
        {
            Add(new("line") { Text = entry.Step + (entry.Agent is null ? "" : $", for {entry.Agent}") + (entry.Ok || entry.Note is not { } note ? "" : $" ({note})"), About = $"{entry.Time:t}  {entry.App}", Value = entry.Result, Style = style });
            return;
        }
        var came = entry.Note is { } word and not ("Done." or "Stopped.") ? $"  {word}" : "";
        Add(new("line")
        {
            Text = $"\u201C{said}\u201D" + (entry.Agent is { } who ? $", by {who}" : ""), About = $"{entry.Time:t}{came}", Value = entry.Result, Style = style,
            Parts = [Button("Run again", () => _host.RunAgain(said, entry.Agent is not null), name: $"Run again: {said}")],
        });
    }
}
