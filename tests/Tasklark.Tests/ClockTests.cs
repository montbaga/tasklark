using Tasklark;
using Xunit;

namespace Tasklark.Tests;

public class ClockTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 8, 14, 0);

    [Theory]
    [InlineData("what time is it")]
    [InlineData("What time is it?")]
    [InlineData("what's the time")]
    [InlineData("What is the time right now?")]
    [InlineData("tell me the time please")]
    [InlineData("can you tell me what time it is")]
    [InlineData("अभी कितने बजे हैं?")]
    [InlineData("टाइम क्या हुआ है")]
    [InlineData("समय क्या है")]
    public void Tells_the_time(string asked) => Assert.Contains("14", Clock.Answer(asked, Now));

    [Theory]
    [InlineData("what day is it")]
    [InlineData("What's the date today?")]
    [InlineData("what is today's date")]
    [InlineData("आज कौन सा दिन है")]
    [InlineData("आज तारीख क्या है")]
    public void Tells_the_day(string asked) => Assert.Contains("26", Clock.Answer(asked, Now));

    [Theory]
    [InlineData("what time is the meeting")]
    [InlineData("what time is it in New York")]
    [InlineData("change the time to 9")]
    [InlineData("what is the date of the invoice")]
    [InlineData("open the clock")]
    [InlineData("type what time is it")]
    [InlineData("दिन की फोटो खोलो")]
    public void Leaves_everything_else(string asked) => Assert.Null(Clock.Answer(asked, Now));
}
