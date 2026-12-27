using global::Windows.Devices.Radios;

namespace Tasklark.Win;

/// <summary>Bluetooth and Wi-Fi, switched by Windows itself: no Settings window, no switch to find.</summary>
public static class Radios
{
    private static Task<IReadOnlyList<Radio>>? _all;
    private static readonly Lock _gate = new();

    /// <summary>Looked up once. Windows lets a desktop app at them without asking anybody.</summary>
    private static IReadOnlyList<Radio> All()
    {
        Task<IReadOnlyList<Radio>> all;
        lock (_gate) all = _all ??= Task.Run(async () =>
        {
            try { return await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed ? (IReadOnlyList<Radio>)[.. await Radio.GetRadiosAsync()] : []; }
            catch (Exception e) { Log.Write("radio", e.GetType().Name + ": " + e.Message); return []; }
        });
        return all.Wait(3000) ? all.Result : [];
    }

    private static RadioKind KindOf(string kind) => kind == "Bluetooth" ? RadioKind.Bluetooth : RadioKind.WiFi;

    public static bool Has(string kind) => All().Any(r => r.Kind == KindOf(kind));

    public static StepResult Set(string kind, bool on)
    {
        var radios = All().Where(r => r.Kind == KindOf(kind)).ToList();
        if (radios.Count == 0) return StepResult.Failed($"This PC has no {kind}.");
        var (state, word) = on ? (RadioState.On, "on") : (RadioState.Off, "off");
        if (radios.All(r => r.State == state)) return StepResult.Told($"{kind} is already {word}.");
        try
        {
            foreach (var radio in radios)
            {
                var setting = radio.SetStateAsync(state).AsTask();
                if (!setting.Wait(5000) || setting.Result != RadioAccessStatus.Allowed) return StepResult.Failed($"Windows did not turn {kind} {word}. Airplane mode may be on.");
            }
        }
        catch (AggregateException e)
        {
            Log.Write("radio", e.InnerException?.Message ?? e.Message);
            lock (_gate) _all = null;
            return StepResult.Failed($"Windows did not turn {kind} {word}.");
        }
        return StepResult.Told($"{kind} is {word}.");
    }
}
