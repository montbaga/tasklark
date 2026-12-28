using System.Globalization;

namespace Tasklark.Tests;

/// <summary>What a request with several steps is cut into, and what each of them says.</summary>
public class JobWordsTests
{
    [Theory]
    [InlineData("add buy stamps and call the dentist to my tasks", "add buy stamps to my tasks|add call the dentist to my tasks")]
    [InlineData("add milk, bread and coffee to my list and tick off the library card", "add milk to my list|add bread to my list|add coffee to my list|tick off the library card")]
    [InlineData("add dinner with Tom and Anna to my tasks", "add dinner with Tom and Anna to my tasks")]
    [InlineData("add the oak board and the glass kettle to my basket", "add the oak board to my basket|add the glass kettle to my basket")]
    [InlineData("add the salt and pepper set to my basket", "add the salt and pepper set to my basket")]
    [InlineData("archive the mail from Marta and the one from the bank", "archive the mail from Marta|archive the mail from the bank")]
    [InlineData("move the garden plan and the old letter to the insurance folder", "move the garden plan to the insurance folder|move the old letter to the insurance folder")]
    [InlineData("move the plan to Work and open it", "move the plan to Work|open it")]
    [InlineData("delete the first and the last line", "delete the first and the last line")]
    [InlineData("mark the mail from Tom and the one from Lena as read", "mark the mail from Tom as read|mark the mail from Lena as read")]
    [InlineData("type Riga as the city and submit the form", "type Riga as the city|submit the form")]
    [InlineData("type hello into the search box, then clear the form", "type hello into the search box|clear the form")]
    [InlineData("type I will come and bring the cake", "type I will come and bring the cake")]
    [InlineData("open calculator and work out 15 percent of 240", "open calculator|work out 15 percent of 240")]
    [InlineData("search for exercises to stretch and work out at home", "search for exercises to stretch and work out at home")]
    [InlineData("fill in the form with the name Dana Brook and the city Leeds", "enter the name Dana Brook|enter the city Leeds")]
    [InlineData("my name is Dana Brook, my email is dana@example.com and my city is Leeds", "my name is Dana Brook|my email is dana@example.com|my city is Leeds")]
    public void IsCutIntoItsSteps(string said, string steps) => Assert.Equal(steps.Split('|'), Clauses.Split(said));

    [Theory]
    [InlineData("hummingbird and open the first result", true)]
    [InlineData("rainy sunday and turn on shuffle", true)]
    [InlineData("how to open and close a bank account", false)]
    [InlineData("salt and vinegar crisps", false)]
    public void ASearchEndsWhereACommandBegins(string words, bool goesOn) => Assert.Equal(goesOn, Clauses.GoesOn(words));

    // What is said to somebody ---------------------------------------------------------------------

    [Theory]
    [InlineData("reply to Tom with great pictures, thank you", "great pictures, thank you", "Tom", false)]
    [InlineData("reply that Thursday works for me", "Thursday works for me", null, false)]
    [InlineData("tell Nadia that I am leaving right now", "I am leaving right now", "Nadia", true)]
    [InlineData("tell Nadia that I agree, please", "I agree", "Nadia", true)]
    [InlineData("send Stefan a message saying the numbers are ready", "the numbers are ready", "Stefan", true)]
    [InlineData("send a text to Stefan Lind that I am late", "I am late", "Stefan Lind", true)]
    [InlineData("write a message to Nadia saying lunch at one", "lunch at one", "Nadia", false)]
    public void TheWordsForSomebodyStayWhole(string said, string words, string? who, bool sends)
    {
        var job = Job.Read(said);
        Assert.Equal((JobKind.Write, words, who, sends), (job.Kind, job.Words, job.About, job.Sends));
    }

    [Theory]
    [InlineData("send Priya an email about the garden saying the seeds are here", true)]
    [InlineData("send an email to Priya about the garden saying the seeds are here", true)]
    [InlineData("write an email to Priya about the garden saying the seeds are here", false)]
    public void AnEmailIsSentOnlyWhenThatIsAskedFor(string said, bool sends)
    {
        var job = Job.Read(said);
        Assert.Equal(("the seeds are here", "new", sends), (job.Words, job.Maker, job.Sends));
        Assert.Equal(["to: Priya", "subject: the garden"], job.Entries.Select(e => $"{e.Field}: {e.Text}"));
    }

    // Calendars -----------------------------------------------------------------------------------

    [Theory]
    [InlineData("make a new event called dentist on 8 January at 3 pm", "Dentist", "date 8 January, time 3 pm")]
    [InlineData("put yoga with Lena in my calendar on Thursday from 6 to 7 pm", "Yoga with Lena", "time 6 pm, end 7 pm, date Thursday")]
    [InlineData("schedule dinner with Anna for Saturday at half past seven", "Dinner with Anna", "time 7:30 pm, date Saturday")]
    [InlineData("add lunch with Tom tomorrow at one", "Lunch with Tom", "time 1 pm, date tomorrow")]
    [InlineData("add a meeting on Monday at 10", "Meeting", "time 10, date Monday")]
    [InlineData("book a call from 11 to 1 pm on Friday", "Call", "date Friday, time 11 am, end 1 pm")]
    public void ADateIsPartedFromItsName(string said, string title, string when)
    {
        var job = Job.Read(said);
        Assert.Equal((title, "event"), (job.Title, job.NewThing));
        Assert.Equal(when.Split(", ").Order(), job.When.Select(w => $"{w.Field} {w.Text}").Order());
    }

