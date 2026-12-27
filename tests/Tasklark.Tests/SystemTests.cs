using Tasklark.Voice;
using Tasklark.Win;

namespace Tasklark.Tests;

/// <summary>What is asked of Windows itself: power, timers, the recycle bin, Bluetooth and Wi-Fi, the volume.</summary>
public class SystemTests
{
    [Theory]
    [InlineData("shut down", PowerAct.ShutDown)]
    [InlineData("shut down the computer", PowerAct.ShutDown)]
    [InlineData("turn off my laptop", PowerAct.ShutDown)]
    [InlineData("restart the PC", PowerAct.Restart)]
    [InlineData("reboot", PowerAct.Restart)]
    [InlineData("sign out of windows", PowerAct.SignOut)]
    [InlineData("put the computer to sleep", PowerAct.Sleep)]
    [InlineData("sleep mode", PowerAct.Sleep)]
    [InlineData("turn off the screen", PowerAct.ScreenOff)]
    public void Power(string said, PowerAct act) => Assert.Equal(new Command.Power(act), Assert.Single(Grammar.Parse(said)!));

    [Theory]
    [InlineData("shut down chrome")]
    [InlineData("go to sleep")]
    [InlineData("sleep")]
    [InlineData("sign out")]
    [InlineData("restart the video")]
    [InlineData("turn off the light mode")]
    public void NoPower(string said) => Assert.DoesNotContain(Grammar.Parse(said) ?? [], c => c is Command.Power);

    [Theory]
    [InlineData("set a timer for 5 minutes", 300)]
    [InlineData("10 minute timer", 600)]
    [InlineData("start a timer for an hour and a half", 5400)]
    [InlineData("timer for 1 minute 30 seconds", 90)]
    [InlineData("set a timer for twenty minutes", 1200)]
    public void Timers(string said, int seconds)
    {
        var alarm = Assert.IsType<Command.Alarm>(Assert.Single(Grammar.Parse(said)!));
        Assert.Equal(TimeSpan.FromSeconds(seconds), alarm.After);
        Assert.Equal("", alarm.Text);
    }

    [Theory]
    [InlineData("set an alarm for 7 am", 7, 0, true)]
    [InlineData("wake me up at 6:30", 6, 30, false)]
    [InlineData("alarm at 7 30 in the evening", 19, 30, true)]
    public void Alarms(string said, int hour, int minute, bool isClear)
    {
        var alarm = Assert.IsType<Command.Alarm>(Assert.Single(Grammar.Parse(said)!));
        Assert.Equal(new TimeOnly(hour, minute), alarm.At);
        Assert.Equal(isClear, alarm.IsClear);
    }

    [Theory]
    [InlineData("remind me in 10 minutes to call Mum", "call Mum", 600)]
    [InlineData("remind me to check the oven in 20 minutes", "check the oven", 1200)]
    public void Reminders(string said, string text, int seconds)
    {
        var alarm = Assert.IsType<Command.Alarm>(Assert.Single(Grammar.Parse(said)!));
        Assert.Equal((text, TimeSpan.FromSeconds(seconds)), (alarm.Text, alarm.After!.Value));
    }

    [Theory]
    [InlineData(10, 7, false, 19)]
    [InlineData(20, 7, false, 7 + 24)]
    [InlineData(10, 7, true, 7 + 24)]
    [InlineData(6, 7, false, 7)]
    public void AnAlarmRingsNextTime(int now, int at, bool isClear, int hours) =>
        Assert.Equal(new DateTime(2027, 1, 4).AddHours(hours), SystemWords.Next(new TimeOnly(at, 0), isClear, new DateTime(2027, 1, 4, now, 0, 0)));

    [Theory]
    [InlineData("empty the recycle bin")]
    [InlineData("clear the trash")]
    public void TheBin(string said) => Assert.IsType<Command.EmptyBin>(Assert.Single(Grammar.Parse(said)!));

    [Fact]
    public async Task TheBinWithABrowserInFront()
    {
        var rig = new Rig(SimWindow.Browser("Google Chrome", "chrome.exe", "https://www.youtube.com/watch?v=abc"));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run("empty the recycle bin");
        Assert.IsType<Step.EmptyBin>(Assert.Single(rig.Desktop.Steps));
    }

    [Theory]
    [InlineData("open google chrome")]
    [InlineData("Open Google Chrome.")]
    [InlineData("switch to google chrome")]
    public async Task ChromeByItsFullName(string said)
    {
        // With YouTube in front this was once a search on YouTube for "google chrome".
        var rig = new Rig(SimWindow.Browser("Google Chrome", "chrome.exe", "https://www.youtube.com/watch?v=abc"), new SimWindow("Notepad", "notepad.exe", "notes.txt - Notepad"));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(said);
        Assert.Equal(["open Google Chrome"], rig.Did);
    }

    [Theory]
    [InlineData("make the text bigger", "zoom_in")]
    [InlineData("the font is too small", "zoom_in")]
    [InlineData("make the text smaller", "zoom_out")]
    public void TextSize(string said, string key) => Assert.Equal(new Command.Shortcut(key), Assert.Single(Grammar.Parse(said)!));

