using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tasklark.Win;

namespace Tasklark.Models;

/// <summary>
/// Gemma 4 E2B in llama.cpp, on this PC. The server is a child process that listens on 127.0.0.1 only,
/// asks for a key made up at each start, and ends with Tasklark. No other address is ever used.
/// </summary>
public sealed class LlamaModel(ModelStore store, Func<Settings> settings) : IModel, IDisposable
{
    private readonly SemaphoreSlim _starting = new(1, 1);
    private readonly SemaphoreSlim _one = new(1, 1);
    private Process? _server;
    private HttpClient? _http;
    private bool _onGpu;

    public bool IsInstalled => store.HasGroup("model");
    public bool IsLoaded => _http is not null && _server is { HasExited: false };
    public bool IsOnGpu => IsLoaded && _onGpu;
    public event Action? StateChanged;

    /// <summary>Loads the model so that the first request need not wait for it.</summary>
    public async Task WarmAsync(CancellationToken ct) => await ClientAsync(ct);

    /// <summary>It is asked something: what a request means was not plain from its words.</summary>
    public event Action? Asked;

    private async Task<HttpClient> ClientAsync(CancellationToken ct)
    {
        if (IsLoaded) return _http!;
        await _starting.WaitAsync(ct);
        try
        {
            if (IsLoaded) return _http!;
            if (!IsInstalled) throw new ModelUnavailableException("The model is not downloaded yet. Get it in Settings, under Models.");
            var gpu = settings().UseGpu;
            if (await StartAsync(gpu, ct)) return _http!;
            // Some graphics drivers fail; the processor always works.
            if (gpu && await StartAsync(false, ct)) return _http!;
            throw new ModelUnavailableException("The model did not start. tasklark.log in the Tasklark folder says why.");
        }
        finally { _starting.Release(); StateChanged?.Invoke(); }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        finally { listener.Stop(); }
    }

    /// <summary>How a program ends when Windows does not find a library for it. The model runtime needs the Visual C++ one, which a fresh PC may not have.</summary>
    private const int NoLibrary = unchecked((int)0xC0000135);

    private async Task<bool> StartAsync(bool gpu, CancellationToken ct)
    {
        Unload();
        var clock = Stopwatch.StartNew();
        var port = FreePort();
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var start = new ProcessStartInfo(store.PathOfId("llama-runtime")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[]
        {
            "-m", store.PathOfId("gemma-4-e2b"), "--host", "127.0.0.1", "--port", port.ToString(), "-c", "8192", "-np", "1",
            // The whole window is kept, so that the list of a window need not be read again for each question.
            "--swa-full", "--no-webui", "-ngl", gpu ? "99" : "0",
        }) start.ArgumentList.Add(argument);
        if (!gpu) { start.ArgumentList.Add("--device"); start.ArgumentList.Add("none"); }
        // Not on the command line, where other programs could read it.
        start.Environment["LLAMA_API_KEY"] = key;
        var process = Process.Start(start);
        if (process is null) return false;
        Native.EndWithUs(process);
        var said = new Queue<string>();
        void Keep(object _, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;
            lock (said) { said.Enqueue(e.Data); if (said.Count > 12) said.Dequeue(); }
        }
        process.ErrorDataReceived += Keep;
        process.OutputDataReceived += Keep;
        process.BeginErrorReadLine();
        process.BeginOutputReadLine();
        var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromMinutes(3) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        try
        {
            while (clock.Elapsed < TimeSpan.FromSeconds(120) && !process.HasExited)
            {
                try
                {
                    using var health = await http.GetAsync("/health", ct);
                    if (health.IsSuccessStatusCode)
                    {
                        (_server, _http, _onGpu) = (process, http, gpu);
                        Log.Write("model", $"loaded in {clock.ElapsedMilliseconds} ms, gpu={gpu}");
                        return true;
                    }
                }
                catch (HttpRequestException) { }
                await Task.Delay(150, ct);
            }
        }
        catch (OperationCanceledException) { End(process); http.Dispose(); throw; }
        var lacksLibrary = process.HasExited && process.ExitCode == NoLibrary;
        lock (said) Log.Write("model", $"no start, gpu={gpu}: {(lacksLibrary ? "a library is not on this PC" : string.Join(" / ", said))}");
        End(process);
        http.Dispose();
        // Nothing of ours helps against that, so there is no second try without the graphics chip.
        if (lacksLibrary) throw new ModelUnavailableException("The model needs a free part from Microsoft that is not on this PC. Install it from https://aka.ms/vc14/vc_redist.x64.exe and try again.");
        return false;
    }

    private static void End(Process process)
    {
        try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { }
        process.Dispose();
    }

