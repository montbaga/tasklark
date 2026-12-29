namespace Tasklark.Tests;

/// <summary>What people say all day, each in one of many wordings. None of it may need a model or an AI: `FakeModel` fails a test that asks it.</summary>
public class EverydayTests
{
    private static Element InPage(Element e) => e with { InPage = true };
    private static Func<Element, Element> At(int x, int y, int width = 200, int height = 30) => e => e with { InPage = true, Bounds = new Box(x, y, width, height) };

    private static SimWindow Notepad() => new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("tab", "Untitled").Add("button", "Add New Tab").Add("document", "Text editor", with: e => e with { Focused = true, Value = "" });
    private static SimWindow Word() => new SimWindow("Microsoft Word", "WINWORD.EXE", "Document1 - Word").Add("button", "Save").Add("button", "Close").Add("document", "Page 1 content", with: e => e with { Focused = true, Value = "" });
    private static SimWindow Code() => new SimWindow("Visual Studio Code", "Code.exe", "notes.md - Visual Studio Code").Add("tab", "notes.md").Add("document", "notes.md", with: e => e with { Focused = true, Value = "hello" });
    private static SimWindow Folder() => new SimWindow("File Explorer", "explorer.exe", "Bills - File Explorer").Add("tab", "Bills").Add("list item", "Bills").Add("list item", "notes");
    private static SimWindow Video() => new SimWindow("Google Chrome", "chrome.exe", "Last Christmas - YouTube - Google Chrome")
        .Add("edit", "Address and search bar", with: e => e with { Value = "youtube.com/watch?v=1" }).Add("button", "Pause (k)", with: InPage).Add("link", "Next", with: InPage);
    private static SimWindow Results() => new SimWindow("Google Chrome", "chrome.exe", "tides - Google Search - Google Chrome")
        .Add("edit", "Address and search bar", with: e => e with { Value = "google.com/search?q=tides" }).Add("link", "Page 5", with: InPage).Add("link", "Next", with: InPage).Add("link", "Previous", with: InPage);

    private static SimWindow Gmail(bool hasDraft = false)
    {
        var w = new SimWindow("Google Chrome", "chrome.exe", "Inbox (3) - someone@gmail.com - Gmail - Google Chrome")
            .Add("tab", "Inbox (3) - someone@gmail.com - Gmail", with: e => e with { Selected = true }).Add("edit", "Address and search bar", with: e => e with { Value = "mail.google.com/mail/u/1/#inbox" }).Add("edit", "Search mail", with: InPage).Add("button", "Compose", with: InPage);
        return hasDraft ? w.Add("edit", "Subject", with: InPage).Add("button", "Save & close", with: InPage) : w;
    }

    private static SimWindow Discord() => new SimWindow("Discord", "Discord.exe", "#general | Tasklark Test - Discord")
        .Add("tree item", "Direct Messages", with: At(16, 32, 40, 40)).Add("tree item", "Gaming Friends", with: At(16, 140, 40, 40)).Add("tree item", "Tasklark Test", with: At(16, 200, 40, 40))
        .Add("link", "general (text channel)", with: At(90, 200)).Add("link", "memes (text channel)", with: At(90, 240)).Add("link", "music (text channel)", with: At(90, 280))
        .Add("button", "Mute", with: At(90, 840, 40, 40)).Add("edit", "Message #general", with: At(400, 840, 500, 40));

    private static async Task<(string Did, Outcome End, Rig Rig)> Run(string request, params SimWindow[] windows)
    {
        var rig = new Rig(windows);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        var end = await rig.Run(request);
        return (string.Join(" | ", rig.Did), end, rig);
    }

    private static string? Clicked(Rig rig) => string.Join(" | ", rig.Desktop.Steps.OfType<Step.Click>().Select(c => c.Element.Label));

    // Pasting and typing ---------------------------------------------------------------------------

    [Theory]
    [InlineData("paste it here", "press Ctrl+V")]
    [InlineData("paste the text into this document", "press Ctrl+V")]
    [InlineData("paste that in a new tab", "press Ctrl+N | press Ctrl+V")]
    [InlineData("paste it into another tab", "press Ctrl+N | press Ctrl+V")]
    [InlineData("write hello in a new tab", "press Ctrl+N | type \"hello\"")]
    [InlineData("type good morning in a new tab", "press Ctrl+N | type \"good morning\"")]
    public async Task InNotepad(string request, string did) => Assert.Equal(did, (await Run(request, Notepad())).Did);

    [Theory]
    [InlineData("paste it in notepad")]
    [InlineData("paste this into Notepad")]
    [InlineData("paste what I copied into the notepad app")]
    public async Task IntoAnApp(string request) => Assert.Equal("open Notepad | press Ctrl+V", (await Run(request, Code(), Notepad())).Did);

