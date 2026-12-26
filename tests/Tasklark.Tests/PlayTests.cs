namespace Tasklark.Tests;

public class PlayTests
{
    [Theory]
    [InlineData("play Last Christmas", "Last Christmas")]
    [InlineData("play some Hindi songs", "Hindi songs")]
    [InlineData("play the song called Hello", "Hello")]
    [InlineData("listen to Taylor Swift", "Taylor Swift")]
    [InlineData("put on a song by Adele", "song by Adele")]
    [InlineData("watch the news", "news")]
    public void ByName(string said, string what) => Assert.Equal(what, Assert.IsType<Command.Play>(PlayWords.Parse(said)).What);

    [Theory]
    [InlineData("play some music")]
    [InlineData("play a song")]
    [InlineData("play something")]
    [InlineData("watch a video")]
    public void WhateverComesFirst(string said) => Assert.True(Assert.IsType<Command.Play>(PlayWords.Parse(said)).IsAnything);

    [Theory]
    [InlineData("play the second one")]
    [InlineData("play it")]
    [InlineData("play chess")]
    [InlineData("put on Bluetooth")]
    [InlineData("open YouTube")]
    public void SomethingElse(string said) => Assert.Null(PlayWords.Parse(said));

    [Theory]
    [InlineData("skip the ad")]
    [InlineData("skip ad")]
    [InlineData("close the advertisement")]
    public void Advertisements(string said) => Assert.IsType<Command.SkipAd>(PlayWords.Parse(said));

    private static SimWindow Results() => new SimWindow("Google Chrome", "chrome.exe", "last christmas - YouTube - Google Chrome").Add("tab", "last christmas - YouTube", with: e => e with { Selected = true })
        .Add("edit", "Address and search bar", with: e => e with { Value = "youtube.com/results?search_query=last+christmas" })
        .Add("link", "Wham! - Last Christmas (Official Video) 4 minutes, 39 seconds", row: 3, with: e => e with { InPage = true })
        .Add("link", "Ariana Grande - Last Christmas (Audio) 3 minutes, 23 seconds", row: 4, with: e => e with { InPage = true });

    [Theory]
    [InlineData("play Last Christmas", "Wham")]
    [InlineData("play the Ariana Grande video", "Ariana")]
    [InlineData("play the second video", "Ariana")]
    [InlineData("play a video", "Wham")]
    public async Task WhatIsInSightIsPlayed(string said, string which)
    {
        var rig = new Rig(Results());
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(said);
        Assert.StartsWith("click " + which, Assert.Single(rig.Did));
    }

    [Theory]
    [InlineData("play the rainy sunday playlist", "click Rainy Sunday")]
    [InlineData("play the playlist called rainy sunday", "click Rainy Sunday")]
    [InlineData("play kitchen dancing", "click Kitchen dancing")]
    [InlineData("play the summer hits playlist", "type \"summer hits playlist\"")]
    public async Task AMusicAppHasListsOfItsOwn(string said, string did)
    {
        var rig = new Rig(new SimWindow("Spotify", "Spotify.exe", "Spotify").Add("button", "Home").Add("edit", "What do you want to play?").Add("button", "Create playlist")
            .Add("list item", "Liked Songs").Add("list item", "Rainy Sunday").Add("list item", "Kitchen dancing").Add("button", "Play"));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(said);
        Assert.StartsWith(did, rig.Did[0]);
    }

    [Fact]
    public async Task AnythingElseIsLookedForOnYouTube()
    {
        var rig = new Rig(Results());
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Desktop.BeforeRead = () =>
        {
            if (rig.Desktop.Steps is [Step.OpenUrl] && rig.Desktop.Front!.Items.All(i => !i.Label.StartsWith("Shape", StringComparison.Ordinal))) rig.Desktop.Front.Add("link", "Shape of You - Ed Sheeran 4 minutes, 24 seconds", row: 2, with: e => e with { InPage = true });
        };
        await rig.Run("play Shape of You");
        Assert.StartsWith("open https://www.youtube.com/results?search_query=Shape%20of%20You", rig.Did[0]);
        Assert.StartsWith("click Shape of You", rig.Did[1]);
    }
}