    public void Unload()
    {
        var (server, http) = (_server, _http);
        (_server, _http) = (null, null);
        http?.Dispose();
        if (server is not null) End(server);
    }

    public void Dispose() => Unload();

    // Gemma's own marks for turns -------------------------------------------------------

    private static string Prompt(string instructions, string request) =>
        $"<|turn>system\n{Clean(instructions)}<turn|>\n<|turn>user\n{Clean(request)}<turn|>\n<|turn>model\n";

    /// <summary>Text from a screen must not be able to end its turn and begin another.</summary>
    private static string Clean(string text) => text.Replace("<|", "< |").Replace("|>", "| >");

    private async Task<JsonNode> CompleteAsync(JsonObject body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var http = await ClientAsync(ct);
            await _one.WaitAsync(ct);
            try
            {
                using var response = await http.PostAsJsonAsync("/completion", body, ct);
                if (!response.IsSuccessStatusCode)
                {
                    Log.Write("model", $"answered {(int)response.StatusCode}");
                    throw new ModelUnavailableException("The model could not read this window. It may be too long.");
                }
                return (await response.Content.ReadFromJsonAsync<JsonNode>(ct))!;
            }
            catch (HttpRequestException) when (attempt == 0) { Unload(); }
            catch (HttpRequestException) { throw new ModelUnavailableException("The model stopped working. Please try again."); }
            finally { _one.Release(); }
        }
    }

    private static string Literal(string text) => '"' + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + '"';

    public async Task<Pick> DecideAsync(IReadOnlyList<Element> elements, string task, CancellationToken ct)
    {
        Asked?.Invoke();
        var names = elements.Select(Prompts.NameOf).ToList();
        // The grammar leaves the model only these names to say.
        var grammar = "root ::= " + string.Join(" | ", names.Append(Prompts.None).Distinct().Select(Literal));
        var reply = await CompleteAsync(new JsonObject
        {
            ["prompt"] = Prompt(Prompts.DecideInstructions(elements), $"\"{Text.OneLine(task, 300)}\""),
            ["n_predict"] = 64, ["temperature"] = 0, ["grammar"] = grammar, ["n_probs"] = 1, ["cache_prompt"] = true,
        }, ct);
        var said = (reply["content"]?.GetValue<string>() ?? "").Trim();
        // The share of all it might have said, forced or not.
        var p = Math.Exp((reply["completion_probabilities"] as JsonArray ?? []).Sum(t => Math.Max(-20, t?["logprob"]?.GetValue<double>() ?? 0)));
        var index = names.IndexOf(said);
        return new Pick(index < 0 ? null : index, p);
    }

    public async Task<double[]> ScoreAsync(string instructions, string question, string[] answers, CancellationToken ct)
    {
        Asked?.Invoke();
        var reply = await CompleteAsync(new JsonObject
        {
            ["prompt"] = Prompt(instructions, question), ["n_predict"] = 1, ["temperature"] = 0, ["n_probs"] = 60, ["cache_prompt"] = true,
        }, ct);
        var top = reply["completion_probabilities"]?[0]?["top_logprobs"] as JsonArray ?? [];
        var shares = new double[answers.Length];
        foreach (var token in top)
        {
            var said = (token?["token"]?.GetValue<string>() ?? "").Trim();
            var at = Array.FindIndex(answers, a => a.Equals(said, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) shares[at] += Math.Exp(token!["logprob"]!.GetValue<double>());
        }
        var all = shares.Sum();
        return all <= 0 ? shares : [.. shares.Select(s => s / all)];
    }

    public async Task<string> GenerateAsync(string instructions, string request, int maxTokens, Action<string>? progress, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["prompt"] = Prompt(instructions, request), ["n_predict"] = maxTokens, ["temperature"] = 0, ["cache_prompt"] = true, ["stream"] = progress is not null,
        };
        if (progress is null) return (await CompleteAsync(body, ct))["content"]?.GetValue<string>() ?? "";
        var http = await ClientAsync(ct);
        await _one.WaitAsync(ct);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "/completion") { Content = JsonContent.Create(body) };
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) throw new ModelUnavailableException("The model could not read this window. It may be too long.");
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct), Encoding.UTF8);
            var text = new StringBuilder();
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (!line.StartsWith("data: ", StringComparison.Ordinal) || line == "data: [DONE]") continue;
                var piece = JsonNode.Parse(line[6..]);
                text.Append(piece?["content"]?.GetValue<string>());
                progress(text.ToString());
                if (piece?["stop"]?.GetValue<bool>() == true) break;
            }
            return text.ToString();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException) { throw new ModelUnavailableException("The model stopped working. Please try again."); }
        finally { _one.Release(); }
    }
}
