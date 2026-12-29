using System.Diagnostics;
using System.Text.Json.Nodes;
using Tasklark.Agents;

namespace Tasklark.Tests;

public class BigWorkTests
{
    [Theory]
    [InlineData("the second one", true)]
    [InlineData("Riga", true)]
    [InlineData("yes, in Word", true)]
    [InlineData("the cheaper of the two", true)]
    [InlineData("open YouTube", false)]
    [InlineData("scroll down", false)]
    [InlineData("close all tabs", false)]
    [InlineData("play Last Christmas", false)]
    public void WhatAnswersAQuestionOfClaude(string said, bool answers) => Assert.Equal(answers, BigWork.Answers(said));

    [Theory]
    [InlineData("hmm", true)]
    [InlineData("the blue", true)]
    [InlineData("open", true)]
    [InlineData("search flights", false)]
    [InlineData("who won", false)]
    [InlineData("order the cheapest printer paper", false)]
    public void AScrapOfTalkIsNoJob(string said, bool isScrap) => Assert.Equal(isScrap, BigWork.IsScrap(said));

    [Theory]
    [InlineData("big job: find me a flight to Oslo", "find me a flight to Oslo")]
    [InlineData("Big job, find me a flight to Oslo", "find me a flight to Oslo")]
    [InlineData("I have a big job for you: clean up my notes", "clean up my notes")]
    [InlineData("please do this big job. Sort my downloads", "Sort my downloads")]
    [InlineData("pig job find a hotel", "find a hotel")]
    [InlineData("long task - compare the two offers", "compare the two offers")]
    [InlineData("let Claude find a hotel", "find a hotel")]
    [InlineData("ask claude to find a hotel", "find a hotel")]
    [InlineData("Claude, find a hotel", "find a hotel")]
    [InlineData("big job", "")]
    [InlineData("let claude do it", "do it")]
    public void ThePersonCanCallItOne(string request, string job) => Assert.Equal(job, BigWork.Named(request));

    [Theory]
    [InlineData("open the big job folder")]
    [InlineData("open claude")]
    [InlineData("type big job in the title")]
    [InlineData("click big jobs")]
    [InlineData("search for claude code on youtube")]
    public void OtherWordsAreNoCall(string request) => Assert.Null(BigWork.Named(request));

    [Theory]
    [InlineData("do it", true)]
    [InlineData("try that again", true)]
    [InlineData("", true)]
    [InlineData("do it with a table of prices", false)]
    public void ItCanBeTheOneBefore(string rest, bool isTheLast) => Assert.Equal(isTheLast, BigWork.MeansTheLast(rest));

    [Theory]
    [InlineData("find 5 cheap flights from Riga to Rome and put them in a table")]
    [InlineData("compare three laptops under 800 euro and write a short overview in Word")]
    [InlineData("go through all files in my downloads and make a list of the invoices")]
    [InlineData("research electric bikes and make a report with pictures")]
    [InlineData("collect the opening hours of several museums in Oslo and save them in a note")]
    [InlineData("plan a three day trip to Lisbon with a list of restaurants")]
    [InlineData("in this folder are three invoices. Rename each file to its invoice number and tell me the sum of the totals")]
    [InlineData("sort all the photos on my desktop into folders based on what they show")]
    [InlineData("fill in this form")]
    [InlineData("open Paint and draw a clock that shows three o'clock")]
    [InlineData("open play 2048.co and play the game for 20 moves")]
    [InlineData("look up how many people live in Riga, Vilnius, and Tallinn and write them as a list in a new notepad tab, biggest first")]
    [InlineData("find the phone number of the museum and put it in an email")]
    [InlineData("sort the files in this folder into three folders, photos, documents and music")]
    [InlineData("what is 18% of 2450? Work it out in the calculator, then write the result in a new notepad tab")]
    public void SomeAreBigBeyondDoubt(string request) => Assert.True(BigWork.Looks(request));

