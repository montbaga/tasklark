using Tasklark.Voice;

namespace Tasklark.Tests;

public class MediaTests
{
    [Theory]
    [InlineData("pause", MediaAct.Pause, 0)]
    [InlineData("pause the video", MediaAct.Pause, 0)]
    [InlineData("stop the music", MediaAct.Pause, 0)]
    [InlineData("play the video", MediaAct.Play, 0)]
    [InlineData("resume", MediaAct.Play, 0)]
    [InlineData("next song", MediaAct.Next, 0)]
    [InlineData("Jump to 1 minute and 30 seconds.", MediaAct.To, 90)]
    [InlineData("jump to one minute and thirty seconds", MediaAct.To, 90)]
    [InlineData("go to 1:30", MediaAct.To, 90)]
    [InlineData("put the playhead at 15 minutes and 15 seconds", MediaAct.To, 915)]
    [InlineData("skip to minute 5", MediaAct.To, 300)]
    [InlineData("go to one hour two minutes in the video", MediaAct.To, 3720)]
    [InlineData("go to 1 minute 30", MediaAct.To, 90)]
    [InlineData("restart the video", MediaAct.To, 0)]
    [InlineData("skip 30 seconds", MediaAct.By, 30)]
    [InlineData("go back ten seconds", MediaAct.By, -10)]
    [InlineData("rewind half a minute", MediaAct.By, -30)]
    [InlineData("skip ahead a minute", MediaAct.By, 60)]
    [InlineData("mute the video", MediaAct.Mute, 0)]
    [InlineData("turn the sound back on", MediaAct.Unmute, 0)]
    [InlineData("turn it up a bit", MediaAct.Louder, 6)]
    [InlineData("make it louder", MediaAct.Louder, 10)]
    [InlineData("a lot quieter", MediaAct.Louder, -25)]
    [InlineData("set the volume to 40 percent", MediaAct.Volume, 40)]
    [InlineData("volume to 20", MediaAct.Volume, 20)]
    [InlineData("make it full screen", MediaAct.FullScreen, 0)]
    [InlineData("leave full screen", MediaAct.LeaveFullScreen, 0)]
    public void WhatIsSaidToAPlayer(string said, MediaAct act, double amount) => Assert.Equal(new Command.Media(act, amount), Assert.Single(Grammar.Parse(said)!));

    [Theory]
    [InlineData("play lofi music on YouTube")]
    [InlineData("pause Spotify")]
    [InlineData("go to the next tab")]
    [InlineData("go back")]
    [InlineData("go back two pages")]
    [InlineData("continue")]
    [InlineData("jump to the end")]
    [InlineData("mute the conversation")]
    [InlineData("skip the ad")]
    [InlineData("turn up the brightness")]
    [InlineData("play the first video")]
    [InlineData("stop")]
    public void WhatIsNot(string said) => Assert.DoesNotContain(Grammar.Parse(said) ?? [], c => c is Command.Media);

    [Fact]
    public void TwoAtOnce() => Assert.Equal([new Command.Media(MediaAct.LeaveFullScreen), new Command.Media(MediaAct.Pause)], Grammar.Parse("leave full screen and pause the video")!);

    [Theory]
    [InlineData("where do I turn on dark mode?", "can you turn it on for me?", "turn on dark mode")]
    [InlineData("turn on bluetooth", "turn it off again", "turn off bluetooth")]
    [InlineData("open notepad", "turn it on", "turn it on")]
    public void ItIsWhatWasNamed(string first, string then, string meant)
    {
        string? topic = null;
        Assert.Equal(first, Topic.Named(first, ref topic));
        Assert.Equal(meant, Topic.Named(then, ref topic));
    }

    [Theory]
    [InlineData("Can you turn it on for me?", true)]
    [InlineData("Change the number of guests to four", true)]
    [InlineData("Jump to 1 minute and 30 seconds.", true)]
    [InlineData("What are you making?", false)]
    [InlineData("Can you believe that?", false)]
    [InlineData("My name is John Miller", false)]
    public void ARequestWithoutTheName(string said, bool isOne) => Assert.Equal(isOne, SpeechGate.IsCommand(said));

    [Theory]
    [InlineData("what is 18% of two thousand four hundred and fifty", "18/100*2450=")]
    [InlineData("add 15 and 27", "15+27=")]
    public void LongNumbers(string said, string keys) => Assert.Equal(keys, Arithmetic.Keys(said));

    [Theory]
    [InlineData("mute", "click Mute")]
    [InlineData("mute it", "click Mute")]
    [InlineData("turn the sound off", "turn the sound off")]
    public async Task InACallMuteIsItsMicrophone(string said, string did)
    {
        var rig = new Rig(new SimWindow("Microsoft Teams", "ms-teams.exe", "Weekly call").Add("button", "Mute").Add("button", "Leave"));
        await rig.Run(said);
        Assert.Equal([did], rig.Did);
    }
}
