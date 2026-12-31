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

    /// <summary>Two folders have that name, and only one of them is on the desktop.</summary>
    private static async Task<(string, string)> InAFolder(string said)
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "New Tab - Google Chrome").Add("tab item", "New Tab"));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        foreach (var file in new[] { @"C:\Sam\Documents\party", @"C:\Sam\Desktop\party", @"C:\Sam\Desktop\party\list.txt" }) rig.Desktop.Files.Add(file);
        var end = await rig.Run(said);
        return (string.Join('|', rig.Desktop.Steps.Select(s => s switch { Step.MakeFile make => make.At, Step.DeleteFile gone => gone.At, Step.OpenFile open => open.At, Step.MoveFile move => move.To, _ => s.Done })), end.Message);
    }

    [Theory]
    [InlineData("create a file called shopping in the party folder on the desktop", @"C:\Sam\Desktop\party\shopping.txt")]
    [InlineData("create a file called shopping on the desktop in the party folder", @"C:\Sam\Desktop\party\shopping.txt")]
    [InlineData("create a file in the party folder on the desktop called shopping", @"C:\Sam\Desktop\party\shopping.txt")]
    [InlineData("create a file called shopping in the party folder in the documents folder", @"C:\Sam\Documents\party\shopping.txt")]
    [InlineData("create a file called shopping in the party folder in Documents", @"C:\Sam\Documents\party\shopping.txt")]
    [InlineData("create a folder called photos in my party folder on my desktop", @"C:\Sam\Desktop\party\photos")]
    [InlineData("make a photos folder in the party folder on the desktop", @"C:\Sam\Desktop\party\photos")]
    [InlineData("create a file in the party folder on the desktop", @"C:\Sam\Desktop\party\New file.txt")]
    [InlineData("create two folders called one and two in the party folder on the desktop", @"C:\Sam\Desktop\party\one|C:\Sam\Desktop\party\two")]
    [InlineData("create a folder called letters on the desktop and create a file called one in the letters folder on the desktop", @"C:\Sam\Desktop\letters|C:\Sam\Desktop\letters\one.txt")]
    [InlineData("open the file list in the party folder on the desktop", @"C:\Sam\Desktop\party\list.txt")]
    [InlineData("delete the file list in the party folder on the desktop", @"C:\Sam\Desktop\party\list.txt")]
    [InlineData("rename the file list in the party folder on the desktop to plan", @"C:\Sam\Desktop\party\plan.txt")]
    [InlineData("move the file list to the party folder in Documents", @"C:\Sam\Documents\party\list.txt")]
    // These are names, and only the end says where.
    [InlineData("create a file called notes in class on the desktop", @"C:\Sam\Desktop\notes in class.txt")]
    [InlineData("create a file called \"notes in the party folder\" on the desktop", @"C:\Sam\Desktop\notes in the party folder.txt")]
    public async Task AFolderMayBeInAnotherPlace(string said, string at) => Assert.Equal(at, (await InAFolder(said)).Item1);

    [Fact]
    public async Task NothingIsMadeWhereThereIsNoSuchFolder() => Assert.Equal(("", "I found no folder called \u201Cpicnic\u201D there."), await InAFolder("create a file called shopping in the picnic folder on the desktop"));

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

    [Theory]
    [InlineData("sort by size", "sort by size, biggest first")]
    [InlineData("sort the files by date", "sort by date, newest first")]
    [InlineData("sort them by date modified", "sort by date, newest first")]
    [InlineData("arrange these by name", "sort by name")]
    [InlineData("sort by name from z to a", "sort by name, from the end")]
    [InlineData("sort alphabetically", "sort by name")]
    [InlineData("order by type", "sort by type")]
    [InlineData("show the oldest files first", "sort by date, oldest first")]
    [InlineData("biggest on top", "sort by size, biggest first")]
    [InlineData("sort by size, smallest first", "sort by size, smallest first")]
    public async Task AFolderIsSortedAtOnce(string said, string did)
    {
        var rig = new Rig(new SimWindow("File Explorer", "explorer.exe", "Bills").Add("split button", "Name").Add("list item", "January").Add("button", "Sort"));
        await rig.Run(said);
        Assert.Equal([did], rig.Did);
    }

    [Theory]
    [InlineData("sort by size", "sort by size, biggest first")]
    [InlineData("show the newest files first", "sort by date, newest first")]
    [InlineData("large icons", "press Ctrl+Shift+2")]
    public async Task AFolderNeedNotBeInFront(string said, string did)
    {
        SimWindow Notes() => new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("menu item", "View").Add("document", "Text editor", with: e => e with { Focused = true });
        var rig = new Rig(Notes(), new SimWindow("File Explorer", "explorer.exe", "Bills").Add("list item", "January"));
        await rig.Run(said);
        Assert.Equal(["open File Explorer", did], rig.Did);
        var none = new Rig(Notes());
        var end = await none.Run(said);
        Assert.Empty(none.Did);
        Assert.Equal("No folder is open.", end.Message);
        Assert.False(end.CanPassOn);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("File")]
    public async Task ThereIsNothingToGoBackTo(string? guess)
    {
        var rig = new Rig(new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("menu item", "File").Add("document", "Text editor", with: e => e with { Focused = true }));
        rig.Model.Picks["go back"] = (guess, 0.4);
        rig.Session.HasHelp = () => true;
        var end = await rig.Run("go back");
        Assert.Empty(rig.Did);
        Assert.Equal("There is no \u201Cgo back\u201D in Notepad.", end.Message);
        Assert.False(end.CanPassOn);
    }

    [Fact]
    public async Task AShopHasItsOwnOrder()
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "Shop - Google Chrome").Add("button", "Sort by price", with: e => e with { InPage = true }));
        await rig.Run("sort by price");
        Assert.Equal(["click Sort by price"], rig.Did);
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