    [Fact]
    public async Task IntoAFieldComesAClickFirst()
    {
        var (did, _, rig) = await Run("paste it into the search mail field", Gmail());
        Assert.Equal("Search mail", Clicked(rig));
        Assert.EndsWith("press Ctrl+V", did);
    }

    // Pages, lines and speed -------------------------------------------------------------------------

    [Theory]
    [InlineData("next page", "press Page Down")]
    [InlineData("go to the next page", "press Page Down")]
    [InlineData("go two pages down", "press Page Down, 2 times")]
    [InlineData("go back three pages", "press Page Up, 3 times")]
    [InlineData("previous page", "press Page Up")]
    [InlineData("go to the last page", "press Ctrl+End")]
    [InlineData("go to the first page", "press Ctrl+Home")]
    [InlineData("go to page 5", "press Ctrl+G | type \"5\" | press Enter | press Escape")]
    public async Task PagesOfADocument(string request, string did) => Assert.Equal(did, (await Run(request, Word())).Did);

    [Theory]
    [InlineData("go to page 5", "Page 5")]
    [InlineData("next page", "Next")]
    [InlineData("previous page", "Previous")]
    public async Task PagesOfASearch(string request, string link) => Assert.Equal(link, Clicked((await Run(request, Results())).Rig));

    [Fact]
    public async Task APageThatIsNotThereIsNotGuessed() => Assert.Empty((await Run("go to page 9", Results())).Did);

    [Fact]
    public async Task BackInABrowserIsWhereOneWas() => Assert.Equal("press Alt+Left", (await Run("go back one page", Results())).Did);

    [Theory]
    [InlineData("go to line 10")]
    [InlineData("jump to line number ten")]
    [InlineData("line 10")]
    public async Task Lines(string request) => Assert.Equal("press Ctrl+G | type \"10\" | press Enter", (await Run(request, Code())).Did);

    [Theory]
    [InlineData("play it faster", "press Shift+>")]
    [InlineData("speed up the video", "press Shift+>")]
    [InlineData("slow it down", "press Shift+<")]
    [InlineData("play it slower", "press Shift+<")]
    [InlineData("play it at double speed", "press Shift+<, 8 times | press Shift+>, 7 times")]
    [InlineData("set the speed to 1.5", "press Shift+<, 8 times | press Shift+>, 5 times")]
    [InlineData("play it at normal speed", "press Shift+<, 8 times | press Shift+>, 3 times")]
    public async Task SpeedOfAVideo(string request, string did) => Assert.Equal(did, (await Run(request, Video())).Did);

    [Fact]
    public async Task WhereThereIsNoVideoNothingIsPressed() => Assert.Empty((await Run("play it faster", Word())).Did);

    // Windows, tabs and folders --------------------------------------------------------------------------

    [Theory]
    [InlineData("put them side by side")]
    [InlineData("put the two windows next to each other")]
    public async Task SideBySide(string request) => Assert.Equal("move the window to the left half | open Notepad | move the window to the right half", (await Run(request, Code(), Notepad())).Did);

    [Theory]
    [InlineData("close both windows")]
    [InlineData("close the two windows")]
    public async Task BothWindowsAreNoTabs(string request)
    {
        // The editor has two tabs, and they are not what is meant.
        var rig = (await Run(request, Code().Add("tab", "todo.md"), Notepad())).Rig;
        Assert.Equal(2, Assert.IsType<Step.CloseWindows>(Assert.Single(rig.Desktop.Steps)).All.Count);
    }

    [Theory]
    [InlineData("shut down spotify")]
    [InlineData("kill spotify")]
    [InlineData("close spotify")]
    public async Task AnAppIsShutAndNotThePc(string request)
    {
        var (did, _, _) = await Run(request, Code(), new SimWindow("Spotify", "Spotify.exe", "Spotify Premium").Add("button", "Play"));
        Assert.StartsWith("close Spotify", did);
    }

    [Theory]
    [InlineData("open downloads in a new tab", "Downloads")]
    [InlineData("open another tab with documents", "Documents")]
    public async Task AFolderInATab(string request, string folder)
    {
        Assert.Equal($"open {folder} in a new tab", (await Run(request, Folder())).Did);
    }

    [Fact]
    public async Task TwoFoldersInTabs()
    {
        Assert.Equal("open Downloads in a new tab | open Documents in a new tab", (await Run("open downloads and documents in two tabs", Folder())).Did);
        // With no such window the first one makes it.
        Assert.EndsWith(" | open Documents in a new tab", (await Run("open downloads and documents in two tabs", Code())).Did);
    }

