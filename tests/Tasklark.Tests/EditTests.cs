using System.Text.RegularExpressions;

namespace Tasklark.Tests;

/// <summary>Changing a text by voice, in the field it stands in.</summary>
public class EditTests
{
    [Theory]
    [InlineData("replace Friday with Monday", EditAct.Swap, "Friday", "Monday")]
    [InlineData("replace the word cat by dog", EditAct.Swap, "cat", "dog")]
    [InlineData("add a line that says dinner is included", EditAct.Append, "", "Dinner is included")]
    [InlineData("write another sentence saying we look forward to it", EditAct.Append, "", "We look forward to it")]
    [InlineData("add see you soon at the end", EditAct.Append, "", "See you soon")]
    [InlineData("write good morning at the top of the note", EditAct.Prepend, "", "Good morning")]
    [InlineData("delete the last sentence", EditAct.Cut, "last sentence", "")]
    [InlineData("remove the word please", EditAct.Cut, "please", "")]
    [InlineData("make the first line bold", EditAct.Style, "first line", "bold")]
    [InlineData("underline the word report", EditAct.Style, "report", "underlined")]
    public void AChangeToTheText(string said, EditAct act, string old, string @new)
    {
        var edit = EditWords.Parse(said);
        Assert.Equal((act, old, @new), (edit!.Act, edit.Old, edit.New));
    }

    [Theory]
    [InlineData("make it bold")]
    [InlineData("replace it with a photo")]
    [InlineData("add a greeting at the end")]
    [InlineData("delete the last message")]
    [InlineData("add milk to the end of the list")]
    [InlineData("remove the filter")]
    [InlineData("make the window smaller")]
    public void NoChangeToTheText(string said) => Assert.Null(EditWords.Parse(said));

    private const string Letter = "Dear team, our meeting is on Friday at 10.\nPlease bring the report. Fridays are busy.";

    private static Rig Note(string text) => new(new SimWindow("Notepad", "notepad.exe", "Dear team - Notepad").Add("button", "File").Add("button", "Writing tools")
        .Add("document", "Text editor", with: e => e with { Value = text, Focused = true, Bounds = new Box(0, 100, 1200, 800) }));

    [Theory]
    [InlineData("change Friday to Monday", "Dear team, our meeting is on Monday at 10.\nPlease bring the report. Fridays are busy.")]
    [InlineData("replace the word report with slides", "Dear team, our meeting is on Friday at 10.\nPlease bring the slides. Fridays are busy.")]
    [InlineData("add a line that says lunch is included, no wait, dinner is included", Letter + "\nDinner is included")]
    [InlineData("delete the last sentence", "Dear team, our meeting is on Friday at 10.\nPlease bring the report. ")]
    [InlineData("write hello at the top", "Hello\n" + Letter)]
    public async Task TheTextIsChanged(string said, string after)
    {
        var rig = Note(Letter);
        Assert.Equal(OutcomeKind.Done, (await rig.Run(said)).Kind);
        Assert.Equal(after, rig.Desktop.Windows[0].ValueOf("Text editor"));
        Assert.Empty(rig.Model.Asked);
        Assert.Empty(rig.Person.Harms);
    }

    [Fact]
    public async Task WordsThatAreNotThereArePassedOn()
    {
        var rig = Note(Letter);
        rig.Session.HasHelp = () => true;
        Assert.True(await rig.Run("change Tuesday to Monday") is { Kind: OutcomeKind.Failed, CanPassOn: true });
        Assert.True(await rig.Run("replace Tuesday with Monday") is { Kind: OutcomeKind.Failed, CanPassOn: true });
        Assert.Empty(rig.Did);
    }

    [Fact]
    public async Task ANewLineInAMessageIsAskedAboutSinceItCanSend()
    {
        var rig = new Rig(new SimWindow("WhatsApp", "WhatsApp.exe", "WhatsApp").Add("document", "Type a message", with: e => e with { Value = "On my way", Focused = true, Bounds = new Box(0, 800, 900, 80) }));
        rig.Person.Confirms = false;
        await rig.Run("add a line that says see you soon");
        Assert.Equal([Harm.Reach], rig.Person.Harms);
        Assert.Empty(rig.Did);
    }

    [Theory]
    [InlineData("make the text sound friendlier and add a greeting at the end")]
    [InlineData("rewrite this mail in a more formal tone")]
    [InlineData("fix the spelling")]
    [InlineData("make it sound more polite")]
    [InlineData("translate the text into French")]
    public void OtherWordsForATextNeedAGoodWriter(string said) => Assert.True(BigWork.Looks(said));

    [Theory]
    [InlineData("make the window shorter")]
    [InlineData("make it bigger")]
    [InlineData("check the mail")]
    [InlineData("make the text bigger")]
    [InlineData("change Friday to Monday")]
    public void TheseDoNot(string said) => Assert.False(BigWork.Looks(said));
}
