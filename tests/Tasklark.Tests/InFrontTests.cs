namespace Tasklark.Tests;

/// <summary>"Delete the email": in the box of a page, or the one that is open. Never a jump to another app.</summary>
public class InFrontTests
{
    private static Element Page(Element e) => e with { InPage = true };
    private static Func<Element, Element> Has(string value, bool focused = false) => e => e with { InPage = true, Value = value, Focused = focused };

    private static SimWindow SignIn(string email = "", bool focused = false) => new SimWindow("Microsoft Edge", "msedge.exe", "Netflix - Personal - Microsoft Edge")
        .Add("edit", "Address and search bar", with: e => e with { Value = "netflix.com/login" })
        .Add("edit", "Email or mobile number", with: Has(email, focused)).Add("edit", "Password", with: e => e with { InPage = true, IsPassword = true })
        .Add("button", "Sign In", with: Page).Add("link", "Forgot email or password?", with: Page);

    private static SimWindow Form() => new SimWindow("Google Chrome", "chrome.exe", "Sign up - Google Chrome")
        .Add("edit", "Address and search bar", with: e => e with { Value = "example.com/join" })
        .Add("edit", "First name", with: Has("Dana")).Add("edit", "Last name", with: Has("Berg")).Add("edit", "Email address", with: Has("dana@example.com"))
        .Add("edit", "Mobile", with: Has("2900")).Add("edit", "City", with: Has("Riga")).Add("edit", "Search this site", with: Has("shoes")).Add("button", "Join", with: Page);

    private static SimWindow Gmail(string title = "Lunch on Friday - dana@example.com - Gmail - Google Chrome", string address = "mail.google.com/mail/u/0/#inbox/F1") => new SimWindow("Google Chrome", "chrome.exe", title)
        .Add("edit", "Address and search bar", with: e => e with { Value = address }).Add("edit", "Search mail", with: Page)
        .Add("button", "Back to Inbox", with: Page).Add("button", "Archive", with: Page).Add("button", "Report spam", with: Page).Add("button", "Delete", with: Page).Add("button", "Mark as unread", with: Page)
        .Add("button", "Print all", with: Page).Add("button", "Reply", with: Page).Add("button", "Forward", with: Page);

    private static async Task<Rig> Run(SimWindow window, params string[] said)
    {
        var rig = new Rig(window);
        rig.Session.HasHelp = () => false;
        foreach (var one in said)
        {
            rig.Model.Picks.TryAdd(one, (null, 0.9));
            await rig.Run(one);
        }
        return rig;
    }

    // The box of a page ------------------------------------------------------------------------

