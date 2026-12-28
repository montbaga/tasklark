using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tasklark.Agents;

/// <summary>Where a model answers, and with what.</summary>
public sealed record AiLink(string Name, string Address, AiForm Form, string Model, string? Key, bool IsHere = false);

/// <summary>What the model wants done. `Arguments` is null when what it wrote is no JSON object.</summary>
public sealed record AiCall(string Id, string Tool, JsonObject? Arguments);

public sealed record AiTurn(string Text, IReadOnlyList<AiCall> Calls)
{
    /// <summary>It was cut off, or a search of its own is not finished: it wants to go on.</summary>
    public bool GoesOn { get; init; }
    public bool Declined { get; init; }
    public long Tokens { get; init; }
}

/// <summary>Why it did not answer, in words for the person.</summary>
public sealed class AiException(string message, bool isTooLong = false) : Exception(message)
{
    /// <summary>The conversation no longer fits into what the model can hold.</summary>
    public bool IsTooLong { get; } = isTooLong;
    /// <summary>What the server said with it, or null when it said nothing.</summary>
    public HttpStatusCode? Status { get; init; }
    /// <summary>Nobody answered at that address.</summary>
    public bool IsAway { get; init; }
}

/// <summary>
/// One conversation with a model over the network, in any of the three usual forms. It only ever grows: what the
/// model said goes back to it as it came, since some check that. What a server does not know (a search of its own,
/// a picture, a strict description) is left out at its first refusal, so that old and unknown models work too.
/// </summary>
public sealed class AiTalk(HttpClient http, AiLink link, string instructions, JsonArray tools)
{
    private readonly List<JsonNode> _history = [];
    /// <summary>What is sent beyond the bare minimum, in the order in which it is given up.</summary>
    private readonly List<string> _extras = [.. link.Form switch
    {
        AiForm.Messages => (string[])["fallback", "search", "effort", "cache", "schema"],
        AiForm.Responses => ["search", "effort", "sealed", "schema"],
        // Google's models think long when nobody says how long, and that before every single step.
        _ => link.Address.Contains("generativelanguage.googleapis.com", StringComparison.Ordinal) ? ["effort", "schema", "asitcame"] : ["schema", "asitcame"],
    }];
    private bool _answered, _sees = true;

    /// <summary>False for a test of the connection: one that is busy is told at once, and not waited for.</summary>
    public bool IsPatient { get; init; } = true;
    /// <summary>Gets the words on why it takes longer.</summary>
    public Action<string>? Tells { get; init; }

    /// <summary>What the pauses between tries are made of; a test has no time for them.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;

    /// <summary>How much has been said, in characters. A picture counts as much as it costs.</summary>
    public int Length { get; private set; }

