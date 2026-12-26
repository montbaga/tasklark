using Tasklark.Voice;

namespace Tasklark.Tests;

public class LanguageTests
{
    private static string Read(string said) => Grammar.Parse(said) is not { } all ? "-" : string.Join("; ", all.Select(c => c switch
    {
        Command.Scroll s => $"scroll {s.Direction} {s.Amount}",
        Command.Shortcut s => $"shortcut {s.Name}",
        Command.Open o => $"open {string.Join("+", o.Names)}",
        Command.OpenUrl u => u.Url + (u.Browser is null ? "" : $" in {u.Browser}"),
        Command.CloseWindow w => $"close {w.AppName ?? "this"}",
        Command.UnderMouse m => m.Click ? "click here" : "explain here",
        Command.Place p => $"place {p.Where}",
        Command.Press k => $"press {k.Keys.Display}",
        Command.Type t => $"type {t.Text}",
        Command.Quit q => $"quit {q.Name}",
        Command.Point p => $"point {p.Target}",
        Command.Find f => $"find {f.Text}",
        _ => c.GetType().Name.ToLowerInvariant(),
    }));

    [Fact]
    public void EveryPhraseIsWrittenRight() => Assert.All(Lexicon.All, l => Assert.True(l.BuildAll() > 0, l.Name));

    [Theory]
    [InlineData("turn on {what}", "turn")]
    [InlineData("[please] (scroll|move) down [a bit]", "scroll,move")]
    [InlineData("{what} (an|ein)schalten", "schalten")]
    [InlineData("undo|take it back", "")]
    public void OnlyPhrasesThatCanFitAreBuilt(string phrase, string needs) => Assert.Equal(needs, string.Join(',', Phrase.Needs(phrase)));

    [Theory]
    [InlineData("scroll down", "scroll Down 1")]
    [InlineData("Could you scroll up a lot, please?", "scroll Up 5")]
    [InlineData("jump to the bottom of the page", "scroll Down 20")]
    [InlineData("scroll down 4 pages", "scroll Down 4")]
    [InlineData("Give me a new tab, would you", "shortcut new_tab")]
    [InlineData("go back a page", "shortcut back")]
    [InlineData("hit ctrl+shift+t", "press Ctrl+Shift+T")]
    [InlineData("push the escape key", "press Escape")]
    [InlineData("press page up", "press Page Up")]
    [InlineData("press ?", "press ?")]
    [InlineData("type Dear all, thanks", "type Dear all, thanks")]
    [InlineData("type \"salt and pepper\"", "type salt and pepper")]
    [InlineData("hold on", "stop")]
    [InlineData("a bit more", "repeat")]
    [InlineData("maximise the window", "place Maximize")]
    [InlineData("snap this window to the right half", "place RightHalf")]
    [InlineData("put the window in the top left corner", "place TopLeft")]
    [InlineData("make it half as wide", "place HalfWidth")]
    [InlineData("send this window to my other monitor", "place OtherScreen")]
    [InlineData("put the window back", "place Restore")]
    [InlineData("close this window", "close this")]
    [InlineData("close the paint window", "close paint")]
    [InlineData("exit spotify", "quit spotify")]
    [InlineData("where's the zoom slider", "point zoom slider")]
    [InlineData("show me the Print button", "point Print")]
    [InlineData("look for totals in this document", "find totals")]
    [InlineData("click this", "click here")]
    [InlineData("what does this button do?", "explain here")]
    [InlineData("visit nuget.org in Edge", "https://nuget.org/ in edge")]
    [InlineData("search youtube for sourdough bread", "https://www.youtube.com/results?search_query=sourdough%20bread")]
    [InlineData("look up C# records on stack overflow", "https://stackoverflow.com/search?q=C%23%20records")]
    [InlineData("google tides at Jurmala", "https://www.google.com/search?q=tides%20at%20Jurmala")]
    [InlineData("take me to reddit", "https://www.reddit.com")]
    [InlineData("press 4, 5 and 6", "press 4; press 5; press 6")]
    [InlineData("press 456", "press 4; press 5; press 6")]
    [InlineData("scroll down and then reload the page", "scroll Down 1; shortcut reload")]
    [InlineData("open paint and spotify", "open paint+spotify")]
    [InlineData("open paint and scroll up", "open paint; scroll Up 1")]
    public void Commands(string said, string meant) => Assert.Equal(meant, Read(said));

    [Theory]
    [InlineData("press Continue")]
    [InlineData("click Archive")]
    [InlineData("show me the total")]
    [InlineData("type blue into the search box")]
    [InlineData("answer the first mail and archive it")]
    [InlineData("open file:///c:/secrets.txt")]
    public void NotForTheRules(string said) => Assert.True(Grammar.Parse(said) is null or [Command.Open], Read(said));

