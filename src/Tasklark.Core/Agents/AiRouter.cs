using System.Net;

namespace Tasklark.Agents;

/// <summary>
/// Which AI does the big jobs, and how it is reached: through the person's own app, with a key, or on this PC.
/// Only the person connects one, and only the one they chose gets a job: when it fails, no other company is tried.
/// </summary>
public sealed class AiRouter(string exe, string folder, Settings settings, IKeys keys, Func<AgentServer.Hands> lend, HttpMessageHandler? handler = null, Func<string, (string Program, string[] First)?>? find = null) : IDisposable
{
    private readonly HttpClient _http = AiTalk.Client(handler);
    private readonly Dictionary<string, BigJob> _apps = AiCatalog.All.Where(m => m.HasApp).ToDictionary(m => m.Id, m => new BigJob(exe, folder, find is null ? null : () => find(m.Id), m.Id));
    private volatile string? _running;

    /// <summary>What the pauses between tries are made of; a test has no time for them.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;

    /// <summary>The one at work, or else the one that would be.</summary>
    public string Current => _running ?? settings.Ai;
    public string Name => NameOf(Current);

    /// <summary>What it is called in the middle of a sentence.</summary>
    public string NameOf(string id) => id switch
    {
        AiCatalog.Here => "your own AI",
        AiCatalog.Other => settings.Ais.GetValueOrDefault(id)?.Name is { Length: > 0 } name ? name : "your AI",
        _ => AiCatalog.Of(id)?.Name ?? "your AI",
    };

    /// <summary>True for a process that a running job started, and for no other that calls itself the same.</summary>
    public bool Owns(uint process) => _apps.Values.Any(a => a.Owns(process));

    public bool HasProgram(string id) => _apps.TryGetValue(id, out var app) && app.IsThere;

    /// <summary>Null for one that is not connected. Claude needs no setup where Claude Code is.</summary>
    public AiSetup? SetupOf(string id) => settings.Ais.TryGetValue(id, out var setup) ? setup.IsOff ? null : setup : id == AiCatalog.Claude && HasProgram(id) ? new AiSetup() : null;

    public bool IsConnected(string id) => SetupOf(id) is not null;

    /// <summary>What it thinks with is on this PC, so nothing leaves it.</summary>
    public bool IsHere(string id) => SetupOf(id) is { Way: not AiWay.App } setup && setup.Address.Length > 0 && AiTalk.IsThisPc(setup.Address);

    /// <summary>There is one that can take a big job now.</summary>
    public bool IsThere => ProblemOf(settings.Ai) is null;

    /// <summary>Why this one can't take a job, in words for the person; null when it can.</summary>
    public string? ProblemOf(string id)
    {
        if (AiCatalog.Of(id) is not { } maker) return "No AI is chosen for big jobs. Connect one in Settings, Big jobs.";
        if (SetupOf(id) is not { } setup) return id == AiCatalog.Claude && !settings.Ais.ContainsKey(id) ? BigJob.NotThereFor(maker) + " Or connect another AI in Settings, Big jobs." : $"{Text.Capital(NameOf(id))} is not connected. You can do that in Settings, Big jobs.";
        return setup.Way == AiWay.App && !HasProgram(id) ? BigJob.NotThereFor(maker) : null;
    }

    // Doing a job ----------------------------------------------------------------------------

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _reached = [];

