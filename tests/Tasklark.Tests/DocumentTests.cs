namespace Tasklark.Tests;

/// <summary>New documents, notes, a name for what was written, and the Enter that goes with it.</summary>
public class DocumentTests
{
    private static Rig Open(string app, string exe)
    {
        var note = new SimWindow("Notepad", "notepad.exe", "Untitled - Notepad").Add("document", "Text editor", with: e => e with { Focused = true, Value = "" });
        var rig = exe == "notepad.exe" ? new Rig(note) : new Rig(new SimWindow(app, exe, app).Add("document", "Page", with: e => e with { Focused = true, Value = "" }), note);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        return rig;
    }

    [Theory]
    [InlineData("Visual Studio Code", "Code.exe", "new file", "press Ctrl+N")]
    [InlineData("Word", "winword.exe", "create a new document", "press Ctrl+N")]
    [InlineData("Word", "winword.exe", "add a new page", "press Ctrl+Enter")]
    [InlineData("Excel", "excel.exe", "new sheet", "press Shift+F11")]
    [InlineData("PowerPoint", "powerpnt.exe", "new slide", "press Ctrl+M")]
    [InlineData("Notepad", "notepad.exe", "new note", "press Ctrl+N")]
    [InlineData("Google Chrome", "chrome.exe", "new file", "open Notepad|press Ctrl+N")]
    [InlineData("Google Chrome", "chrome.exe", "make a note: buy milk", "open Notepad|press Ctrl+N|type \"buy milk\"")]
    [InlineData("Google Chrome", "chrome.exe", "note down call Anna at five", "open Notepad|press Ctrl+N|type \"call Anna at five\"")]
    [InlineData("Notepad", "notepad.exe", "type hello and press enter", "type \"hello\"|press Enter")]
    [InlineData("Notepad", "notepad.exe", "copy everything", "press Ctrl+A|press Ctrl+C")]
    [InlineData("Notepad", "notepad.exe", "new line", "press Enter")]
    [InlineData("Google Chrome", "chrome.exe", "new line", "press Shift+Enter")]
    [InlineData("Word", "winword.exe", "make it bold", "press Ctrl+B")]
    public async Task InTheAppThatIsOpen(string app, string exe, string said, string did)
    {
        var rig = Open(app, exe);
        await rig.Run(said);
        Assert.Equal(did.Split('|'), rig.Did);
    }

    [Fact]
    public async Task APageThatMakesThemKeepsThem()
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "Files - Google Chrome").Add("button", "New document", with: e => e with { InPage = true }));
        await rig.Run("new document");
        Assert.Equal(["click New document"], rig.Did);
    }

    [Theory]
    [InlineData("save it as Bills", "Bills")]
    [InlineData("save this file as shopping list", "shopping list")]
    public async Task ANameForIt(string said, string name)
    {
        var rig = Open("Notepad", "notepad.exe");
        rig.Desktop.Front!.OnKey = (window, keys) => { if (keys is { Ctrl: true, Shift: true, Key: "s" }) window.Add("edit", "File name:", row: 8, with: e => e with { Value = "Untitled.txt" }); };
        Assert.Equal(OutcomeKind.Done, (await rig.Run(said)).Kind);
        Assert.Equal(["press Ctrl+Shift+S", $"type \"{name}\" into File name:", "press Enter"], rig.Did);
        Assert.Equal(name, rig.Desktop.Front.ValueOf("File name:"));
    }

    [Fact]
    public async Task ANewFolderGetsItsNameLater()
    {
        var rig = new Rig(new SimWindow("File Explorer", "explorer.exe", "Desktop"));
        rig.Desktop.Files.Add(@"C:\Sam\Desktop\New folder");
        await rig.Run("new folder");
        Assert.Contains(@"C:\Sam\Desktop\New folder (2)", rig.Desktop.Files);
        await rig.Run("call it Bills");
        Assert.Contains(@"C:\Sam\Desktop\Bills", rig.Desktop.Files);
        Assert.DoesNotContain(@"C:\Sam\Desktop\New folder (2)", rig.Desktop.Files);
        // In one go it has the name from the start.
        await rig.Run("make a new folder and call it Work");
        Assert.Equal("make the folder Work", rig.Did[^1]);
    }
}
