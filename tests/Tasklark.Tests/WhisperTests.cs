using Tasklark;
using Tasklark.Voice;

namespace Tasklark.Tests;

/// <summary>The second ear, without the model itself: what it is asked, and what becomes of its answer.</summary>
public class WhisperTests
{
    private static readonly WakeName Mithu = new("Mithu");
    private static readonly AppIndex Apps = new([new("Notepad", "n"), new("Calculator", "c"), new("Google Chrome", "g")], new AppRef("Google Chrome", "g"));

    [Theory]
    [InlineData("close it. close it. close it.", "close it. ")]
    [InlineData("米图打开浏览器米图打开浏览器米图打开浏览器米图打开", "米图打开浏览器")]
    [InlineData("İtu bütün sekmeleri kapat. İtu bütün sekmeleri kapat.", "İtu bütün sekmeleri kapat.")]
    [InlineData("మూసివేయయయయయయయయయ", "మూసివేయ")]
    // Cut off in the middle of the second time.
    [InlineData("মিঠু যুটিউবে পুরণ গান খজো মিঠু যুটিউবে পুরণ গ", "মিঠু যুটিউবে পুরণ গান খজো")]
    // Not a word at all, or not said.
    [InlineData("ŞŞŞŞŞŞŞŞ", "")]
    [InlineData("[Music]", "")]
    [InlineData("(applause) open Chrome ♪", "open Chrome")]
    // Said like that.
    [InlineData("bye bye", "bye bye")]
    [InlineData("type ha ha ha", "type ha ha ha")]
    [InlineData("open Chrome and open Notepad", "open Chrome and open Notepad")]
    [InlineData("add 11111 and 22222", "add 11111 and 22222")]
    [InlineData("返回返回返回返回返回", "返回")]
    public void WhatItRepeatsWasSaidOnce(string heard, string said) => Assert.Equal(said.Trim(), WhisperEar.Once(heard));

    [Theory]
    [InlineData("米图打开浏览器", "打开浏览器")]
    [InlineData("你图打开计算器", "打开计算器")]
    [InlineData("مٹھو کروم کھولو", "کروم کھولو")]
    [InlineData("ميثو أفتح كوروم", "أفتح كوروم")]
    [InlineData("మిత్తూ, క్రోమ్ తెరువు", "క్రోమ్ తెరువు")]
    [InlineData("மித்து, குரோமைத் திற", "குரோமைத் திற")]
    [InlineData("Эй, Миту, открой хром", "открой хром")]
    [InlineData("Hey Mithu, Chrome'u aç", "Chrome'u aç")]
    // It was not called.
    [InlineData("打开浏览器", "打开浏览器")]
    [InlineData("Müzik aç", "Müzik aç")]
    [InlineData("Git YouTube'a", "Git YouTube'a")]
    [InlineData("افتح كروم", "افتح كروم")]
    public void TheNameIsFoundInAnyLetters(string heard, string rest) => Assert.Equal(rest, heard[SecondEar.EndOfName(heard, Mithu, 1)..].TrimStart(' ', ','));

    [Theory]
    [InlineData("Mithu, open Chrome", false)]
    [InlineData("Mithu, close all tabs", false)]
    [InlineData("stop", false)]
    [InlineData("Mithu", false)]
    [InlineData("Mithu, find the cheapest flight to Paris and write it down", false)]
    [InlineData("what does this page say", false)]
    [InlineData("delete email", false)]
    [InlineData("turn on dark mode", false)]
    [InlineData("search for cheap flights to Lisbon", false)]
    [InlineData("Mithu, open Matthon Korum", true)]
    // Made up of what the fast ones know, and nobody says it.
    [InlineData("Me to CH.", true)]
    [InlineData("It's a kider.", true)]
    [InlineData("Mithu, open Duk", true)]
    [InlineData("Ito button székmedelik kaphat.", true)]
    public void OnlyWhatWasNotUnderstoodIsHeardAgain(string first, bool again) => Assert.Equal(again, new SecondEar((_, _, _, _) => Task.FromResult(""), new FakeModel(), "tr").Wants(first, Mithu, Apps));

