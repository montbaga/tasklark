using System.Text.Json;

namespace Tasklark.Tests;

public class HistoryTests
{
    private static Rig Notes(bool keepsWords = true)
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("button", "Save").Add("document", "Text editor", with: e => e with { Focused = true, Value = "" }));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Settings.KeepRequests = keepsWords;
        return rig;
    }

    private static string Path(Rig rig) => (string)typeof(History).GetField("_path", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(rig.History)!;
    /// <summary>The requests and what became of them, in the order they were said.</summary>
    private static List<(string, Fate)> Asked(Rig rig) => [.. rig.History.Read().Where(e => e.Said is not null).Reverse().Select(e => (e.Said!, e.Fate))];

    [Fact]
    public async Task EachRequestSaysWhatBecameOfIt()
    {
        var rig = Notes();
        await rig.Run("scroll down");
        await rig.Run("click the red button");
        // It would have to know more: nothing was done.
        await rig.Run("open the file nobody has");
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await rig.Session.JobAsync("a long job", _ => throw new OperationCanceledException(), default);
        Assert.Equal([("scroll down", Fate.Worked), ("click the red button", Fate.Failed), ("open the file nobody has", Fate.Failed), ("a long job", Fate.Stopped)], Asked(rig));
        Assert.Equal(["Stopped", "Didn\u2019t work", "Didn\u2019t work", "Worked"], rig.History.Read().Where(e => e.Said is not null).Select(e => e.Result));
    }

    [Fact]
    public async Task ARequestAndItsStepsHaveTheSameNumber()
    {
        var rig = Notes();
        await rig.Run("scroll down");
        await rig.Run("type hello");
        var all = rig.History.Read();
        Assert.Equal(4, all.Count);
        Assert.Equal(2, all.GroupBy(e => e.Run).Count(g => g.Key > 0 && g.Count(e => e.Said is null) == 1 && g.Count(e => e.Said is not null) == 1));
    }

    [Fact]
    public async Task WhatIsTakenBackIsMarkedSo()
    {
        var rig = Notes();
        await rig.Run("scroll down");
        await rig.Run("type hello");
        // Scrolling in between changes nothing about what Ctrl+Z takes back.
        await rig.Run("scroll up");
        await rig.Run("undo that");
        Assert.Equal([("scroll down", Fate.Worked), ("type hello", Fate.Undone), ("scroll up", Fate.Worked), ("undo that", Fate.Worked)], Asked(rig));
        Assert.Equal(Fate.Undone, rig.History.Read().Single(e => e.Step.StartsWith("Type", StringComparison.Ordinal)).Fate);
        // A second one takes back something from before, and nobody knows what.
        await rig.Run("undo");
        Assert.Single(Asked(rig), a => a.Item2 == Fate.Undone);
    }

    [Fact]
    public async Task AnAgentThatTypesAfterwardsTakesNothingBack()
    {
        var rig = Notes();
        await rig.Run("type hello");
        // Windows asks for a password just then: no keys are pressed, and the text still stands.
        rig.Desktop.SystemPrompt = true;
        await rig.Run("undo");
        rig.Desktop.SystemPrompt = false;
        var screen = rig.Desktop.Read(rig.Desktop.FrontWindow()!);
        rig.Settings.AgentsUseMyApps = true;
        await rig.Session.AgentStepAsync("Codex", "1", new Step.Type("more"), screen, default);
        Assert.Equal(Fate.Worked, Asked(rig)[0].Item2);
        Assert.Contains(rig.History.Read(), e => e is { Agent: "Codex", Run: 0 });
    }

    [Fact]
    public async Task TheUndoButtonMarksItToo()
    {
        var rig = Notes();
        await rig.Run("type hello");
        Assert.True(await rig.Session.UndoAsync(default));
        Assert.Equal([("type hello", Fate.Undone)], Asked(rig));
        // "No, …" after that is about something that is gone already.
        rig.Session.Correct();
        Assert.Equal([("type hello", Fate.Undone)], Asked(rig));
    }

    [Theory]
    [InlineData("scroll down")]
    [InlineData("click Save")]
    [InlineData("open Calculator")]
    public async Task WhatCannotBeTakenBackIsNotMarked(string request)
    {
        var rig = Notes();
        await rig.Run(request);
        await rig.Run("undo that");
        Assert.Equal(Fate.Worked, Asked(rig)[0].Item2);
    }

    [Fact]
    public async Task UndoInAnotherWindowTakesBackSomethingElse()
    {
        var rig = Notes();
        await rig.Run("type hello");
        await rig.Run("open Calculator");
        Assert.Equal("Calculator", rig.Desktop.FrontWindow()?.AppName);
        await rig.Run("undo");
        Assert.DoesNotContain(Asked(rig), a => a.Item2 == Fate.Undone);
    }

    [Fact]
    public async Task AWindowPutBackIsTakenBack()
    {
        var rig = Notes();
        await rig.Run("maximize this window");
        await rig.Run("undo that");
        Assert.Equal([("maximize this window", Fate.Undone), ("undo that", Fate.Worked)], Asked(rig));
    }

    [Fact]
    public async Task ACorrectionIsAboutTheLastRequestOnly()
    {
        var rig = Notes();
        await rig.Run("scroll down");
        await rig.Run("open Calculator");
        rig.Session.Correct();
        await rig.Run("open Paint");
        Assert.Equal([("scroll down", Fate.Worked), ("open Calculator", Fate.Corrected), ("open Paint", Fate.Worked)], Asked(rig));
        // Nothing to correct in taking something back.
        await rig.Run("undo");
        rig.Session.Correct();
        Assert.Single(Asked(rig), a => a.Item2 == Fate.Corrected);
    }

    [Fact]
    public async Task WithoutTheWordsTheStepsAreMarkedAndNothingSaidIsKept()
    {
        var rig = Notes(keepsWords: false);
        await rig.Run("type my secret plan");
        await rig.Run("undo that");
        await rig.Run("click Save");
        rig.Session.Correct();
        Assert.Equal([Fate.Corrected, Fate.Worked, Fate.Undone], rig.History.Read().Select(e => e.Fate));
        var file = File.ReadAllText(Path(rig));
        Assert.DoesNotContain("secret", file);
        Assert.DoesNotContain("undo that", file);
    }

    [Fact]
    public async Task ChangedTextIsNotKeptEither()
    {
        var rig = new Rig();
        rig.History.Add(new Step.Edit(new Element("document", "Text editor"), "old secret", "new secret"), "Notepad", null, true);
        await Task.CompletedTask;
        Assert.Equal("Change text in Text editor", Assert.Single(rig.History.Read()).Step);
        Assert.DoesNotContain("secret", File.ReadAllText(Path(rig)));
    }

    [Fact]
    public async Task NothingIsWrittenWhereNoHistoryIsWanted()
    {
        var rig = Notes();
        rig.Settings.KeepHistory = false;
        await rig.Run("type hello");
        await rig.Run("undo that");
        rig.Session.Correct();
        Assert.False(File.Exists(Path(rig)));
        // Cleared, it stays empty.
        rig.Settings.KeepHistory = true;
        await rig.Run("type hello");
        rig.History.Clear();
        await rig.Session.UndoAsync(default);
        Assert.False(File.Exists(Path(rig)));
    }

    [Fact]
    public void LinesFromBeforeThereWereMarksAreStillRead()
    {
        var rig = Notes();
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path(rig))!);
        var now = JsonSerializer.Serialize(DateTime.Now);
        File.WriteAllLines(Path(rig),
        [
            $$"""{"Time":{{now}},"App":"Windows","Step":"Open Notepad","Agent":null,"Ok":true,"Note":null,"Said":null}""",
            "half a li",
            $$"""{"Time":{{now}},"App":"","Step":"Request","Agent":null,"Ok":false,"Note":"I don't see it.","Said":"click it"}""",
        ]);
        rig.History.Mark(5, Fate.Undone);
        Assert.Equal([("click it", Fate.Failed)], Asked(rig));
        Assert.Equal(["Didn\u2019t work", "Worked"], rig.History.Read().Select(e => e.Result));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("youtube", true)]
    [InlineData("you chro", true)]
    [InlineData("tab YouTube", true)]
    [InlineData("undone", true)]
    [InlineData("claude", true)]
    [InlineData("firefox", false)]
    [InlineData("youtube worked", false)]
    public void ASearchLooksAtEverythingInALine(string search, bool finds) =>
        Assert.Equal(finds, new HistoryEntry(DateTime.Now, "Google Chrome", "Request", "Claude", true) { Said = "open YouTube in the first tab", Note = "Done.", Mark = Fate.Undone }.Has(search));

    [Theory]
    [InlineData("do that again")]
    [InlineData("do it again")]
    [InlineData("please do that again")]
    [InlineData("can you do that again?")]
    [InlineData("do that one more time")]
    [InlineData("run that again")]
    [InlineData("repeat that")]
    [InlineData("repeat the last command")]
    [InlineData("do the last one again")]
    [InlineData("try that again")]
    [InlineData("phir se karo")]
    [InlineData("\u092B\u093F\u0930 \u0938\u0947 \u0915\u0930\u094B")]
    public void ThisMeansTheWholeRequestBefore(string said) => Assert.Equal([new Command.Repeat(true)], Grammar.Parse(Hindi.InEnglish(said, Rig.Apps) ?? said));

    [Theory]
    [InlineData("again")]
    [InlineData("more")]
    [InlineData("a bit more")]
    [InlineData("keep going")]
    [InlineData("run this")]
    [InlineData("do it")]
    [InlineData("click try again")]
    [InlineData("play it again")]
    [InlineData("scroll down again")]
    public void AndThisDoesNot(string said) => Assert.False(Grammar.Parse(said) is [Command.Repeat { All: true }]);

    [Theory]
    [InlineData("more")]
    [InlineData("do it again")]
    public async Task AfterScrollingBothScrollOn(string said)
    {
        var rig = Notes();
        await rig.Run("scroll down");
        await rig.Run(said);
        Assert.Equal(["scroll down", "scroll down"], rig.Did);
    }

    [Theory]
    [InlineData("no, open Edge", "open Edge")]
    [InlineData("No. Open Edge", "Open Edge")]
    [InlineData("No open Edge", "open Edge")]
    [InlineData("no, the other one", "the other one")]
    [InlineData("no the second one", "the second one")]
    [InlineData("no, no, Edge", "Edge")]
    [InlineData("no wait, close it", "close it")]
    [InlineData("I meant Edge", "Edge")]
    [InlineData("no, I said open Edge", "open Edge")]
    [InlineData("that\u2019s wrong, open Edge", "open Edge")]
    [InlineData("not that one, the second", "the second")]
    [InlineData("open Edge instead", "open Edge")]
    [InlineData("what can I use instead?", null)]
    [InlineData("type call me instead", null)]
    [InlineData("no, type call me instead", "type call me instead")]
    [InlineData("\u0928\u0939\u0940\u0902 \u0915\u094D\u0930\u094B\u092E \u0916\u094B\u0932\u094B", "\u0915\u094D\u0930\u094B\u092E \u0916\u094B\u0932\u094B")]
    [InlineData("open Edge", null)]
    [InlineData("no", null)]
    [InlineData("no, thanks", null)]
    [InlineData("no, that\u2019s fine", null)]
    [InlineData("no more tabs", null)]
    [InlineData("open notes", null)]
    [InlineData("actually, what time is it?", null)]
    [InlineData("type no in the box", null)]
    [InlineData("search for butter instead of oil", null)]
    public void WhoCorrectsSaysSo(string said, string? meant) => Assert.Equal(meant, Corrections.Begins(said));
}