    [Theory]
    [InlineData("open notepad and type hello")]
    [InlineData("Open Notepad. Scroll down. Go to the next tab")]
    [InlineData("jump to one minute and thirty seconds in the video")]
    [InlineData("search for the best pizza recipes on youtube")]
    [InlineData("add 15, 27 and 8")]
    [InlineData("open calculator and add 12 and 30 and then multiply it by 2")]
    [InlineData("write an email to Bob that says I will be ten minutes late today")]
    [InlineData("find the file called report and open it in Word please")]
    [InlineData("what are the five newest mails about?")]
    [InlineData("make the window half as wide and put it on the left")]
    [InlineData("sort the files in this folder by date")]
    [InlineData("find the invoice from March and move it to the documents folder")]
    [InlineData("move the photos into the documents folder")]
    [InlineData("select all the text and copy it to the note on the left")]
    [InlineData("move the window to the second screen and make it full size")]
    [InlineData("rename the file to invoice 2231 and move it to the documents folder")]
    public void AllElseStaysOnThisPc(string request) => Assert.False(BigWork.Looks(request));

    [Theory]
    [InlineData("tick everything on this list that has to go in the fridge")]
    [InlineData("please select all the mails that are older than a month")]
    [InlineData("uncheck every box with a price over 20 euro")]
    [InlineData("mark all the messages from people who asked something")]
    [InlineData("can you check off everything that is done")]
    [InlineData("star each song without words")]
    public void SomeOfManyTakesChoosing(string request) => Assert.True(BigWork.Sweeps(request) && BigWork.Looks(request));

    [Theory]
    [InlineData("select everything")]
    [InlineData("select all the text")]
    [InlineData("delete everything in this field")]
    [InlineData("tick the box that says I agree")]
    [InlineData("tick all the boxes")]
    [InlineData("click the button that says every day")]
    [InlineData("check my mail")]
    [InlineData("add everything to the cart")]
    [InlineData("close all tabs with videos")]
    public void OneThingOrAllOfThemDoesNot(string request) => Assert.False(BigWork.Sweeps(request));

    /// <summary>With no AI at hand it says so. To do one of them and call it done would be worse.</summary>
    [Fact]
    public async Task NothingIsDoneByHalves()
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "List").Add("check box", "Milk", with: e => e with { On = false }).Add("check box", "Salt", with: e => e with { On = false }));
        var outcome = await rig.Run("tick everything on this list that has to go in the fridge");
        Assert.Equal(OutcomeKind.Failed, outcome.Kind);
        Assert.True(outcome.CanPassOn);
        Assert.Empty(rig.Did);
        Assert.Empty(rig.Model.Asked);
    }

    [Theory]
    [InlineData("now draw the hands again in red and make them thicker")]
    [InlineData("make it a bit bigger please")]
    [InlineData("change the number of guests to four and write in the message that we bring a cake")]
    [InlineData("add another column with the prices")]
    [InlineData("translate that into French")]
    public void MoreAboutWhatWasJustMade(string request) => Assert.True(BigWork.GoesOn(request));

    [Theory]
    [InlineData("open Chrome")]
    [InlineData("scroll down")]
    [InlineData("search for red shoes")]
    [InlineData("what time is it")]
    [InlineData("write a mail to Tom")]
    public void ANewWishIsNoMore(string request) => Assert.False(BigWork.GoesOn(request));

    /// <summary>The requests of the benches are all small ones.</summary>
    [Fact]
    public void NoBenchRequestIsSentAway()
    {
        var folder = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(folder, "bench"))) folder = Path.GetDirectoryName(folder)!;
        var requests = Directory.EnumerateFiles(Path.Combine(folder, "bench"), "*.json").Where(f => !f.EndsWith("job-steps.json", StringComparison.Ordinal)).SelectMany(f => Texts(JsonNode.Parse(File.ReadAllText(f)))).Where(t => t.Contains(' ')).ToList();
        Assert.True(requests.Count > 40);
        Assert.DoesNotContain(requests, r => BigWork.Looks(r) || BigWork.Named(r) is not null);

        static IEnumerable<string> Texts(JsonNode? node) => node switch
        {
            JsonArray a => a.SelectMany(Texts),
            // The note at the top is about the file.
            JsonObject o => o.Where(p => p.Key != "note").SelectMany(p => Texts(p.Value)),
            JsonValue v when v.TryGetValue<string>(out var s) => [s],
            _ => [],
        };
    }
}