    [Fact]
    public void ChromeAgain()
    {
        var all = Grammar.Parse("restart chrome")!;
        Assert.Equal(new Command.Quit("chrome"), all[0]);
        Assert.Equal(["chrome"], Assert.IsType<Command.Open>(all[1]).Names);
    }

    [Theory]
    [InlineData("how much time is left", true)]
    [InlineData("when is my alarm", true)]
    [InlineData("what timers do I have", true)]
    [InlineData("set a timer", false)]
    public void AboutTimers(string said, bool isIt) => Assert.Equal(isIt, SystemWords.IsAboutAlarms(said));

    [Theory]
    [InlineData("how much storage do I have", true)]
    [InlineData("how much space is left", true)]
    [InlineData("is my disk full", true)]
    [InlineData("free space on the c drive", true)]
    [InlineData("how much battery do I have", false)]
    [InlineData("clear some space", false)]
    public void Storage(string said, bool isIt) => Assert.Equal(isIt, PcWords.IsAboutStorage(said));

    [Theory]
    [InlineData("turn up the volume a bit", MediaAct.Louder, 6)]
    [InlineData("turn it up more", MediaAct.Louder, 10)]
    [InlineData("increase the volume to 80", MediaAct.Volume, 80)]
    [InlineData("increase volume to maximum", MediaAct.Volume, 100)]
    [InlineData("volume to max", MediaAct.Volume, 100)]
    [InlineData("half volume", MediaAct.Volume, 50)]
    [InlineData("it's too quiet", MediaAct.Louder, 10)]
    [InlineData("I can't hear it", MediaAct.Louder, 10)]
    [InlineData("too loud", MediaAct.Louder, -10)]
    [InlineData("turn it up by 20", MediaAct.Louder, 20)]
    [InlineData("make it loud", MediaAct.Louder, 10)]
    public void Volume(string said, MediaAct act, double amount) => Assert.Equal(new Command.Media(act, amount), Assert.Single(Grammar.Parse(said)!));

    [Theory]
    [InlineData("it's too bright", -20)]
    [InlineData("the screen is too dark", 20)]
    public void Brightness(string said, double amount) => Assert.Equal(new Command.Pc(PcAct.Brighter, amount), PcWords.Parse(said));

    [Theory]
    [InlineData("set a timer for 5 minutes", true)]
    [InlineData("shut down the computer", true)]
    [InlineData("turn it up a bit", true)]
    [InlineData("remind me in 5 minutes to call Mum", false)]
    [InlineData("play", false)]
    [InlineData("turn on bluetooth", true)]
    [InlineData("night light on", true)]
    [InlineData("turn on the", false)]
    public void NoWaitAfterThem(string said, bool isWhole) => Assert.Equal(isWhole, SpeechGate.IsWhole(said, Rig.Apps, new WakeName("Taski")));

    [Theory]
    [InlineData("turn off bluetooth", "Bluetooth", false)]
    [InlineData("bluetooth off", "Bluetooth", false)]
    [InlineData("wifi on", "Wi-Fi", true)]
    [InlineData("turn on the wi-fi", "Wi-Fi", true)]
    [InlineData("disconnect bluetooth", "Bluetooth", false)]
    public async Task RadiosWithoutSettings(string said, string kind, bool on)
    {
        var rig = new Rig();
        rig.Desktop.Radios.Add("Bluetooth");
        rig.Desktop.Radios.Add("Wi-Fi");
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(said);
        Assert.Equal(new Step.Radio(kind, on), Assert.Single(rig.Desktop.Steps));
    }

    [Theory]
    [InlineData("airplane mode on")]
    [InlineData("turn on night light")]
    [InlineData("do not disturb on")]
    public async Task OtherSwitchesInSettings(string said)
    {
        var rig = new Rig();
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(said);
        Assert.StartsWith("ms-settings:", Assert.IsType<Step.OpenApp>(rig.Desktop.Steps[0]).App.Id);
    }

    [Fact]
    public async Task ShuttingDownWaitsForStop()
    {
        var rig = new Rig();
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var outcome = await rig.Session.RunAsync("shut down the computer", stop.Token);
        Assert.Equal(OutcomeKind.Stopped, outcome.Kind);
        Assert.Empty(rig.Desktop.Steps);
    }

    [Theory]
    [InlineData("set a timer for 5 minutes")]
    [InlineData("empty the recycle bin")]
    [InlineData("put the computer to sleep")]
    public async Task NoModelNeeded(string said)
    {
        var rig = new Rig();
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(said);
        Assert.Empty(rig.Model.Asked);
        Assert.False(Assert.Single(rig.Desktop.Steps).ActsInApp);
    }

    [Fact]
    public void EchoTellsThePcFromAVoice()
    {
        var echo = new Echo();
        // The loudspeaker plays, and the microphone hears a tenth of it.
        var noise = new Random(3);
        for (var i = 0; i < 100; i++)
        {
            var played = 0.3f + (float)noise.NextDouble() * 0.4f;
            echo.Hear(played, played * 0.1f);
        }
        Assert.True(echo.IsOnlyThePc(0.05f));
        Assert.True(echo.IsVoice(0.3f));
        echo.Hear(0, 0.3f);
        for (var i = 0; i < 6; i++) echo.Hear(0, 0.3f);
        Assert.False(echo.IsVoice(0.3f) || echo.IsOnlyThePc(0.001f));
    }
}
