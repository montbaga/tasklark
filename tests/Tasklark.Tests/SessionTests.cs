namespace Tasklark.Tests;

/// <summary>Whole requests on a made-up PC. The fake model fails the test when it is asked something the rules should settle.</summary>
public class SessionTests
{
    private static SimWindow Mail()
    {
        var w = new SimWindow("Outlook (new)", "olk.exe", "Inbox - Outlook");
        w.Add("button", "New mail", _ => { w.Items.Clear(); w.Add("edit", "To").Add("edit", "Subject").Add("document", "Message body").Add("button", "Send").Add("button", "Discard"); });
        w.Add("button", "Archive").Add("button", "Delete").Add("button", "Reply", _ => { w.Items.Clear(); w.Add("document", "Message body", with: e => e with { Focused = true }).Add("button", "Send"); });
        w.Add("list item", "Dana Whitfield, Invoice 2231", _ => w.Set("Dana Whitfield, Invoice 2231", e => e with { Selected = true }));
        w.Add("list item", "Sam Ortiz, Lunch on Tuesday?");
        return w;
    }

    /// <summary>The words that once made it scroll about in the editor and click a button there.</summary>
    [Fact]
    public async Task TenTabsAreTenTabs()
    {
        var editor = new SimWindow("Visual Studio Code", "Code.exe", "app.cs").Add("button", "Open Quick Access");
        var rig = new Rig(editor, new SimWindow("Google Chrome", "chrome.exe", "News - Google Chrome"));
        Assert.Equal(OutcomeKind.Done, (await rig.Run("open ten chrome tabs")).Kind);
        Assert.Equal(["open Google Chrome", "press Ctrl+T, 10 times"], rig.Did);

        // One that was just started has its first tab already.
        rig = new Rig(new SimWindow("Visual Studio Code", "Code.exe", "app.cs"));
        Assert.Equal(OutcomeKind.Done, (await rig.Run("open ten chrome tabs")).Kind);
        Assert.Equal(["open Google Chrome", "press Ctrl+T, 9 times"], rig.Did);
    }

    [Fact]
    public async Task WithHelpAtHandItNeitherGuessesNorSearchesAbout()
    {
        var editor = new SimWindow("Visual Studio Code", "Code.exe", "app.cs") { Partial = true }.Add("button", "Open Quick Access").Add("button", "Run");
        var rig = new Rig(editor);
        rig.Model.Picks["sort my photos by date"] = ("Open Quick Access", 0.4);
        rig.Session.HasHelp = () => true;
        var outcome = await rig.Run("sort my photos by date");
        Assert.True(outcome is { Kind: OutcomeKind.Failed, CanPassOn: true });
        Assert.Empty(rig.Did);
        Assert.Empty(rig.Person.Questions);
    }