    [Theory]
    [InlineData("desplázate hacia abajo", "scroll Down 1")]
    [InlineData("abre la calculadora", "open calculadora")]
    [InlineData("nach unten scrollen", "scroll Down 1")]
    [InlineData("öffne Notepad", "open notepad")]
    [InlineData("ouvre un nouvel onglet", "shortcut new_tab")]
    [InlineData("ferme cette fenêtre", "close this")]
    [InlineData("przewiń w dół", "scroll Down 1")]
    [InlineData("ritini uz leju", "scroll Down 1")]
    [InlineData("atver Notepad", "open notepad")]
    [InlineData("role para baixo", "scroll Down 1")]
    [InlineData("apri Notepad", "open notepad")]
    [InlineData("scroll naar beneden", "scroll Down 1")]
    [InlineData("向下滚动", "scroll Down 1")]
    [InlineData("打开计算器", "open 计算器")]
    [InlineData("下にスクロール", "scroll Down 1")]
    [InlineData("아래로 스크롤", "scroll Down 1")]
    public void OtherLanguages(string said, string meant) => Assert.Equal(meant, Read(said));

    [Theory]
    [InlineData("haz clic en Guardar", "click Guardar")]
    [InlineData("klick auf Speichern", "click Speichern")]
    [InlineData("clique sur Enregistrer", "click Enregistrer")]
    [InlineData("kliknij Zapisz", "click Zapisz")]
    [InlineData("nospied Saglabāt", "click Saglabāt")]
    [InlineData("点击保存", "click 保存")]
    [InlineData("click Save", "click Save")]
    public void ThePlannerThinksInEnglish(string said, string english) => Assert.Equal(english, Grammar.InEnglish(said));

    [Theory]
    [InlineData("shell:startup")]
    [InlineData("vbscript:msgbox")]
    [InlineData("https://bank.example@evil.example/login")]
    [InlineData("ms-settings:privacy")]
    [InlineData("https://two words.com")]
    [InlineData("http://x\u0007.com")]
    public void OnlyTheWeb(string address) => Assert.Null(Urls.Validate(address));

    [Fact]
    public void AFileIsNoWebsite()
    {
        Assert.Null(Urls.ParseOpen("open budget.xlsx"));
        Assert.Equal("https://example.md/page", Urls.ParseOpen("open example.md/page")?.Url);
    }

    [Theory]
    [InlineData("start Paint, sorry, start Spotify", "start Spotify")]
    [InlineData("go to Paint, no, Excel", "go to Excel")]
    [InlineData("open the mail and press Reply, I mean Forward", "open the mail and press Forward")]
    [InlineData("switch bluetooth on, wait, off", "switch bluetooth off")]
    [InlineData("scroll down no wait up", "scroll up")]
    [InlineData("close the window, never mind", "stop")]
    [InlineData("choose No", "choose No")]
    [InlineData("write no, not today", "write no, not today")]
    [InlineData("show files with no owner", "show files with no owner")]
    [InlineData("how much did it actually rain", "how much did it actually rain")]
    [InlineData("type \"stop, no, go\"", "type \"stop, no, go\"")]
    public void TakenBack(string said, string meant) => Assert.Equal(meant, Corrections.Apply(said));

    [Theory]
    [InlineData("ctrl+t", "Ctrl+T")]
    [InlineData("control shift escape", "Ctrl+Shift+Escape")]
    [InlineData("alt left arrow", "Alt+Left")]
    [InlineData("ctrl++", "Ctrl++")]
    [InlineData("ctrl+-", "Ctrl+-")]
    [InlineData("f5", "F5")]
    [InlineData("save", null)]
    [InlineData("ctrl", null)]
    [InlineData("", null)]
    public void Keys(string text, string? shown) => Assert.Equal(shown, KeyCombo.Parse(text)?.Display);

    [Theory]
    [InlineData("multiply that by 2", "*2=")]
    [InlineData("times three", "*3=")]
    [InlineData("add 5 more", "+5=")]
    [InlineData("subtract 7 from that", "-7=")]
    [InlineData("divide it by 4", "/4=")]
    [InlineData("add 2 and 3", null)]
    [InlineData("add milk", null)]
    public void SumsThatGoOn(string said, string? keys) => Assert.Equal(keys, Arithmetic.Next(said));

