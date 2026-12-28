namespace Tasklark.Tests;

/// <summary>The whole jobs again, as far as the rules alone do them: GitHub has no model to ask.</summary>
public class WholeJobTests
{
    public static TheoryData<string> Names => [.. WholeJobs.All.Concat(WholeJobs.Second).Concat(WholeJobs.Third).Where(j => !j.NeedsModel).Select(j => j.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task IsDoneToTheEnd(string name)
    {
        var job = WholeJobs.All.Concat(WholeJobs.Second).Concat(WholeJobs.Third).Single(j => j.Name == name);
        var model = new FakeModel();
        var result = await WholeJobs.RunAsync(job, model);
        Assert.True(result.Verdict == (job.IsTooMuch ? Verdict.GaveUp : Verdict.Right), $"{job.Request}\n{result.Verdict}: {result.Why}\n{string.Join("; ", result.Did)} -> {result.Outcome.Message}\nThe model was asked: {string.Join(" | ", model.Asked)}");
        Assert.Empty(model.Asked);
    }
}
