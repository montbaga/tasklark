using Tasklark;
using Tasklark.Voice;

namespace Tasklark.Tests;

public class HindiTests
{
    [Fact]
    public void EveryRuleIsWrittenRightly() => Assert.True(Hindi.BuildAll() > 100);

    [Theory]
    // Apps, tabs and pages.
    [InlineData("क्रोम खोलो", "open Chrome")]
    [InlineData("क्रोम में दस टैब खोलो", "open 10 tabs in Chrome")]
    [InlineData("पांच नए टैब खोलो क्रोम में", "open 5 tabs in Chrome")]
    [InlineData("सारे टैब बंद करो", "close all tabs")]
    [InlineData("सभी टैब बंद कर दीजिए", "close all tabs")]
    [InlineData("क्रोम के सारे टैब हटा दो", "close all tabs in Chrome")]
    [InlineData("इस टैब को छोड़कर सारे टैब बंद करो", "close all other tabs")]
    [InlineData("यूट्यूब वाले टैब बंद करो", "close all YouTube tabs")]
    [InlineData("यह टैब बंद करो", "close this tab")]
    [InlineData("सब कुछ बंद कर दो", "close everything")]
    // Every way to be polite.
    [InlineData("क्या आप क्रोम खोल सकते हैं", "open Chrome")]
    [InlineData("प्लीज़ यूट्यूब खोल दीजिये", "open YouTube")]
    [InlineData("मुझे क्रोम खोलना है", "open Chrome")]
    // Windows, pages, sound.
    [InlineData("सबसे नीचे जाओ", "scroll to the bottom")]
    [InlineData("थोड़ा ऊपर करो", "scroll up")]
    [InlineData("वापस जाओ", "go back")]
    // Misheard, but plain.
    [InlineData("Gmail को लो", "open Gmail")]
    [InlineData("चीमेल कोलो", "open Gmail")]
    [InlineData("उबर स्रोल करो", "scroll up")]
    [InlineData("पिश्ला टैब बंद करो", "close previous tab")]
    [InlineData("विंडो को बाईं तरफ कर दो", "put the window on the left")]
    [InlineData("वॉल्यूम पचास परसेंट करो", "set the volume to 50 percent")]
    [InlineData("आवाज़ बंद करो", "mute the sound")]
    [InlineData("गाना रोको", "pause the music")]
    [InlineData("वाई-फाई बंद करो", "turn off wifi")]
    [InlineData("डार्क मोड चालू करो", "turn on dark mode")]
    // Things in the window.
    [InlineData("साइन इन पर क्लिक करो", "click sign in")]
    [InlineData("सेव पर क्लिक करो", "click save")]
    [InlineData("दूसरा रिजल्ट खोलो", "open the second result")]
    [InlineData("ईमेल डिलीट करो", "delete email")]
    [InlineData("नाम में राहुल शर्मा लिखो", "type Rahul Sharma in the name field")]
    [InlineData("ईमेल में राहुल एट जीमेल डॉट कॉम लिखो", "type Rahul at gmail.com in the email field")]
    // Words that are to be typed or looked for stay as they were said.
    [InlineData("नोटपैड खोलो और लिखो आज मौसम अच्छा है", "open Notepad and type आज मौसम अच्छा है")]
    [InlineData("गूगल पर दिल्ली का मौसम सर्च करो", "search Google for दिल्ली का मौसम")]
    [InlineData("यूट्यूब पर अरिजीत सिंह के गाने चलाओ", "play अरिजीत सिंह के गाने on YouTube")]
    [InlineData("पिंटरेस्ट खोलकर दीवार की सजावट सर्च करो", "open Pinterest and search for दीवार की सजावट")]
    // Numbers and the clock.
    [InlineData("पच्चीस गुणा चार कितना होता है", "what is 25 times 4")]
    [InlineData("दो सौ पचास गुणा चार", "what is 250 times 4")]
    [InlineData("कितने बजे हैं", "what time is it")]
    [InlineData("कितने टैब खुले हैं", "how many tabs are open")]
    [InlineData("क्रोम में कितने टैब खुले हैं", "how many tabs are open")]
    [InlineData("कौन कौन से टैब खुले हैं", "which tabs are open")]
    // Answers.
    [InlineData("हाँ", "yes")]
    [InlineData("हां जी", "yes")]
    [InlineData("नहीं", "no")]
    [InlineData("रुको", "stop")]
    [InlineData("बस करो", "stop")]
    [InlineData("टैब बंद मत करो", "stop")]
    // As people type it.
    [InlineData("chrome kholo", "open Chrome")]
    [InlineData("das tab kholo", "open 10 new tabs")]
    [InlineData("saare tab band kardo", "close all tabs")]
    [InlineData("email delete karo", "delete email")]
    [InlineData("youtube par arijit singh ke gaane chalao", "play arijit singh ke gaane on YouTube")]
    [InlineData("notepad kholo aur likho hello", "open Notepad and type hello")]
    // A big job goes on in the words of the person.
    [InlineData("बड़ा काम पांच सस्ते होटल ढूंढो और टेबल बनाओ", "big job: पांच सस्ते होटल ढूंढो और टेबल बनाओ")]
    public void AnEnglishCommand(string said, string english)
    {
        Assert.Equal(english, Hindi.InEnglish(said, Rig.Apps));
        if (!english.StartsWith("open Pinterest", StringComparison.Ordinal)) return;
        Assert.Equal(said, Hindi.Original(english));
    }

