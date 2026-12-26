using Tasklark;

namespace Tasklark.Tests;

/// <summary>"Open Pinterest in Chrome": the site at once, and no looking about in the window.</summary>
public class SiteTests
{
    private const string Pinterest = "https://www.pinterest.com";

    [Theory]
    [InlineData("open pinterest in chrome", Pinterest, "chrome")]
    [InlineData("Open Pinterest in Chrome.", Pinterest, "chrome")]
    [InlineData("open pinterest and chrome", Pinterest, "chrome")]
    [InlineData("open pinterest on google chrome", Pinterest, "chrome")]
    [InlineData("open pinterest on the chrome browser", Pinterest, "chrome")]
    [InlineData("open pinterest in a new chrome tab", Pinterest, "chrome")]
    [InlineData("open pinterest website in chrome", Pinterest, "chrome")]
    [InlineData("open pinterest.com in chrome", Pinterest, "chrome")]
    [InlineData("open pinterest dot com in chrome", Pinterest, "chrome")]
    [InlineData("in chrome, open pinterest", Pinterest, "chrome")]
    [InlineData("open chrome and open pinterest", Pinterest, "chrome")]
    [InlineData("open chrome and then go to pinterest", Pinterest, "chrome")]
    [InlineData("open chrome, pinterest", Pinterest, "chrome")]
    [InlineData("open pin interest in chrome", Pinterest, "chrome")]
    [InlineData("open pintrest in chrome", Pinterest, "chrome")]
    [InlineData("open interest in chrome", Pinterest, "chrome")]
    [InlineData("open pinterest", Pinterest, null)]
    [InlineData("go to pinterest", Pinterest, null)]
    [InlineData("open the pinterest website", Pinterest, null)]
    [InlineData("open pinterest in a new tab", Pinterest, null)]
    [InlineData("visit facebook", "https://www.facebook.com", null)]
    [InlineData("open insta in edge", "https://www.instagram.com", "edge")]
    [InlineData("open target in chrome", "https://www.target.com", "chrome")]
    [InlineData("Open flip card in Chrome.", "https://www.flipkart.com", "chrome")]
    [InlineData("Open Instagram and Chrome.", "https://www.instagram.com", "chrome")]
    [InlineData("search interest for wall art", "https://www.pinterest.com/search/pins/?q=wall%20art", null)]
    [InlineData("search pinterest for wall art", "https://www.pinterest.com/search/pins/?q=wall%20art", null)]
    [InlineData("search for wall art on pinterest in chrome", "https://www.pinterest.com/search/pins/?q=wall%20art", "chrome")]
    [InlineData("search for cheap flights in chrome", "https://www.google.com/search?q=cheap%20flights", "chrome")]
    [InlineData("search whatsapp for stickers", "https://www.google.com/search?q=site%3Aweb.whatsapp.com%20stickers", null)]
    [InlineData("open example.com in firefox", "https://example.com/", "firefox")]
    [InlineData("open example dot com", "https://example.com/", null)]
    public void ASiteByItsName(string said, string url, string? browser)
    {
        var page = Urls.ParseOpen(said);
        Assert.Equal((url, browser), (page?.Url, page?.Browser));
    }

    [Theory]
    [InlineData("open target")]
    [InlineData("search messages for the code")]
    [InlineData("search documents for the lease")]
    [InlineData("open threads")]
    [InlineData("open the medium one")]
    [InlineData("open chrome")]
    [InlineData("open chrome settings")]
    [InlineData("open settings in chrome")]
    [InlineData("open ten chrome tabs")]
    [InlineData("open chrome tabs")]
    [InlineData("open the interesting mail")]
    [InlineData("open calculator")]
    [InlineData("open notes.txt")]
    [InlineData("click the first result in chrome")]
    [InlineData("open chrome and type hello")]
    [InlineData("open the printer list")]
    public void WhatIsNoSite(string said) => Assert.Null(Urls.ParseOpen(said));

    [Theory]
    [InlineData("open khan academy lessons in chrome", "khan academy lessons")]
    [InlineData("go to riga zoo", "riga zoo")]
    [InlineData("open settings in chrome", null)]
    [InlineData("open the second tab", null)]
    [InlineData("open bookmarks", null)]
    [InlineData("open the invoice", null)]
    [InlineData("click riga zoo", null)]
    public void ANameThatTheWebMayKnow(string said, string? name) => Assert.Equal(name, Urls.NameIn(said));

    private static SimWindow Chrome() => new SimWindow("Google Chrome", "chrome.exe", "New Tab - Google Chrome") { Partial = true }.Add("edit", "Address and search bar").Add("button", "New Tab").Add("button", "Reload");

    private static async Task<List<Step>> StepsOf(string said, params SimWindow[] windows)
    {
        var rig = new Rig(windows);
        rig.Session.HasHelp = () => true;
        await rig.Session.RunAsync(said, default);
        return rig.Desktop.Steps;
    }