    [Theory]
    [InlineData("delete email")]
    [InlineData("delete the email")]
    [InlineData("delete email that was in the opened screen")]
    [InlineData("delete the email on this page")]
    [InlineData("delete email address")]
    [InlineData("delete my email id")]
    [InlineData("remove the email that I typed")]
    [InlineData("clear the email field")]
    [InlineData("clear email")]
    [InlineData("erase the email from the box")]
    [InlineData("empty the email box")]
    [InlineData("delete the text in the email field")]
    [InlineData("delete what is in the email box")]
    [InlineData("please delete the wrong email")]
    [InlineData("can you delete the email for me")]
    [InlineData("delete the mobile number")]
    public async Task TheBoxIsEmptiedAndNoAppIsOpened(string said)
    {
        var window = SignIn("dana at example com");
        var rig = await Run(window, said);
        Assert.Equal(["clear Email or mobile number"], rig.Did);
        Assert.Equal("", window.ValueOf("Email or mobile number"));
        Assert.DoesNotContain(rig.Person.Questions, q => q.StartsWith("Clear", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("delete it")]
    [InlineData("clear it")]
    [InlineData("erase that")]
    [InlineData("delete the text")]
    [InlineData("clear the text")]
    [InlineData("delete everything")]
    [InlineData("clear the field")]
    [InlineData("delete what I typed")]
    [InlineData("remove what you wrote")]
    [InlineData("clear")]
    public async Task ItIsTheFieldThatIsWorkedIn(string said)
    {
        var window = SignIn("wrong", focused: true);
        var rig = await Run(window, said);
        Assert.Equal(["clear Email or mobile number"], rig.Did);
    }

    [Theory]
    [InlineData("delete the first name", "First name")]
    [InlineData("clear last name", "Last name")]
    [InlineData("delete the surname", "Last name")]
    [InlineData("clear the city", "City")]
    [InlineData("delete the phone number", "Mobile")]
    [InlineData("clear the search box", "Search this site")]
    [InlineData("clear the search", "Search this site")]
    [InlineData("remove the email address", "Email address")]
    [InlineData("wipe the address bar", "Address and search bar")]
    public async Task TheRightBoxOfMany(string said, string field)
    {
        var rig = await Run(Form(), said);
        Assert.Equal([$"clear {field}"], rig.Did);
    }

    [Fact]
    public async Task ThePasswordBoxCanBeEmptied()
    {
        var rig = await Run(SignIn("dana@example.com"), "delete the password");
        Assert.Equal(["clear Password"], rig.Did);
    }

    [Theory]
    [InlineData("clear the email field")]
    [InlineData("delete email")]
    [InlineData("that email is wrong, delete it")]
    public async Task AnEmptyBoxIsSaidToBeEmpty(string said)
    {
        var rig = new Rig(SignIn());
        Assert.Contains("empty already", (await rig.Run(said)).Message);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task ALongTextGoesOnlyAfterAYes()
    {
        var note = new SimWindow("Notepad", "notepad.exe", "Plan - Notepad").Add("document", "Text editor", with: e => e with { Focused = true, Value = new string('a', 300), Bounds = new Box(0, 100, 1200, 800) });
        var rig = new Rig(note);
        rig.Person.Confirms = false;
        await rig.Run("delete all the text");
        Assert.Empty(rig.Did);
        Assert.Equal([Harm.Loss], rig.Person.Harms);
    }

    [Fact]
    public async Task DeleteItIsNoWayToLoseANote()
    {
        var note = new SimWindow("Notepad", "notepad.exe", "Plan - Notepad").Add("document", "Text editor", with: e => e with { Focused = true, Value = "Short plan", Bounds = new Box(0, 100, 1200, 800) });
        Assert.Empty((await Run(note, "delete it")).Did);
    }

    [Fact]
    public async Task DeleteItAfterTypingTakesBackWhatWasTyped()
    {
        var note = new SimWindow("Notepad", "notepad.exe", "Plan - Notepad").Add("document", "Text editor", with: e => e with { Focused = true, Value = "Short plan. ", Bounds = new Box(0, 100, 1200, 800) });
        await Run(note, "type see you at noon", "delete that");
        Assert.Equal("Short plan. ", note.ValueOf("Text editor"));
    }

    [Theory]
    [InlineData("reset my password")]
    [InlineData("clean up the text")]
    [InlineData("clear history")]
    [InlineData("clear the filters")]
    [InlineData("delete the photo")]
    [InlineData("delete my account")]
    [InlineData("login page")]
    [InlineData("city hall")]
    [InlineData("email settings")]
    [InlineData("name tag")]
    [InlineData("add phone Dana to the list")]
    [InlineData("write message saying hello to them")]
    [InlineData("the city is wrong")]
    public async Task TheseLeaveTheFieldsAlone(string said)
    {
        var window = Form().Add("edit", "Search history", with: Has("old")).Add("edit", "Account number", with: Has("12")).Add("edit", "Password", with: e => e with { InPage = true, IsPassword = true }).Add("edit", "Message", with: Has("Hello"));
        var before = window.Items.Select(i => i.Value).ToList();
        try { await Run(window, said); } catch (InvalidOperationException) { }
        Assert.Equal(before, window.Items.Select(i => i.Value));
    }

    [Theory]
    [InlineData("rub out the email")]
    [InlineData("get rid of the email")]
    [InlineData("that email is wrong, delete it")]
    [InlineData("the email is not right, clear it")]
    public async Task OtherWordsForTheSame(string said) => Assert.Equal(["clear Email or mobile number"], (await Run(SignIn("wrong"), said)).Did);

    // Addresses ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("john dot smith at gmail dot com", "john.smith@gmail.com")]
    [InlineData("john dot smith at the rate gmail dot com", "john.smith@gmail.com")]
    [InlineData("John.Smith at the rate of gmail.com", "john.smith@gmail.com")]
    [InlineData("john smith at gmail dot com", "johnsmith@gmail.com")]
    [InlineData("john underscore smith 22 at yahoo dot co dot in", "john_smith22@yahoo.co.in")]
    [InlineData("john dash smith at sign outlook dot com", "john-smith@outlook.com")]
    [InlineData("j dot smith one two three at hot mail dot com", "j.smith123@hotmail.com")]
    [InlineData("J-O-H-N at gmail.com", "john@gmail.com")]
    [InlineData("j o h n double t at gmail dot com", "johntt@gmail.com")]
    [InlineData("b for bravo k as in kilo at icloud dot com", "bk@icloud.com")]
    [InlineData("john smith all small letters no spaces at gmail dot com", "johnsmith@gmail.com")]
    [InlineData("john.smith@gmail.com", "john.smith@gmail.com")]
    [InlineData("john dot smith nineteen ninety at g mail dot com", "john.smith1990@gmail.com")]
    [InlineData("anna at my company dot com", "anna@mycompany.com")]
    [InlineData("john.smith at the rategmail.com", "john.smith@gmail.com")]
    [InlineData("john.smith at therate gmail.com", "john.smith@gmail.com")]
    [InlineData("Annaberg at therateyahoo.com", "annaberg@yahoo.com")]
    [InlineData("ravi.kumar at theratoutlook.com", "ravi.kumar@outlook.com")]
    [InlineData("ravi.kumar at the ratofoutlook.com", "ravi.kumar@outlook.com")]
    [InlineData("ravi.kumar at the rate ofoutlook.com", "ravi.kumar@outlook.com")]
    [InlineData("ravi.kumar at the ratooutlook.com", "ravi.kumar@outlook.com")]
    [InlineData("sofia at the ratemycompany.com", "sofia@mycompany.com")]
    [InlineData("tom at live.com", "tom@live.com")]
    [InlineData("tom at redhat.com", "tom@redhat.com")]
    public void ASpokenAddress(string said, string address) => Assert.Equal(address, Spoken.Address(said, isForMail: true));

    [Theory]
    [InlineData("see you at noon")]
    [InlineData("look at example.com")]
    [InlineData("we meet at the station dot")]
    [InlineData("buy it at shop dot com")]
    [InlineData("send me an email at gmail dot com")]
    [InlineData("hello")]
    public void NoAddress(string said) => Assert.Null(Spoken.Address(said));

    [Theory]
    [InlineData("two nine double four one", "29441")]
    [InlineData("plus three seven one 2 9 1", "+371291")]
    [InlineData("oh seven seven", "077")]
    [InlineData("four guests", null)]
    public void ASpokenNumber(string said, string? number) => Assert.Equal(number, Spoken.Number(said));

    [Theory]
    [InlineData("enter email john dot smith at the rate gmail dot com")]
    [InlineData("enter my email john dot smith at gmail dot com")]
    [InlineData("type john dot smith at gmail dot com in the email field")]
    [InlineData("type email address john.smith@gmail.com")]
    [InlineData("my email is john dot smith at gmail dot com")]
    [InlineData("email john dot smith at gmail dot com")]
    [InlineData("email id john dot smith at the rate gmail dot com")]
    [InlineData("the email is john dot smith at gmail dot com")]
    [InlineData("change the email to john dot smith at gmail dot com")]
    [InlineData("sign in with john dot smith at gmail dot com")]
    [InlineData("fill in the email with john dot smith at gmail dot com")]
    public async Task AnAddressGoesIntoItsFieldInPlaceOfTheOldOne(string said)
    {
        var window = SignIn("wrong@example.com");
        var rig = await Run(window, said);
        Assert.Equal("john.smith@gmail.com", window.ValueOf("Email or mobile number"));
        Assert.Equal(["type \"john.smith@gmail.com\" into Email or mobile number"], rig.Did);
    }

    [Fact]
    public async Task WrongAddressDeletedAndSaidAgain()
    {
        var window = SignIn();
        await Run(window, "enter email john at yahoo dot com", "delete it", "enter email dana dot berg at the rate gmail dot com");
        Assert.Equal("dana.berg@gmail.com", window.ValueOf("Email or mobile number"));
    }

    [Theory]
    [InlineData("enter email dana at gmail dot com and click sign in")]
    [InlineData("my email is dana at gmail dot com and then press sign in")]
    public async Task TheAddressAndThenTheButton(string said)
    {
        var rig = await Run(SignIn(), said);
        Assert.Equal(["type \"dana@gmail.com\" into Email or mobile number", "click Sign In"], rig.Did);
    }

    [Theory]
    [InlineData("my name is Dana", "First name")]
    [InlineData("first name Mara", "First name")]
    [InlineData("enter city Liepaja", "City")]
    [InlineData("city is Liepaja", "City")]
    [InlineData("enter phone number two nine double four", "Mobile")]
    public async Task OtherFieldsByTheirNames(string said, string field)
    {
        var window = Form();
        if (said == "my name is Dana") window.Items.RemoveAll(i => i.Label == "Last name");
        var rig = await Run(window, said);
        Assert.EndsWith($"into {field}", Assert.Single(rig.Did));
    }

    [Theory]
    [InlineData("enter emailmara.berg at the rate gmail.com")]
    [InlineData("my emailmara.berg at gmail.com")]
    [InlineData("type mara.berg at the rategmail.com")]
    [InlineData("enter mara dot berg at gmail dot com")]
    public async Task AnAddressDoesNotGoIntoTheName(string said)
    {
        var window = Form();
        window.Set("First name", e => e with { Focused = true });
        await Run(window, said);
        Assert.Equal(("Dana", "mara.berg@gmail.com"), (window.ValueOf("First name"), window.ValueOf("Email address")));
    }

    [Theory]
    [InlineData("my name is Dana")]
    [InlineData("my email is dana at gmail dot com")]
    public async Task WithoutSuchAFieldNothingIsDone(string said)
    {
        var rig = new Rig(new SimWindow("Visual Studio Code", "Code.exe", "main.js").Add("button", "Account and usage, dana@example.com").Add("edit", "Search").Add("tab", "names.txt"));
        Assert.Contains("I see no field", (await rig.Run(said)).Message);
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task APageThatIsNotReadableYetGetsAMoment()
    {
        var window = new SimWindow("Google Chrome", "chrome.exe", "Sign in - Google Chrome").Add("edit", "Address and search bar");
        var rig = new Rig(window);
        var looks = 0;
        rig.Desktop.BeforeRead = () => { if (++looks == 3) window.Add("edit", "Full name", with: Page).Add("edit", "Email", with: Page).Add("button", "Send", with: Page); };
        await rig.Run("my name is Mara Berg");
        Assert.Equal(["type \"Mara Berg\" into Full name"], rig.Did);
    }

    [Fact]
    public async Task ASecondAddressInAMailStaysBesideTheFirst()
    {
        var mail = new SimWindow("Outlook (new)", "olk.exe", "New message - Outlook").Add("edit", "To", with: e => e with { Value = "sam@example.com; ", Focused = true });
        await Run(mail, "type dana at example dot com");
        Assert.Equal("sam@example.com; dana@example.com", mail.ValueOf("To"));
    }

    [Fact]
    public async Task SeveralFieldsInOneGo()
    {
        var window = Form();
        await Run(window, "enter first name Mara, city Liepaja and email mara at gmail dot com");
        Assert.Equal(("Mara", "Liepaja", "mara@gmail.com"), (window.ValueOf("First name"), window.ValueOf("City"), window.ValueOf("Email address")));
    }

    [Theory]
    [InlineData("enter password hunter2")]
    [InlineData("password hunter2")]
    [InlineData("my password is hunter2")]
    public async Task APasswordIsNeverTypedAndNeverPassedOn(string said)
    {
        var rig = new Rig(new SimWindow("Microsoft Edge", "msedge.exe", "Netflix - Microsoft Edge").Add("edit", "Email or mobile number", with: Has("", true)));
        rig.Session.HasHelp = () => true;
        var end = await rig.Run(said);
        Assert.Contains("yourself", end.Message);
        Assert.False(end.CanPassOn);
        Assert.Empty(rig.Did);
        Assert.Empty(rig.Model.Asked);
    }

    // The mail that is open -------------------------------------------------------------------------

    [Theory]
    [InlineData("delete email", "Delete")]
    [InlineData("delete the email", "Delete")]
    [InlineData("delete email that was in the opened screen", "Delete")]
    [InlineData("delete the email I'm looking at", "Delete")]
    [InlineData("delete the open email", "Delete")]
    [InlineData("archive the email", "Archive")]
    [InlineData("archive email", "Archive")]
    [InlineData("mark the email as unread", "Mark as unread")]
    [InlineData("reply to the email", "Reply")]
    [InlineData("forward the email", "Forward")]
    [InlineData("print the email", "Print all")]
    [InlineData("report the email as spam", "Report spam")]
    public async Task TheMailInTheBrowserIsTheOne(string said, string button)
    {
        foreach (var window in new[] { Gmail(), Gmail("Lunch on Friday - Google Chrome", "mail.example.org/x"), Gmail("(2) Lunch | Company post - Google Chrome", "post.example.org") })
        {
            var rig = new Rig(window);
            rig.Session.HasHelp = () => false;
            rig.Model.Picks[said] = (button, 0.95);
            await rig.Run(said);
            Assert.Equal([$"click {button}"], rig.Did);
            if (button == "Delete") Assert.Contains(Harm.Loss, rig.Person.Harms);
        }
    }

    [Theory]
    [InlineData("delete the email")]
    [InlineData("delete the event")]
    [InlineData("delete the note")]
    [InlineData("delete the message")]
    [InlineData("delete the song")]
    [InlineData("delete the reminder")]
    [InlineData("archive the email")]
    [InlineData("print the note")]
    [InlineData("edit the event")]
    [InlineData("delete the chat that's open on the screen")]
    public async Task WithNothingLikeItInFrontNoAppIsOpened(string said) =>
        Assert.DoesNotContain((await Run(new SimWindow("Google Chrome", "chrome.exe", "Weather - Google Chrome").Add("button", "Today", with: Page), said)).Did, d => d.StartsWith("open", StringComparison.Ordinal));

    [Theory]
    [InlineData("Google Keep - Google Chrome", "delete the note")]
    [InlineData("WhatsApp - Google Chrome", "delete the chat")]
    [InlineData("WhatsApp - Google Chrome", "check my messages")]
    [InlineData("Shopping | Trello - Google Chrome", "open my to do list")]
    [InlineData("Spotify - Web Player - Google Chrome", "play the song")]
    [InlineData("Dana Berg - Outlook - Google Chrome", "archive the email")]
    [InlineData("November 2026 - Google Calendar - Google Chrome", "delete the event")]
    public async Task OpenInTheBrowserIsOpenEnough(string title, string said) =>
        Assert.DoesNotContain((await Run(new SimWindow("Google Chrome", "chrome.exe", title).Add("button", "More", with: Page), said)).Did, d => d.StartsWith("open", StringComparison.Ordinal));

    [Theory]
    [InlineData("change my email", "Change email")]
    [InlineData("add an event", "Add event")]
    [InlineData("verify my email", "Verify email")]
    [InlineData("resend the email", "Resend email")]
    [InlineData("update the email address", "Update")]
    [InlineData("add a note", "Add note")]
    public async Task AButtonOfThePageGoesBeforeAnApp(string said, string button)
    {
        var rig = new Rig(new SimWindow("Google Chrome", "chrome.exe", "Account - Google Chrome").Add("button", button, with: Page).Add("link", "Help", with: Page));
        rig.Model.Picks[said] = (button, 0.95);
        await rig.Run(said);
        Assert.Equal([$"click {button}"], rig.Did);
    }

    [Theory]
    [InlineData("check my email")]
    [InlineData("open my mail")]
    [InlineData("show me my inbox")]
    [InlineData("delete the email from Sam")]
    [InlineData("write an email to Sam")]
    public async Task FromElsewhereTheMailAppIsOpened(string said) =>
        Assert.StartsWith("open Outlook", (await Run(new SimWindow("Google Chrome", "chrome.exe", "Weather - Google Chrome").Add("button", "Today", with: Page), said)).Did[0]);
}