    [Fact]
    public async Task ExplorerWithTabs() => Assert.Equal("open File Explorer | press Ctrl+T, 2 times", (await Run("open file explorer with three tabs", Code(), Folder())).Did);

    [Theory]
    [InlineData("open chrome in incognito", "open Google Chrome | press Ctrl+Shift+N")]
    [InlineData("open an incognito window in chrome", "open Google Chrome | press Ctrl+Shift+N")]
    public async Task Incognito(string request, string did) => Assert.Equal(did, (await Run(request, Code(), Results())).Did);

    [Theory]
    [InlineData("make a new google doc", "https://docs.google.com/document/create")]
    [InlineData("create a google sheet", "https://docs.google.com/spreadsheets/create")]
    [InlineData("open my linkedin profile", "https://www.linkedin.com/in/me/")]
    [InlineData("open linkedin messages", "https://www.linkedin.com/messaging/")]
    [InlineData("youtube please", "https://www.youtube.com")]
    [InlineData("open the youtube app", "https://www.youtube.com")]
    public async Task PagesByTheirName(string request, string page) => Assert.Equal(page, Assert.IsType<Step.OpenUrl>(Assert.Single((await Run(request, Results())).Rig.Desktop.Steps)).Url);

    // Chats ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("send hello in the memes channel", true)]
    [InlineData("say hello in memes", true)]
    [InlineData("post hello in memes", true)]
    [InlineData("type hello in memes", false)]
    [InlineData("write hello in the memes channel", false)]
    public async Task IntoAnotherChannel(string request, bool isSent)
    {
        var (did, _, rig) = await Run(request, Discord());
        Assert.Equal("memes (text channel)", Clicked(rig));
        Assert.Equal(isSent, did.EndsWith(" | press Enter", StringComparison.Ordinal));
        Assert.Equal("hello", Assert.Single(rig.Desktop.Steps.OfType<Step.Type>()).Text);
    }

    [Theory]
    [InlineData("send hello in the memes channel")]
    [InlineData("say hello in memes")]
    [InlineData("send hi in the chat")]
    public async Task WhoeverWantsToBeAskedIsAskedBeforeItIsSent(string request)
    {
        var rig = new Rig(Discord());
        rig.Person.Confirms = false;
        await rig.Run(request);
        Assert.Contains(Harm.Reach, rig.Person.Harms);
        Assert.DoesNotContain(rig.Desktop.Steps, s => s is Step.Press);
    }

