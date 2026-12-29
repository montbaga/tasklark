using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Tasklark.Win;

namespace Tasklark.Agents;

/// <summary>One call of an agent, on its way from `Tasklark.exe --mcp` to the running app.</summary>
public sealed record AgentCall(string Tool, string Client, string Session)
{
    public string? App { get; init; }
    public string? Find { get; init; }
    public string? Id { get; init; }
    /// <summary>For `click`: several rows to pick together.</summary>
    public string[]? Ids { get; init; }
    public string? Text { get; init; }
    public bool Submit { get; init; }
    public string? Keys { get; init; }
    public string? Direction { get; init; }
    public int Amount { get; init; } = 1;
    public string? Url { get; init; }
    public double[][][]? Lines { get; init; }
    /// <summary>For `drag`: [x, y, radius] each, the radius as a share of the shorter side.</summary>
    public double[][]? Circles { get; init; }
    /// <summary>For `drag`: x, y, width and height on the last picture, in place of an id.</summary>
    public double[]? Area { get; init; }
    /// <summary>For `type`: what is in the field goes.</summary>
    public bool Replace { get; init; }
    /// <summary>Read the window again after the step, to save a call.</summary>
    public bool Then { get; init; }
    /// <summary>That reading was not asked for, so it is kept short.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsShort { get; init; }
    /// <summary>For `click`: a place on the last picture, and what is there.</summary>
    public double? X { get; init; }
    public double? Y { get; init; }
    public string? Name { get; init; }
    /// <summary>For `click`: with the mouse itself.</summary>
    public bool Mouse { get; init; }
    /// <summary>For `window`: where it goes.</summary>
    public string? Where { get; init; }
    /// <summary>For a step within `steps`: the next one goes on in the same window, so this one need not wait for the window to come to rest.</summary>
    public bool Flows { get; init; }
    /// <summary>For `steps`: each one a call of its own.</summary>
    public AgentCall[]? Steps { get; init; }
}

public sealed record AgentReply(string Text, bool IsError = false, string? PictureBase64 = null);

public static class AgentPipe
{
    /// <summary>One for each person signed in to the PC.</summary>
    public static string Name => "tasklark-agents-" + (WindowsIdentity.GetCurrent().User?.Value ?? "user");
    public static readonly JsonSerializerOptions Json = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, Json) + "\n"), ct);
        await stream.FlushAsync(ct);
    }
}

/// <summary>
/// Where coding agents come in: a named pipe that only the same Windows user can open, nothing on the
/// network. Whether a step is done is up to `Session`; this class finds the control an agent means and
/// words the answer, and it names no window that the agent has no business in.
/// </summary>
public sealed class AgentServer(IDesktop desktop, Session session, Func<AppIndex> apps, Settings settings, string? pipeName = null, Func<NamedPipeServerStream, string>? programOf = null) : IDisposable
{
    private readonly CancellationTokenSource _end = new();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _connected = [];
    private readonly Dictionary<string, Memory> _memories = [];
    private CancellationTokenSource? _running;
    private const int PictureWidth = 1400, Much = 40_000, Enough = 14_000;

    /// <summary>Tells the helper of the person's own big job by its process. It needs no switch in Settings: the person just asked for it.</summary>
    public Func<uint, bool>? IsOwn { get; set; }
    /// <summary>What the person calls whoever does their big job.</summary>
    public Func<string> OwnName { get; set; } = () => BigJob.Name;

    /// <summary>What the next job of the person was told before it began: it knows those ids from its first step on.</summary>
    private Memory? _ahead;

    /// <summary>
    /// A job of the person begins. With `sees` it gets what the window in front shows along with its words, which saves
    /// the AI a turn, whichever it is. Null when there is nothing to tell, or not without asking the person.
    /// </summary>
    public string? Begin(bool sees)
    {
        _ahead = null;
        if (!sees || desktop.IsSystemPromptShowing() || desktop.FrontWindow() is not { } window || Safety.IsPasswordApp(window) || !session.IsOpenToJob(OwnName(), window)) return null;
        var memory = new Memory { IsOwn = true };
        var screen = desktop.Read(window);
        memory.Window = screen.Window;
        var text = Describe(screen, null, memory, Enough);
        _ahead = memory;
        return text;
    }