    public static HttpClient Client(HttpMessageHandler? handler = null) =>
        // A redirect would carry the key to wherever it points.
        new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(15), PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromMinutes(10), MaxResponseContentBufferSize = 32 << 20 };

    /// <summary>Null when a key may go to this address: over https, or without leaving the house.</summary>
    public static string? Problem(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo.Length > 0) return "That is no web address. It starts with https://";
        return uri.Scheme == "https" || IsNear(uri) ? null : "That address is not safe: anybody on the way could read the key. It has to start with https://";
    }

    public static bool IsThisPc(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.IsLoopback;

    /// <summary>On this PC or in the same house, where some ask for no key.</summary>
    public static bool IsNear(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) && IsNear(uri);

    private static bool IsNear(Uri uri) => uri.IsLoopback || IPAddress.TryParse(uri.Host, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork && ip.GetAddressBytes() is var b && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31);

    // What is said -----------------------------------------------------------------------------

    public void Say(string text)
    {
        Length += text.Length;
        _history.Add(new JsonObject { ["role"] = "user", ["content"] = text });
    }

    private const string NoEyes = "(You can't see pictures. Work with `look`.)";

    public void Answer(IReadOnlyList<(AiCall Call, AgentReply Reply)> done)
    {
        Length += done.Sum(d => d.Reply.Text.Length + (d.Reply.PictureBase64 is null ? 0 : 6000));
        if (link.Form == AiForm.Messages)
        {
            var results = new JsonArray();
            foreach (var (call, reply) in done)
            {
                var content = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = Words(reply) } };
                if (Shown(reply) is { } picture) content.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = picture } });
                results.Add(new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = call.Id, ["content"] = content, ["is_error"] = reply.IsError });
            }
            _history.Add(new JsonObject { ["role"] = "user", ["content"] = results });
            return;
        }
        var seen = new JsonArray();
        foreach (var (call, reply) in done)
        {
            if (link.Form == AiForm.Responses)
            {
                JsonNode output = Shown(reply) is { } picture
                    ? new JsonArray { new JsonObject { ["type"] = "input_text", ["text"] = Words(reply) }, new JsonObject { ["type"] = "input_image", ["image_url"] = "data:image/jpeg;base64," + picture } }
                    : Words(reply);
                _history.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = call.Id, ["output"] = output });
                continue;
            }
            _history.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = call.Id, ["content"] = Words(reply) });
            if (Shown(reply) is { } shot) seen.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + shot } });
        }
        // In this form an answer of a tool is only text, so the picture comes after it.
        if (seen.Count == 0) return;
        seen.Insert(0, new JsonObject { ["type"] = "text", ["text"] = "The picture from `screenshot`:" });
        _history.Add(new JsonObject { ["role"] = "user", ["content"] = seen });

        string? Shown(AgentReply reply) => _sees ? reply.PictureBase64 : null;
        string Words(AgentReply reply) => reply.PictureBase64 is not null && !_sees ? $"{reply.Text} {NoEyes}" : reply.Text;
    }

    // What goes out ------------------------------------------------------------------------------

    private JsonObject Body()
    {
        bool Has(string extra) => _extras.Contains(extra);
        var history = new JsonArray([.. _history.Select(h => h.DeepClone())]);
        var list = new JsonArray();
        foreach (var tool in tools.OfType<JsonObject>())
        {
            var schema = tool["inputSchema"]!.DeepClone();
            if (!Has("schema")) Simplify(schema);
            list.Add(link.Form switch
            {
                AiForm.Messages => new JsonObject { ["name"] = tool["name"]!.DeepClone(), ["description"] = tool["description"]!.DeepClone(), ["input_schema"] = schema },
                AiForm.Responses => new JsonObject { ["type"] = "function", ["name"] = tool["name"]!.DeepClone(), ["description"] = tool["description"]!.DeepClone(), ["parameters"] = schema, ["strict"] = false },
                _ => new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = tool["name"]!.DeepClone(), ["description"] = tool["description"]!.DeepClone(), ["parameters"] = schema } },
            });
        }
        switch (link.Form)
        {
            case AiForm.Messages:
                if (Has("search")) list.Add(new JsonObject { ["type"] = "web_search_20250305", ["name"] = "web_search", ["max_uses"] = 8 });
                var messages = new JsonObject { ["model"] = link.Model, ["max_tokens"] = 16000, ["system"] = instructions, ["tools"] = list, ["messages"] = history };
                if (Has("cache")) messages["cache_control"] = new JsonObject { ["type"] = "ephemeral" };
                if (Has("effort")) messages["output_config"] = new JsonObject { ["effort"] = "low" };
                if (Has("fallback")) messages["fallbacks"] = "default";
                return messages;
            case AiForm.Responses:
                if (Has("search")) list.Add(new JsonObject { ["type"] = "web_search" });
                // Nothing is kept on the server. Its thoughts come back sealed, and go to it again with the next step.
                var responses = new JsonObject { ["model"] = link.Model, ["instructions"] = instructions, ["tools"] = list, ["store"] = false };
                if (Has("sealed")) responses["include"] = new JsonArray("reasoning.encrypted_content");
                else foreach (var thought in history.Where(h => h?["type"]?.ToString() == "reasoning").ToList()) history.Remove(thought);
                if (Has("effort")) responses["reasoning"] = new JsonObject { ["effort"] = "low" };
                responses["input"] = history;
                return responses;
            default:
                if (!Has("asitcame"))
                    foreach (var said in history.OfType<JsonObject>().Where(h => h["role"]?.ToString() == "assistant"))
                        foreach (var name in said.Select(p => p.Key).Where(k => k is not ("role" or "content" or "tool_calls")).ToList()) said.Remove(name);
                history.Insert(0, new JsonObject { ["role"] = "system", ["content"] = instructions });
                var chat = new JsonObject { ["model"] = link.Model, ["messages"] = history, ["tools"] = list };
                if (Has("effort")) chat["reasoning_effort"] = "low";
                return chat;
        }
    }

    /// <summary>Some servers refuse a description that says more than what kind of thing is wanted.</summary>
    private static void Simplify(JsonNode? schema)
    {
        switch (schema)
        {
            case JsonObject o:
                // A property may itself be called one of these.
                foreach (var name in (string[])["additionalProperties", "minItems", "maxItems", "minimum", "maximum"]) if (o[name] is JsonValue) o.Remove(name);
                if (o["required"] is JsonArray { Count: 0 }) o.Remove("required");
                foreach (var (_, value) in o.ToList()) Simplify(value);
                break;
            case JsonArray a: foreach (var value in a) Simplify(value); break;
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, link.Address.TrimEnd('/') + path);
        if (link.Form == AiForm.Messages)
        {
            request.Headers.Add("anthropic-version", "2026-10-21");
            if (link.Key is { Length: > 0 }) request.Headers.TryAddWithoutValidation("x-api-key", link.Key);
            if (path == "/messages" && _extras.Contains("fallback")) request.Headers.Add("anthropic-beta", "server-side-fallback-2026-07-01");
        }
        else if (link.Key is { Length: > 0 }) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + link.Key);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        // Some turn away a program that does not say its name.
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Tasklark", null));
        return request;
    }

    /// <summary>The names of its models; empty when the server keeps no list.</summary>
    public async Task<List<string>> ModelsAsync(CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, link.Form == AiForm.Messages ? "/models?limit=1000" : "/models");
        using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
        late.CancelAfter(TimeSpan.FromSeconds(20));
        (HttpStatusCode, string, TimeSpan?) got;
        try { got = await SendAsync(request, late.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AiException($"{link.Name} took too long to answer.") { IsAway = true }; }
        var (status, text, _) = got;
        if (status is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed) return [];
        if ((int)status is < 200 or >= 300) throw Problem(status, text);
        // One that lists tools per model says which of them have none.
        return Parse(text)?["data"] is JsonArray all ? [.. all.OfType<JsonObject>().Where(m => m["supported_parameters"] is not JsonArray can || can.Any(c => c?.ToString() == "tools")).Select(m => m["id"]?.ToString() ?? "").Where(id => id.Length > 0)] : [];
    }

    private async Task<(HttpStatusCode Status, string Text, TimeSpan? After)> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using var response = await http.SendAsync(request, ct);
            var after = response.Headers.RetryAfter is { } retry ? retry.Delta ?? retry.Date - DateTimeOffset.Now : null;
            return (response.StatusCode, await response.Content.ReadAsStringAsync(ct), after);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AiException($"{link.Name} took too long to answer.") { IsAway = true }; }
        catch (HttpRequestException e)
        {
            Win.Log.Write("ai", $"{link.Name}: {e.HttpRequestError}");
            throw new AiException(link.IsHere ? $"{link.Name} does not answer. Is the program running?" : $"{link.Name} can't be reached. Is this PC on the internet?") { IsAway = true };
        }
    }

    /// <summary>What the model says to all that was said so far.</summary>
    public async Task<AiTurn> NextAsync(CancellationToken ct)
    {
        for (var again = 0; ;)
        {
            using var request = Request(HttpMethod.Post, link.Form switch { AiForm.Messages => "/messages", AiForm.Responses => "/responses", _ => "/chat/completions" });
            request.Content = new StringContent(Body().ToJsonString(), Encoding.UTF8, "application/json");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var (status, text, after) = await SendAsync(request, ct);
            if ((int)status is >= 200 and < 300)
            {
                Win.Log.Write("ai", $"{link.Name}, {link.Model}: answered after {clock.ElapsedMilliseconds} ms");
                if (Parse(text) is not { } answer) throw new AiException($"{link.Name} sent an answer that I can't read. Is the address right?");
                // Some report trouble with a good status.
                if (answer["error"] is JsonObject) throw Problem(status, text);
                var turn = Read(answer);
                _answered = true;
                Length += turn.Text.Length + turn.Calls.Sum(c => c.Arguments?.ToJsonString().Length ?? 0);
                return turn;
            }
            if (status is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity && !IsTooLong(text) && !HasNoTools(text) && !IsUnpaid(text) && GiveUpSomething(text)) continue;
            // Busy, or broken for a moment. No money left does not pass by waiting.
            if ((status == HttpStatusCode.TooManyRequests && !IsUnpaid(text) || (int)status >= 500) && IsPatient && again++ < 3)
            {
                var pause = after is { } asked && asked > TimeSpan.Zero ? asked : TimeSpan.FromSeconds(2 << again);
                if (pause < TimeSpan.FromSeconds(70)) { Win.Log.Write("ai", $"{link.Name}, {link.Model}: {(int)status}, again in {pause.TotalSeconds:0} s"); Tells?.Invoke($"{link.Name} is busy. I try again in {pause.TotalSeconds:0} seconds."); await Wait(pause, ct); continue; }
            }
            throw Problem(status, text);
        }
    }

    /// <summary>After a refusal: one thing less that the server may not know. False when there is nothing left to leave out.</summary>
    private bool GiveUpSomething(string why)
    {
        var hasPicture = _history.Any(HasPicture);
        // What worked before is not to blame: the picture that came last is.
        if (hasPicture && (_answered || Says(why, "image", "vision", "multimodal", "picture")))
        {
            _sees = false;
            for (var i = 0; i < _history.Count; i++) if (HasPicture(_history[i])) _history[i] = Blind(_history[i]);
            return true;
        }
        if (_extras.Count == 0 || _answered && !_extras.Contains("asitcame")) return false;
        var gone = _answered ? "asitcame" : _extras[0];
        Win.Log.Write("ai", $"{link.Name}, {link.Model}: goes on without \u201C{gone}\u201D: {Text.OneLine(Said(why), 160)}");
        return _extras.Remove(gone);
    }

    private static bool HasPicture(JsonNode node) => node switch
    {
        JsonObject o => o["type"] is JsonValue type && type.ToString() is "image" or "image_url" or "input_image" || o.Any(p => p.Value is JsonObject or JsonArray && HasPicture(p.Value)),
        JsonArray a => a.Any(v => v is JsonObject or JsonArray && HasPicture(v)),
        _ => false,
    };

    private static JsonNode Blind(JsonNode node)
    {
        switch (node)
        {
            case JsonObject o when o["type"] is JsonValue type && type.ToString() is "image" or "image_url" or "input_image":
                return new JsonObject { ["type"] = type.ToString() == "input_image" ? "input_text" : "text", ["text"] = NoEyes };
            case JsonObject o: return new JsonObject(o.Select(p => KeyValuePair.Create(p.Key, p.Value is null ? null : (JsonNode?)Blind(p.Value))));
            case JsonArray a: return new JsonArray([.. a.Select(v => v is null ? null : Blind(v))]);
            default: return node.DeepClone();
        }
    }

    // What comes back -----------------------------------------------------------------------------

    private AiTurn Read(JsonObject answer)
    {
        var text = new StringBuilder();
        var calls = new List<AiCall>();
        var usage = answer["usage"] as JsonObject;
        long Count(string name) => usage?[name] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;
        switch (link.Form)
        {
            case AiForm.Messages:
                var said = answer["content"] as JsonArray ?? [];
                foreach (var part in said.OfType<JsonObject>())
                {
                    if (part["type"]?.ToString() == "text") text.Append(part["text"]);
                    else if (part["type"]?.ToString() == "tool_use") calls.Add(new(part["id"]?.ToString() ?? "", part["name"]?.ToString() ?? "", part["input"]?.DeepClone() as JsonObject));
                }
                var stop = answer["stop_reason"]?.ToString();
                // Such an answer is to be thrown away, and nothing in it done.
                if (stop is "refusal" or "schema_enforcement_failed") return new("", []) { Declined = stop == "refusal", GoesOn = stop != "refusal", Tokens = Count("input_tokens") + Count("output_tokens") };
                if (said.Count > 0) _history.Add(new JsonObject { ["role"] = "assistant", ["content"] = said.DeepClone() });
                if (stop == "max_tokens") Unfinished(calls);
                return new(text.ToString(), calls) { GoesOn = stop is "pause_turn", Tokens = Count("input_tokens") + Count("cache_read_input_tokens") + Count("cache_creation_input_tokens") + Count("output_tokens") };
            case AiForm.Responses:
                foreach (var item in (answer["output"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    _history.Add(item.DeepClone());
                    if (item["type"]?.ToString() == "function_call") calls.Add(new(item["call_id"]?.ToString() ?? "", item["name"]?.ToString() ?? "", Arguments(item["arguments"])));
                    else if (item["type"]?.ToString() == "message") foreach (var part in (item["content"] as JsonArray ?? []).OfType<JsonObject>()) text.Append(part["text"] ?? part["refusal"]);
                }
                return new(text.ToString(), calls) { Tokens = Count("input_tokens") + Count("output_tokens") };
            default:
                var message = (answer["choices"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?["message"] as JsonObject ?? throw new AiException($"{link.Name} sent an answer that I can't read. Is the address right?");
                if (message["content"] is JsonArray parts) foreach (var part in parts.OfType<JsonObject>()) text.Append(part["type"]?.ToString() == "text" ? part["text"] : null);
                else text.Append(message["content"]);
                var kept = (JsonObject)message.DeepClone();
                kept["role"] = "assistant";
                foreach (var call in (kept["tool_calls"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    // Without a name of its own the answer could not be told apart from the others.
                    if (call["id"]?.ToString() is not { Length: > 0 }) call["id"] = "call_" + Guid.NewGuid().ToString("n")[..12];
                    calls.Add(new(call["id"]!.ToString(), call["function"]?["name"]?.ToString() ?? "", Arguments(call["function"]?["arguments"])));
                }
                if (kept["tool_calls"] is not JsonArray { Count: > 0 }) kept.Remove("tool_calls");
                _history.Add(kept);
                return new(text.ToString(), calls) { Tokens = Count("prompt_tokens") + Count("completion_tokens") };
        }
    }

    /// <summary>The last call was cut off in the middle: it is answered, and not done.</summary>
    private static void Unfinished(List<AiCall> calls) { if (calls.Count > 0) calls[^1] = calls[^1] with { Arguments = null }; }

    private static JsonObject? Arguments(JsonNode? node)
    {
        if (node is JsonObject o) return (JsonObject)o.DeepClone();
        var text = node?.ToString();
        return string.IsNullOrWhiteSpace(text) ? [] : Parse(text);
    }

    private static JsonObject? Parse(string text)
    {
        try { return JsonNode.Parse(text) as JsonObject; }
        catch (JsonException) { return null; }
    }

    // What went wrong -----------------------------------------------------------------------------

    private static bool Says(string text, params string[] words) => words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));
    private static bool IsTooLong(string text) => Says(text, "context length", "context_length", "context window", "maximum context", "context size", "exceed_context", "prompt is too long", "too many tokens", "input token count");
    private static bool IsUnpaid(string text) => Says(text, "insufficient_quota", "insufficient balance", "credit balance", "billing", "no credits", "out of credits");
    private static bool HasNoTools(string text) => Says(text, "does not support tools", "tool use is not supported", "tools is not supported", "support tool use", "does not support function", "tools are not supported", "function calling is not");

    private static string Said(string text)
    {
        if (Parse(text) is not { } o)
        {
            // Some wrap it in a list.
            try { if (JsonNode.Parse(text) is JsonArray { Count: > 0 } list && list[0] is JsonObject first) o = first; else return text.TrimStart().StartsWith('<') ? "" : text; }
            catch (JsonException) { return text.TrimStart().StartsWith('<') ? "" : text; }
        }
        return o["error"] switch { JsonObject e => (e["message"] ?? e["code"])?.ToString() ?? "", JsonValue v => v.ToString(), _ => (o["message"] ?? o["detail"])?.ToString() ?? "" };
    }

    private AiException Problem(HttpStatusCode status, string text) => new(Worded(status, text, out var isTooLong), isTooLong) { Status = status };

    private string Worded(HttpStatusCode status, string text, out bool isTooLong)
    {
        var said = Text.OneLine(Said(text), 200);
        // A key can be part of what the server says about it.
        Win.Log.Write("ai", $"{link.Name}, {link.Model}: {(int)status}" + (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? "" : " " + said));
        isTooLong = IsTooLong(text) || status == HttpStatusCode.RequestEntityTooLarge;
        if (isTooLong)
            return $"This job is longer than {link.Model} can hold in mind." + (link.IsHere ? " Give it a larger context in its program, 32,000 or more, or choose another model." : " Ask for a part of it, or choose another model.");
        if (HasNoTools(text)) return $"{link.Model} can only talk, not act, so it can't do big jobs. Choose another model.";
        if (IsUnpaid(text) || status == HttpStatusCode.PaymentRequired) return $"Your {link.Name} account has no credit left. A key is paid apart from a monthly plan.";
        return status switch
        {
            HttpStatusCode.Unauthorized => $"{link.Name} did not accept the key. Copy it once more, all of it.",
            HttpStatusCode.Forbidden => $"{link.Name} says that this key may not do that. Look at its rights on the page of the key.",
            HttpStatusCode.NotFound => $"{link.Name} has nothing called \u201C{Text.OneLine(link.Model, 60)}\u201D at that address. Choose another model in Settings, Big jobs.",
            HttpStatusCode.TooManyRequests => $"{link.Name} is busy, or your limit there is reached." + (said.Length > 0 ? $" It says: {said}" : ""),
            >= HttpStatusCode.InternalServerError => $"{link.Name} has trouble of its own right now. Try again in a while.",
            // Google says it with another number.
            _ when Says(text, "api key not valid", "api_key_invalid", "invalid api key", "incorrect api key") => $"{link.Name} did not accept the key. Copy it once more, all of it.",
            _ => $"{link.Name} refused" + (said.Length > 0 ? $": {said}" : $" (number {(int)status})."),
        };
    }
}