    /// <summary>
    /// A job may come soon. Whichever AI it is, the time it takes to get to it is spent now: its app starts, or the line
    /// to its address is opened. No word of the person goes out, and no key either.
    /// </summary>
    public void Prepare(string id, bool isAsking)
    {
        if (_running is not null || ProblemOf(id) is not null || SetupOf(id) is not { } setup) return;
        if (setup.Way == AiWay.App)
        {
            var app = _apps[id];
            app.IsAsking = isAsking;
            app.Prepare(ModelOf(id, setup), settings.BigJobEffort, settings.BigJobBudget);
            return;
        }
        var address = new Uri(Link(id, setup, null).Address);
        // A line that is not used is closed after a minute or so.
        if (_reached.TryGetValue(id, out var last) && DateTime.Now - last < TimeSpan.FromSeconds(50)) return;
        _reached[id] = DateTime.Now;
        _ = Task.Run(async () =>
        {
            try
            {
                using var late = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                using var request = new HttpRequestMessage(HttpMethod.Head, new Uri(address, "/"));
                using var _ = await _http.SendAsync(request, late.Token);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
        });
    }

    private string ModelOf(string id, AiSetup setup) => id == AiCatalog.Claude ? settings.BigJobModel : setup.Model;

    public void Dispose()
    {
        foreach (var app in _apps.Values) app.Dispose();
        _http.Dispose();
    }

    /// <summary>`id`: the one the person named for this job.</summary>
    public async Task<Outcome> RunAsync(string id, string message, bool isAsking, Action<string> says, CancellationToken ct)
    {
        if (ProblemOf(id) is { } problem) return new(OutcomeKind.Failed, problem);
        var setup = SetupOf(id)!;
        _running = id;
        try
        {
            if (setup.Way == AiWay.App)
            {
                var app = _apps[id];
                app.IsAsking = isAsking;
                return await app.RunAsync(message, ModelOf(id, setup), settings.BigJobEffort, settings.BigJobBudget, says, ct);
            }
            var key = setup.Way == AiWay.Key ? keys.Get(id) : null;
            if (key is null && setup.Way == AiWay.Key && !AiTalk.IsNear(setup.Address)) return new(OutcomeKind.Failed, $"The key for {NameOf(id)} is gone from Windows. Connect it once more in Settings, Big jobs.");
            using var hands = lend();
            return await new ChatJob(_http, Link(id, setup, key), hands.DoAsync) { Wait = Wait }.RunAsync(message, BigJob.InstructionsFor(isAsking, setup.Form != AiForm.Chat), says, ct);
        }
        finally { _running = null; }
    }

    private AiLink Link(string id, AiSetup setup, string? key) =>
        new(id == AiCatalog.Here && setup.Name.Length > 0 ? setup.Name : Text.Capital(NameOf(id)), setup.Address.Length > 0 ? setup.Address : AiCatalog.Of(id)!.Address, setup.Form, setup.Model, key, setup.Way == AiWay.Here);

    // Connecting -----------------------------------------------------------------------------

    /// <summary>Connects one and has it do the big jobs. Null when it worked, or else what went wrong; then nothing is changed.</summary>
    public async Task<string?> ConnectAsync(string id, AiSetup wanted, string key, CancellationToken ct)
    {
        var maker = AiCatalog.Of(id)!;
        AiSetup? setup;
        try
        {
            if (wanted.Way == AiWay.App) (setup, key) = (new AiSetup { Model = wanted.Model.Trim() }, "");
            else
            {
                key = Cleaned(key);
                if (key.Any(c => c is < '!' or > '~')) return "That is no key: it has letters or spaces that no key has.";
                if (wanted.Way == AiWay.Key && key.Length == 0 && !(id == AiCatalog.Other && AiTalk.IsNear(wanted.Address))) return "Paste the key first.";
                if (id != AiCatalog.Other && AiCatalog.WhoseKey(key) is { } owner && owner != maker) return $"This key is from {owner.Name}, not from {maker.Name}, so I did not send it. Paste it at the top of this page.";
                setup = await ReachAsync(maker, wanted, key.Length > 0 ? key : null, ct);
            }
            if (wanted.Way == AiWay.App && await TryAppAsync(id, setup.Model, ct) is { } why) return why;
            keys.Set(id, wanted.Way == AiWay.Key && key.Length > 0 ? key : null);
        }
        catch (AiException e) { return e.Message; }
        catch (IOException e) { return e.Message; }
        settings.Ais[id] = setup;
        settings.Ai = id;
        // Whoever connects one wants to use it.
        if (settings.BigJobs == BigJobs.Off) settings.BigJobs = BigJobs.AskFirst;
        settings.Save();
        return null;
    }

    /// <summary>Whose key this is: by its mark, or else by asking the one or two whose keys look like it. Null when it is from none of them.</summary>
    public async Task<AiMaker?> OwnerAsync(string key, CancellationToken ct)
    {
        key = Cleaned(key);
        if (AiCatalog.WhoseKey(key) is { } sure) return sure;
        foreach (var maker in AiCatalog.MayOwn(key))
            try
            {
                await new AiTalk(_http, new AiLink(maker.Name, maker.Address, maker.Form, "", key), "", []) { Wait = Wait }.ModelsAsync(ct);
                return maker;
            }
            catch (AiException e) when (e.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest) { }
        return null;
    }

    /// <summary>The key goes, and so does all else that was set up for it. The account at the company stays as it is.</summary>
    public void Disconnect(string id)
    {
        keys.Set(id, null);
        settings.Ais.Remove(id);
        if (id == AiCatalog.Claude) settings.Ais[id] = new AiSetup { IsOff = true };
        // No other takes its place by itself: the person chooses who sees their windows.
        if (settings.Ai == id) settings.Ai = "";
        settings.Save();
    }

    public void Use(string id)
    {
        settings.Ai = id;
        settings.Save();
    }

    /// <summary>Whether a connected one still answers and can use tools; null when it can.</summary>
    public async Task<string?> TryAsync(string id, CancellationToken ct)
    {
        if (ProblemOf(id) is { } problem) return problem;
        var setup = SetupOf(id)!;
        if (setup.Way == AiWay.App) return await TryAppAsync(id, id == AiCatalog.Claude ? settings.BigJobModel : setup.Model, ct);
        try { await ChatJob.TryAsync(_http, Link(id, setup, keys.Get(id)), ct, Wait); return null; }
        catch (AiException e) { return e.Message; }
    }

    /// <summary>The app is there, signed in, and reaches Tasklark.</summary>
    private async Task<string?> TryAppAsync(string id, string model, CancellationToken ct)
    {
        using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
        late.CancelAfter(TimeSpan.FromMinutes(2));
        if (id == AiCatalog.Claude) model = settings.BigJobModel;
        try
        {
            var outcome = await _apps[id].RunAsync("This is a test of the connection. Use no tool, do nothing, and answer with this one word: ready", model, "low", 1, _ => { }, late.Token);
            return outcome.Kind == OutcomeKind.Answered ? null : outcome.Message;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return $"{AiCatalog.Of(id)!.AppName} did not answer in two minutes. Open a terminal, type {AiCatalog.Of(id)!.SignIn}, and look whether it asks you something."; }
    }

    public static string Cleaned(string key)
    {
        key = key.Trim().Trim('"', '\'', '\u201C', '\u201D').Trim();
        return key.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? key[7..].Trim() : key;
    }

    /// <summary>Finds out how to talk to it: at which address, in which of the three forms, with which model.</summary>
    private async Task<AiSetup> ReachAsync(AiMaker maker, AiSetup wanted, string? key, CancellationToken ct)
    {
        var isOther = maker.Id == AiCatalog.Other;
        var address = maker.Address.Length > 0 ? maker.Address : Base(wanted.Address);
        if (AiTalk.Problem(address) is { } problem) throw new AiException(problem);
        var name = wanted.Name.Trim() is { Length: > 0 } given ? Text.OneLine(given, 30) : isOther ? new Uri(address).Host : "";
        AiException? first = null;
        foreach (var at in isOther && !HasVersion(address) ? (string[])[address, address + "/v1"] : [address])
            foreach (var form in isOther ? (AiForm[])[AiForm.Chat, AiForm.Responses, AiForm.Messages] : [maker.Form])
            {
                var setup = new AiSetup { Way = wanted.Way, Model = wanted.Model.Trim(), Address = maker.Address.Length > 0 ? "" : at, Form = form, Name = name };
                var link = new AiLink(name.Length > 0 ? name : Text.Capital(maker.Name), at, form, setup.Model, key, wanted.Way == AiWay.Here);
                try
                {
                    string[] models = setup.Model.Length > 0 ? [setup.Model] : [.. AiCatalog.Picks(maker, AiCatalog.Talkers(await new AiTalk(_http, link, "", []) { Wait = Wait }.ModelsAsync(ct))).Distinct().Take(3)];
                    if (models.Length == 0) { first ??= new AiException("It does not tell which models it has. Type the name of one below the address."); continue; }
                    AiException? best = null;
                    for (var i = 0; ; i++)
                        try
                        {
                            setup.Model = models[i];
                            await ChatJob.TryAsync(_http, link with { Model = setup.Model }, ct, Wait);
                            return setup;
                        }
                        // Some list models that this account can't use or that can't use tools; and one may be busy or slow where the next is not.
                        catch (AiException e) when (i + 1 < models.Length && !e.IsAway && e.Status is not (HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired)) { best ??= e; }
                        // What the best model said tells more than the last resort.
                        catch (AiException e) when (best is not null && e.Status is not (HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired)) { throw best; }
                }
                catch (AiException e)
                {
                    // Nobody there, or too many tries already: another form will not change that.
                    if (!isOther || e.IsAway || e.Status is HttpStatusCode.TooManyRequests) throw;
                    // "No such page" says the least, so anything else is told rather than that.
                    if (first is null || IsNoPage(first) && !IsNoPage(e)) first = e;
                }
            }
        throw IsNoPage(first!) ? new AiException("Nothing at that address speaks a form that I know. Look for \u201Cbase URL\u201D or \u201Cendpoint\u201D on the maker's page for developers.") : first!;
    }

    private static bool IsNoPage(AiException e) => e.Status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed;

    private static bool HasVersion(string address) => System.Text.RegularExpressions.Regex.IsMatch(new Uri(address).AbsolutePath, @"/v\d");

    /// <summary>People copy the whole address of one call; what is wanted is where it begins.</summary>
    public static string Base(string address)
    {
        address = address.Trim().Trim('"').TrimEnd('/');
        if (address.Length > 0 && !address.Contains("://", StringComparison.Ordinal)) address = (address.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || address.StartsWith("127.", StringComparison.Ordinal) ? "http://" : "https://") + address;
        foreach (var end in (string[])["/chat/completions", "/completions", "/responses", "/messages", "/models"])
            if (address.EndsWith(end, StringComparison.OrdinalIgnoreCase)) address = address[..^end.Length].TrimEnd('/');
        return address;
    }

    // Models ---------------------------------------------------------------------------------

    /// <summary>The models of a connected one that can hold a conversation; empty when it does not tell.</summary>
    public async Task<List<string>> ModelsAsync(string id, CancellationToken ct)
    {
        if (SetupOf(id) is not { Way: not AiWay.App } setup) return [];
        try { return AiCatalog.Talkers(await new AiTalk(_http, Link(id, setup, keys.Get(id)), "", []).ModelsAsync(ct)); }
        catch (AiException) { return []; }
    }

    /// <summary>The programs on this PC that run a model and answer now.</summary>
    public async Task<List<(string Name, string Address, List<string> Models)>> FindHereAsync(CancellationToken ct)
    {
        var all = await Task.WhenAll(AiCatalog.OnThisPc.Select(async place =>
        {
            using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
            late.CancelAfter(TimeSpan.FromSeconds(3));
            try { return (place.Name, place.Address, Models: AiCatalog.Talkers(await new AiTalk(_http, new AiLink(place.Name, place.Address, AiForm.Chat, "", null, true), "", []).ModelsAsync(late.Token))); }
            catch (Exception e) when (e is AiException or OperationCanceledException) { return (place.Name, place.Address, Models: []); }
        }));
        ct.ThrowIfCancellationRequested();
        return [.. all.Where(a => a.Models.Count > 0)];
    }
}
