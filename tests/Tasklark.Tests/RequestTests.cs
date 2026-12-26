using Tasklark.Voice;

namespace Tasklark.Tests;

/// <summary>What people ask for in their own words, on made-up windows: which thing is meant, and by what way it is done.</summary>
public class RequestTests
{
    private static Func<Element, Element> At(int x, int y) => e => e with { Bounds = new Box(x, y, 200, 24) };

    private static SimWindow Shop() => new SimWindow("Google Chrome", "chrome.exe", "Mugs - Google Chrome")
        .Add("link", "Blue mug", row: 1).Add("button", "Add to basket", row: 1, x: 300, with: e => e with { RuntimeId = "blue" })
        .Add("link", "Green teapot", row: 2).Add("button", "Add to basket", row: 2, x: 300, with: e => e with { RuntimeId = "green" })
        .Add("link", "White plate", row: 3).Add("button", "Add to basket", row: 3, x: 300, with: e => e with { RuntimeId = "white" });

    private static async Task Does(Rig rig, string request, params string[] steps)
    {
        var outcome = await rig.Run(request);
        Assert.True(steps.SequenceEqual(rig.Did), $"{request}: {string.Join(", ", rig.Did)} | {outcome.Kind}: {outcome.Message} | {string.Join(" / ", rig.Person.Questions)} | model: {string.Join(" / ", rig.Model.Asked)}");
    }

    private static string Clicked(Rig rig) => Assert.IsType<Step.Click>(Assert.Single(rig.Desktop.Steps)).Element.RuntimeId;

    [Theory]
    [InlineData("add the green teapot to the basket", "green")]
    [InlineData("add the white plate to my basket", "white")]
    public async Task TheButtonBesideTheThingIsMeant(string request, string id)
    {
        var rig = new Rig(Shop());
        await rig.Run(request);
        Assert.Equal(id, Clicked(rig));
    }

