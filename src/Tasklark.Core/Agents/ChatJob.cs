using System.Text;
using System.Text.Json.Nodes;

namespace Tasklark.Agents;

/// <summary>
/// One big job that Tasklark itself leads with a model on the network: it passes on what the model wants done, step
/// by step, through the same door as the steps of any agent, until the model has nothing more to do.
/// </summary>
public sealed class ChatJob(HttpClient http, AiLink link, Func<AgentCall, CancellationToken, Task<AgentReply>> act)
{
    private const int Rounds = 120, Long = 300_000;
    private const long Tokens = 3_000_000;
    public const string TooBig = "This job grew too big, so I stopped it. Ask for a part of it.";

    /// <summary>What the pauses between tries are made of; a test has no time for them.</summary>
    public Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;

    /// <summary>`stop` is the person's; a model that works for them has no use for it.</summary>
    private static JsonArray Tools() => new([.. McpRelay.Tools().Where(t => t!["name"]!.ToString() != "stop").Select(t => t!.DeepClone())]);

    private AiTalk Begin(string message, string instructions, Action<string> says)
    {
        var talk = new AiTalk(http, link, instructions, Tools()) { Wait = Wait, Tells = says };
        talk.Say(message);
        return talk;
    }

    /// <summary>`says` gets the short words on what is done now.</summary>
    public async Task<Outcome> RunAsync(string message, string instructions, Action<string> says, CancellationToken ct)
    {
        var talk = Begin(message, instructions, says);
        var done = new List<string>();
        var (last, spent, asked, idle, fresh) = ("", 0L, false, 0, true);
        for (var round = 0; round < Rounds; round++)
        {
            AiTurn turn;
            try { turn = await talk.NextAsync(ct); }
            // What it forgets then is the wording, not the job.
            catch (AiException e) when (e.IsTooLong && !fresh) { Again(4000); continue; }
            catch (AiException e) { return new(OutcomeKind.Failed, e.Message); }
            fresh = false;
            spent += turn.Tokens;
            if (turn.Declined) return new(OutcomeKind.Failed, $"{link.Name} does not want to do this job.");
            if (spent > Tokens) return new(OutcomeKind.Failed, TooBig);
            var words = BigJob.Plain(turn.Text);
            if (turn.Calls.Count == 0)
            {
                if (turn.GoesOn) { if (++idle > 10) break; continue; }
                if (words.Length > 0) return new(OutcomeKind.Answered, words);
                if (asked) return new(OutcomeKind.Failed, $"{link.Name} ended without an answer.");
                asked = true;
                talk.Say("Go on with the job, or say what came of it.");
                continue;
            }
            if (words.Length > 0) says(words);
            var replies = new List<(AiCall, AgentReply)>();
            foreach (var call in turn.Calls)
            {
                // Whatever it planned after a step that failed was planned without knowing that.
                var reply = replies.Any(r => r.Item2.IsError) ? new AgentReply("Not done, since the one before it did not work.", true) : await DoAsync(call, ct);
                replies.Add((call, reply));
                done.Add($"{call.Tool} {Text.OneLine(call.Arguments?.ToJsonString() ?? "", 160)}: {Text.OneLine(reply.Text, 160)}");
                last = reply.Text;
            }
            talk.Answer(replies);
            if (talk.Length > Long) Again(12_000);
        }
        return new(OutcomeKind.Failed, TooBig);

        void Again(int kept)
        {
            var text = new StringBuilder(message).Append("\n\nYou are in the middle of this job. What you did so far, and what came of each step:\n");
            foreach (var line in done.TakeLast(60)) text.Append("- ").Append(line).Append('\n');
            text.Append("\nThe last answer you got:\n").Append(last.Length > kept ? last[..kept] + "\u2026" : last).Append("\n\nIds from before may be old: look again, then go on from there.");
            talk = Begin(text.ToString(), instructions, says);
            fresh = true;
        }
    }

    private async Task<AgentReply> DoAsync(AiCall call, CancellationToken ct)
    {
        if (call.Arguments is null) return new("That call was no valid JSON, so nothing was done. Send it again.", true);
        var problem = "Unknown tool";
        if (call.Tool == "stop" || McpRelay.Read(call.Tool, call.Arguments, link.Name, out problem) is not { } step) return new($"Nothing was done: {problem}.", true);
        return await act(step, ct);
    }

    // Is it any good for this? --------------------------------------------------------------------

    /// <summary>Longer than this nobody wants to wait for each step. A model on a PC takes its time to wake up.</summary>
    private static TimeSpan Soon(AiLink link) => link.IsHere || AiTalk.IsNear(link.Address) ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(20);

    /// <summary>Has the model use a tool that does nothing. It throws `AiException` when it can't, or not soon.</summary>
    public static async Task TryAsync(HttpClient http, AiLink link, CancellationToken ct, Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        using var late = CancellationTokenSource.CreateLinkedTokenSource(ct);
        late.CancelAfter(Soon(link));
        try { await AskAsync(http, link, late.Token, wait); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AiException($"{link.Model} took too long to answer. Try again, or choose another model."); }
    }

    private static async Task AskAsync(HttpClient http, AiLink link, CancellationToken ct, Func<TimeSpan, CancellationToken, Task>? wait)
    {
        var tool = new JsonObject
        {
            ["name"] = "ready", ["description"] = "Tells Tasklark that you can use tools.",
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["word"] = new JsonObject { ["type"] = "string", ["description"] = "The word yes." } }, ["required"] = new JsonArray("word"), ["additionalProperties"] = false },
        };
        var talk = new AiTalk(http, link, "This is a short test of whether you can use tools. Do only what is asked.", [tool]) { Wait = wait ?? Task.Delay, IsPatient = link.IsHere };
        talk.Say("Call the tool `ready` with the word \u201Cyes\u201D. Nothing else is to be done.");
        for (var i = 0; i < 2; i++)
        {
            if ((await talk.NextAsync(ct)).Calls.Any(c => c is { Tool: "ready", Arguments: not null })) return;
            talk.Say("Please call the tool `ready` now.");
        }
        throw new AiException($"{link.Model} answered, but it did not use a tool, so it can't do big jobs. Choose another model.");
    }
}
