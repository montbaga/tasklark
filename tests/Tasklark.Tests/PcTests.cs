namespace Tasklark.Tests;

/// <summary>What is asked of the PC itself, whatever is in front.</summary>
public class PcTests
{
    [Theory]
    [InlineData("increase the brightness", PcAct.Brighter, 20)]
    [InlineData("make the screen a bit brighter", PcAct.Brighter, 10)]
    [InlineData("dim the screen", PcAct.Brighter, -20)]
    [InlineData("brightness down", PcAct.Brighter, -20)]
    [InlineData("reduce brightness by 30 percent", PcAct.Brighter, -30)]
    [InlineData("set the brightness to 40", PcAct.Brightness, 40)]
    [InlineData("brightness seventy percent", PcAct.Brightness, 70)]
    [InlineData("full brightness", PcAct.Brightness, 100)]
    [InlineData("turn on dark mode", PcAct.Dark, 0)]
    [InlineData("dark mode", PcAct.Dark, 0)]
    [InlineData("turn off light mode", PcAct.Dark, 0)]
    [InlineData("turn off dark mode", PcAct.Light, 0)]
    [InlineData("switch to light mode", PcAct.Light, 0)]
    public void Settings(string said, PcAct act, double amount) => Assert.Equal(new Command.Pc(act, amount), PcWords.Parse(said));

    [Theory]
    [InlineData("make it bigger")]
    [InlineData("open display settings")]
    [InlineData("search for dark mode")]
    [InlineData("the dark knight")]
    public void SomethingElse(string said) => Assert.Null(PcWords.Parse(said));

    [Theory]
    [InlineData("how much battery do I have", true)]
    [InlineData("What's the battery level?", true)]
    [InlineData("battery", true)]
    [InlineData("is the laptop charging", true)]
    [InlineData("open battery settings", false)]
    [InlineData("buy a battery", false)]
    public void TheBattery(string said, bool isIt) => Assert.Equal(isIt, PcWords.IsAboutBattery(said));

    [Theory]
    [InlineData("switch window", "open Google Chrome")]
    [InlineData("go back to the other window", "open Google Chrome")]
    [InlineData("show me Chrome", "open Google Chrome")]
    [InlineData("bring up the calculator", "open Calculator")]
    [InlineData("turn on dark mode", "turn on dark mode")]
    [InlineData("set brightness to 60", "set the brightness to 60 %")]
    [InlineData("lock the screen", "press Win+L")]
    [InlineData("open my computer", "open Computer")]
    [InlineData("change the wallpaper", "open Settings")]
    [InlineData("connect to the wifi", "open Settings")]
    public async Task FromAnyWindow(string said, string did)
    {
        var rig = new Rig(new SimWindow("Visual Studio Code", "Code.exe", "notes.md - Visual Studio Code").Add("button", "Explorer"), new SimWindow("Google Chrome", "chrome.exe", "Weather - Google Chrome").Add("tab", "Weather", with: e => e with { Selected = true }));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        await rig.Run(said);
        Assert.Equal([did], rig.Did);
    }
}