    private Memory OwnMemory() => Interlocked.Exchange(ref _ahead, null) ?? new Memory { IsOwn = true };

    /// <summary>What `look` told one agent: the ids it knows, and the window it works in.</summary>
    private sealed class Memory
    {
        public Dictionary<string, Element> Elements { get; } = [];
        public Dictionary<string, string> Ids { get; } = [];
        public WindowInfo? Window { get; set; }
        public bool IsOwn { get; init; }
        /// <summary>The window on the last picture, and how much smaller the picture is.</summary>
        public (nint Window, Box Bounds, double Scale)? Picture { get; set; }
        public int Next { get; set; } = 1;
    }

    public event Action? AgentsChanged;
    public IReadOnlyList<string> Connected { get { lock (_gate) return [.. _connected.Values.Distinct()]; } }

    public void Start() => _ = Task.Run(AcceptAsync);
    public void Dispose() => _end.Cancel();
    public void StopStep() => _running?.Cancel();

    private NamedPipeServerStream Listen()
    {
        var security = new PipeSecurity();
        var me = WindowsIdentity.GetCurrent().User!;
        security.AddAccessRule(new PipeAccessRule(me, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return NamedPipeServerStreamAcl.Create(pipeName ?? AgentPipe.Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    private async Task AcceptAsync()
    {
        while (!_end.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = Listen();
                await pipe.WaitForConnectionAsync(_end.Token);
                var connected = pipe;
                pipe = null;
                _ = Task.Run(() => ServeAsync(connected));
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Write("agents", e.Message);
                await Task.Delay(2000);
            }
            // A pipe nobody serves would leave the next agent waiting for an answer.
            finally { pipe?.Dispose(); }
        }
    }

    /// <summary>One connection is one agent, from its first call until it quits.</summary>
    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        string? key = null;
        var own = IsOwn?.Invoke(Native.ClientOf(pipe.SafePipeHandle)) == true;
        var program = own ? "" : (programOf ?? ProgramOf)(pipe);
        using var gone = CancellationTokenSource.CreateLinkedTokenSource(_end.Token);
        try
        {
            await using (pipe)
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
                // Reading ahead notices when the agent leaves in the middle of a step.
                var next = reader.ReadLineAsync(gone.Token).AsTask();
                while (await next is { } line)
                {
                    if (JsonSerializer.Deserialize<AgentCall>(line, AgentPipe.Json) is not { } call) break;
                    if (key is null)
                    {
                        key = Guid.NewGuid().ToString("n");
                        lock (_gate) { if (!own) _connected[key] = Shown(call.Client, program); _memories[key] = own ? OwnMemory() : new Memory(); }
                        AgentsChanged?.Invoke();
                    }
                    next = reader.ReadLineAsync(gone.Token).AsTask();
                    using var step = CancellationTokenSource.CreateLinkedTokenSource(gone.Token);
                    var work = AnswerAsync(call with { Client = own ? OwnName() : Shown(call.Client, program), Session = key }, step.Token);
                    _ = next.ContinueWith(t =>
                    {
                        // The step may be long over by then.
                        try { if (t.IsFaulted || (t.IsCompletedSuccessfully && t.Result is null)) step.Cancel(); }
                        catch (ObjectDisposedException) { }
                    }, TaskScheduler.Default);
                    await AgentPipe.WriteAsync(pipe, await work, gone.Token);
                }
            }
        }
        catch (Exception e) when (e is IOException or JsonException or OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            if (key is not null)
            {
                string? name;
                lock (_gate) { _connected.Remove(key, out name); _memories.Remove(key); }
                session.Forget(name ?? "", key);
                AgentsChanged?.Invoke();
            }
        }
    }

    /// <summary>The hands for a big job that is thought through inside Tasklark: the same door as the pipe, without the pipe.</summary>
    public sealed class Hands : IDisposable
    {
        private readonly AgentServer _server;
        private readonly string _key = Guid.NewGuid().ToString("n");
        internal Hands(AgentServer server)
        {
            _server = server;
            lock (server._gate) server._memories[_key] = server.OwnMemory();
        }
        public Task<AgentReply> DoAsync(AgentCall call, CancellationToken ct) => _server.AnswerAsync(call with { Client = _server.OwnName(), Session = _key }, ct);
        public void Dispose()
        {
            lock (_server._gate) _server._memories.Remove(_key);
            _server.Forget("", _key);
        }
    }

    public Hands Lend() => new(this);
    private void Forget(string name, string key) => session.Forget(name, key);

    /// <summary>
    /// The file name of the program that asks. A name anybody can give themselves; so the person also sees
    /// which program it is: the one that started the relay, or whoever came to the pipe without it.
    /// </summary>
    private static string ProgramOf(NamedPipeServerStream pipe)
    {
        var client = Native.ClientOf(pipe.SafePipeHandle);
        var exe = Native.ExeOf(client);
        if (!exe.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(exe);
        var parent = Native.ExeOf(Native.ParentOf(client));
        return parent.Length > 0 ? Path.GetFileName(parent) : "a program that has ended";
    }

    private static string Shown(string name, string program) => program.Length > 0 ? $"{Shown(name)} ({program})" : Shown(name);

    /// <summary>What an agent calls itself, cut to one short line.</summary>
    public static string Shown(string name) => Tasklark.Text.OneLine(name, 40) is { Length: > 0 } shown ? shown : "An agent";

    private async Task<AgentReply> AnswerAsync(AgentCall call, CancellationToken ct)
    {
        Memory memory;
        lock (_gate) memory = _memories[call.Session];
        if (!memory.IsOwn && !settings.AgentsOn) return new("The person has agents switched off in Tasklark. They can change that in its Settings, on the page Agents.", true);
        try
        {
            switch (call.Tool)
            {
                case "connect": return new("connected");
                case "stop": StopStep(); return new("Stopped.");
                case "look": return await LookAsync(call, memory, ct);
                case "screenshot": return await ScreenshotAsync(call, memory, ct);
            }
            using var running = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _running = running;
            try
            {
                // Whoever opens something wants to see it next. For the person's own job that is one turn less to wait for.
                if (memory.IsOwn && !call.Then && (call.Tool == "open" || call is { Tool: "steps", Steps: [.., { Tool: "open" }] })) call = call with { Then = true, IsShort = true };
                if (call.Tool != "steps") return await WithLookAsync(await StepAsync(call, memory, running.Token), call, memory, running.Token);
                return await SeveralAsync(call, memory, running.Token);
            }
            finally { _running = null; }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Write("agents", e.ToString());
            return new("That did not work.", true);
        }
    }

    /// <summary>The window an agent asks for, when the person lets it read there.</summary>
    private async Task<(WindowInfo? Window, string? Problem)> WindowForAsync(AgentCall call, Memory memory, CancellationToken ct)
    {
        // Two apps that are open may have much the same name: the one that is allowed is meant.
        var window = string.IsNullOrWhiteSpace(call.App) ? desktop.FrontWindow() : desktop.WindowOf(call.App);
        if (window is null) return (null, call.App is null ? "No window is open." : $"{Tasklark.Text.OneLine(call.App, 60)} has no window. `open` it first.");
        if (Safety.IsPasswordApp(window)) return (null, Safety.AgentRefusal(window));
        if (string.IsNullOrWhiteSpace(call.App) && Limits(call.Client, memory) is { } limits && !limits.Has(window.AppName)) return (null, "The app in front is not one of yours. " + limits.Says);
        return await session.AgentLookAsync(call.Client, call.Session, window, ct, memory.IsOwn) is { } no ? (null, no) : (window, null);
    }

    private AgentLimits? Limits(string client, Memory memory) => memory.IsOwn ? null : settings.AgentLimits.GetValueOrDefault(client);

    private async Task<AgentReply> LookAsync(AgentCall call, Memory memory, CancellationToken ct)
    {
        if (desktop.IsSystemPromptShowing()) return new("Windows itself is asking the person something, such as an administrator password. Wait for them.", true);
        var (window, problem) = await WindowForAsync(call, memory, ct);
        if (window is null) return new(problem!, true);
        var screen = desktop.Read(window);
        memory.Window = screen.Window;
        var text = Describe(screen, call.Find, memory, call.IsShort ? Enough : Much);
        // A game, a remote desktop, an app that draws itself: there the picture says more.
        if (memory.IsOwn && string.IsNullOrWhiteSpace(call.Find) && screen.Controls.Count(c => c.Label.Length > 0) < 6 && screen.Items.Sum(i => i.Label.Length) < 200)
            text += "\n\nThis window tells little about itself. `screenshot` shows it, and `click` takes a place on that picture.";
        return new(text);
    }

    /// <summary>`then: "look"` puts the new reading under the answer.</summary>
    private async Task<AgentReply> WithLookAsync(AgentReply reply, AgentCall call, Memory memory, CancellationToken ct)
    {
        if (reply.IsError || !call.Then || memory.Window is not { } window) return reply;
        var look = await LookAsync(call with { Tool = "look", App = window.AppName, Find = call.Find }, memory, ct);
        return new($"{reply.Text}\n\n{look.Text}");
    }

    /// <summary>Several steps in one call, each judged and asked about on its own; the first that fails ends them.</summary>
    private async Task<AgentReply> SeveralAsync(AgentCall call, Memory memory, CancellationToken ct)
    {
        if (call.Steps is not { Length: > 0 and <= 20 } steps) return new("`steps` takes 1 to 20 steps.", true);
        var said = new StringBuilder();
        for (var i = 0; i < steps.Length; i++)
        {
            if (steps[i].Tool is not ("click" or "type" or "press" or "scroll" or "drag" or "open" or "window")) return new($"{said}{i + 1}. There is no step \u201C{Tasklark.Text.OneLine(steps[i].Tool, 20)}\u201D.", true);
            var next = i + 1 < steps.Length ? steps[i + 1] : null;
            var flows = steps[i].Tool == "press" ? next?.Tool == "press" && Moves.Contains(steps[i].Keys ?? "") : steps[i] is { Tool: "type" or "click", Submit: false } && next is { Tool: "type" or "click", Id: not null };
            var reply = await StepAsync(steps[i] with { Client = call.Client, Session = call.Session, Flows = flows }, memory, ct);
            said.Append(i + 1).Append(". ").Append(reply.Text).Append('\n');
            if (reply.IsError) return new(said + (i + 1 < steps.Length ? $"Steps {i + 2} to {steps.Length} were not done." : ""), true);
        }
        return await WithLookAsync(new(said.ToString().TrimEnd()), call, memory, ct);
    }

    /// <summary>A circle that is round on the screen, whatever the shape of the area; what lies outside runs along its edge.</summary>
    public static IReadOnlyList<(double X, double Y)> Round(double[] circle, Box area)
    {
        var side = (double)Math.Min(area.Width, area.Height);
        double across = circle[2] * side / Math.Max(1, area.Width), down = circle[2] * side / Math.Max(1, area.Height);
        var points = Math.Clamp((int)(circle[2] * side / 3), 16, 72);
        return [.. Enumerable.Range(0, points + 1).Select(i => 2 * Math.PI * i / points).Select(a => (Math.Clamp(circle[0] + across * Math.Sin(a), 0, 1), Math.Clamp(circle[1] - down * Math.Cos(a), 0, 1)))];
    }

    private static readonly HashSet<string> Moves = new(StringComparer.OrdinalIgnoreCase) { "left", "right", "up", "down", "space", "w", "a", "s", "d" };

    private static string IdOf(Element item, Memory memory)
    {
        var key = item.RuntimeId.Length > 0 ? item.RuntimeId : $"{item.Role}|{item.Label}|{item.Bounds}";
        if (!memory.Ids.TryGetValue(key, out var id)) memory.Ids[key] = id = $"e{memory.Next++}";
        memory.Elements[id] = item;
        return id;
    }

    private static string Describe(ScreenState screen, string? find, Memory memory, int most)
    {
        var lines = new List<string>();
        var last = "";
        foreach (var item in screen.Items)
        {
            string line;
            if (item.IsText)
            {
                if (item.Label == last) continue;
                line = item.Label;
            }
            else
            {
                var id = IdOf(item, memory);
                line = $"- [{id}] {item.Role} \u201C{item.Label}\u201D";
                if (item.IsPassword) line += " (password, not shown)";
                else if (item.Value is { Length: > 0 } value) line += $": \u201C{value}\u201D";
                if (item.On is { } on) line += on ? " (on)" : " (off)";
                if (item.Selected && item.On is null) line += " (selected)";
                if (item.Focused) line += " (has the keyboard)";
                if (!item.Enabled) line += " (unavailable)";
                if (item.Bounds is { Width: > 400, Height: > 250 } b) line += $" ({b.Width} \u00D7 {b.Height})";
            }
            last = item.Label;
            lines.Add(line);
        }
        var head = new List<string> { $"App: {screen.Window.AppName}", $"Window: {screen.Window.Title}" };
        if (screen.Dialog is { } dialog) head.Add($"A dialog is open: {dialog}");
        if (screen.Window.IsElevated) head.Add("This app runs as administrator: Tasklark can read it but not work in it.");
        if (!string.IsNullOrWhiteSpace(find))
        {
            var wanted = Tasklark.Text.Words(find);
            var hits = Enumerable.Range(0, lines.Count).Where(i => Tasklark.Text.Words(lines[i]) is var words && wanted.All(w => words.Any(x => x.Contains(w, StringComparison.Ordinal)))).ToList();
            if (hits.Count == 0) head.Add($"Nothing in this window says \u201C{Tasklark.Text.OneLine(find, 100)}\u201D.");
            var kept = hits.SelectMany(i => Enumerable.Range(i - 2, 5)).Where(i => i >= 0 && i < lines.Count).Distinct().Order().ToList();
            lines = [.. kept.SelectMany((i, n) => n > 0 && kept[n - 1] < i - 1 ? new[] { "\u2026", lines[i] } : [lines[i]])];
        }
        var text = new StringBuilder(string.Join('\n', head)).Append('\n');
        foreach (var line in lines)
        {
            if (text.Length > most) { text.Append(most == Much ? "\nThere is more. Give `find` to see a part of it." : "\nThere is more. `look` shows it all, and with `find` a part of it."); break; }
            text.Append('\n').Append(line);
        }
        if (screen.Partial) text.Append("\n\nMore is below what shows. Scroll to see it.");
        return text.ToString();
    }

    /// <summary>The picture with the ids of `look` written on the controls, so that both can be used together.</summary>
    private async Task<AgentReply> ScreenshotAsync(AgentCall call, Memory memory, CancellationToken ct)
    {
        if (!memory.IsOwn && !settings.AgentPictures) return new("Pictures are off (Settings, Agents). `look` gives you the text and the controls.", true);
        var (window, problem) = await WindowForAsync(call, memory, ct);
        if (window is null) return new(problem!, true);
        var screen = desktop.Read(window);
        memory.Window = screen.Window;
        var marks = screen.Controls.Where(c => c.Enabled && !c.Bounds.IsEmpty && c.Bounds.Width < window.Bounds.Width * 0.8).Take(120).Select(c => new Mark(IdOf(c, memory), c.Bounds)).ToList();
        memory.Picture = (window.Handle, screen.Window.Bounds, Math.Min(1.0, (double)PictureWidth / Math.Max(1, screen.Window.Bounds.Width)));
        return desktop.Picture(screen.Window, PictureWidth, marks) is { } picture ? new($"{window.AppName}: {window.Title}. The ids on it are those of `look`.", false, Convert.ToBase64String(picture)) : new("There is no picture of that window.", true);
    }

    public static readonly Dictionary<string, WindowPlace> Places = new()
    {
        ["maximize"] = WindowPlace.Maximize, ["minimize"] = WindowPlace.Minimize, ["restore"] = WindowPlace.Restore, ["left half"] = WindowPlace.LeftHalf, ["right half"] = WindowPlace.RightHalf,
    };

    /// <summary>Where on the screen a place on the last picture is; null when there is no such place, and `why` says so.</summary>
    private (int X, int Y)? OnPicture(double x, double y, Memory memory, WindowInfo? window, out string why, out ScreenState? seen)
    {
        (why, seen) = ("Take a `screenshot` of this window first; x and y are a place on it.", null);
        if (memory.Picture is not { } last || window is null || last.Window != window.Handle) return null;
        var (px, py) = (last.Bounds.X + (int)(x / last.Scale), last.Bounds.Y + (int)(y / last.Scale));
        why = "That place is not on the picture.";
        if (!last.Bounds.Contains(px, py)) return null;
        why = "The window has moved since the picture. Take a new one.";
        seen = desktop.Read(window);
        return seen.Window.Bounds == last.Bounds ? (px, py) : null;
    }

    /// <summary>
    /// A place on the picture is a control when one is there, and then judged by its name. If not, the words
    /// that stand there say what it is, before those of the agent.
    /// </summary>
    private async Task<Step> AtPointAsync(int x, int y, string? name, ScreenState screen)
    {
        var under = screen.Controls.Where(c => c.Enabled && c.Bounds.Contains(x, y) && c.Role is not ("document" or "pane" or "group" or "list" or "tree" or "table" or "image" or "custom"))
            .OrderBy(c => (long)c.Bounds.Width * c.Bounds.Height).FirstOrDefault();
        if (under is not null && under.Label.Length > 0 && (long)under.Bounds.Width * under.Bounds.Height < (long)screen.Window.Bounds.Width * screen.Window.Bounds.Height / 6)
            return new Step.Click(under) { Opens = under.Role is "list item" or "data item" };
        var lines = await desktop.ReadPictureAsync(screen.Window);
        var here = lines.Where(l => new Box(l.Bounds.X - 8, l.Bounds.Y - 8, l.Bounds.Width + 16, l.Bounds.Height + 16).Contains(x, y)).OrderBy(l => Math.Abs(l.Bounds.CenterY - y)).FirstOrDefault();
        return new Step.ClickPoint(x, y, Tasklark.Text.OneLine(here?.Text ?? (string.IsNullOrWhiteSpace(name) ? "this place" : name), 60));
    }

    private async Task<AgentReply> StepAsync(AgentCall call, Memory memory, CancellationToken ct)
    {
        Element? element = null;
        if (call.Id is { } id && !memory.Elements.TryGetValue(id.Trim('[', ']', ' '), out element)) return new($"I gave you no id {Tasklark.Text.OneLine(id, 20)}. `look` lists the ids.", true);
        var window = memory.Window ?? desktop.FrontWindow();
        Step step;
        switch (call.Tool)
        {
            case "click" when element is null && call is { X: { } x, Y: { } y }:
                if (OnPicture(x, y, memory, window, out var why, out var seen) is not { } at) return new(why, true);
                step = await AtPointAsync(at.X, at.Y, call.Name, seen!);
                break;
            case "window" when call.Where is { } where:
                if (window is null) return new("No window is open.", true);
                if (where == "close") step = new Step.CloseWindow(window.AppName);
                else if (Places.TryGetValue(where, out var place)) step = new Step.Place(place);
                else return new($"A window can go to: {string.Join(", ", Places.Keys)}; or close.", true);
                break;
            case "click" when call.Ids is { Length: > 0 and <= 200 } ids:
                var rows = new List<Element>();
                foreach (var one in ids)
                {
                    if (!memory.Elements.TryGetValue(one.Trim('[', ']', ' '), out var row)) return new($"I gave you no id {Tasklark.Text.OneLine(one, 20)}. `look` lists the ids.", true);
                    rows.Add(row);
                }
                step = new Step.Choose(rows);
                break;
            case "click" when element is not null: step = new Step.Click(element) { Opens = element.Role is "list item" or "data item", ByMouse = call.Mouse, Flows = call.Flows && !call.Mouse && element.IsSwitch }; break;
            case "type" when call.Text is { Length: > 0 } text:
                // With no id it goes where the keyboard is; a field there is judged like one that was named.
                if (element is null && window is not null && desktop.Read(window).Focused is { IsField: true } here) element = here;
                if (text.Length > 20_000 || text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) return new("That text has keys in it, or is too long.", true);
                step = new Step.Type(text.Replace("\r\n", "\n"), element) { Replaces = call.Replace, Flows = call.Flows && element is not null };
                break;
            case "press":
                if (KeyCombo.Parse(call.Keys) is not { } keys) return new("There is no such key. Give one such as enter, escape, down, ctrl+t or ctrl+shift+z.", true);
                step = new Step.Press(keys) { Flows = call.Flows };
                break;
            case "scroll": step = new Step.Scroll(call.Direction == "up" ? Direction.Up : Direction.Down, Math.Clamp(call.Amount, 1, 20), element); break;
            case "drag" when element is not null || call.Area is { Length: 4 }:
                double[][][] lines = call.Lines ?? [];
                var circles = call.Circles ?? [];
                if (lines.Length + circles.Length is 0 or > 200 || lines.Sum(l => l.Length) > 4000 || lines.Any(l => l.Length == 0 || l.Any(p => p.Length != 2 || p.Any(v => v is not (>= 0 and <= 1)))))
                    return new("Lines are lists of [x, y] points from 0 to 1, at most 200 lines and 4000 points.", true);
                if (circles.Any(c => c.Length != 3 || c.Any(v => v is not (>= 0 and <= 1)) || c[2] == 0)) return new("Circles are [x, y, radius], each from 0 to 1.", true);
                var isOnPicture = element is null;
                if (call is { Area: { } area } && isOnPicture)
                {
                    if (area[2] < 8 || area[3] < 8) return new("That area is too small to draw in.", true);
                    if (OnPicture(area[0], area[1], memory, window, out var no, out _) is not { } from || OnPicture(area[0] + area[2], area[1] + area[3], memory, window, out no, out _) is not { } to) return new(no, true);
                    element = new Element("image", "the drawing area") { Bounds = new Box(from.X, from.Y, to.X - from.X, to.Y - from.Y) };
                }
                step = new Step.Drag([.. circles.Select(c => Round(c, element!.Bounds)), .. lines.Select(l => (IReadOnlyList<(double, double)>)[.. l.Select(p => (p[0], p[1]))])], element!) { OnPicture = isOnPicture };
                break;
            case "open" when call.Url is { Length: > 0 } url:
                if (Urls.Validate(url) is not { } address) return new("Only http and https addresses can be opened.", true);
                step = new Step.OpenUrl(address, TaskPlan.BrowserInUse(desktop, window ?? new WindowInfo(0, 0, "Desktop", "explorer.exe", "Desktop")));
                break;
            case "open" when call.App is { Length: > 0 } app:
                var match = apps().Resolve(app);
                if (match is not AppMatch.Found found) return new($"There is no app called {Tasklark.Text.OneLine(app, 60)}." + (match is AppMatch.Maybe near ? $" There is: {string.Join(", ", near.Apps.Take(5).Select(a => a.Name))}." : ""), true);
                step = new Step.OpenApp(found.App);
                break;
            default: return new("Something is missing in that call.", true);
        }
        window ??= new WindowInfo(0, 0, "Desktop", "explorer.exe", "Desktop");
        var screen = window.Handle == 0 && desktop.FrontWindow() is null ? new ScreenState(window, []) : desktop.Read(window);
        var result = await session.AgentStepAsync(call.Client, call.Session, step, screen, ct, memory.IsOwn);
        if (!result.Ok) return new(result.Problem ?? "That did not work.", true);
        if (call is { Tool: "type", Submit: true })
        {
            var enter = await session.AgentStepAsync(call.Client, call.Session, new Step.Press(new KeyCombo(false, false, false, false, "enter")), desktop.Read(window), ct, memory.IsOwn);
            if (!enter.Ok) return new("Typed, but Enter was not pressed: " + enter.Problem, true);
        }
        var front = desktop.FrontWindow();
        if (front is null) { memory.Window = null; return new("Done."); }
        // What else the person has open is not for an agent that is held to some apps, or never came there.
        var isKnown = front.Handle == window.Handle || (Limits(call.Client, memory) is not { } limits ? !Safety.IsPasswordApp(front) : limits.Has(front.AppName)) && (step is Step.OpenApp or Step.OpenUrl || front.ProcessId == window.ProcessId);
        if (!isKnown) return new("Done. Another app is in front now.");
        memory.Window = front;
        // Some controls say yes to a click and do nothing.
        if (step is Step.Click { ByMouse: false, Element.IsField: false } && front.Handle == window.Handle && desktop.Read(front).Signature == screen.Signature)
            return new($"Done, but nothing in {front.AppName} changed. If it should have, click it once more with `mouse`.");
        return new($"Done. In front now: {front.AppName}: {front.Title}");
    }
}