    [Theory]
    [InlineData("open chrome")]
    [InlineData("close all tabs")]
    [InlineData("play the band on tour")]
    [InlineData("atver pārlūku")]
    public void OtherLanguagesAreLeftAlone(string said) => Assert.Null(Hindi.InEnglish(said, Rig.Apps));

    [Theory]
    [InlineData("इस पेज पर क्या लिखा है")]
    [InlineData("इस पेज का सारांश बताओ")]
    [InlineData("यह वीडियो किस बारे में है")]
    [InlineData("मौसम कैसा है")]
    public void AQuestionStaysInHindi(string said)
    {
        Assert.Null(Hindi.InEnglish(said, Rig.Apps));
        Assert.True(Hindi.IsQuestion(said));
        Assert.True(Job.IsQuestion(said));
    }

    [Fact]
    public void ASearchForAQuestionIsNoQuestion() => Assert.False(Hindi.IsQuestion("search Google for मौसम कैसा है"));

    /// <summary>What the two recognizers made of a voice, as it came out of them.</summary>
    [Theory]
    [InlineData("Sabitab Bandakardu", "सभी टैब बंद कर दो", "close all tabs")]
    [InlineData("Mid to Sari tabandaro.", "मिट्ठू सारे टैब बंद करो", "Mithu, close all tabs")]
    [InlineData("Me to YouTube search karu.", "मी टू यूट्यूब पर नए गाने सर्च करो", "Mithu, search YouTube for नए गाने")]
    [InlineData("Him with two pin chest colour.", "हे मिट्ठूप इं्ट्रेस्ट खोलो", "Mithu, open Pinterest")]
    [InlineData("Pro May the Stab Colo.", "प्रोम में दस टैब खोलो", "open 10 tabs in Chrome")]
    [InlineData("Email delete go", "मेल डिलीट करो", "delete email")]
    [InlineData("Mitu.", "मिट्ठू", "Mitu.")]
    [InlineData("Screen per kyli kah.", "मिट्ठू स्क्रीन पर क्या लिखा है", "Mithu, स्क्रीन पर क्या लिखा है")]
    // English stays English, whatever the Hindi one makes of it.
    [InlineData("Mithu, close all tabs.", "मेथ यू क्लोज ऑल थेब्स", "Mithu, close all tabs.")]
    [InlineData("search YouTube for relaxing music.", "सर्च यू ट्यूब फॉर रेलैक्सिंग मज़िक", "search YouTube for relaxing music.")]
    [InlineData("Undo.", "हाँ जी", "Undo.")]
    [InlineData("Screenshot low", "स्क्रीन शॉट लो", "take a screenshot")]
    [InlineData("make the window bigger", "मैं एक द गन जाऊ बिग", "make the window bigger")]
    [InlineData("what does this page say about refunds", "व्हाट चज दिस फेज से अबाट रिफ़ॉर्न्स", "what does this page say about refunds")]
    [InlineData("Search for cheap flights to Lisbon.", "सर्च फॉर शिप फ तो विस्बन", "Search for cheap flights to Lisbon.")]
    // A cough.
    [InlineData("", "हाँ", "")]
    [InlineData("Yes.", "येस", "Yes.")]
    [InlineData("", "", "")]
    public void TheRightOneOfTwo(string other, string hindi, string right) => Assert.Equal(right, Hindi.Choose(other, hindi, new WakeName("Mithu"), Rig.Apps));