    [Fact]
    public async Task WhatIsForbiddenIsNotPassedOn()
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Untitled").Add("button", "Save"));
        rig.Settings.BlockedApps.Add("Notepad");
        Assert.True(await rig.Run("click save") is { Kind: OutcomeKind.Failed, CanPassOn: false });
    }

    private static SimWindow Browser() => new SimWindow("Google Chrome", "chrome.exe", "Shop - Google Chrome")
        .Add("edit", "Address and search bar").Add("edit", "Search products", with: e => e with { InPage = true })
        .Add("link", "Returns policy", w => w.Add("text", "You can return it")).Add("button", "Buy now", with: e => e with { InPage = true });

    [Fact]
    public async Task AShortcutNeedsNoModel()
    {
        var rig = new Rig(Browser());
        Assert.Equal(OutcomeKind.Done, (await rig.Run("open a new tab")).Kind);
        Assert.Equal(["press Ctrl+T"], rig.Did);
        Assert.Empty(rig.Model.Asked);
    }

    [Fact]
    public async Task ACommandTheAppLacksIsDeclined()
    {
        var rig = new Rig(new SimWindow("Paint", "mspaint.exe", "Untitled - Paint"));
        var outcome = await rig.Run("reload");
        Assert.Equal(OutcomeKind.Failed, outcome.Kind);
        Assert.Contains("Paint", outcome.Message);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task AnExactNameIsClicked()
    {
        var rig = new Rig(Mail());
        await rig.Run("click the Archive button");
        Assert.Equal(["click Archive"], rig.Did);
        Assert.Equal(["allow Outlook (new)"], rig.Person.Questions);
    }

    [Fact]
    public async Task TheModelPicksWhatWordsDoNot()
    {
        var rig = new Rig(Mail());
        rig.Model.Picks["answer this message"] = ("Reply", 0.8);
        await rig.Run("answer this message");
        Assert.Equal("click Reply", rig.Did[0]);
    }

    [Fact]
    public async Task AnUnsurePickIsAskedAbout()
    {
        var rig = new Rig(Mail());
        rig.Model.Picks["deal with this message"] = ("Reply", 0.4);
        rig.Person.Confirms = false;
        var outcome = await rig.Run("deal with this message");
        Assert.Contains("Did you mean \u201CReply\u201D?", rig.Person.Questions);
        Assert.Equal(OutcomeKind.Declined, outcome.Kind);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task WhatIsNotThereIsSaidToBeMissing()
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Notes") { Partial = true }.Add("button", "Close"));
        rig.Desktop.IsAtTheEnd = true;
        rig.Model.Picks["click the purple elephant button"] = (null, 0.8);
        Assert.Contains("I don't see", (await rig.Run("click the purple elephant button")).Message);
        rig.Desktop.Steps.Clear();
        Assert.Equal("This is the end already.", (await rig.Run("scroll down")).Message);
    }

    [Fact]
    public async Task ANameThatIsNowhereIsNoReasonToClickSomethingElse()
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Notes").Add("button", "User avatar").Add("button", "Close"));
        rig.Model.Picks["click the purple elephant button"] = ("User avatar", 0.8);
        rig.Person.Confirms = false;
        await rig.Run("click the purple elephant button");
        Assert.Equal("Did you mean \u201CUser avatar\u201D?", rig.Person.Questions[^1]);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task WithoutQuestionsAGuessIsDoneUnlessItTakesSomethingAway()
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Notes").Add("button", "User avatar").Add("button", "Place order"));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Model.Picks["deal with my picture"] = ("User avatar", 0.4);
        rig.Model.Picks["deal with my profile"] = ("Place order", 0.4);
        await rig.Run("deal with my picture");
        var outcome = await rig.Run("deal with my profile");
        Assert.Empty(rig.Person.Questions);
        Assert.Equal(["click User avatar"], rig.Did);
        Assert.Equal(OutcomeKind.Failed, outcome.Kind);
        Assert.Contains("left it", outcome.Message);
    }

    [Fact]
    public async Task TheModelMayNotGuessAButtonThatTakesThingsAway()
    {
        var rig = new Rig(Mail());
        rig.Model.Picks["put this one away"] = ("Archive", 0.9);
        Assert.Equal(OutcomeKind.Failed, (await rig.Run("put this one away")).Kind);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task ARiskyStepWaitsForConfirm()
    {
        var rig = new Rig(Mail());
        rig.Person.Confirms = false;
        await rig.Run("click delete");
        Assert.Equal(["allow Outlook (new)", "Click \u201CDelete\u201D?"], rig.Person.Questions);
        Assert.Equal(Harm.Loss, Assert.Single(rig.Person.Harms));
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task OpeningAMailToDeleteItAsksOnlyOnce()
    {
        var rig = new Rig(Mail());
        await rig.Run("open the invoice and delete it");
        Assert.Equal(["click Dana Whitfield, Invoice 2231", "click Delete"], rig.Did);
        Assert.Equal(1, rig.Person.Questions.Count(q => q.StartsWith("Click", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AMailIsFilledInFieldByField()
    {
        var window = Mail();
        var rig = new Rig(window);
        var outcome = await rig.Run("draft an email to Priya about Budget saying See you at noon");
        Assert.Equal(OutcomeKind.Done, outcome.Kind);
        Assert.Equal(["click New mail", "type \"Priya\" into To", "type \"Budget\" into Subject", "type \"See you at noon\" into Message body"], rig.Did);
        Assert.DoesNotContain("click Send", rig.Did);
    }

    [Fact]
    public async Task TextGoesIntoTheFieldThatIsNamed()
    {
        var window = Browser();
        var rig = new Rig(window);
        await rig.Run("type red shoes into the search products box");
        Assert.Equal("red shoes", window.ValueOf("Search products"));
    }

    [Fact]
    public async Task ASearchIsTypedAndSent()
    {
        var rig = new Rig(Browser());
        await rig.Run("search for red shoes");
        Assert.Equal(["type \"red shoes\" into Search products", "press Enter"], rig.Did);
    }

    [Fact]
    public async Task ASwitchIsLeftAloneWhenItIsRight()
    {
        var window = new SimWindow("Settings", "SystemSettings.exe", "Settings").Add("button", "Night light", with: e => e with { On = true }).Add("button", "Dark mode", with: e => e with { On = false });
        var rig = new Rig(window);
        Assert.Equal("Night light is already on.", (await rig.Run("turn on night light")).Message);
        Assert.Empty(rig.Did);
        await rig.Run("turn on dark mode");
        Assert.Equal(["click Dark mode (was off)"], rig.Did);
    }

    [Fact]
    public async Task AModeIsPickedFromAListWhenThereIsNoSwitch()
    {
        // The page of Windows: closed, the list shows only the mode that is on.
        var window = new SimWindow("Settings", "SystemSettings.exe", "Settings").Add("text", "Choose your mode", row: 0, x: 300).Add("list item", "Light", row: 0)
            .Add("button", "Transparency effects", with: e => e with { On = true }).Add("combo box", "Accent color");
        window.Add("combo box", "Choose your mode", w => w.Add("list item", "Dark", row: 8).Add("list item", "Custom", row: 9), row: 0);
        var rig = new Rig(window);
        Assert.Equal("Light mode is already on.", (await rig.Run("turn off dark mode")).Message);
        Assert.Empty(rig.Did);
        Assert.Equal(OutcomeKind.Done, (await rig.Run("turn on dark mode")).Kind);
        Assert.Equal(["click Choose your mode", "click Dark"], rig.Did);
    }

    [Fact]
    public async Task DarkModeNeedsNoWindow()
    {
        // Notepad has a Settings button of its own.
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Untitled").Add("document", "Text editor").Add("button", "Settings"));
        Assert.Equal(OutcomeKind.Done, (await rig.Run("turn on dark mode")).Kind);
        Assert.Equal(["turn on dark mode"], rig.Did);
    }

    [Fact]
    public async Task TheCalculatorIsOpenedAndUsed()
    {
        var calculator = new SimWindow("Calculator", "CalculatorApp.exe", "Calculator").Add("text", "Display is 0", with: e => e with { Focused = true });
        var rig = new Rig(Mail(), calculator);
        var outcome = await rig.Run("open calculator and add 3 and 4");
        Assert.Equal(OutcomeKind.Done, outcome.Kind);
        Assert.Equal(["open Calculator", "press Escape", "type \"3+4=\""], rig.Did);
    }

    [Theory]
    [InlineData("hello from Tasklark", "", "hello kkkkkkkkkkkkk", true)]
    [InlineData("hello from Tasklark", "", "hello from Tasklark", false)]
    [InlineData("hello from Tasklark", "My list: ", "My list: Hello from Tasklark.", false)]
    [InlineData("teh first line", "", "The first line", false)]
    [InlineData("see you at noon", "Dear Ann, best, Tom", "Dear Ann, seeeeeeeeee best, Tom", true)]
    [InlineData("hello from Tasklark", "", "", false)]
    [InlineData("12", "", "99", false)]
    public void GarbledTextIsNoticed(string typed, string before, string now, bool isGarbled) => Assert.Equal(isGarbled, Typing.IsGarbled(typed, before, now));

    [Fact]
    public async Task TheCalculatorGoesOnFromItsResult()
    {
        var rig = new Rig(new SimWindow("Calculator", "CalculatorApp.exe", "Calculator").Add("text", "Display is 0", with: e => e with { Focused = true }).Add("button", "Plus"));
        Assert.Equal(OutcomeKind.Done, (await rig.Run("add 15, 27 and 8, then multiply that by 2")).Kind);
        Assert.Equal(["press Escape", "type \"15+27+8=\"", "type \"*2=\""], rig.Did);
    }

    [Fact]
    public async Task TwinsAreToldApartByTheirRow()
    {
        var window = new SimWindow("Google Chrome", "chrome.exe", "Basket");
        window.Add("text", "Blue mug", row: 1).Add("button", "Edit", row: 1, x: 300).Add("text", "Green teapot", row: 2).Add("button", "Edit", row: 2, x: 300, with: e => e with { RuntimeId = "second" });
        var rig = new Rig(window);
        Assert.Equal(OutcomeKind.Asked, (await rig.Run("click edit")).Kind);
        Assert.Empty(rig.Did);
        await rig.Run("click edit for the green teapot");
        Assert.Equal("second", Assert.IsType<Step.Click>(Assert.Single(rig.Desktop.Steps)).Element.RuntimeId);
    }

    [Fact]
    public async Task ATargetThatIsGoneIsNotClicked()
    {
        var window = Mail();
        var rig = new Rig(window);
        var readings = 0;
        rig.Desktop.BeforeRead = () => { if (++readings == 2) window.Items.RemoveAll(i => i.Label == "Archive"); };
        var outcome = await rig.Run("click archive");
        Assert.Equal(OutcomeKind.Failed, outcome.Kind);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task TheWindowIsReadOnlyAsOftenAsNeeded()
    {
        var rig = new Rig(Mail());
        rig.Settings.Allow(rig.Desktop.Front!.Info);
        await rig.Run("click archive");
        Assert.Equal(2, rig.Desktop.Readings);

        rig.Session.ReadAhead();
        while (rig.Desktop.Readings < 3) await Task.Delay(5);
        await rig.Run("click archive");
        Assert.Equal(4, rig.Desktop.Readings);
        Assert.Equal(["click Archive", "click Archive"], rig.Did);
    }

    [Fact]
    public async Task AClickThatChangesNothingIsNotCalledDone()
    {
        var rig = new Rig(Mail());
        Assert.Contains("nothing in the window changed", (await rig.Run("click archive")).Message);
    }

    [Fact]
    public async Task TextOnThePictureIsTheLastResortAndAsks()
    {
        var window = new SimWindow("Odd App", "odd.exe", "Odd").Add("button", "Menu");
        var rig = new Rig(window);
        rig.Model.Picks["click Start game"] = (null, 0.9);
        rig.Desktop.Picture.Add(new TextLine("Start game", new Box(100, 100, 80, 20)));
        await rig.Run("click Start game");
        Assert.IsType<Step.ClickPoint>(Assert.Single(rig.Desktop.Steps));
        Assert.Equal(Harm.Unknown, Assert.Single(rig.Person.Harms));
    }

    [Fact]
    public async Task AQuestionIsAnsweredAndNothingIsTouched()
    {
        var rig = new Rig(Mail());
        rig.Model.Replies["who wrote about lunch"] = "Sam Ortiz.";
        var outcome = await rig.Run("who wrote about lunch");
        Assert.Equal((OutcomeKind.Answered, "Sam Ortiz."), (outcome.Kind, outcome.Message));
        Assert.Empty(rig.Did);
        Assert.Empty(rig.Person.Questions);
    }

    [Fact]
    public async Task WithoutAModelTheRulesStillWork()
    {
        var rig = new Rig(Mail()) { Model = { IsMissing = true } };
        Assert.Equal(OutcomeKind.Done, (await rig.Run("open notepad")).Kind);
        Assert.Equal((OutcomeKind.Failed, "no model"), ((await rig.Run("do something clever with it")) is var o ? (o.Kind, o.Message) : default));
    }

    [Fact]
    public async Task AllowingOnceHoldsForOneRequest()
    {
        var rig = new Rig(Browser());
        await rig.Run("scroll down and reload");
        Assert.Single(rig.Person.Questions);
        await rig.Run("scroll down");
        Assert.Equal(2, rig.Person.Questions.Count);
        rig.Person.App = AppAnswer.Always;
        await rig.Run("scroll down");
        await rig.Run("scroll down");
        Assert.Equal(3, rig.Person.Questions.Count);
        Assert.Contains("chrome", Settings.Load(null!).AllowedApps.Concat(rig.Settings.AllowedApps));
    }

    [Theory]
    [InlineData(ActingPolicy.ShowOnly, 0, OutcomeKind.Shown)]
    [InlineData(ActingPolicy.AllApps, 1, OutcomeKind.Done)]
    public async Task Policies(ActingPolicy policy, int steps, OutcomeKind kind)
    {
        var rig = new Rig(Browser());
        rig.Settings.Policy = policy;
        Assert.Equal(kind, (await rig.Run("reload")).Kind);
        Assert.Equal(steps, rig.Did.Count);
        Assert.Empty(rig.Person.Questions);
    }

    [Fact]
    public async Task RiskyStepsAreConfirmedWhenAllAppsAreAllowed()
    {
        var rig = new Rig(Browser());
        rig.Settings.Policy = ActingPolicy.AllApps;
        await rig.Run("click buy now");
        Assert.Equal(["Click \u201CBuy now\u201D?"], rig.Person.Questions);
    }

    [Fact]
    public async Task SomeThingsAreNeverDone()
    {
        var elevated = new SimWindow("Registry Editor", "regedit.exe", "Registry Editor").Add("button", "Find");
        elevated.Info = elevated.Info with { IsElevated = true };
        Assert.Contains("administrator", (await new Rig(elevated).Run("click find")).Message);

        var prompt = new Rig(Mail());
        prompt.Desktop.SystemPrompt = true;
        Assert.Contains("wants an answer from you", (await prompt.Run("click archive")).Message);

        var blocked = new Rig(Mail());
        blocked.Settings.BlockedApps.Add("outlook (new)");
        Assert.Contains("leave", (await blocked.Run("click archive")).Message);

        var login = new Rig(new SimWindow("Google Chrome", "chrome.exe", "Sign in").Add("edit", "Password", with: e => e with { IsPassword = true, InPage = true }));
        Assert.Contains("secret", (await login.Run("type hunter2 into the password field")).Message);

        foreach (var rig in new[] { prompt, blocked, login }) Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task APauseHoldsTheNextStep()
    {
        var rig = new Rig(Browser());
        rig.Settings.Policy = ActingPolicy.AllApps;
        rig.Session.Happened += e => { if (e is SessionEvent.StepDone && rig.Did.Count == 1) rig.Session.Pause(); };
        var run = rig.Run("scroll down and reload");
        await Task.Delay(200);
        Assert.False(run.IsCompleted);
        Assert.Single(rig.Did);
        rig.Session.Resume();
        await run;
        Assert.Equal(2, rig.Did.Count);
    }

    [Fact]
    public async Task StopEndsAPausedRequest()
    {
        var rig = new Rig(Browser());
        rig.Settings.Policy = ActingPolicy.AllApps;
        using var stop = new CancellationTokenSource();
        rig.Session.Happened += e => { if (e is SessionEvent.StepDone) { rig.Session.Pause(); stop.CancelAfter(50); } };
        Assert.Equal(OutcomeKind.Stopped, (await rig.Session.RunAsync("scroll down and reload", stop.Token)).Kind);
        Assert.Single(rig.Did);
        Assert.False(rig.Session.IsPaused);
    }

    [Fact]
    public async Task AListIsScrolledUntilTheRowIsThere()
    {
        var window = new SimWindow("File Explorer", "explorer.exe", "Documents") { Partial = true };
        window.Add("list item", "Alpha.docx");
        window.OnScroll = (w, _) => { w.Items.Clear(); w.Add("list item", "Zebra.docx"); w.Partial = false; };
        var rig = new Rig(window);
        rig.Model.Picks["open zebra"] = (null, 0.9);
        await rig.Run("open zebra");
        Assert.Equal(["scroll down", "click Zebra.docx"], rig.Did);
    }

    [Fact]
    public async Task TheHistoryKeepsTheRequestOnlyWhereThatIsWanted()
    {
        var rig = new Rig(new SimWindow("Mail", "mail.exe", "Inbox").Add("button", "Archive"));
        await rig.Run("click Archive");
        Assert.All(rig.History.Read(), e => Assert.Null(e.Said));
        rig.Settings.KeepRequests = true;
        await rig.Run("click Archive"); await rig.Run("click the red button");
        var said = rig.History.Read().Where(e => e.Said is not null).ToList();
        // The newest goes first.
        Assert.Equal(["click the red button", "click Archive"], said.Select(e => e.Said));
        Assert.Equal([false, true], said.Select(e => e.Ok));
        rig.Settings.KeepHistory = false;
        await rig.Run("click Archive");
        Assert.Equal(2, rig.History.Read().Count(e => e.Said is not null));
    }

    [Fact]
    public async Task HistoryKeepsStepsButNotTypedText()
    {
        var rig = new Rig(Browser());
        await rig.Run("type my secret plan into the search products box");
        var entry = Assert.Single(rig.History.Read());
        Assert.Equal("Type 14 characters in Search products", entry.Step);
        rig.History.Clear();
        Assert.Empty(rig.History.Read());
    }

    [Fact]
    public async Task TypingCanBeTakenBack()
    {
        var rig = new Rig(Browser());
        await rig.Run("type hello into the search products box");
        Assert.True(rig.Session.CanUndo);
        Assert.True(await rig.Session.UndoAsync(default));
        Assert.Equal("press Ctrl+Z", rig.Did[^1]);
        Assert.False(rig.Session.CanUndo);
    }

    [Fact]
    public void WhatThePageSaysStandsBeforeTheBookmarks()
    {
        var screen = new ScreenState(new WindowInfo(1, 1, "Bus times", "chrome.exe", "Google Chrome"),
            [new("tab", "Bus times"), new("tab", "Cake shop"), new("button", "School diary"), new("text", "Line 7 leaves at 12:30.") { InPage = true }]);
        var text = Prompts.AnswerInstructions(screen);
        Assert.True(text.IndexOf("Line 7", StringComparison.Ordinal) < text.IndexOf("School diary", StringComparison.Ordinal));
        Assert.Contains("Open tabs: Bus times; Cake shop", text);
    }
}