    [Theory]
    [InlineData("write hi in the chat", false)]
    [InlineData("type hi in this chat", false)]
    [InlineData("send hi in the chat", true)]
    public async Task IntoThisChat(string request, bool isSent)
    {
        var (did, _, rig) = await Run(request, Discord());
        Assert.Equal("hi", Assert.Single(rig.Desktop.Steps.OfType<Step.Type>()).Text);
        Assert.Equal(isSent, did.EndsWith("press Enter", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("show my friends")]
    [InlineData("open the friends list")]
    public async Task FriendsAreNoServer(string request)
    {
        var discord = Discord();
        discord.OnClick["Direct Messages"] = w => { if (w.Items.All(i => i.Label != "Friends")) w.Add("link", "Friends", with: At(82, 92, 284, 36)); };
        Assert.Equal("Direct Messages | Friends", Clicked((await Run(request, discord)).Rig));
    }

    [Theory]
    [InlineData("show online friends", "Online")]
    [InlineData("show all friends", "All")]
    public async Task FriendsByKind(string request, string tab) =>
        Assert.Equal(tab, Clicked((await Run(request, Discord().Add("link", "Friends", with: At(82, 92, 284, 36)).Add("tab", "Online", with: At(500, 40, 60, 30)).Add("tab", "All", with: At(570, 40, 60, 30)))).Rig));

    [Theory]
    [InlineData("mute this channel")]
    [InlineData("mute the server")]
    public async Task OnesOwnMicrophoneIsNoChannel(string request) => Assert.Empty((await Run(request, Discord())).Did);

    [Fact]
    public async Task TheListOfChannelsIsScrolledAndNotTheChat()
    {
        var scroll = Assert.IsType<Step.Scroll>(Assert.Single((await Run("scroll the channel list down", Discord())).Rig.Desktop.Steps));
        Assert.EndsWith("(text channel)", scroll.At?.Label);
    }

    [Theory]
    [InlineData("search for hello")]
    [InlineData("find hello")]
    public async Task ASearchThatDoesNotComeUpIsNotSentAsAMessage(string request)
    {
        var discord = Discord();
        discord.Set("Message #general", e => e with { Focused = true });
        Assert.Empty((await Run(request, discord)).Rig.Desktop.Steps.OfType<Step.Type>());
    }

    [Theory]
    [InlineData("search for hello")]
    [InlineData("find hello")]
    public async Task ASearchInAChatGoesIntoItsField(string request)
    {
        var discord = Discord();
        discord.Set("Message #general", e => e with { Focused = true });
        discord.OnKey = (w, key) =>
        {
            if (key is not { Ctrl: true, Key: "f" }) return;
            w.Set("Message #general", e => e with { Focused = false });
            w.Add("combo box", "Search Tasklark Test", with: e => At(900, 40)(e) with { Focused = true });
        };
        Assert.Equal("hello", Assert.Single((await Run(request, discord)).Rig.Desktop.Steps.OfType<Step.Type>()).Text);
    }

    // Mails --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("save and close")]
    [InlineData("save the draft and close it")]
    [InlineData("close the draft")]
    [InlineData("close it")]
    public async Task ADraftIsClosedByItsButton(string request) => Assert.Equal("Save & close", Clicked((await Run(request, Gmail(hasDraft: true))).Rig));

    [Theory]
    [InlineData("save and close")]
    [InlineData("save the draft and close it")]
    [InlineData("close the draft")]
    public async Task WithoutADraftTheBrowserStaysOpen(string request)
    {
        var (did, end, rig) = await Run(request, Gmail());
        Assert.Empty(did);
        Assert.Single(rig.Desktop.Windows);
        Assert.Contains("no draft", end.Message);
    }

    [Theory]
    [InlineData("show unread mails")]
    [InlineData("show me only the unread ones")]
    public async Task UnreadOfTheAccountInFront(string request) => Assert.Equal("https://mail.google.com/mail/u/1/#search/is%3Aunread", Assert.IsType<Step.OpenUrl>(Assert.Single((await Run(request, Gmail())).Rig.Desktop.Steps)).Url);

    [Theory]
    [InlineData("check my mail")]
    [InlineData("check for new emails")]
    [InlineData("open my inbox")]
    public async Task WhoeverReadsMailsInGmailGetsThem(string request)
    {
        var (did, _, rig) = await Run(request, Code(), Gmail());
        Assert.DoesNotContain("Outlook", did);
        Assert.Equal("Google Chrome", rig.Desktop.Front!.Info.AppName);
    }

    [Fact]
    public async Task AMailWhosePageDoesNotComeUpIsWrittenNowhere()
    {
        var (_, end, rig) = await Run("send an email to Tom saying hello", Code(), Gmail());
        Assert.IsType<Step.OpenUrl>(Assert.Single(rig.Desktop.Steps));
        Assert.Contains("wrote nothing", end.Message);
    }

    [Fact]
    public async Task WithNothingToReplyToNothingIsTypedAndNobodyIsAsked()
    {
        var (did, end, _) = await Run("reply saying thank you", Gmail());
        Assert.Empty(did);
        Assert.NotEqual(OutcomeKind.Asked, end.Kind);
    }

    // Nobody waits for nothing -------------------------------------------------------------------------------------

    [Theory]
    [InlineData("scroll down")]
    [InlineData("undo")]
    [InlineData("type hello")]
    [InlineData("next page")]
    public async Task AfterTheLastKeyItIsOver(string request)
    {
        var rig = (await Run(request, Word())).Rig;
        Assert.Single(rig.Desktop.Steps);
        Assert.Empty(rig.Desktop.Waited);
    }

    [Theory]
    [InlineData("go to line 10", 2)]
    [InlineData("undo and type hello", 1)]
    public async Task BetweenTwoStepsTheWindowComesToRest(string request, int times) => Assert.Equal(times, (await Run(request, Code())).Rig.Desktop.Waited.Count);

    // What must stay as it was -----------------------------------------------------------------------------------

    [Theory]
    [InlineData("type paste it here", "paste it here")]
    [InlineData("type go to page 5", "go to page 5")]
    [InlineData("type next page", "next page")]
    [InlineData("type close the draft", "close the draft")]
    public async Task WordsToTypeAreOnlyTyped(string request, string typed) => Assert.Equal($"type \"{typed}\"", (await Run(request, Notepad())).Did);

    [Fact]
    public async Task ALateBrowserLeavesTheDesktopAlone()
    {
        // The page has not come up: the first thing in sight is no video.
        var desk = new SimWindow("Desktop", "explorer.exe", "Program Manager").Add("list item", "Recycle Bin");
        Assert.Empty(Clicked((await Run("play despacito", desk)).Rig)!);
    }
}