    [Theory]
    [InlineData("राहुल शर्मा", "rahul sharma")]
    [InlineData("मुंबई", "mumbai")]
    [InlineData("सपना", "sapna")]
    [InlineData("क्रोम", "krom")]
    public void InLatinLetters(string hindi, string latin) => Assert.Equal(latin, Hindi.Latin(hindi));

    [Fact]
    public async Task ANameOnTheScreenIsFoundByItsSound()
    {
        var rig = new Rig(new SimWindow("WhatsApp", "whatsapp.exe", "WhatsApp").Add("button", "Rahul Sharma").Add("button", "Priya"));
        rig.Settings.Policy = ActingPolicy.NeverAsk;
        rig.Model.Picks["click rahul"] = ("Rahul Sharma", 0.9);
        var outcome = await rig.Run(Hindi.InEnglish("राहुल पर क्लिक करो", Rig.Apps)!);
        Assert.Equal(OutcomeKind.Done, outcome.Kind);
        Assert.Equal(["click Rahul Sharma"], rig.Did);
        // On a page in Hindi it is there as it was said.
        var page = new Rig(new SimWindow("Google Chrome", "chrome.exe", "समाचार - Google Chrome").Add("button", "खेल समाचार").Add("button", "राजनीति"));
        page.Settings.Policy = ActingPolicy.NeverAsk;
        await page.Run(Hindi.InEnglish("राजनीति पर क्लिक करो", Rig.Apps)!);
        Assert.Equal(["click राजनीति"], page.Did);
    }

