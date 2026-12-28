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
        Line("#", 60, 60), Line("+", 60, 90), Line("Study Group", 90, 10), Line("# general", 100, 60), Line("# memes", 100, 90), Line("O news 3", 100, 120), Line("Lounge", 100, 150),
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
    public async Task AChannelThatIsNotThereIsNotGuessed()
    {
        var rig = new Rig(new SimWindow("Chatter", "chatter.exe", "Chatter").Add("button", "Threads", with: e => e with { InPage = true }).Add("link", "news", with: e => e with { InPage = true }));
        rig.Session.HasHelp = () => true;
        rig.Model.Picks["open the birthday channel"] = ("Threads", 0.97);
        Assert.True((await rig.Run("open the birthday channel")).CanPassOn);
        Assert.Empty(rig.Desktop.Steps);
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

    /// <summary>As Slack has it: a row with the bare name, and buttons about the channel that is open.</summary>
    [Theory]
    [InlineData("go to the project news channel")]
    [InlineData("open the channel project news")]
    [InlineData("open project news")]
    public async Task TheRowGoesBeforeTheButtonsAboutIt(string request)
    {
        var rig = new Rig(new SimWindow("Slack", "slack.exe", "project-news (Channel) - Slack")
            .Add("button", "Channel details for #project-news", with: e => e with { InPage = true }, x: 500).Add("button", "Star channel", with: e => e with { InPage = true }, x: 480)
            .Add("link", "project-news", with: e => e with { InPage = true }).Add("tree item", "Channels", with: e => e with { InPage = true }).Add("edit", "Message to project-news", with: e => e with { InPage = true }, x: 500));
        await rig.Run(request);
        Assert.Equal("project-news", Assert.IsType<Step.Click>(Assert.Single(rig.Desktop.Steps)).Element.Label);
    }

    [Fact]
    public void ARowWithoutANameIsCalledByTheTextInIt()
    {
        // As in Slack: a row, in it something to press of the same size, and in that the name.
        Element Row(string role, int y, int height = 28) => new(role, "?") { Bounds = new Box(130, y, 220, height) };
        Element Said(string text, int y) => new("text", text) { Bounds = new Box(160, y + 4, 60, 18) };
        var rows = Rows.Named(
            [(3, Row("tree item", 100), false), (3, Row("button", 100), true), (4, Row("list item", 140), false), (5, Row("button", 180), true), (6, Row("button", 220, 400), true), (7, Row("button", 260), true)],
            [Said("news", 100), Said("Maria Lopez", 140), Said("big card", 300), Said("Threads", 260)],
            [new("tree item", "Threads") { Bounds = new Box(125, 258, 240, 32) }]).ToList();
        Assert.Equal([("link", "news"), ("list item", "Maria Lopez")], rows.Select(r => (r.Row.Role, r.Row.Label)));
        Assert.Equal([3, 4], rows.Select(r => r.At));
    }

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

    /// <summary>The real Friends page: the own account at the bottom is called just what was said, the friend a little more.</summary>
    [Theory]
    [InlineData("message Monty")]
    [InlineData("message Monty Fitness")]
    public async Task NobodyWritesToThemselves(string request)
    {
        Func<Element, Element> At(int x, int y, int width, int height) => e => e with { InPage = true, Bounds = new Box(x, y, width, height) };
        var rig = new Rig(new SimWindow("Discord", "Discord.exe", "Friends - Discord")
            .Add("list item", "Monty Fitness Wave to Monty Fitness", with: At(121, 460, 429, 66)).Add("link", "Monty Fitness, Wave", with: At(121, 461, 429, 64))
            .Add("link", "Monty Fitness (direct message), Online", with: At(121, 461, 300, 64)).Add("link", "Monty, Online", with: At(23, 921, 277, 64))
            .Add("button", "Mute", with: At(310, 930, 45, 45)).Add("button", "User Settings", with: At(410, 930, 45, 45)));
        await rig.Run(request);
        Assert.Equal("Monty Fitness (direct message), Online", Assert.IsType<Step.Click>(Assert.Single(rig.Desktop.Steps)).Element.Label);
    }

    /// <summary>Another app is in front, and the chat app shows a server: it goes there, to the direct messages, and to the chat.</summary>
    [Theory]
    [InlineData("message Monty")]
    [InlineData("message Monty on Discord")]
    public async Task ItGoesToWhereTheChatsAre(string request)
    {
        Func<Element, Element> inPage = e => e with { InPage = true };
        var discord = new SimWindow("Discord", "Discord.exe", "#memes | Test - Discord");
        Func<Element, Element> icon = e => e with { InPage = true, Bounds = new Box(35, 60, 60, 60) };
        // Among the members of the server is somebody of that name too: the person at the PC.
        discord.Add("link", "Direct Messages", w => { w.Items.Clear(); w.Add("link", "Monty Fitness (direct message)", with: inPage); }, icon)
            .Add("link", "memes (text channel)", with: inPage).Add("button", "Monty, Online", with: inPage);
        var editor = new SimWindow("Visual Studio Code", "Code.exe", "monty.md - Visual Studio Code").Add("tab", "monty.md", with: inPage).Add("button", "Add", with: inPage);
        var rig = new Rig(editor, discord);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(request);
        Assert.Equal(["Direct Messages", "Monty Fitness (direct message)"], rig.Desktop.Steps.OfType<Step.Click>().Select(c => c.Element.Label));
        Assert.DoesNotContain(rig.Desktop.Steps, s => s is Step.Scroll);
    }

    [Fact]
    public async Task TheHeadingOverTheChatsIsLeftAlone()
    {
        var slack = new SimWindow("Slack", "slack.exe", "general - Slack")
            .Add("tree item", "Direct messages", with: e => e with { InPage = true, Bounds = new Box(100, 300, 240, 28) }).Add("link", "general (channel)", with: e => e with { InPage = true });
        var rig = new Rig(slack);
        await rig.Run("message Monty");
        Assert.DoesNotContain(rig.Desktop.Steps, s => s is Step.Click);
    }

    /// <summary>Slack is open, Discord is behind it; in Slack there are only messages by somebody of that name.</summary>
    [Fact]
    public async Task WhatSomebodyWroteIsNoChatWithThem()
    {
        Func<Element, Element> inPage = e => e with { InPage = true };
        var editor = new SimWindow("Visual Studio Code", "Code.exe", "notes - Visual Studio Code").Add("tab", "notes", with: inPage);
        var slack = new SimWindow("Slack", "slack.exe", "general - Slack").Add("list item", "Monty Example: all done. 4:36 PM.", with: e => e with { InPage = true, Bounds = new Box(400, 600, 700, 80) })
            .Add("button", "Monty Example", with: e => e with { InPage = true, Bounds = new Box(480, 605, 139, 35) }).Add("link", "Monty Example, you", with: inPage);
        var discord = new SimWindow("Discord", "Discord.exe", "Friends - Discord").Add("link", "Monty Fitness (direct message)", with: inPage);
        var rig = new Rig(editor, slack, discord);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run("message Monty");
        Assert.Equal(["Monty Fitness (direct message)"], rig.Desktop.Steps.OfType<Step.Click>().Select(c => c.Element.Label));
        // The next time it goes straight there.
        rig.Desktop.Steps.Clear();
        rig.Desktop.Front = editor;
        await rig.Run("message Monty");
        Assert.Equal("Discord", Assert.Single(rig.Desktop.Steps.OfType<Step.OpenApp>()).App.Name);
    }

    [Fact]
    public void AnIconIsCalledByTheTextHiddenInIt()
    {
        // As in Discord: two things of the same size in each other, and the name in a text without a place.
        Element Icon(int y) => new("button", "?") { Bounds = new Box(35, y, 60, 60) };
        var rows = Rows.Named([(0, Icon(60), true), (0, Icon(60), true), (0, Icon(145), true), (0, Icon(230), true)], [], [],
            r => r.Bounds.Y switch { 60 => ["Direct Messages"], 145 => ["Our Server", "Our Server"], _ => [] }).ToList();
        Assert.Equal(["Direct Messages", "Our Server"], rows.Select(r => r.Row.Label));
    }

    /// <summary>A cough or a breath is written down as next to nothing, and must not break the listening.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(".")]
    [InlineData("...")]
    [InlineData("Um.")]
    [InlineData("Uh, um.")]
    [InlineData("Okay.")]
    [InlineData("And")]
    [InlineData("And then")]
    [InlineData("Please.")]
    [InlineData("Can you")]
    [InlineData("Hey Taski.")]
    [InlineData("Hey Taski, um.")]
    [InlineData("Hey Taski, message")]
    [InlineData("?")]
    [InlineData("\u0964")]
    public void NearlyNothingIsHeardWithoutHarm(string text)
    {
        var name = new Voice.WakeName("Taski");
        Assert.InRange(Voice.SpeechGate.QuietAfter(text, Rig.Apps, name), 0.1f, 2f);
        Voice.SpeechGate.IsCommand(text);
        Voice.SpeechGate.IsStray(text);
        new Voice.SecondEar((_, _, _, _) => Task.FromResult(""), new FakeModel(), "").Wants(text, name, Rig.Apps);
    }

    [Fact]
    public void ANameIsNoReasonToWait()
    {
        var name = new Voice.WakeName("Taski");
        Assert.True(Voice.SpeechGate.QuietAfter("Hey Taski, message Monty", Rig.Apps, name) < 0.5f);
        Assert.True(Voice.SpeechGate.IsCommand("message Monty"));
        Assert.False(new Voice.SecondEar((_, _, _, _) => Task.FromResult(""), new FakeModel(), "am").Wants("Hey Taski, message Monty", name, Rig.Apps));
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