    [Theory]
    [InlineData("open pinterest in chrome", Pinterest)]
    [InlineData("open pinterest", Pinterest)]
    [InlineData("pinterest", Pinterest)]
    [InlineData("open chrome and go to pinterest", Pinterest)]
    [InlineData("open a new tab and open pinterest", Pinterest)]
    [InlineData("open pinterest and search for wall art", "https://www.pinterest.com/search/pins/?q=wall%20art")]
    [InlineData("open chrome and search for wall art", "https://www.google.com/search?q=wall%20art")]
    [InlineData("open riga zoo", "https://www.google.com/search?q=riga%20zoo")]
    [InlineData("open riga zoo in chrome", "https://www.google.com/search?q=riga%20zoo")]
    public async Task OneStepAndThePageIsThere(string said, string url)
    {
        // In the browser itself, with the browser behind another window, and never in one that is not open.
        Assert.Equal([new Step.OpenUrl(url, "chrome")], await StepsOf(said, Chrome()));
        if (!said.Contains("riga")) Assert.Equal([new Step.OpenUrl(url, "chrome")], await StepsOf(said, new SimWindow("Visual Studio Code", "Code.exe", "notes").Add("button", "Open Quick Access"), Chrome()));
    }

    [Theory]
    [InlineData("open facebook, pinterest and youtube in chrome", "https://www.facebook.com https://www.pinterest.com https://www.youtube.com")]
    [InlineData("open facebook and instagram", "https://www.facebook.com https://www.instagram.com")]
    [InlineData("search youtube for lofi music", "https://www.youtube.com/results?search_query=lofi%20music")]
    public async Task SeveralSites(string said, string urls) => Assert.Equal(urls.Split(' ').Select(u => new Step.OpenUrl(u, "chrome")), await StepsOf(said, Chrome()));

    [Fact]
    public async Task AnAppGoesBeforeASiteOfTheSameName()
    {
        Assert.Equal(["open Spotify"], (await StepsOf("open spotify", Chrome())).Select(s => s.Done));
        Assert.Equal([new Step.OpenUrl("https://open.spotify.com", "chrome")], await StepsOf("open spotify in chrome", Chrome()));
        Assert.Equal("open Spotify", (await StepsOf("search spotify for jazz", Chrome()))[0].Done);
        Assert.Equal(["open Notepad", "open https://www.facebook.com"], (await StepsOf("open notepad and facebook", Chrome())).Select(s => s.Done));
    }

    [Theory]
    [InlineData("open incognito window")]
    [InlineData("open a private window")]
    [InlineData("open a new incognito tab")]
    public async Task APrivateWindow(string said) => Assert.Equal(["press Ctrl+Shift+N"], (await StepsOf(said, Chrome())).Select(s => s.Done));

    [Fact]
    public async Task WhatThePageItselfHasIsLookedForThere()
    {
        var chrome = Chrome().Add("link", "Riga Zoo - opening hours", with: e => e with { InPage = true });
        Assert.Equal(["click Riga Zoo - opening hours"], (await StepsOf("open riga zoo", chrome)).Select(s => s.Done));
    }

    [Fact]
    public async Task TheFirstResultIsNoFilterOfTheSearchPage()
    {
        var page = new SimWindow("Google Chrome", "chrome.exe", "riga zoo - Google Search - Google Chrome") { Partial = true };
        foreach (var filter in new[] { "AI Mode", "All", "Images", "Videos" }) page.Add("link", filter, with: e => e with { InPage = true });
        page.OnScroll = (w, _) =>
        {
            if (w.Items.Count > 6) return;
            w.Add("link", "Riga Zoo https://rigazoo.lv", with: e => e with { InPage = true }).Add("link", "Translate this page", with: e => e with { InPage = true }).Add("link", "Riga Zoo - Wikipedia https://en.wikipedia.org \u203A wiki", with: e => e with { InPage = true });
        };
        Assert.Equal("click Riga Zoo https://rigazoo.lv", (await StepsOf("open the first result", page))[^1].Done);
        Assert.Equal("click Riga Zoo - Wikipedia https://en.wikipedia.org \u203A wiki", (await StepsOf("click the second result", page)).Single().Done);
    }

    [Theory]
    [InlineData("play lofi music on youtube", null)]
    [InlineData("open youtube and play lofi music", null)]
    [InlineData("play lofi music on youtube in chrome", null)]
    [InlineData("play the second video", "Lofi for work 3 hours, 1 minute")]
    [InlineData("click on the first video", "Lofi beats 1 hour, 2 minutes")]
    public async Task PlayMeansPlay(string said, string? click)
    {
        var page = new SimWindow("Google Chrome", "chrome.exe", "lofi - YouTube - Google Chrome") { Partial = true };
        foreach (var link in new[] { "Home", "Shorts", "An advertisement", "Lofi beats 1 hour, 2 minutes", "Lofi for work 3 hours, 1 minute" }) page.Add("link", link, with: e => e with { InPage = true });
        var steps = await StepsOf(said, page);
        if (click is null) Assert.Equal(new Step.OpenUrl("https://www.youtube.com/results?search_query=lofi%20music", "chrome") { IsAwaited = true }, steps[0]);
        Assert.Equal("click " + (click ?? "Lofi beats 1 hour, 2 minutes"), steps[^1].Done);
        Assert.Equal(click is null ? 2 : 1, steps.Count);
    }

    [Fact]
    public async Task AnUnknownNameIsNoButtonOfAnotherProgram()
    {
        var rig = new Rig(new SimWindow("Visual Studio Code", "Code.exe", "notes").Add("button", "Open Quick Access"));
        rig.Session.HasHelp = () => true;
        rig.Model.Picks["open riga zoo"] = ("Open Quick Access", 0.95);
        var outcome = await rig.Session.RunAsync("open riga zoo", default);
        Assert.True(outcome.CanPassOn);
        Assert.Empty(rig.Desktop.Steps);
    }
}
