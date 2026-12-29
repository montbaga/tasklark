namespace Tasklark.Tests;

/// <summary>"Compose a message" is a mail. From the user's own test: it went to Teams, with Gmail in front.</summary>
public class NewMailTests
{
    private static Element InPage(Element e) => e with { InPage = true };
    private static SimWindow Gmail(bool isLoaded = true)
    {
        var w = new SimWindow("Google Chrome", "chrome.exe", "Inbox (3) - someone@gmail.com - Gmail - Google Chrome")
            .Add("edit", "Address and search bar", with: e => e with { Value = "mail.google.com/mail/u/0/#inbox" });
        return isLoaded ? w.Add("button", "Compose", s => s.Add("edit", "To recipients", with: InPage), InPage) : w;
    }
    private static SimWindow Teams() => new SimWindow("Microsoft Teams", "ms-teams.exe", "Chat | Microsoft Teams").Add("button", "New message", with: InPage);
    private static SimWindow Editor() => new SimWindow("Visual Studio Code", "Code.exe", "notes.md - Visual Studio Code").Add("tab", "notes.md");

    private static async Task<List<Step>> Steps(string request, params SimWindow[] windows)
    {
        var rig = new Rig(windows);
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(request);
        return rig.Desktop.Steps;
    }

    [Theory]
    [InlineData("compose a message")]
    [InlineData("Compose a message.")]
    [InlineData("compose a message on gmail")]
    [InlineData("compose a message in Gmail")]
    [InlineData("compose a new mail")]
    [InlineData("write a new message")]
    [InlineData("send a message on gmail")]
    [InlineData("draft an email")]
    [InlineData("compose")]
    public async Task WithGmailInFrontItIsOneClick(string request) =>
        Assert.Equal("Compose", Assert.IsType<Step.Click>(Assert.Single(await Steps(request, Gmail(), Teams()))).Element.Label);

    [Theory]
    [InlineData("compose a message on gmail")]
    [InlineData("compose a message in G mail")]
    [InlineData("write an email in gmail")]
    [InlineData("start a new gmail message")]
    public async Task FromElsewhereItIsOnePage(string request) =>
        Assert.Equal("https://mail.google.com/mail/?view=cm&fs=1", Assert.IsType<Step.OpenUrl>(Assert.Single(await Steps(request, Editor(), Teams()))).Url);

    [Fact]
    public async Task GmailBehindIsReasonEnough() =>
        Assert.StartsWith("https://mail.google.com/mail/?view=cm", Assert.IsType<Step.OpenUrl>(Assert.Single(await Steps("compose a message", Editor(), Teams(), Gmail()))).Url);

    [Fact]
    public async Task ItWaitsForNoButton() =>
        Assert.StartsWith("https://mail.google.com/mail/?view=cm", Assert.IsType<Step.OpenUrl>(Assert.Single(await Steps("compose a message", Gmail(isLoaded: false), Teams()))).Url);

    [Fact]
    public async Task TheAddressGoesAlong() =>
        Assert.Equal("https://mail.google.com/mail/?view=cm&fs=1&to=john.smith%40gmail.com", Assert.IsType<Step.OpenUrl>(Assert.Single(await Steps("compose an email to john dot smith at gmail dot com on gmail", Editor()))).Url);

    [Theory]
    [InlineData("open the mail")]
    [InlineData("send the message")]
    [InlineData("send a message")]
    [InlineData("write a message to Anna saying hello")]
    [InlineData("open my email")]
    [InlineData("send a message in teams")]
    [InlineData("message Monty")]
    [InlineData("compose a song")]
    [InlineData("new tab")]
    public void ThisIsNoEmptyMail(string request) => Assert.Null(NewMail.In(request));
}
