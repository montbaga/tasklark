using System.Windows.Threading;
using Tasklark.Models;
using Tasklark.Win;

namespace Tasklark.App;

/// <summary>When Tasklark looks for a new version, tells of one, and lets it take its place: never in the middle of something.</summary>
public sealed class Updater
{
    private readonly Host _host;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private DateTime _nextLook = DateTime.Now + TimeSpan.FromMinutes(1);
    private bool _stopped;

    public Updates Updates { get; }
    /// <summary>Somebody asked for the new version, and it is on its way.</summary>
    public bool IsBusy { get; private set; }
    /// <summary>It is here, and waits until nothing else runs.</summary>
    public bool Waits { get; private set; }

    private Settings S => _host.Settings;

    public Updater(Host host)
    {
        _host = host;
        var now = typeof(Updater).Assembly.GetName().Version!;
        Updates = new Updates(now);
#if DEBUG
        // For trying it out with releases of one's own.
        if (Environment.GetEnvironmentVariable("TASKLARK_UPDATES") is { Length: > 0 } place) Updates = new Updates(now, api: place + "latest", files: place + "files/");
#endif
        Updates.Changed += () => _ui.BeginInvoke(_host.ShowUpdate);
        Task.Run(Updates.Tidy);
    }

    /// <summary>From the timer that ticks each minute.</summary>
    public void WhenIdle()
    {
        if (StorePackage.IsHere || !S.LookForUpdates || !S.SetupDone || !Install.IsHome || IsBusy || DateTime.Now < _nextLook) return;
        // The clock may have been wrong when it looked last.
        if (S.LookedForUpdates is { } last && last <= DateTime.Now && DateTime.Now - last < TimeSpan.FromDays(1)) { _nextLook = last.AddDays(1); return; }
        _ = LookAsync();
    }

    public async Task LookAsync()
    {
        await Updates.AskAsync();
        _nextLook = DateTime.Now + (Updates.Problem is null ? TimeSpan.FromDays(1) : TimeSpan.FromHours(1));
        // After a restart nobody would know of a new one, so only the answer that there is none counts for the day.
        if (Updates.State != UpdateState.Newest) return;
        S.LookedForUpdates = DateTime.Now;
        S.Save();
    }

    /// <summary>One line, once for each version, when something was just done and nothing else is going on.</summary>
    public async void Tell()
    {
        if (Updates.New is not { } release || S.ToldUpdate == release.Name || IsBusy) return;
        await Task.Delay(2500);
        if (IsBusy || S.ToldUpdate == release.Name || _host.IsBusy || !_host.Bar.IsQuiet) return;
        S.ToldUpdate = release.Name;
        S.Save();
        _host.Bar.Say(S.VoiceOn ? $"{release.Name} is here. Say \u201Cupdate yourself\u201D." : $"{release.Name} is here. Right-click the bird.");
    }

    /// <summary>What was said about its own version.</summary>
    public async void Answer(UpdateAsk ask, bool isSure)
    {
        if (ask == UpdateAsk.Which) { _host.Bar.Say($"I am on version {Updates.Now.ToString(3)}."); return; }
        if (StorePackage.IsHere) { _host.Bar.Say("The Microsoft Store keeps me up to date by itself."); return; }
        // A film may say it. What goes to the internet has to be asked for by name.
        if (!isSure) { _host.Bar.Say($"Say \u201C{_host.Voice.Name.Name}, update yourself\u201D."); return; }
        if (ask == UpdateAsk.Update) { await UpdateAsync(); return; }
        if (IsBusy) { _host.Bar.Say($"{Updates.New?.Name} is on its way."); return; }
        _host.Bar.Say("Looking for a new version\u2026");
        await LookAsync();
        _host.Bar.Say(Updates.New is { } release ? $"{release.Name} is here. Say \u201Cupdate yourself\u201D." : Found);
    }

    private string Found => Updates.Problem ?? $"I am up to date: {Updates.Now.ToString(3)}.";

    /// <summary>One click, or "update yourself": it gets the new version, waits until nothing runs, and lets it take over.</summary>
    public async Task UpdateAsync()
    {
        if (IsBusy) { _host.Bar.Say(Waits ? "It starts as soon as nothing else runs." : $"{Updates.New?.Name ?? "It"} is on its way."); return; }
        (IsBusy, _stopped) = (true, false);
        try
        {
            if (Updates.New is null)
            {
                _host.Bar.Say("Looking for a new version\u2026");
                await LookAsync();
            }
            if (Updates.New is not { } release) { _host.Bar.Say(Found); return; }
            _host.Bar.Say($"Getting {release.Name}. You can go on.");
            var setup = await Updates.GetAsync();
            Waits = setup is not null;
            _host.ShowUpdate();
            while (!_stopped && setup is not null && (_host.IsBusy || !_host.Bar.IsQuiet)) await Task.Delay(300);
            if (_stopped) { _host.Bar.Say("Stopped. \u201CUpdate yourself\u201D goes on with it."); return; }
            if (setup is not null)
            {
                _host.Bar.Say($"Changing to {release.Name}. One moment\u2026");
                await Updates.PlaceAsync(setup);
            }
            // Still here: something was in the way.
            if (Updates.Problem is { } problem) _host.Bar.Say(problem);
        }
        finally
        {
            IsBusy = Waits = false;
            _host.ShowUpdate();
        }
    }

    public void Stop()
    {
        if (!IsBusy || Updates.State == UpdateState.Placing) return;
        _stopped = true;
        Updates.Stop();
    }
}
