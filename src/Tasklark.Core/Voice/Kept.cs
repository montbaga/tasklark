using Tasklark.Win;

namespace Tasklark.Voice;

/// <summary>
/// Something large that is loaded when it is first wanted, and let go when it is not wanted any more, also while it still
/// loads. There is never a second one next to it: two ears would do everything twice.
/// </summary>
public sealed class Kept<T> : IDisposable where T : class, IDisposable
{
    private readonly Lock _gate = new();
    private Task<T?>? _loading;
    private Task _leaving = Task.CompletedTask;

    /// <summary>What is there now; null while it still loads.</summary>
    public T? Now { get { lock (_gate) return _loading is { IsCompletedSuccessfully: true } done ? done.Result : null; } }
    /// <summary>It is there, or on its way.</summary>
    public bool IsWanted { get { lock (_gate) return _loading is not null; } }
    /// <summary>It was to be there, and did not load.</summary>
    public bool HasFailed { get { lock (_gate) return _loading is { IsCompleted: true } done && (!done.IsCompletedSuccessfully || done.Result is null); } }

    /// <summary>`load` runs only if it is not there yet. Null when it did not load, and also when it was let go before it was there.</summary>
    public async Task<T?> GetAsync(Func<T?> load)
    {
        Task<T?> mine;
        lock (_gate)
        {
            var before = _leaving;
            mine = _loading ??= Task.Run(async () => { await before; return load(); });
        }
        var it = await mine;
        lock (_gate) return ReferenceEquals(mine, _loading) ? it : null;
    }

    public void Drop()
    {
        lock (_gate)
        {
            if (_loading is not { } old) return;
            _loading = null;
            var before = _leaving;
            _leaving = Task.Run(async () =>
            {
                await before;
                try { (await old)?.Dispose(); }
                catch (Exception e) { Log.Write("voice", e.ToString()); }
            });
        }
    }

    /// <summary>At the end of the app, which does not wait for what still loads.</summary>
    public void Dispose()
    {
        var it = Now;
        lock (_gate) _loading = null;
        it?.Dispose();
    }
}
