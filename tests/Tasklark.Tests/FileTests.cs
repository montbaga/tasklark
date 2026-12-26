namespace Tasklark.Tests;

/// <summary>Folders and text files by voice, and many tabs in whatever words.</summary>
public class FileTests
{
    private static async Task<Rig> Run(params string[] said)
    {
        var rig = new Rig(new SimWindow("Visual Studio Code", "Code.exe", "notes.md - Visual Studio Code").Add("button", "Explorer"), new SimWindow("Google Chrome", "chrome.exe", "New Tab - Google Chrome").Add("tab item", "New Tab"));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Session.HasHelp = () => true;
        foreach (var one in said) await rig.Run(one);
        return rig;
    }

    [Theory]
    [InlineData("open ten tabs in Chrome")]
    [InlineData("open Chrome with 10 tabs")]
    [InlineData("open Google Chrome with ten new tabs")]
    [InlineData("can you open Chrome and open ten tabs in it")]
    [InlineData("open ten tabs in the Chrome browser")]
    [InlineData("open ten different tabs in Chrome")]
    // An editor is in front, which has no tabs of that kind.
    [InlineData("open ten tabs")]
    public async Task ManyTabsAreOneStep(string said) => Assert.Equal(["open Google Chrome", "press Ctrl+T, 10 times"], (await Run(said)).Did);

    [Theory]
    [InlineData("open five tabs in Chrome and then close them")]
    [InlineData("open Chrome with five tabs and close them all")]
    public async Task ThemAreTheOnesJustOpened(string said) => Assert.Equal(["open Google Chrome", "press Ctrl+T, 5 times", "press Ctrl+W, 5 times"], (await Run(said)).Did);

    [Fact]
    public async Task ThemMayComeInANewSentence() => Assert.Equal("press Ctrl+W, 5 times", (await Run("open five tabs in Chrome", "close them")).Did[^1]);

    [Theory]
    [InlineData("create a folder called Paris trip", @"C:\Sam\Desktop\Paris trip")]
    [InlineData("create a new folder named Paris trip in Documents", @"C:\Sam\Documents\Paris trip")]
    [InlineData("make a folder called Paris trip on the desktop", @"C:\Sam\Desktop\Paris trip")]
    [InlineData("make a Paris trip folder in the Downloads folder", @"C:\Sam\Downloads\Paris trip")]
    [InlineData("in Documents, create a folder called Paris trip", @"C:\Sam\Documents\Paris trip")]
    [InlineData("create a text file called packing list in Documents", @"C:\Sam\Documents\packing list.txt")]
    [InlineData("create a file named notes dot md in Documents", @"C:\Sam\Documents\notes.md")]
    [InlineData("create a file called \"in and out\"", @"C:\Sam\Desktop\in and out.txt")]
    [InlineData("create a folder in Documents", @"C:\Sam\Documents\New folder")]
    public async Task ItIsMadeWhereItWasSaid(string said, string at) => Assert.Equal(at, Assert.IsType<Step.MakeFile>((await Run(said)).Desktop.Steps[^1]).At);

    [Theory]
    [InlineData("create a file called report.exe in Documents")]
    [InlineData("make a file for the taxes")]
    [InlineData("create a folder called Trip and open it")]
    public void OneClauseThatIsNoSuchThing(string said) => Assert.Null(FileWords.Making(said));

    [Fact]
    public async Task AFolderAFileInItAndItsWords()
    {
        var rig = await Run("create a folder called Paris trip in Documents, then create a file called packing list in it and write passport, tickets and camera in it");
        Assert.Equal(["make the folder Paris trip", "make the file packing list.txt"], rig.Did);
        var file = Assert.IsType<Step.MakeFile>(rig.Desktop.Steps[^1]);
        Assert.Equal((@"C:\Sam\Documents\Paris trip\packing list.txt", "passport, tickets and camera"), (file.At, file.Text));
    }

    [Fact]
    public async Task ItGoesOnInNewSentences()
    {
        var rig = await Run("create a folder called Paris trip in Documents", "create a text file called packing list in it", "write sunglasses in it", "open it");
        Assert.Equal(["make the folder Paris trip", "make the file packing list.txt", "write in packing list.txt", "open packing list.txt"], rig.Did);
        Assert.Equal(@"C:\Sam\Documents\Paris trip\packing list.txt", Assert.IsType<Step.WriteFile>(rig.Desktop.Steps[2]).At);
    }

    [Fact]
    public async Task AFolderIsOpenedByItsName()
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("document", "Text editor"));
        rig.Desktop.Files.Add(@"C:\Sam\Documents\Paris trip");
        await rig.Run("open the Paris trip folder");
        Assert.Equal(["open Paris trip"], rig.Did);
    }
}