    [Theory]
    [InlineData("2+3*4=", "3*4+2=")]
    [InlineData("20-3*4=", "-3*4+20=")]
    [InlineData("-5+3*4=", "3*4-5=")]
    [InlineData("12+30-2=", "12+30-2=")]
    [InlineData("15/100*80=", "15/100*80=")]
    [InlineData("2*3+4*5=", null)]
    public void SumsFromLeftToRight(string keys, string? typed) => Assert.Equal(typed, Arithmetic.FromLeftToRight(keys));

    [Theory]
    [InlineData("add 8 and 5", "8+5=", "13")]
    [InlineData("work out twelve times seven", "12*7=", "84")]
    [InlineData("subtract 3 from ten", "10-3=", "7")]
    [InlineData("what is two hundred and five", null, null)]
    [InlineData("what's twenty five plus one hundred", "25+100=", "125")]
    [InlineData("1,250 divided by 4", "1250/4=", "312.5")]
    [InlineData("15 percent of 80", "15/100*80=", "12")]
    [InlineData("2 plus 3 times 4", "2+3*4=", "14")]
    [InlineData("7 divided by 0", "7/0=", null)]
    [InlineData("add milk and eggs", null, null)]
    [InlineData("add 15 and 27 and 8", "15+27+8=", "50")]
    [InlineData("Add 15, 27, and 8.", "15+27+8=", "50")]
    [InlineData("add fifteen, twenty seven and eight", "15+27+8=", "50")]
    [InlineData("the sum of 1,200 and 300", "1200+300=", "1500")]
    [InlineData("multiply 25 by 4", "25*4=", "100")]
    [InlineData("divide 100 by 8", "100/8=", "12.5")]
    [InlineData("add 5", null, null)]
    public void Sums(string said, string? keys, string? result)
    {
        Assert.Equal(keys, Arithmetic.Keys(said));
        if (keys is not null) Assert.Equal(result, Arithmetic.Solve(keys));
    }

    [Theory]
    [InlineData("chrome", "Google Chrome")]
    [InlineData("vs code", "Visual Studio Code")]
    [InlineData("the calculator app", "Calculator")]
    [InlineData("my email", "Outlook (new)")]
    [InlineData("browser", "Google Chrome")]
    [InlineData("files", "File Explorer")]
    public void AppNames(string said, string app) => Assert.Equal(app, Assert.IsType<AppMatch.Found>(Rig.Apps.Resolve(said)).App.Name);

    [Theory]
    [InlineData("the downloads folder", "shell:Downloads")]
    [InlineData("bluetooth settings", "ms-settings:bluetooth")]
    [InlineData("windows update settings", "ms-settings:windowsupdate")]
    [InlineData("the tax folder", null)]
    public void PlacesOfWindows(string said, string? id) => Assert.Equal(id, WindowsPlaces.Find(said)?.Id);

    [Fact]
    public void AnUnclearAppIsAskedAbout()
    {
        Assert.Equal(2, Assert.IsType<AppMatch.Maybe>(Rig.Apps.Resolve("visual studio")).Apps.Count);
        Assert.Equal("Spotify", Assert.IsType<AppMatch.Maybe>(Rig.Apps.Resolve("spotifi")).Apps[0].Name);
        Assert.IsType<AppMatch.None>(Rig.Apps.Resolve("the quarterly report"));
    }

    [Theory]
    [InlineData("open ten chrome tabs", "open chrome|new_tab x10")]
    [InlineData("Open 10 new tabs in Chrome.", "open chrome|new_tab x10")]
    [InlineData("open three new Edge windows please", "open edge|new_window x3")]
    [InlineData("open a new chrome window", "open chrome|new_window x1")]
    [InlineData("open five tabs", "new_tab x5")]
    [InlineData("close three tabs", "close_tab x3")]
    [InlineData("press tab five times", "press Tab x5")]
    [InlineData("go back twice", "back x2")]
    [InlineData("open the downloads tab", "ToTabCalled")]
    [InlineData("open the Sound tab", "ToTabCalled")]
    public void CountedThings(string said, string? commands) => Assert.Equal(commands, Grammar.Parse(said) is not { } all ? null : string.Join('|', all.Select(c => c switch
    {
        Command.Open open => "open " + string.Join(',', open.Names),
        Command.Shortcut shortcut => $"{shortcut.Name} x{shortcut.Times}",
        Command.Press press => $"press {press.Keys.Display} x{press.Times}",
        _ => c.GetType().Name,
    })));

