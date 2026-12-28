namespace Tasklark.Tests;

/// <summary>Apps that don't tell Windows what they show, and chats that are opened by a name.</summary>
public sealed class InSightTests
{
    private static TextLine Line(string text, int x, int y) => new(text, new Box(x, y, 80, 20));

    /// <summary>A chat app of which only the words on its picture are known.</summary>
    private static Rig Painted(params TextLine[] lines)
    {
        var rig = new Rig(new SimWindow("Chatter", "chatter.exe", "Chatter").Add("button", "Close"));
        rig.Session.HasHelp = () => true;
        rig.Desktop.Picture.AddRange(lines);
        // The small model finds nothing that fits among the few names.
        foreach (var asked in (string[])["open memes", "switch to the memes channel", "go to the news channel", "open the Lounge voice channel", "click Study Group", "click Join", "open the birthday channel"]) rig.Model.Picks[asked] = (null, 0.9);
        return rig;
    }

    private static readonly TextLine[] Server =
    [
        Line("Study Group", 90, 10), Line("# general", 100, 60), Line("# memes", 100, 90), Line("O news 3", 100, 120), Line("Lounge", 100, 150),
        Line("alexmatei MBE", 100, 200), Line("ALEX323jh RoE", 100, 230), Line("Maria", 100, 260),
        Line("memes", 400, 10), Line("Maria Today at 14:05", 400, 60), Line("did you see the memes from yesterday", 400, 80), Line("Maria", 400, 120),
    ];

    [Theory]
    [InlineData("open memes", 140, 100)]
    [InlineData("switch to the memes channel", 140, 100)]
    [InlineData("go to the news channel", 140, 130)]
    [InlineData("join the Lounge voice channel", 140, 160)]
    [InlineData("click Study Group", 130, 20)]
    [InlineData("message Maria", 140, 270)]
    [InlineData("message alexmatei", 140, 210)]
    [InlineData("open my chat with Maria", 140, 270)]
    public async Task WordsInPlainSightAreClicked(string request, int x, int y)
    {
        var rig = Painted(Server);
        var outcome = await rig.Run(request);
        Assert.True(outcome.Kind == OutcomeKind.Done, outcome.Message);
        var click = Assert.IsType<Step.ClickPoint>(Assert.Single(rig.Desktop.Steps));
        Assert.Equal((x, y), (click.X, click.Y));
    }

    [Fact]
    public async Task AGuessWithoutAWordOfItDoesNotGoBeforeWhatIsWritten()
    {
        var rig = Painted(Server);
        rig.Model.Picks["open memes"] = ("Close", 0.99);
        await rig.Run("open memes");
        Assert.IsType<Step.ClickPoint>(Assert.Single(rig.Desktop.Steps));
    }

    [Fact]
    public async Task ThePictureIsReadWithoutAModelToo()
    {
        var rig = Painted(Server);
        rig.Model.IsMissing = true;
        Assert.Equal(OutcomeKind.Done, (await rig.Run("open memes")).Kind);
        Assert.True((await rig.Run("open the birthday channel")).CanPassOn);
    }

    [Fact]
    public async Task SeveralPeopleAreShownAndNoneIsOpened()
    {
        var rig = Painted(Server);
        var outcome = await rig.Run("message Alex");
        Assert.Equal(OutcomeKind.Shown, outcome.Kind);
        Assert.Contains("alexmatei", outcome.Message);
        Assert.Contains("ALEX323jh", outcome.Message);
        Assert.DoesNotContain(rig.Desktop.Steps, s => s is Step.ClickPoint or Step.Click);
    }

    [Fact]
    public async Task AButtonInEveryRowIsNoneOfThem()
    {
        var rig = Painted(Line("Join", 500, 100), Line("Join", 500, 140), Line("Join", 500, 180));
        Assert.True((await rig.Run("click Join")).CanPassOn);
        Assert.Empty(rig.Desktop.Steps);
    }

    [Theory]
    [InlineData("message Peter")]
    [InlineData("open the birthday channel")]
    public async Task WhatIsNowhereGoesOnToTheAi(string request)
    {
        var rig = Painted(Server);
        Assert.True((await rig.Run(request)).CanPassOn);
        Assert.False(BigWork.IsScrap(request));
        Assert.Empty(rig.Desktop.Steps);
    }

    [Theory]
    [InlineData("message Alex", "Alex")]
    [InlineData("text my Alex Smith", "Alex Smith")]
    [InlineData("message Maria on Discord", "Maria")]
    [InlineData("open the chat with Study Group", "Study Group")]
    [InlineData("text size", null)]
    [InlineData("message her", null)]
    [InlineData("send a message", null)]
    [InlineData("open the message from Sam", null)]
    public void WhoseChat(string said, string? who) => Assert.Equal(who, Job.Read(said).Chat);

    [Theory]
    [InlineData("search for Maria in the direct messages", "Maria")]
    [InlineData("look for the tracking number in my chats", "the tracking number")]
    [InlineData("search for rice in a pan", "rice in a pan")]
    public void WhereItIsLookedForIsNotTyped(string said, string words) => Assert.Equal(words, Job.Read(said).Words);

    /// <summary>As the real Discord names its things.</summary>
    [Theory]
    [InlineData("open news", "unread, news (text channel)")]
    [InlineData("go to news", "unread, news (text channel)")]
    [InlineData("switch to the news channel", "unread, news (text channel)")]
    [InlineData("open memes", "memes (text channel)")]
    [InlineData("open general", "general (text channel)")]
    [InlineData("go to the general channel", "general (text channel)")]
    [InlineData("join the General voice channel", "General (voice channel)")]
    [InlineData("message Maria", "2 mentions, Maria (direct message)")]
    public async Task AChannelInFrontGoesBeforeAnApp(string request, string label)
    {
        var rig = new Rig(new SimWindow("Discord", "Discord.exe", "#memes | Test - Discord")
            .Add("button", "memes (text channel)", with: e => e with { InPage = true }, x: 300)
            .Add("link", "general (text channel)", with: e => e with { InPage = true }).Add("link", "memes (text channel)", with: e => e with { InPage = true })
            .Add("link", "unread, news (text channel)", with: e => e with { InPage = true }).Add("button", "General (voice channel)", with: e => e with { InPage = true })
            .Add("link", "2 mentions, Maria (direct message)", with: e => e with { InPage = true }));
        var apps = new AppIndex([new AppRef("News", "news"), new AppRef("Discord", "discord")], null);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await new Session(rig.Desktop, rig.Model, () => apps, Keymap.Default, rig.Settings, rig.Person, rig.History).RunAsync(request, CancellationToken.None);
        Assert.Equal(label, Assert.IsType<Step.Click>(Assert.Single(rig.Desktop.Steps)).Element.Label);
    }

    [Fact]
    public async Task TheListComesBeforeWhatWasWritten()
    {
        var window = new SimWindow("Chatter", "chatter.exe", "Chatter")
            .Add("list item", "Maria, hello all", x: 500).Add("link", "Maria (direct message)", x: 80).Add("button", "Call Maria", x: 700);
        var rig = new Rig(window);
        await rig.Run("message Maria");
        Assert.Equal("Maria (direct message)", Assert.IsType<Step.Click>(Assert.Single(rig.Desktop.Steps)).Element.Label);
    }
}