    [Theory]
    [InlineData("open the second result", "click Second page")]
    [InlineData("open the last result", "click Third page")]
    public async Task ResultsAreCounted(string request, string done)
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "lark - Google Search").Add("link", "First page", with: e => e with { InPage = true }).Add("link", "Second page", with: e => e with { InPage = true }).Add("link", "Third page", with: e => e with { InPage = true }));
        await Does(rig, request, [done]);
    }

    [Fact]
    public async Task ACommandOnlyTheMenusHaveIsFoundThere()
    {
        var rig = new Rig(new SimWindow("Paint", "mspaint.exe", "Untitled - Paint").Add("document", "Canvas"));
        rig.Desktop.MenuBar.AddRange([new(["Image", "Flip horizontally"], 11, true), new(["Image", "Invert colors"], 12, true), new(["File", "Exit"], 13, true)]);
        await rig.Run("invert colors");
        var step = Assert.Single(rig.Desktop.Steps);
        Assert.Contains("Invert colors", step.Done);
    }

    [Fact]
    public async Task ThisIsWhatIsUnderTheMouse()
    {
        var rig = new Rig(new SimWindow("Paint", "mspaint.exe", "Untitled - Paint").Add("button", "Brushes", with: At(0, 0)).Add("button", "Eraser", with: At(300, 0)));
        rig.Desktop.Mouse = (320, 10);
        await Does(rig, "click this", ["click Eraser"]);
    }

    [Fact]
    public async Task AThingInAnotherWindowIsFoundThere()
    {
        var player = new SimWindow("Spotify", "Spotify.exe", "Spotify").Add("button", "Pause");
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("document", "Text editor"), player);
        await Does(rig, "pause spotify", ["open Spotify", "click Pause"]);
    }

    [Fact]
    public async Task ALongListIsReadOnThroughItsButton()
    {
        var window = new SimWindow("Microsoft Edge", "msedge.exe", "Orders - Microsoft Edge").Add("link", "Order 1001", with: e => e with { InPage = true });
        window.Add("button", "Load more", w => w.Add("link", "Order 2002", with: e => e with { InPage = true }), e => e with { InPage = true });
        var rig = new Rig(window);
        rig.Model.Picks["open order 2002"] = (null, 0.9);
        await Does(rig, "open order 2002", ["click Load more", "click Order 2002"]);
    }

    [Fact]
    public async Task SeveralFieldsAreFilledInFromOneSentence()
    {
        var window = new SimWindow("Google Chrome", "chrome.exe", "Sign up").Add("edit", "First name", with: e => e with { InPage = true }).Add("edit", "City", with: e => e with { InPage = true });
        var rig = new Rig(window);
        await rig.Run("set first name to Dana and city to Riga");
        Assert.Equal(("Dana", "Riga"), (window.ValueOf("First name"), window.ValueOf("City")));
    }

    [Fact]
    public async Task ANameThatWasHeardAlmostRightIsFound()
    {
        var rig = new Rig(new SimWindow("Paint", "mspaint.exe", "Untitled - Paint").Add("button", "Brushes").Add("button", "Layers"));
        rig.Model.Picks["click brushez"] = (null, 0.9);
        await Does(rig, "click brushez", ["click Brushes"]);
    }

    [Fact]
    public async Task AMailIsPassedOn()
    {
        var mail = new SimWindow("Outlook (new)", "olk.exe", "Inbox - Outlook").Add("button", "Reply");
        mail.Add("button", "Forward", w => { w.Items.Clear(); w.Add("edit", "To").Add("document", "Message body").Add("button", "Send"); });
        var rig = new Rig(mail);
        await Does(rig, "forward this to Priya", ["click Forward", "type \"Priya\" into To"]);
    }

    [Theory]
    [InlineData("press reply, no, press forward", "click Forward")]
    [InlineData("click archive, I mean delete", "click Delete")]
    public async Task ACorrectionReplacesWhatWasSaid(string request, string done)
    {
        var rig = new Rig(new SimWindow("Outlook (new)", "olk.exe", "Inbox - Outlook").Add("button", "Reply").Add("button", "Forward").Add("button", "Archive").Add("button", "Delete"));
        await Does(rig, request, [done]);
    }

    [Fact]
    public async Task ANumberIsNeverHeardAlmostRight()
    {
        var rig = new Rig(new SimWindow("File Explorer", "explorer.exe", "Places").Add("list item", "Place 10").Add("list item", "Place 20"));
        rig.Desktop.Picture.Add(new TextLine("Place 10", new Box(10, 0, 80, 20)));
        rig.Model.Picks["choose place 40"] = (null, 0.9);
        Assert.Contains("don't see", (await rig.Run("choose place 40")).Message);
        Assert.Empty(rig.Did);
    }

    [Theory]
    [InlineData("show me seven, eight and equals", 3)]
    [InlineData("where are seven and eight", 2)]
    public async Task SeveralThingsAreShownAndNoneIsPressed(string request, int marks)
    {
        var rig = new Rig(new SimWindow("Calculator", "CalculatorApp.exe", "Calculator").Add("button", "Seven").Add("button", "Eight").Add("button", "Equals"));
        var shown = new List<Step.Point>();
        rig.Session.Happened += e => { if (e is SessionEvent.Proposed { Step: Step.Point point }) shown.Add(point); };
        Assert.Equal(OutcomeKind.Shown, (await rig.Run(request)).Kind);
        Assert.Equal(marks - 1, Assert.Single(shown).Others.Count);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task ATabIsNoApp()
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "News - Google Chrome").Add("tab", "Spotify - Web Player").Add("tab", "News"));
        await Does(rig, "open the Spotify tab", "click Spotify - Web Player");
    }

    [Fact]
    public async Task UndoPutsAWindowBack()
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("document", "Text editor"));
        await rig.Run("make it full screen");
        await Does(rig, "You made it full screen, can you please undo that?", "maximize the window", "put the window back");
        await Does(rig, "undo that", "maximize the window", "put the window back", "press Ctrl+Z");
    }

    [Theory]
    [InlineData("scroll down", true)]
    [InlineData("yes", true)]
    [InlineData("stop", true)]
    [InlineData("open calculator", true)]
    [InlineData("hey tasky, go back", true)]
    // What the recognizer makes of an English "stop" in a noisy room.
    [InlineData("Стоп.", true)]
    // Visual Studio 2022 or Visual Studio Code? And what is typed or looked for may go on.
    [InlineData("open visual studio", false)]
    [InlineData("type hello", false)]
    [InlineData("search for", false)]
    public void ASentenceEndsWhenItIsWhole(string text, bool whole) => Assert.Equal(whole, SpeechGate.IsWhole(text, Rig.Apps, new WakeName(null)));

    [Theory]
    [InlineData("scroll down", 0.2f)]
    [InlineData("click the second result", 0.6f)]
    [InlineData("how big is this file", 0.7f)]
    [InlineData("click the", 1f)]
    [InlineData("open settings and", 1f)]
    [InlineData("type see you", 1f)]
    [InlineData("reply to this email", 1f)]
    // A big job is told in more than one breath.
    [InlineData("Hey Tasky, big job.", 1.6f)]
    [InlineData("Hey Tasky, big job, find three hotels in Rome", 1.6f)]
    public void AnUnfinishedSentenceIsWaitedFor(string text, float quiet) => Assert.Equal(quiet, SpeechGate.QuietAfter(text, Rig.Apps, new WakeName(null)));

    [Theory]
    [InlineData("and then open Notepad.", "open Notepad")]
    [InlineData("Then scroll down", "scroll down")]
    [InlineData("and he said no", null)]
    [InlineData("open Notepad", null)]
    [InlineData("and", null)]
    public void ASentenceMayGoOnAfterABreath(string text, string? more) => Assert.Equal(more, SpeechGate.GoesOn(text));
}
