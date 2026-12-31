namespace Tasklark.Tests;

/// <summary>Several pages, each in a tab of its own; and windows and folders by name.</summary>
public class PageTests
{
    private const string YouTube = "open https://www.youtube.com", Instagram = "open https://www.instagram.com";

    private static async Task<Rig> Run(Action<SimWindow>? make, params string[] said)
    {
        var chrome = new SimWindow("Google Chrome", "chrome.exe", "Weather - Google Chrome").Add("tab", "Weather", with: e => e with { Selected = true }).Add("edit", "Address and search bar");
        make?.Invoke(chrome);
        var rig = new Rig(new SimWindow("Visual Studio Code", "Code.exe", "notes.md - Visual Studio Code").Add("button", "Explorer"), chrome);
        foreach (var file in new[] { @"C:\Sam\Desktop\Work", @"C:\Sam\Documents\notes.txt" }) rig.Desktop.Files.Add(file);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Session.HasHelp = () => true;
        foreach (var one in said) await rig.Run(one);
        return rig;
    }

    [Theory]
    [InlineData("open 2 tabs in Chrome, YouTube in first tab and Instagram in second")]
    [InlineData("open 2 tabs in chrome youtube in first tab and insta in 2nd")]
    [InlineData("open 2 tabs in Chrome. YouTube in the first and Instagram in the second.")]
    [InlineData("open two tabs in Chrome. In the first tab open YouTube. In the second tab open Instagram.")]
    [InlineData("open to tabs in Chrome, YouTube in the first and Instagram in the second")]
    [InlineData("open two tabs in Chrome, one with YouTube and one with Instagram")]
    [InlineData("open two tabs in Chrome, one YouTube and the other Instagram")]
    [InlineData("open two tabs in Chrome one with YouTube one with Instagram")]
    [InlineData("open two tabs in Chrome, YouTube first and Instagram second")]
    [InlineData("open two tabs in Chrome first one YouTube second one Instagram")]
    [InlineData("open two tabs in Chrome with YouTube and Instagram")]
    [InlineData("I want two tabs in Chrome, YouTube and Instagram")]
    [InlineData("open YouTube in one tab and Instagram in another")]
    [InlineData("open YouTube and first tab and Instagram and second tab")]
    [InlineData("open YouTube and Instagram in two tabs")]
    [InlineData("open YouTube and Instagram in Chrome")]
    [InlineData("open Instagram in the second tab and YouTube in the first tab")]
    [InlineData("open YouTube on the first tab of Chrome and Instagram on the second tab")]
    [InlineData("open Google Chrome and open 2 tabs, YouTube in tab 1 and Instagram in tab 2")]
    [InlineData("can you please open two tabs in Chrome, one for YouTube and the other one for Instagram")]
    public async Task EachPageHasItsTab(string said)
    {
        Assert.Equal([YouTube, Instagram], (await Run(null, said)).Did);
        Assert.False(BigWork.Looks(said));
    }

    [Theory]
    [InlineData("open three tabs, YouTube in the first, Khan Academy in the second and LinkedIn in the third", "https://www.youtube.com https://www.khanacademy.org https://www.linkedin.com")]
    [InlineData("open 2 tabs in Chrome and search for cats in the first and dogs in the second", "https://www.google.com/search?q=cats https://www.google.com/search?q=dogs")]
    [InlineData("search for hotels in New York in the first tab and flights to New York in the second tab", "https://www.google.com/search?q=hotels%20in%20New%20York https://www.google.com/search?q=flights%20to%20New%20York")]
    [InlineData("open two tabs in Chrome, search for lofi music on YouTube in the first and open Gmail in the second", "https://www.youtube.com/results?search_query=lofi%20music https://mail.google.com")]
    [InlineData("open Gmail and Calendar in Chrome", "https://mail.google.com https://calendar.google.com")]
    [InlineData("open YouTube in three tabs", "https://www.youtube.com https://www.youtube.com https://www.youtube.com")]
    [InlineData("open Pinterest and search for wall art in Chrome", "https://www.pinterest.com/search/pins/?q=wall%20art")]
    public async Task ManyKindsOfPages(string said, string pages) => Assert.Equal(pages.Split(' ').Select(p => "open " + p), (await Run(null, said)).Did);

