using Tasklark.Voice;

namespace Tasklark.Tests;

/// <summary>Voice is switched on and off while its files still load: nothing may listen afterwards, and never two at once.</summary>
public class KeptTests
{
    private sealed class Ear(List<Ear> all) : IDisposable
    {
        public bool IsGone { get; private set; }
        public void Dispose() { lock (all) IsGone = true; }
    }

    private readonly List<Ear> _all = [];
    private readonly Kept<Ear> _kept = new();
    /// <summary>Loading takes until this is let go.</summary>
    private readonly SemaphoreSlim _files = new(0);
    private int _most;

    private Ear Load()
    {
        _files.Wait(TimeSpan.FromSeconds(10));
        lock (_all)
        {
            var ear = new Ear(_all);
            _all.Add(ear);
            _most = Math.Max(_most, _all.Count(e => !e.IsGone));
            return ear;
        }
    }

    private async Task Until(Func<bool> isSo)
    {
        for (var i = 0; i < 500 && !Says(); i++) await Task.Delay(10);
        Assert.True(Says());
        bool Says() { lock (_all) return isSo(); }
    }

    [Fact]
    public async Task OffWhileItLoadsLeavesNothing()
    {
        var on = _kept.GetAsync(Load);
        _kept.Drop();
        Assert.False(_kept.IsWanted);
        _files.Release();
        Assert.Null(await on);
        Assert.Null(_kept.Now);
        Assert.False(_kept.HasFailed);
        await Until(() => _all is [{ IsGone: true }]);
    }

    [Fact]
    public async Task OnAgainAtOnceGivesOneAndNotTwo()
    {
        var first = _kept.GetAsync(Load);
        _kept.Drop();
        var second = _kept.GetAsync(Load);
        _files.Release(2);
        Assert.Null(await first);
        var ear = Assert.IsType<Ear>(await second);
        Assert.Same(ear, _kept.Now);
        Assert.False(ear.IsGone);
        Assert.Equal((2, 1), (_all.Count, _most));
        _kept.Drop();
        Assert.Null(_kept.Now);
        await Until(() => _all.All(e => e.IsGone));
    }

    [Fact]
    public async Task WhoeverAsksMeanwhileGetsTheSame()
    {
        var both = new[] { _kept.GetAsync(Load), _kept.GetAsync(Load) };
        Assert.Null(_kept.Now);
        _files.Release();
        var got = await Task.WhenAll(both);
        Assert.Same(got[0], got[1]);
        Assert.Same(got[0], await _kept.GetAsync(Load));
        Assert.Single(_all);
    }

    [Fact]
    public async Task ManySwitchesInARowEndAsTheLastOne()
    {
        _files.Release(100);
        var random = new Random(7);
        for (var i = 0; i < 40; i++)
        {
            _ = _kept.GetAsync(Load);
            if (random.Next(2) == 0) await Task.Delay(random.Next(4));
            _kept.Drop();
        }
        await Until(() => _all.All(e => e.IsGone));
        Assert.Null(_kept.Now);
        Assert.NotNull(await _kept.GetAsync(Load));
        Assert.Equal(1, _most);
    }

    [Fact]
    public async Task WhatDoesNotLoadIsToldAndTheNextTryIsNew()
    {
        Assert.Null(await _kept.GetAsync(() => null));
        Assert.True(_kept.HasFailed);
        _kept.Drop();
        Assert.False(_kept.HasFailed);
        _files.Release();
        Assert.NotNull(await _kept.GetAsync(Load));
        _kept.Dispose();
        Assert.True(Assert.Single(_all).IsGone);
        Assert.Null(_kept.Now);
    }
}
