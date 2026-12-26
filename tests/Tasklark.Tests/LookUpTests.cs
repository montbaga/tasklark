namespace Tasklark.Tests;

/// <summary>What everybody looks up, and what is only said to be friendly.</summary>
public class LookUpTests
{
    private static string? Sought(string said) => (Grammar.Clause(said) as IReadOnlyList<Command>)?[0] is Command.LookUp look ? Uri.UnescapeDataString(look.Url.Split('=')[^1]) : null;

    [Theory]
    [InlineData("what is the weather in Riga", "what is the weather in Riga")]
    [InlineData("show me the weather", "weather")]
    [InlineData("weather tomorrow", "weather tomorrow")]
    [InlineData("will it rain tomorrow", "will it rain tomorrow")]
    [InlineData("show me latest news", "latest news")]
    [InlineData("cricket score", "cricket score")]
    [InlineData("what's the gold price", "what's the gold price")]
    [InlineData("convert 10 dollars to euro", "convert 10 dollars to euro")]
    [InlineData("translate hello to Latvian", "translate hello to Latvian")]
    [InlineData("what time is it in New York", "what time is it in New York")]
    [InlineData("time in London", "time in London")]
    [InlineData("find a hotel in Riga", "a hotel in Riga")]
    [InlineData("show me pictures of cats", "cats")]
    [InlineData("videos of the northern lights", "the northern lights")]
    public void IsOnTheWeb(string said, string words) => Assert.Equal(words, Sought(said));

    [Theory]
    [InlineData("show me pictures of this")]
    [InlineData("translate the text into French")]
    [InlineData("convert this to a PDF")]
    [InlineData("open the news folder")]
    [InlineData("what is the weather widget for")]
    [InlineData("find the invoice")]
    [InlineData("what time is it")]
    [InlineData("scroll down")]
    public void IsNot(string said) => Assert.Null(Sought(said));

    [Theory]
    [InlineData("virat kohli wife", "virat kohli wife")]
    [InlineData("show me red shoes", "red shoes")]
    [InlineData("best phone under 200 euro", "best phone under 200 euro")]
    [InlineData("beauty and the beast", "beauty and the beast")]
    [InlineData("over the rainbow", "over the rainbow")]
    [InlineData("feed the cat", null)]
    [InlineData("crop the picture", null)]
    [InlineData("rotate the second photo", null)]
    [InlineData("click the bell", null)]
    public void WhatNoWindowHas(string said, string? words) => Assert.Equal(words, WebWords.Sought(said));

    [Theory]
    [InlineData("who is the president of India", true)]
    [InlineData("how old is Virat Kohli", true)]
    [InlineData("how do I make tea", true)]
    [InlineData("tell me a joke", true)]
    [InlineData("what is the price of this", false)]
    [InlineData("what is the price", false)]
    [InlineData("who sent the email", false)]
    [InlineData("read the comments", false)]
    [InlineData("what does it say", false)]
    [InlineData("what is my name", false)]
    public void QuestionsAboutTheWorld(string said, bool isIt) => Assert.Equal(isIt, WebWords.IsOfTheWorld(said));

    [Fact]
    public async Task AQuestionTheScreenCannotAnswerGoesToTheWeb()
    {
        var rig = new Rig(SimWindow.Browser("Google Chrome", "chrome.exe", "https://www.youtube.com"));
        rig.Model.Replies["president of India"] = "That is not on the screen.";
        Assert.Equal(OutcomeKind.Done, (await rig.Run("who is the president of India")).Kind);
        Assert.Equal(["open https://www.google.com/search?q=who%20is%20the%20president%20of%20India"], rig.Did);
        // What was only overheard stays on this PC.
        var quiet = new Rig(SimWindow.Browser("Google Chrome", "chrome.exe", "https://www.youtube.com"));
        quiet.Model.Replies["president of India"] = "That is not on the screen.";
        quiet.Session.MayLookUp = () => false;
        Assert.Equal(OutcomeKind.Answered, (await quiet.Run("who is the president of India")).Kind);
        Assert.Empty(quiet.Did);
    }

    [Theory]
    [InlineData("thank you")]
    [InlineData("Okay, thanks.")]
    [InlineData("hello")]
    [InlineData("how are you?")]
    [InlineData("what can you do")]
    public void SmallTalkGetsAShortAnswer(string said) => Assert.NotNull(SmallTalk.Answer(said, "Taski"));

    [Fact]
    public void ItHasTheNameThatWasGivenToIt() => Assert.Contains("Mithu", SmallTalk.Answer("who are you", "Mithu"));

    [Theory]
    [InlineData("open YouTube")]
    [InlineData("help me write a letter")]
    [InlineData("type thank you")]
    [InlineData("hello world")]
    public void WorkIsNoSmallTalk(string said) => Assert.Null(SmallTalk.Answer(said, "Taski"));
}