    [Theory]
    [InlineData("New Tab", true)]
    [InlineData("New tab - Memory usage - 41.2 MB", true)]
    [InlineData("about:blank - Memory usage - 19.0 MB", true)]
    [InlineData("YouTube", false)]
    [InlineData("What is new in tabs", false)]
    public void ATabWithoutAPage(string title, bool isEmpty) => Assert.Equal(isEmpty, Urls.IsEmptyTab(title));

    [Fact]
    public async Task WhatIsLeftAreEmptyTabs()
    {
        Assert.Equal(["open Google Chrome", "press Ctrl+T", YouTube], (await Run(null, "open two tabs in Chrome, YouTube in the second one")).Did);
        Assert.Equal([YouTube, Instagram, "press Ctrl+W, 2 times"], (await Run(null, "go to Chrome", "open two tabs in Chrome, YouTube and Instagram, and then close them")).Did[1..]);
    }

    [Fact]
    public async Task EmptyTabsThatWaitAreUsed()
    {
        var rig = await Run(c => c.Add("tab", "New Tab").Add("tab", "New Tab"), "open YouTube in the first tab and Instagram in the second tab");
        // The page that is there stays as it is.
        Assert.All(rig.Desktop.Steps.OfType<Step.OpenUrl>(), s => Assert.Equal("New Tab", s.At?.Label));
        // Told only about one, its tab may hold another page.
        var one = await Run(c => c.Add("tab", "Mail"), "open Instagram in the second tab");
        Assert.Equal("Mail", Assert.IsType<Step.OpenUrl>(Assert.Single(one.Desktop.Steps)).At?.Label);
        // No such tab: a new one.
        Assert.Null(Assert.IsType<Step.OpenUrl>(Assert.Single((await Run(null, "open Instagram in the second tab")).Desktop.Steps)).At);
    }

    /// <summary>Two empty tabs come with "open two tabs", as in a real browser.</summary>
    private static void OpensTabs(SimWindow chrome) => chrome.OnKey = (w, keys) => { if (keys.ToString() == "Ctrl+T") w.Add("tab", "New Tab").Add("tab", "New Tab"); };

    [Theory]
    [InlineData("YouTube in the first and Instagram in the second.")]
    [InlineData("In the first one YouTube and in the second one Instagram.")]
    [InlineData("One with YouTube and one with Instagram.")]
    [InlineData("First YouTube, second Instagram.")]
    [InlineData("YouTube and Instagram.")]
    [InlineData("And open YouTube in the first and Instagram in the second.")]
    [InlineData("Open YouTube and Instagram.")]
    [InlineData("YouTube in the first.|And Instagram in the second.")]
    public async Task ThePagesMayComeAfterABreath(string said)
    {
        var rig = await Run(OpensTabs, ["open two tabs in Chrome", .. said.Split('|')]);
        Assert.Equal(["open Google Chrome", "press Ctrl+T, 2 times", YouTube + " in the tab New Tab", Instagram + " in the tab New Tab"], rig.Did);
        Assert.Equal(["Weather", "www.youtube.com", "www.instagram.com"], rig.Desktop.Windows[1].Items.Where(i => i.Role == "tab").Select(i => i.Label));
    }

    [Fact]
    public async Task WordsWithoutAVerbArePagesOnlyWhileTabsWait()
    {
        var rig = await Run(OpensTabs);
        Assert.False(rig.Session.FillsTabs("YouTube and Gmail"));
        await rig.Run("open two tabs in Chrome");
        foreach (var said in new[] { "YouTube and Gmail", "Cats in the first and dogs in the second.", "Wikipedia in the second one" }) Assert.True(rig.Session.FillsTabs(said), said);
        foreach (var said in new[] { "The first of May is fine.", "That is nice and quiet.", "Let's have lunch and then go home.", "I'll take the second one.", "One moment." }) Assert.False(rig.Session.FillsTabs(said), said);
        await rig.Run("YouTube and Gmail");
        Assert.False(rig.Session.FillsTabs("YouTube and Gmail"));
    }