    private static async Task<(string? Said, int Times)> Hear(string language, string first, string quick, string? careful, params (string Said, string English)[] model)
    {
        var fake = new FakeModel();
        foreach (var (said, english) in model) fake.Replies[said] = english;
        var times = 0;
        var ear = new SecondEar((_, _, window, _) => { times++; return Task.FromResult(window > SecondEar.Quick ? careful ?? throw new InvalidOperationException("asked twice") : quick); }, fake, language);
        return (await ear.HearAsync(new float[VoiceInput.Rate * 2], first, Mithu, Apps, () => false, () => true), times);
    }

    [Fact]
    public async Task AClearCommandNeedsOneLook() =>
        Assert.Equal(("Mithu, scroll down", 1), await Hear("tr", "Mitsu Ashok Aider", "Mitu aşağı kaydır.", null, ("aşağı kaydır", "scroll down")));

    [Fact]
    public async Task ClosingNeedsTheSameTwice()
    {
        Assert.Equal(("Mithu, close all tabs", 2), await Hear("tr", "Mithu button", "Mitu bütün sekmeleri kapat.", "Mitu bütün sekmeleri kapat", ("bütün sekmeleri kapat", "close all tabs")));
        // Heard two ways: the careful one counts when it takes nothing away. If it does: "Yes?", and it is said once more.
        Assert.Equal(("Mithu, open five new tabs", 2), await Hear("ur", "Mithu adukkota tablu", "مٹھو پانج نۓ", "مٹھو پانچ نئے ٹیب", ("پانج نۓ", "close all tabs"), ("پانچ نئے ٹیب", "open five new tabs")));
        Assert.Equal(("Mithu, close all tabs", 3), await Hear("ur", "Mithu adukkota tablu", "مٹھو پانج نۓ", "مٹھو پانچ نئے ٹیب", ("پانج نۓ", "close this window"), ("پانچ نئے ٹیب", "close all tabs")));
        // Only the last one makes something of it, and it would close things: "Yes?", and it is said once more.
        Assert.Equal(("Mithu", 2), await Hear("ur", "Mithu adukkota tablu", "مٹھو پانج", "مٹھو پانچ نئے ٹیب", ("پانج", "unclear"), ("پانچ نئے ٹیب", "close all tabs")));
    }

    [Theory]
    // The long look comes first, and is enough.
    [InlineData("scroll down", "scroll down", "Mithu, scroll down", 1)]
    [InlineData("close all tabs", "close all tabs", "Mithu, close all tabs", 2)]
    [InlineData("close all tabs", "open five new tabs", "Mithu", 2)]
    [InlineData("unclear", "close all tabs", "Mithu", 1)]
    public async Task SomeLanguagesGetTheLongLookAtOnce(string careful, string again, string said, int times)
    {
        var looks = new List<int>();
        var ear = new SecondEar((_, _, window, _) => { looks.Add(window); return Task.FromResult(window == SecondEar.Careful ? "మిత్తూ ఐదు" : "మిత్తూ ఆదు"); }, new FakeModel { Replies = { ["ఐదు"] = careful, ["ఆదు"] = again } }, "te");
        Assert.Equal(said, await ear.HearAsync(new float[VoiceInput.Rate * 2], "Mithu adukkota tablu", Mithu, Apps, () => false, () => true));
        Assert.Equal(times, looks.Count);
        Assert.Equal(SecondEar.Careful, looks[0]);
    }

    [Theory]
    [InlineData("itu bi parlak kom", "type \"itu bi parlak kom\"", "")]
    [InlineData("itu bi parlak kom", "type \"ich komme später\"", "")]
    [InlineData("இது அந்து புதிய கத்திரா", "type \"ithu andhu pudhiya katha\"", "")]
    [InlineData("సాప్ పంచు", "type \"saap panchu\"", "")]
    [InlineData("నమస్తే అమ్మా అని రాయి", "type \"namaste amma\"", "type \"namaste amma\"")]
    [InlineData("şunu yaz: geç kalıyorum", "type \"geç kalıyorum\"", "type \"geç kalıyorum\"")]
    public async Task NoiseIsNotTyped(string said, string model, string english) =>
        Assert.Equal(english, await Foreign.InEnglishAsync(said, "Turkish", "Mithu", new FakeModel { Replies = { [said] = model } }, default));

    [Fact]
    public void NoExampleClosesOrSendsAnything() => Assert.DoesNotMatch("-> *(close|quit|delete|send|remove|clear)", Foreign.Instructions);