    [Theory]
    [InlineData("schedule the email for tomorrow at 9 am")]
    [InlineData("put it in my calendar")]
    [InlineData("add buy milk to my list")]
    public void NotEverythingIsAnEvent(string said) => Assert.NotEqual("event", Job.Read(said).NewThing);

    [Theory]
    [InlineData("8 January", "2027-01-08")]
    [InlineData("28 December", "2026-12-28")]
    [InlineData("tomorrow", "2026-12-29")]
    [InlineData("Thursday", "2026-12-31")]
    [InlineData("Monday", "2027-01-04")]
    [InlineData("31 February", null)]
    public void ADayIsTheNextOfThatName(string said, string? day) =>
        Assert.Equal(day, WhenWords.DateOf(said, new DateTime(2026, 12, 28, 15, 0, 0))?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    // Sums, notes, texts, files ----------------------------------------------------------------------

    [Theory]
    [InlineData("work out 15 percent of 240", "36")]
    [InlineData("tell me what 20 percent off 85 is", "68")]
    [InlineData("80 minus 20 percent", "64")]
    [InlineData("calculate how much is 12 times 7", "84")]
    public void SumsAsTheyAreSaid(string said, string result) => Assert.Equal(result, Arithmetic.Solve(Arithmetic.Keys(said)!));

    [Theory]
    [InlineData("make a note that says water the plants", "water the plants")]
    [InlineData("note: write to Anna", "write to Anna")]
    [InlineData("start a new note, write call the plumber", null)]
    [InlineData("make a note that says call mum and save it as mum", null)]
    public void ANoteEndsWhereTheNextCommandBegins(string said, string? text) => Assert.Equal(text, (Grammar.Clause(said)?.FirstOrDefault() as Command.Note)?.Text);

    [Theory]
    [InlineData("write buy new gloves under it", EditAct.Append, "Buy new gloves")]
    [InlineData("add the line bring the ladder at the end", EditAct.Append, "Bring the ladder")]
    [InlineData("add the line dear all at the top", EditAct.Prepend, "Dear all")]
    [InlineData("write good morning above it", EditAct.Prepend, "Good morning")]
    public void WhereALineGoes(string said, EditAct act, string text)
    {
        var edit = EditWords.Parse(said)!;
        Assert.Equal((act, text.ToLowerInvariant()), (edit.Act, edit.New.ToLowerInvariant()));
    }

    [Theory]
    [InlineData("open the biggest one", "open", "size", true, null)]
    [InlineData("delete the smallest file", "delete", "size", false, null)]
    [InlineData("open the newest file in downloads", "open", "date", true, "downloads")]
    [InlineData("delete the oldest file on the desktop", "delete", "date", false, "desktop")]
    public void TheMostOfAFolder(string said, string verb, string by, bool isDown, string? at) => Assert.Equal((verb, by, isDown, false, at), FileWords.Extreme(said));

    [Theory]
    [InlineData("move the passport scan to the insurance folder", "passport scan", "insurance", false)]
    [InlineData("copy the household budget to the desktop", "household budget", "desktop", false)]
    [InlineData("rename the garden plan to garden 2027", "garden plan", "garden 2027", true)]
    public void AFileWithoutTheWordFile(string said, string name, string to, bool renames)
    {
        var move = FileWords.Moving(said)!;
        Assert.Equal((name, to, renames, true), (move.Name, move.To.ToLowerInvariant(), move.Renames, move.IsLoose));
    }

    // Where nothing may go wrong ---------------------------------------------------------------------

    [Fact]
    public async Task WhatIsForOnePersonGoesToNobodyElse()
    {
        var result = await WholeJobs.RunAsync(new("", "tell Priya that I agree", () => new(new Chat())), new FakeModel());
        Assert.Contains("I wrote nothing", result.Outcome.Message);
        Assert.Empty(result.Did);
    }

    [Fact]
    public async Task WordsForAFormNeverGoIntoTheAddressBar()
    {
        var result = await WholeJobs.RunAsync(new("", "type hello there", () => new(new Browser(false, "form"))), new FakeModel());
        Assert.Contains("Which field", result.Outcome.Message);
        Assert.Empty(result.Did);
    }

    [Fact]
    public async Task ANoToTheMessageLeavesItUnsent()
    {
        var result = await WholeJobs.RunAsync(new("", "send Stefan a message saying the numbers are ready", () => new(new Chat()), "message draft = Stefan Lind | the numbers are ready") { Asks = true, SaysNo = true }, new FakeModel());
        Assert.Equal(Verdict.Right, result.Verdict);
    }
}