    // What Parakeet wrote down when Windows voices said "Hey Taski".
    [Theory]
    [InlineData("Hey Taski, open Notepad", "open Notepad")]
    [InlineData("Hey Tasky, big job, find three hotels in Rome.", "big job, find three hotels in Rome.")]
    [InlineData("Okay Taskie, turn on dark mode.", "turn on dark mode.")]
    [InlineData("Tusky, scroll down.", "scroll down.")]
    [InlineData("A tasky, open notepad.", "open notepad.")]
    [InlineData("I taski, what time is it?", "what time is it?")]
    [InlineData("Haitaski, what time is it?", "what time is it?")]
    [InlineData("Hey task key open Paint", "open Paint")]
    [InlineData("Hey, Tasky.", "")]
    [InlineData("Taski", "")]
    // Somebody else, or a television, was speaking until then.
    [InlineData("across the river. Hey Tasky, open Pinterest in Chrome.", "open Pinterest in Chrome.")]
    [InlineData("The mayor promised. Tasky, search for wall art.", "search for wall art.")]
    [InlineData("and the first visitors hey Tasky scroll down", "scroll down")]
    [InlineData("They finished the task. He was glad", null)]
    [InlineData("I said hello to Tessa and left", null)]
    [InlineData("Hey Tessa, how are you", null)]
    [InlineData("Hey, ask him about it", null)]
    [InlineData("Okay, thanks", null)]
    [InlineData("The task list is long", null)]
    [InlineData("Task list is long", null)]
    [InlineData("Tasks are done", null)]
    [InlineData("A task is open", null)]
    [InlineData("open Notepad", null)]
    [InlineData("", null)]
    public void TheNameIsHeard(string said, string? rest) => Assert.Equal(rest, new WakeName(null).After(said));

    [Theory]
    [InlineData("Jarvis", "Hey Jervis, scroll down", "scroll down")]
    [InlineData("Jarvis", "Hey Taski, scroll down", null)]
    [InlineData("Mister Smith", "Okay Mr. Smith, scroll down", null)]
    [InlineData("Mister Smith", "Hey mister Smyth, scroll down", "scroll down")]
    [InlineData("Zoë", "Hey Zoey, scroll down", "scroll down")]
    [InlineData("Max", "Hey Max, scroll down", "scroll down")]
    [InlineData("Max", "Hey Matt, scroll down", null)]
    [InlineData("Дружок", "Дружок, открой почту", "открой почту")]
    [InlineData("Tasklark", "Hey task lark open Notepad.", "open Notepad.")]
    [InlineData("Tasklark", "Hey Tess Clark, scroll down.", "scroll down.")]
    [InlineData("Tasklark", "Hey task clock, open Paint", "open Paint")]
    [InlineData("Tasklark", "Tesla shares went up", null)]
    public void AnyNameWillDo(string name, string said, string? rest) => Assert.Equal(rest, new WakeName(name).After(said));

    [Theory]
    [InlineData("Jarvis", true)]
    [InlineData("  Mister   Smith ", true)]
    [InlineData("Anne-Marie", true)]
    [InlineData("Jānis", true)]
    [InlineData("open", false)]
    [InlineData("stop", false)]
    [InlineData("yes", false)]
    [InlineData("hello", false)]
    [InlineData("Al", false)]
    [InlineData("R2D2", false)]
    [InlineData("the best helper in the whole world", false)]
    public void SomeWordsAreNoName(string name, bool isGood)
    {
        Assert.Equal(isGood, WakeName.Problem(name) is null);
        if (!isGood) Assert.Equal("Taski", new WakeName(name).Name);
    }

    [Theory]
    [InlineData("Hey Computer, open Notepad", "open Notepad")]
    [InlineData("Computer, open Notepad", "open Notepad")]
    [InlineData("computer settings", "computer settings")]
    public void TypedItOnlyGoesWhenItIsACall(string typed, string request) => Assert.Equal(request, new WakeName("Computer").Without(typed));

    [Fact]
    public void SpokenAnswers()
    {
        foreach (var yes in new[] { "Yes.", "go ahead", "Ja!", "sí", "oui", "tak", "jā", "はい" }) Assert.True(SpeechGate.Answer(yes), yes);
        foreach (var no in new[] { "Don't", "no thanks", "nein", "non", "nie", "nē", "いいえ" }) Assert.False(SpeechGate.Answer(no) ?? true, no);
        Assert.Null(SpeechGate.Answer("yes to all of the invoices"));
        foreach (var stop in new[] { "Stop!", "hold on", "para", "stopp", "arrête", "停" }) Assert.True(SpeechGate.IsStop(stop), stop);
        Assert.False(SpeechGate.IsStop("stop the music"));
        Assert.True(SpeechGate.IsFiller("Um, okay."));
        Assert.False(SpeechGate.IsFiller("okay open it"));
    }