    [Fact]
    public async Task WhatMakesNoSenseIsAskedForAgain()
    {
        Assert.Equal("Mithu", (await Hear("ta", "Mithu guru mettere", WhisperEar.Once("க்ர்ர்ர்ர்ர்ர்ர்"), "இதுக்கு", ("இதுக்கு", "unclear"))).Said);
        // Letters of a language that was not spoken.
        Assert.Equal("Mithu", (await Hear("te", "Mithu guru mettere", "ཚཚས་ཀ", "ཚཚས་ཀ")).Said);
        // And nothing at all is said to somebody who did not call.
        Assert.Null((await Hear("ta", "It guru mettere", "", "")).Said);
    }

    [Fact]
    public async Task AWordLikeTheNameCountsOnlyWithACommand()
    {
        Assert.Equal("Mithu, open calculator", (await Hear("tr", "Itu esap makinesina age", "İtu hesap makinesini aç.", null, ("hesap", "open calculator"))).Said);
        Assert.Null((await Hear("tr", "Itu esap makinesina age", "İtu çok güzel bir gün.", "İtu çok güzel bir gün.", ("güzel", "it is a beautiful day"))).Said);
    }

    [Fact]
    public async Task AQuestionStaysInItsLanguage()
    {
        var (said, times) = await Hear("tr", "Mithu bu saif", "Mitu, bu sayfada ne yazıyor?", null, ("bu sayfada ne", "? what does this page say"));
        Assert.Equal(("Mithu, bu sayfada ne yazıyor?", 1), (said, times));
        Assert.True(Job.IsQuestion("bu sayfada ne yazıyor?"));
    }

    [Fact]
    public async Task ForHindiItOnlyMendsWhatIsKnown()
    {
        Assert.Equal("Mithu, open Calculator", (await Hear("hi", "Mithu, कैलकुटा कूलो", "मिट्ठू कैलकुलेटर खोलो", null)).Said, ignoreCase: true);
        Assert.Null((await Hear("hi", "Mithu, कल क्या करना है", "मिट्ठू कल का खाना", null)).Said);
    }

    [Theory]
    [InlineData("I speak Tamil", "ta")]
    [InlineData("I also speak Urdu.", "ur")]
    [InlineData("listen for Arabic too", "ar")]
    [InlineData("I speak English", "")]
    [InlineData("I speak Klingon", null)]
    [InlineData("speak louder", null)]
    [InlineData("open Chrome", null)]
    public void TheLanguageCanBeSaid(string request, string? code) => Assert.Equal(code, Foreign.Asked(request));

    [Theory]
    [InlineData("закрой все вкладки", true)]
    [InlineData("குரோமைத் திற", true)]
    [InlineData("क्रोम खोलो", false)]
    [InlineData("open Chrome", false)]
    [InlineData("type 你好", false)]
    public void TypedInOtherLettersItGoesThroughTheModel(string request, bool isForeign) => Assert.Equal(isForeign, Foreign.Is(request));

    [Fact]
    public async Task WhatMakesNoSenseIsNoCommand()
    {
        var model = new FakeModel { Replies = { ["закрой"] = "close all tabs.", ["ыва"] = "unclear" } };
        Assert.Equal("close all tabs", await Foreign.InEnglishAsync("закрой все вкладки", "Russian", "Mithu", model, default));
        Assert.Equal("", await Foreign.InEnglishAsync("ыва", null, "Mithu", model, default));
        // Without a model it stays as it was.
        Assert.Equal("ыва", await Foreign.InEnglishAsync("ыва", null, "Mithu", new FakeModel { IsMissing = true }, default));
    }

    [Fact]
    public void EveryLanguageHasItsOwnCodeAndLetters()
    {
        Assert.Equal(Foreign.Languages.Count, Foreign.Languages.Select(l => l.Code).Distinct().Count());
        Assert.True(Foreign.IsIn("குரோமைத் திற YouTube", "ta"));
        Assert.False(Foreign.IsIn("ཚཚཚས", "ta"));
        Assert.True(Foreign.IsIn("YouTube'da eski şarkılar", "tr"));
    }

    [Theory]
    [InlineData("குரோம்", "kurom")]
    [InlineData("Chrome", "Chrome")]
    public void OtherLettersAreRead(string text, string latin) => Assert.Equal(latin, Romanized.Of(text));
}