    [Fact]
    public async Task AllTabsCloseInHindiToo()
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "News - Google Chrome"));
        rig.Settings.Policy = ActingPolicy.AllApps;
        await rig.Run(Hindi.InEnglish("सारे टैब बंद करो", Rig.Apps)!);
        Assert.Equal(["close all tabs"], rig.Did);
        Assert.Empty(rig.Person.Questions);
    }

    [Fact]
    public async Task WhatNoRuleKnowsTheModelPutsIntoEnglish()
    {
        var model = new FakeModel();
        model.Replies["सबसे सस्ता"] = "select the cheapest one.\nextra";
        Assert.Equal("select the cheapest one", await Hindi.InEnglishAsync("सबसे सस्ता वाला लेकर आओ", model, default));
        Assert.Equal("सबसे सस्ता वाला लेकर आओ", Hindi.Original("select the cheapest one"));
        model.IsMissing = true;
        Assert.Equal("कुछ और", await Hindi.InEnglishAsync("कुछ और", model, default));
    }

    [Fact]
    public void ButtonsInHindiAreJudgedToo()
    {
        var screen = new ScreenState(new WindowInfo(1, 1, "x", "chrome.exe", "Google Chrome"), []);
        Assert.Equal(Harm.Loss, Safety.Of("", new Step.Click(new Element("button", "हटाएं")), screen));
        Assert.Equal(Harm.Money, Safety.Of("", new Step.Click(new Element("button", "अभी खरीदें")), screen));
        Assert.Equal(Harm.None, Safety.Of("", new Step.Click(new Element("button", "रद्द करें")), screen));
        Assert.True(Safety.IsSecret(new Element("edit", "पासवर्ड")));
    }

    /// <summary>What the recognizer really wrote for these sentences, in three voices and at three speeds.</summary>
    [Theory]
    [InlineData("सारे कैम बंद करो", "close all tabs")]
    [InlineData("सभी टैड बंद कर दो", "close all tabs")]
    [InlineData("सभी तै बंद कर दो", "close all tabs")]
    [InlineData("साभी टैब बंद कर दो", "close all tabs")]
    [InlineData("प्रो के सारे कैब बंद करो", "close all tabs in Chrome")]
    [InlineData("रूम के सारे टैब बंद करो", "close all tabs in Chrome")]
    [InlineData("बाकी़ी सारे टैब बंद करो", "close all other tabs")]
    [InlineData("बस टैब खोलो", "open 10 new tabs")]
    [InlineData("क्रोम में दस नहीं टैग खोलो", "open 10 tabs in Chrome")]
    [InlineData("ती पैप बंद करो", "close 3 tabs")]
    [InlineData("मेया टैब खोलो", "open a new tab")]
    [InlineData("अगला कैब", "next tab")]
    [InlineData("सारी विडो बंद करो", "close all windows")]
    [InlineData("प्रोओम बंद करो", "close Chrome")]
    [InlineData("यह विो बंद करो", "close this window")]
    [InlineData("इस टैब को छोड़ कर सारे टैप बंद करो", "close all other tabs")]
    [InlineData("ऊगल क्रोम के सभी टैब बंद कर दो", "close all tabs in Chrome")]
    [InlineData("क्रू में पाँच टैब खल और", "open 5 tabs in Chrome")]
    [InlineData("मेर सारे कैब बंद करो", "close all tabs")]
    [InlineData("डुक जाओ", "stop")]
    [InlineData("डुको", "stop")]
    [InlineData("पाच टैग खोलो", "open 5 new tabs")]
    [InlineData("साथत पैप खो लो", "open 7 new tabs")]
    // Such words stay as they are where nothing is opened or closed, and in what is to be written or looked for.
    [InlineData("यूट्यूब पर नया टेप रिकॉर्डर सर्च करो", "search YouTube for नया टेप रिकॉर्डर")]
    [InlineData("लिखो सारे कैब बंद करो", "type सारे कैब बंद करो")]
    [InlineData("सारे ऐप बंद करो", "close all apps")]
    public void ShortWordsAreMisheardNowAndThen(string heard, string right) => Assert.Equal(right, Hindi.InEnglish(heard, Rig.Apps));

    [Fact]
    public void ATabWithItsFirstSoundLostDoesNotCloseTheBrowser()
    {
        var name = new WakeName("Mithu");
        Assert.Equal("close this tab", Hindi.Choose("Abb Bandikaro", "ऐप बंद करो", name, Rig.Apps, () => true));
        Assert.Equal("close this window", Hindi.Choose("Abb Bandikaro", "ऐप बंद करो", name, Rig.Apps, () => false));
        Assert.Equal("close this window", Hindi.InEnglish("ऐप बंद करो", Rig.Apps));
    }

    /// <summary>While it is awake, no name is needed; but people also talk to each other.</summary>
    [Theory]
    [InlineData("इस पेज पर क्या लिखा है", true)]
    [InlineData("स्क्रीन पर क्या लिखा है", true)]
    [InlineData("यह वीडियो किस बारे में है", true)]
    [InlineData("इसका मतलब बताओ", true)]
    [InlineData("व्हाट्सएप पर राहुल को मैसेज भेजो", true)]
    [InlineData("मुझे घर जाना है", false)]
    [InlineData("तुम क्या कर रहे हो", false)]
    [InlineData("आज बहुत गर्मी है", false)]
    [InlineData("अच्छा", false)]
    public void ARequestIsToldFromTalk(string said, bool isOne) => Assert.Equal(isOne, SpeechGate.IsCommand(said));

    [Theory]
    [InlineData("सौ में से तीस घटाओ", "what is 100 minus 30")]
    [InlineData("पांच को चार से गुणा करो", "what is 5 times 4")]
    [InlineData("दस में बीस जोड़ो", "what is 10 plus 20")]
    [InlineData("सौ को पांच से भाग दो", "what is 100 divided by 5")]
    public void SumsToldTheOtherWayRound(string said, string right) => Assert.Equal(right, Hindi.InEnglish(said, Rig.Apps));
}
