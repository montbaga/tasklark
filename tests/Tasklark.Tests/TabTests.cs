namespace Tasklark.Tests;

/// <summary>Whole conversations about tabs, with a browser whose tabs come and go as they do in a real one.</summary>
public class TabTests
{
    private static string Address(string page) => Urls.HomeOf(page) ?? page;

    private static Rig Open(string pages)
    {
        var editor = new SimWindow("Visual Studio Code", "Code.exe", "notes.md - Visual Studio Code");
        var rig = pages.Length == 0 ? new Rig(editor) : new Rig(SimWindow.Browser("Google Chrome", "chrome.exe", [.. pages.Split(',').Select(Address)]), editor);
        rig.Desktop.Lives = true;
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Session.HasHelp = () => true;
        return rig;
    }

    /// <summary>The tabs by the names of their pages, with a star at the one in front.</summary>
    private static string Tabs(Rig rig, string app = "Google Chrome") =>
        rig.Desktop.Windows.FirstOrDefault(w => w.Info.AppName == app) is { Pages: { } pages } window ? string.Join(',', pages.Select((p, n) => SimWindow.NameOf(p) + (n == window.At ? "*" : ""))) : "";

    [Theory]
    [InlineData("Weather", "open YouTube|open Instagram|go to YouTube|close Instagram", "Weather,YouTube*")]
    [InlineData("Weather", "open ten tabs|close all tabs|open YouTube", "YouTube*")]
    [InlineData("Weather", "open two tabs|YouTube in the first tab and Instagram in the second tab|close both", "Weather*")]
    [InlineData("Weather", "new tab|YouTube|new tab|Instagram", "Weather,YouTube,Instagram*")]
    [InlineData("Weather", "open YouTube|in the second tab", "Weather,YouTube*")]
    [InlineData("Weather", "clothes all tabs|opened YouTube", "YouTube*")]
    [InlineData("Weather", "open YouTube here|open Instagram in this tab", "Instagram*")]
    [InlineData("Weather", "open YouTube and close the first tab", "YouTube*")]
    [InlineData("Weather", "open YouTube|open Instagram|close both", "Weather*")]
    [InlineData("Weather", "open two tabs|close both", "Weather*")]
    [InlineData("YouTube", "open Instagram and close YouTube", "Instagram*")]
    [InlineData("YouTube", "open Facebook Instagram and Twitter", "YouTube,Facebook,Instagram,Twitter*")]
    [InlineData("YouTube", "show me WhatsApp|take me to YouTube", "YouTube*,Whatsapp")]
    [InlineData("YouTube,Gmail", "switch to YouTube", "YouTube*,Gmail")]
    [InlineData("YouTube,Gmail", "show me the first tab|close it", "Gmail*")]
    [InlineData("YouTube,Instagram", "close the second tab", "YouTube*")]
    [InlineData("YouTube,Instagram", "close other tabs", "Instagram*")]
    [InlineData("YouTube,Instagram", "close both tabs|open Gmail", "Gmail*")]
    [InlineData("YouTube,Instagram,Weather", "close YouTube and Instagram", "Weather*")]
    [InlineData("YouTube,Instagram,Weather", "close the YouTube tab|reopen the tab|go to the first tab", "Instagram*,Weather,YouTube")]
    [InlineData("YouTube,Instagram", "close all tabs", "")]
    [InlineData("YouTube,Instagram", "close YouTube|close Instagram", "")]
    [InlineData("New Tab", "open YouTube|search for weather", "weather - Google*")]
    public async Task TabsAreAsTheyWereAskedFor(string before, string said, string after)
    {
        var rig = Open(before);
        foreach (var one in said.Split('|')) Assert.Equal(OutcomeKind.Done, (await rig.Run(one)).Kind);
        Assert.Equal(after, Tabs(rig));
        Assert.Empty(rig.Person.Questions);
        Assert.Empty(rig.Model.Asked);
    }

    [Fact]
    public async Task WithEveryTabClosedItIsTheBrowserThatWasUsedLast()
    {
        var rig = Open("YouTube,Instagram");
        rig.Desktop.UsedLast = "chrome";
        await rig.Run("close all tabs");
        await rig.Run("open YouTube");
        Assert.Equal("chrome", Assert.IsType<Step.OpenUrl>(rig.Desktop.Steps[^1]).Browser);
        // "In Chrome" puts it right when Windows chose another.
        var other = Open("");
        other.Desktop.UsedLast = "edge";
        await other.Run("open YouTube");
        await other.Run("in Chrome");
        Assert.Equal("chrome", Assert.IsType<Step.OpenUrl>(other.Desktop.Steps[^1]).Browser);
        Assert.Equal("YouTube*", Tabs(other));
    }

    [Theory]
    [InlineData("Weather", "close Microsoft Edge", "Microsoft Edge is not open.")]
    [InlineData("Weather", "close Instagram", "Instagram is not open.")]
    [InlineData("YouTube,Weather", "go to the fifth tab", "There are only 2 tabs.")]
    [InlineData("Weather", "go to the second tab", "There is only one tab.")]
    [InlineData("Weather", "go to the Weather tab", "That tab is in front.")]
    public async Task WhatIsNotThereIsSaidAndNobodyElseIsAsked(string pages, string said, string answer)
    {
        var rig = Open(pages);
        var outcome = await rig.Run(said);
        Assert.Equal(answer, outcome.Message);
        Assert.False(outcome.CanPassOn);
        Assert.Empty(rig.Did);
    }

    [Theory]
    [InlineData("open a new tab")]
    [InlineData("new tab")]
    public async Task AnEditorHasNoTabsLikeThat(string said)
    {
        var rig = Open("YouTube");
        rig.Desktop.Front = rig.Desktop.Windows[^1];
        await rig.Run(said);
        Assert.Equal(["open Google Chrome", "press Ctrl+T"], rig.Did);
    }

    [Theory]
    [InlineData("scroll down")]
    [InlineData("close this")]
    [InlineData("maximize the window")]
    [InlineData("save it as Bills")]
    [InlineData("close the tab")]
    public async Task WithNothingOpenThereIsNothingToDoItTo(string said)
    {
        var rig = new Rig();
        rig.Session.HasHelp = () => true;
        var outcome = await rig.Run(said);
        Assert.Equal("Nothing is open.", outcome.Message);
        Assert.False(outcome.CanPassOn);
    }

    [Theory]
    [InlineData("YouTube", "copy the link", "press Ctrl+L|press Ctrl+C|press Escape, 2 times")]
    [InlineData("YouTube", "open Chrome settings", "press Ctrl+T|type \"chrome://settings\" into Address and search bar|press Enter")]
    [InlineData("YouTube", "open extensions", "press Ctrl+T|type \"chrome://extensions\" into Address and search bar|press Enter")]
    [InlineData("YouTube", "open incognito", "press Ctrl+Shift+N")]
    [InlineData("YouTube", "clear browsing history", "press Ctrl+Shift+Delete")]
    [InlineData("YouTube", "show my downloads in Chrome", "press Ctrl+J")]
    [InlineData("YouTube", "translate this page to Hindi", "open https://translate.google.com/translate?sl=auto&tl=hi&u=https%3A%2F%2Fwww.youtube.com%2F")]
    [InlineData("YouTube", "send a WhatsApp message", "open https://web.whatsapp.com")]
    public async Task ABrowserIsWorkedByItsKeys(string pages, string said, string did)
    {
        var rig = Open(pages);
        await rig.Run(said);
        Assert.Equal(did.Split('|'), rig.Did);
    }
}