/// <summary>What Claude Code says, and a stand-in for the program itself.</summary>
public sealed class BigJobTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tasklark-big-").FullName;
    private readonly List<string> _said = [];
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private Outcome? Read(string line) => BigJob.Read(line, _said.Add);

    [Fact]
    public void ItsReportIsUnderstood()
    {
        Assert.Null(Read("""{"type":"system","subtype":"init","mcp_servers":[{"name":"tasklark","status":"connected"}]}"""));
        Assert.Null(Read("""{"type":"assistant","message":{"content":[{"type":"text","text":"Comparing the prices."},{"type":"tool_use","name":"WebSearch","input":{"query":"flights Riga Rome"}},{"type":"tool_use","name":"mcp__tasklark__look","input":{}}]}}"""));
        Assert.Null(Read("""{"type":"something new"}"""));
        Assert.Null(Read("not json"));
        Assert.Equal(["Comparing the prices.", "Searching the web: flights Riga Rome"], _said);
        Assert.Equal(new Outcome(OutcomeKind.Answered, "Done\nFive flights are in the table."), Read("""{"type":"result","subtype":"success","is_error":false,"result":"## Done\n**Five** flights are in the table."}"""));
    }

    [Theory]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"Invalid API key · Please run /login"}""", "not signed in")]
    [InlineData("""{"type":"result","subtype":"success","is_error":true,"result":"You've hit your limit · resets 3pm"}""", "no room left")]
    [InlineData("""{"type":"result","subtype":"error_max_budget_usd","is_error":true}""", "too big")]
    [InlineData("""{"type":"result","subtype":"error_during_execution","is_error":true}""", "could not go on")]
    [InlineData("""{"type":"system","subtype":"init","mcp_servers":[{"name":"tasklark","status":"failed"}]}""", "Start Tasklark again")]
    public void ItsTroublesAreToldInPlainWords(string line, string words)
    {
        var outcome = Read(line);
        Assert.Equal(OutcomeKind.Failed, outcome?.Kind);
        Assert.Contains(words, outcome!.Message);
    }

    [Fact]
    public void ItGetsNamesOfAppsAndNoTitles()
    {
        var text = BigJob.Message("find a hotel ", new("find a flight", "The 9:40 is cheapest."), "Edge", ["Edge", "Word", "Edge"], BigJob.ForDocuments(["Paint", "WPS Sheets", "Notepad", "Password Keeper"]), new DateTime(2026, 3, 2, 9, 5, 0));
        Assert.Contains("the person asked: find a flight", text);
        Assert.Contains("The job: find a hotel\n", text);
        Assert.Contains("Monday, 2 March 2026, 09:05", text);
        Assert.Contains("In front: Edge. Open: Edge, Word. For documents this PC has: WPS Sheets, Notepad.", text);
    }

    [Fact]
    public void TheProgramIsFoundBehindTheScriptOfNpm()
    {
        var npm = Directory.CreateDirectory(Path.Combine(_folder, "npm")).FullName;
        Assert.Null(BigJob.Find([npm]));
        File.WriteAllText(Path.Combine(npm, "claude.cmd"), "");
        Assert.Null(BigJob.Find([npm]));
        var bin = Directory.CreateDirectory(Path.Combine(npm, "node_modules", "@anthropic-ai", "claude-code", "bin")).FullName;
        File.WriteAllText(Path.Combine(bin, "claude.exe"), "");
        Assert.Equal(Path.Combine(bin, "claude.exe"), BigJob.Find([npm])?.Program);
    }

    private BigJob StandIn(string script, double firstWord = 15)
    {
        var file = Path.Combine(_folder, "claude.ps1");
        File.WriteAllText(file, script);
        return new BigJob(@"C:\Apps\Tasklark.exe", _folder, () => (Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", file])) { FirstWord = TimeSpan.FromSeconds(firstWord) };
    }

    /// <summary>The first one hangs before it says a word. The second says who it is, and may think longer than that.</summary>
    [Fact(Timeout = 60000)]
    public async Task OneThatIsStuckIsReplaced()
    {
        using var job = StandIn("""
            $id = $PID
            $isFirst = @(Get-ChildItem (Split-Path $PSCommandPath) -Filter *.pid).Count -eq 0
            '' | Out-File (Join-Path (Split-Path $PSCommandPath) "$id.pid")
            if ($isFirst) { Start-Sleep 60 }
            '{"type":"system","subtype":"init"}'
            Start-Sleep 7
            '{"type":"result","subtype":"success","is_error":false,"result":"' + $id + '"}'
            """, 6);
        var outcome = await job.RunAsync("x", "m", "low", 1, _ => { }, default);
        Assert.Equal(OutcomeKind.Answered, outcome.Kind);
        var all = Directory.GetFiles(_folder, "*.pid").Select(f => Path.GetFileNameWithoutExtension(f)).ToList();
        Assert.Equal(2, all.Count);
        var stuck = all.Single(p => p != outcome.Message);
        for (var i = 0; i < 50 && Lives(stuck); i++) await Task.Delay(100);
        Assert.False(Lives(stuck));
    }

    [Fact(Timeout = 60000)]
    public async Task TwoThatAreStuckAreTheEndOfIt()
    {
        using var job = StandIn("Start-Sleep 60", 1);
        var outcome = await job.RunAsync("x", "m", "low", 1, _ => { }, default);
        Assert.Equal(new Outcome(OutcomeKind.Failed, "Claude Code did not answer. Please try it again."), outcome);
    }

    [Fact(Timeout = 60000)]
    public async Task ItGetsTheJobAndNoToolsOfItsOwn()
    {
        var job = StandIn("""
            $job = [Console]::In.ReadToEnd()
            $all = $args -join ' '
            $ok = $job -like '*find a hotel*' -and $all -like '*--tools WebSearch --strict-mcp-config*' -and $all -like '*--permission-mode dontAsk*' -and -not $env:CLAUDECODE -and (Get-ChildItem).Count -eq 0
            '{"type":"assistant","message":{"content":[{"type":"text","text":"' + $PID + '"}]}}'
            '{"type":"result","subtype":"success","is_error":false,"result":"' + $ok + '"}'
            """);
        var owned = false;
        var outcome = await job.RunAsync("The job: find a hotel", "some-model", "low", 1, text => owned = job.Owns(uint.Parse(text)), new CancellationTokenSource(50000).Token);
        Assert.Equal(new Outcome(OutcomeKind.Answered, "True"), outcome);
        Assert.True(owned);
        Assert.False(job.Owns((uint)Environment.ProcessId));
        Assert.Equal(@"C:\Apps\Tasklark.exe", JsonNode.Parse(File.ReadAllText(Path.Combine(_folder, "big-jobs", "tools.json")))!["mcpServers"]!["tasklark"]!["command"]!.GetValue<string>());
    }

    [Fact(Timeout = 60000)]
    public async Task StopEndsItAndAllThatItStarted()
    {
        var job = StandIn("""
            $child = Start-Process ping -ArgumentList '-n 60 127.0.0.1' -WindowStyle Hidden -PassThru
            '{"type":"assistant","message":{"content":[{"type":"text","text":"' + $child.Id + '"}]}}'
            Start-Sleep 60
            """);
        using var stop = new CancellationTokenSource();
        var child = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.RunAsync("x", "m", "low", 1, text => { child = int.Parse(text); Assert.True(job.Owns((uint)child)); stop.Cancel(); }, stop.Token));
        Assert.True(child > 0);
        for (var i = 0; i < 50 && Process.GetProcesses().Any(p => p.Id == child); i++) await Task.Delay(100);
        Assert.DoesNotContain(Process.GetProcesses(), p => p.Id == child);
    }

    [Fact(Timeout = 60000)]
    public async Task AnEndWithoutAWordIsAFailure() =>
        Assert.Equal(OutcomeKind.Failed, (await StandIn("exit 3").RunAsync("x", "m", "low", 1, _ => { }, default)).Kind);

    private const string TellsWho = """
        $id = $PID
        '' | Out-File (Join-Path (Split-Path $PSCommandPath) "$id.pid")
        $job = [Console]::In.ReadToEnd()
        '{"type":"assistant","message":{"content":[{"type":"text","text":"at work"}]}}'
        '{"type":"result","subtype":"success","is_error":false,"result":"' + $id + '"}'
        """;

    private static bool Lives(string id) => Process.GetProcesses().Any(p => p.Id == int.Parse(id));

    /// <summary>The one that was started ahead gets the job, and before that it is nobody's hand.</summary>
    [Fact(Timeout = 60000)]
    public async Task TheOneThatIsReadyDoesTheJob()
    {
        using var job = StandIn(TellsWho);
        job.Prepare("m", "low", 1);
        var ready = await Child();
        Assert.False(job.Owns(uint.Parse(ready)));
        // Asked for again, it is still the same one.
        job.Prepare("m", "low", 1);
        Assert.Equal(new Outcome(OutcomeKind.Answered, ready), await job.RunAsync("x", "m", "low", 1, _ => Assert.True(job.Owns(uint.Parse(ready))), default));
        // Another model, or none ready: a new one.
        job.Prepare("m", "low", 1);
        ready = await Child(ready);
        var other = await job.RunAsync("x", "another", "low", 1, _ => { }, default);
        Assert.Equal(OutcomeKind.Answered, other.Kind);
        Assert.NotEqual(ready, other.Message);
        for (var i = 0; i < 50 && Lives(ready); i++) await Task.Delay(100);
        Assert.False(Lives(ready));
    }

    [Fact(Timeout = 60000)]
    public async Task WhoeverWaitsInVainIsLetGo()
    {
        var job = StandIn(TellsWho);
        job.Prepare("m", "low", 1);
        var ready = await Child();
        job.Dispose();
        for (var i = 0; i < 50 && Lives(ready); i++) await Task.Delay(100);
        Assert.False(Lives(ready));
    }

    /// <summary>It gave up waiting without a word: a new one does the job, and only then.</summary>
    [Theory(Timeout = 60000)]
    [InlineData(false, OutcomeKind.Answered)]
    [InlineData(true, OutcomeKind.Failed)]
    public async Task OneThatFailsWithoutAWordIsReplaced(bool speaks, OutcomeKind kind)
    {
        var mark = Path.Combine(_folder, "first");
        using var job = StandIn($$"""
            if (-not (Test-Path '{{mark}}')) {
              '' | Out-File '{{mark}}'
              $job = [Console]::In.ReadToEnd()
              if ('{{speaks}}' -eq 'True') { '{"type":"assistant","message":{"content":[{"type":"text","text":"at work"}] } }' }
              exit 3
            }
            """ + "\n" + TellsWho);
        job.Prepare("m", "low", 1);
        for (var i = 0; i < 100 && !File.Exists(mark); i++) await Task.Delay(100);
        Assert.Equal(kind, (await job.RunAsync("x", "m", "low", 1, _ => { }, default)).Kind);
    }

    /// <summary>The stand-in that waits now.</summary>
    private async Task<string> Child(string? not = null)
    {
        for (var i = 0; ; i++)
        {
            Assert.True(i < 100);
            if (Directory.GetFiles(_folder, "*.pid").Select(f => Path.GetFileNameWithoutExtension(f)).FirstOrDefault(p => p != not && Lives(p)) is { } id) return id;
            await Task.Delay(50);
        }
    }

    [Theory]
    [InlineData("click the blue button", true)]
    [InlineData("reply to Tom that I agree", true)]
    [InlineData("please scroll to the comments", true)]
    [InlineData("shorten this text", true)]
    [InlineData("find me a flight to Rome", false)]
    [InlineData("who won the match yesterday", false)]
    [InlineData("compare three laptops and make a table in Excel", false)]
    [InlineData("what does this page say about prices?", true)]
    public void TheWindowGoesAlongOnlyWhenTheJobIsAboutIt(string request, bool isHere) => Assert.Equal(isHere, BigWork.IsHere(request));

    [Fact]
    public void WhatTheWindowShowsStandsBelowTheJob()
    {
        var text = BigJob.Message("press save", null, "Shop", ["Shop"], [], new DateTime(2026, 3, 2, 9, 5, 0), "App: Shop\n- [e1] button \u201CSave\u201D");
        Assert.True(text.IndexOf("The job: press save", StringComparison.Ordinal) < text.IndexOf("[e1] button", StringComparison.Ordinal));
        Assert.DoesNotContain("What `look` tells", BigJob.Message("press save", null, "Shop", ["Shop"], [], DateTime.Now));
    }
}
