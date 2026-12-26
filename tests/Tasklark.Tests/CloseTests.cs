using Tasklark;
using Tasklark.Agents;

namespace Tasklark.Tests;

public class CloseTests
{
    private static SimWindow Chrome() => new("Google Chrome", "chrome.exe", "News - Google Chrome");
    private static SimWindow Code() => new("Visual Studio Code", "Code.exe", "main.py - Visual Studio Code");
    private static SimWindow Notes() => new("Notepad", "notepad.exe", "notes.txt - Notepad");

    [Theory]
    [InlineData("close all tabs")]
    [InlineData("close all the tabs")]
    [InlineData("Close all tabs.")]
    [InlineData("please close all of my open tabs now")]
    [InlineData("can you close all tabs")]
    [InlineData("close every tab")]
    [InlineData("close every single tab")]
    [InlineData("close all ten tabs")]
    [InlineData("close all 10 tabs")]
    [InlineData("close all these tabs")]
    [InlineData("shut all tabs")]
    [InlineData("close all browser tabs")]
    [InlineData("close all tabs in the browser")]
    [InlineData("close them all")]
    [InlineData("close all of them")]
    [InlineData("close all")]
    [InlineData("close all the Chrome tabs")]
    [InlineData("close all tabs in Chrome")]
    public async Task AllTabsAreOneStepAndNoQuestion(string request)
    {
        var rig = new Rig(Chrome());
        rig.Settings.Policy = ActingPolicy.AllApps;
        Assert.Equal(OutcomeKind.Done, (await rig.Run(request)).Kind);
        Assert.Equal(["close all tabs"], rig.Did);
        Assert.Empty(rig.Person.Questions);
        Assert.Empty(rig.Model.Asked);
    }

    [Theory]
    [InlineData("close all other tabs", "close all other tabs")]
    [InlineData("close the other tabs", "close all other tabs")]
    [InlineData("close all tabs except this one", "close all other tabs")]
    [InlineData("close all tabs but this", "close all other tabs")]
    [InlineData("close every tab except the current one", "close all other tabs")]
    [InlineData("close all tabs except YouTube", "close all tabs except youtube")]
    [InlineData("close all YouTube tabs", "close the youtube tabs")]
    [InlineData("close the YouTube tabs", "close the youtube tabs")]
    public async Task SomeOfThemStay(string request, string did)
    {
        var rig = new Rig(Chrome());
        rig.Settings.Policy = ActingPolicy.AllApps;
        await rig.Run(request);
        Assert.Equal([did], rig.Did);
        Assert.Empty(rig.Person.Questions);
    }

    [Fact]
    public async Task TabsAreThoseOfTheBrowserAlsoWhenAnEditorIsInFront()
    {
        var rig = new Rig(Code(), Chrome());
        rig.Settings.Policy = ActingPolicy.AllApps;
        await rig.Run("close all tabs");
        Assert.Equal("chrome.exe", Assert.IsType<Step.CloseTabs>(Assert.Single(rig.Desktop.Steps)).Of.Exe);
    }

    [Fact]
    public async Task WindowsAreAskedAboutOnlyWhenTheyAreMany()
    {
        var rig = new Rig(Chrome(), Notes(), Code());
        rig.Settings.Policy = ActingPolicy.AllApps;
        await rig.Run("close all Chrome windows");
        Assert.Empty(rig.Person.Questions);
        Assert.Equal(["close google chrome"], rig.Did);
        await rig.Run("close all windows");
        Assert.Single(rig.Person.Questions);
        Assert.Equal("close 3 windows", rig.Did[^1]);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run("close everything");
        await rig.Run("close all other windows");
        await rig.Run("close all apps except Chrome");
        Assert.Single(rig.Person.Questions);
        Assert.Equal(["close 3 windows", "close 2 windows", "close 2 windows"], rig.Did[^3..]);
    }

    [Theory]
    [InlineData("close this tab")]
    [InlineData("close the tab")]
    [InlineData("close three tabs")]
    [InlineData("close Chrome")]
    [InlineData("close the window")]
    [InlineData("close all tickets in the list and write a report")]
    [InlineData("open all tabs")]
    public void OtherThingsAreNotAllOfThem(string request) => Assert.Null(CloseWords.Parse(request));

    [Theory]
    [InlineData("bring back all tabs")]
    [InlineData("reopen the closed tabs")]
    [InlineData("reopen the last tab")]
    public void TheyComeBack(string request) => Assert.Equal(new Command.Shortcut("reopen_tab"), Assert.Single(Grammar.Parse(request)!));

    [Fact]
    public async Task WhatSettingsSaysToLeaveAloneStaysOpen()
    {
        var rig = new Rig(Notes(), Chrome());
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Settings.BlockedApps.Add("Google Chrome");
        Assert.Equal(OutcomeKind.Failed, (await rig.Run("close all tabs in Chrome")).Kind);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public void ClaudeIsToldWhetherAnybodyIsAsked()
    {
        var job = new BigJob("tasklark.exe", Path.GetTempPath());
        Assert.Contains("Tasklark asks them before", job.Instructions);
        job.IsAsking = false;
        Assert.Contains("nobody is asked", job.Instructions);
        Assert.DoesNotContain("Tasklark asks them before", job.Instructions);
        Assert.DoesNotContain("{{", job.Instructions);
    }
}