    [Theory]
    [InlineData("go to the second tab", "press Ctrl+2")]
    [InlineData("switch to the first tab", "press Ctrl+1")]
    [InlineData("go to the last tab", "press Ctrl+9")]
    [InlineData("close the second tab", "press Ctrl+2, press Ctrl+W")]
    [InlineData("go to the second tab and open Instagram", "open https://www.instagram.com in the tab Mail")]
    [InlineData("reopen the closed tab", "press Ctrl+Shift+T")]
    public async Task TabsByNumber(string said, string did)
    {
        var rig = await Run(c => c.Add("tab", "Mail"), "go to Chrome", said);
        Assert.Equal(did, string.Join(", ", rig.Did.Skip(1)));
    }

    [Fact]
    public async Task ATabThatIsNotThereIsNotClosed()
    {
        var rig = await Run(null, "go to Chrome", "close the second tab");
        Assert.DoesNotContain(rig.Did, d => d.StartsWith("press", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("play the second one")]
    [InlineData("click the first one")]
    [InlineData("open the first video")]
    [InlineData("open YouTube")]
    [InlineData("open ten tabs in Chrome")]
    [InlineData("open YouTube and search for cats and play the first one")]
    [InlineData("type one and two in the first field")]
    [InlineData("look up the prices and write them in a new notepad tab, biggest first")]
    [InlineData("select the first one")]
    [InlineData("first open Notepad and then open Calculator")]
    public void NoPages(string said) => Assert.Null(PageWords.Parse(said));

    [Theory]
    [InlineData("क्रोम में दो टैब खोलो, पहले में यूट्यूब और दूसरे में इंस्टाग्राम")]
    [InlineData("पहले टैब में यूट्यूब और दूसरे टैब में इंस्टाग्राम खोलो")]
    [InlineData("यूट्यूब पहले टैब में और इंस्टाग्राम दूसरे टैब में खोलो")]
    [InlineData("दो टैब खोलो यूट्यूब और इंस्टाग्राम")]
    [InlineData("क्रोम में यूट्यूब और इंस्टाग्राम खोलो")]
    [InlineData("chrome mein do tab kholo pehle mein youtube aur dusre mein instagram")]
    public async Task InHindiToo(string said) => Assert.Equal([YouTube, Instagram], (await Run(null, Assert.IsType<string>(Hindi.InEnglish(said, Rig.Apps)))).Did);

    // Windows ------------------------------------------------------------------------------

    [Theory]
    [InlineData("move Chrome to the left and Notepad to the right", "open Google Chrome|move the window to the left half|open Notepad|move the window to the right half")]
    [InlineData("open Chrome and Notepad side by side", "open Google Chrome|move the window to the left half|open Notepad|move the window to the right half")]
    [InlineData("put Chrome and File Explorer side by side", "open Google Chrome|move the window to the left half|open File Explorer|move the window to the right half")]
    [InlineData("show the file explorer and Notepad next to each other", "open File Explorer|move the window to the left half|open Notepad|move the window to the right half")]
    [InlineData("move File Explorer to the left", "open File Explorer|move the window to the left half")]
    [InlineData("move File Explorer to the left and Chrome to the right", "open File Explorer|move the window to the left half|open Google Chrome|move the window to the right half")]
    [InlineData("maximize File Explorer", "open File Explorer|maximize the window")]
    [InlineData("maximize Chrome", "open Google Chrome|maximize the window")]
    [InlineData("move the window to the left", "move the window to the left half")]
    [InlineData("show the desktop", "press Win+M")]
    [InlineData("take a screenshot and save it", "press Win+Printscreen")]
    [InlineData("close Notepad and Chrome", "close Google Chrome")]
    [InlineData("close Chrome and Visual Studio Code", "close Google Chrome|close Visual Studio Code")]
    [InlineData("reload the page", "open Google Chrome|press Ctrl+R")]
    public async Task WindowsByName(string said, string did) => Assert.Equal(did, string.Join('|', (await Run(null, said)).Did));

    [Theory]
    [InlineData("put the calculator and the text editor side by side", "calculator|text editor")]
    [InlineData("put the video player and Chrome next to each other", "video player|Chrome")]
    // A part of the window or of the page is no app.
    [InlineData("put the picture and the text side by side", null)]
    [InlineData("put this window and Chrome side by side", null)]
    public void AnAppMayBeCalledLikeAPartOfAWindow(string said, string? apps) =>
        Assert.Equal(apps, WindowWords.Parse(said) is { } all ? string.Join('|', all.OfType<Command.Open>().SelectMany(o => o.Names)) : null);

    // Folders ------------------------------------------------------------------------------

    private static string Told(Step step) => step switch
    {
        Step.MakeFile make => $"make {make.At}{(make.Text.Length > 0 ? $" [{make.Text}]" : "")}", Step.DeleteFile gone => $"bin {gone.At}",
        Step.MoveFile move => $"{(move.Copies ? "copy" : "move")} {move.At} > {move.To}", Step.OpenFile open => $"open {open.At}", _ => step.Done,
    };

    [Theory]
    [InlineData("create a folder on the desktop called Paris trip", @"make C:\Sam\Desktop\Paris trip")]
    [InlineData("create a text file on the desktop called shopping and write milk and bread in it", @"make C:\Sam\Desktop\shopping.txt [milk and bread]")]
    [InlineData("create a folder called Paris in Local Disk C", @"make C:\Paris")]
    [InlineData("open the C drive and create a folder called Paris", @"open Drive C|make C:\Paris")]
    [InlineData("open Documents and create a folder called Office and inside it create a file called todo", @"open Documents|make C:\Sam\Documents\Office|make C:\Sam\Documents\Office\todo.txt")]
    [InlineData("create a folder called Office and a file called todo in it", @"make C:\Sam\Desktop\Office|make C:\Sam\Desktop\Office\todo.txt")]
    [InlineData("create three folders on the desktop called one, two and three", @"make C:\Sam\Desktop\one|make C:\Sam\Desktop\two|make C:\Sam\Desktop\three")]
    [InlineData("create a folder called Salt and Pepper", @"make C:\Sam\Desktop\Salt and Pepper")]
    [InlineData("delete the folder Work", @"bin C:\Sam\Desktop\Work")]
    [InlineData("delete the file notes from Documents", @"bin C:\Sam\Documents\notes.txt")]
    [InlineData("rename the Work folder to Office", @"move C:\Sam\Desktop\Work > C:\Sam\Desktop\Office")]
    [InlineData("rename the file notes to diary", @"move C:\Sam\Documents\notes.txt > C:\Sam\Documents\diary.txt")]
    [InlineData("move the file notes to the Work folder", @"move C:\Sam\Documents\notes.txt > C:\Sam\Desktop\Work\notes.txt")]
    [InlineData("copy the folder Work to Documents", @"copy C:\Sam\Desktop\Work > C:\Sam\Documents\Work")]
    public async Task FoldersInWhateverOrder(string said, string did) => Assert.Equal(did, string.Join('|', (await Run(null, said)).Desktop.Steps.Select(Told)));

    [Theory]
    [InlineData("delete the folder Unknown")]
    [InlineData("delete the Downloads folder")]
    [InlineData("delete the file notes from the desktop")]
    [InlineData("delete this folder")]
    [InlineData("delete the last email")]
    public async Task OnlyWhatWasNamedIsDeleted(string said) => Assert.Empty((await Run(null, said)).Desktop.Steps.OfType<Step.DeleteFile>());

    [Fact]
    public async Task DeletingIsAskedUnlessThePersonWantsNoQuestions()
    {
        var rig = new Rig(new SimWindow("Visual Studio Code", "Code.exe", "notes.md").Add("button", "Explorer"));
        rig.Desktop.Files.Add(@"C:\Sam\Desktop\Work");
        rig.Person.Confirms = false;
        await rig.Run("delete the folder Work");
        Assert.Contains(@"C:\Sam\Desktop\Work", rig.Desktop.Files);
        Assert.Contains(Harm.Loss, rig.Person.Harms);
    }
}