    private static readonly (string, string)[] YesAlwaysNo = [("Yes", "once"), ("Always", "always"), ("No", "no")];

    [Theory]
    [InlineData("Yes.", "once")]
    [InlineData("Yes, do it.", "once")]
    [InlineData("Go ahead!", "once")]
    [InlineData("Always.", "always")]
    [InlineData("Yes, always.", "always")]
    [InlineData("Always allow it", "always")]
    [InlineData("Not always", null)]
    [InlineData("Don't always do that", null)]
    [InlineData("No.", "no")]
    [InlineData("No, stop.", "no")]
    [InlineData("No, leave it as it is.", "no")]
    [InlineData("Yes, wait, no.", null)]
    [InlineData("Stop!", "no")]
    [InlineData("Yes, but not this one", null)]
    [InlineData("Yes, no, wait", null)]
    [InlineData("I always say that to people", null)]
    [InlineData("", null)]
    public void AQuestionIsAnsweredByVoice(string said, string? value) => Assert.Equal(value, SpeechGate.Choose(said, YesAlwaysNo));

    [Fact]
    public void YesToClaudeCountsFromThenOn()
    {
        (string, string)[] choices = [("Yes", "always"), ("Just this time", "yes"), ("No", "no")];
        Assert.Equal("always", SpeechGate.Choose("Yes.", choices));
        Assert.Equal("always", SpeechGate.Choose("Always.", choices));
        Assert.Equal("yes", SpeechGate.Choose("Just this time.", choices));
        Assert.Equal("no", SpeechGate.Choose("No.", choices));
    }

    [Fact]
    public void AlwaysIsNoAnswerWhereItIsNotOffered() => Assert.Null(SpeechGate.Choose("always", [("Yes", "yes"), ("No", "no")]));

    [Theory]
    [InlineData("Open the calculator.", true)]
    [InlineData("open ten chrome tabs", true)]
    [InlineData("scroll down", true)]
    [InlineData("close it", true)]
    [InlineData("big job: sort my downloads", true)]
    [InlineData("12 plus 30", true)]
    [InlineData("Why, what are you making?", false)]
    [InlineData("I think we should eat now", false)]
    [InlineData("Did you see that?", false)]
    [InlineData("That was a good film.", false)]
    [InlineData("Yes.", false)]
    [InlineData("Times two.", true)]
    [InlineData("plus 5", true)]
    [InlineData("Two times, I think.", false)]
    [InlineData("YouTube in the first and Wikipedia in the second.", true)]
    [InlineData("YouTube and Wikipedia.", false)]
    public void WhileAwakeOnlyACommandNeedsNoName(string said, bool isCommand) => Assert.Equal(isCommand, SpeechGate.IsCommand(said));

    [Fact]
    public void ItGoesToSleepWhenTold()
    {
        foreach (var bye in new[] { "Go to sleep.", "Stop listening", "That's all.", "Goodbye!" }) Assert.True(SpeechGate.IsGoodbye(bye), bye);
        Assert.False(SpeechGate.IsGoodbye("put the PC to sleep"));
    }

    [Theory]
    [InlineData("open calculator and add 3 and 4", "open calculator|add 3 and 4")]
    [InlineData("open calculator and multiply 25 by 4", "open calculator|multiply 25 by 4")]
    [InlineData("open calculator and add 15, 27 and 8", "open calculator|add 15, 27 and 8")]
    [InlineData("add milk and eggs to my list", "add milk and eggs to my list")]
    [InlineData("turn on dark mode and night light", "turn on dark mode|turn on night light")]
    [InlineData("type \"a, b and c\" and press enter", "type \"a, b and c\"|press enter")]
    [InlineData("open the invoice, archive it then go back", "open the invoice|archive it|go back")]
    public void PartsOfARequest(string said, string parts) => Assert.Equal(parts.Split('|'), Clauses.Split(said));

    [Fact]
    public void EveryLanguageKnowsTheBasics()
    {
        Assert.True(Lexicon.All.Count >= 10);
        Assert.Equal("en", Lexicon.All[0].Code);
        foreach (var lexicon in Lexicon.All)
        {
            Assert.True(lexicon.Yes.Count > 0 && lexicon.No.Count > 0 && lexicon.Verbs.Count > 0, lexicon.Name);
            foreach (var harm in new[] { Harm.Loss, Harm.Reach, Harm.Money, Harm.Access, Harm.Session }) Assert.True(lexicon.Harms.ContainsKey(harm), $"{lexicon.Name}: {harm}");
        }
    }
}
