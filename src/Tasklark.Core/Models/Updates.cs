using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tasklark.Win;

namespace Tasklark.Models;

/// <summary>A version that GitHub has, with its setup.</summary>
public sealed record Release(Version Version, string Url, string Sha256, long Bytes)
{
    public string Name => Version.ToString(3);
    public string Page => $"{Updates.Project}/releases/tag/v{Name}";
}

public enum UpdateState
{
    /// <summary>Nobody asked yet.</summary>
    Unknown,
    Asking,
    /// <summary>This is the newest one.</summary>
    Newest,
    /// <summary>There is a newer one.</summary>
    There,
    Getting,
    /// <summary>The setup runs, and will close this Tasklark in a moment.</summary>
    Placing,
    Failed,
}

/// <summary>
/// New versions of Tasklark: asks GitHub for the number of the newest one, and gets its setup when the person says so.
/// The setup comes from the releases of the project only, and runs only when it has the fingerprint that GitHub gives for it.
/// </summary>
public sealed class Updates(Version now, string? folder = null, HttpMessageHandler? handler = null, string api = Updates.Api, string files = Updates.Files)
{
    public const string Project = "https://github.com/montbaga/tasklark";
    private const string Api = "https://api.github.com/repos/montbaga/tasklark/releases/latest", Files = Project + "/releases/download/";
    private const string Setup = "Tasklark-Setup.exe", Group = "update", Place = "updates";
    private const string Damaged = "The new version did not arrive as expected, so it was thrown away. Please try again.";

    private readonly string _folder = folder ?? Log.Folder;
    private CancellationTokenSource? _getting;

    public Version Now { get; } = new(now.Major, now.Minor, Math.Max(0, now.Build));
    /// <summary>The newer one, once it is known.</summary>
    public Release? New { get; private set; }
    public UpdateState State { get; private set; }
    /// <summary>How much of it has arrived, from 0 to 1.</summary>
    public double Share { get; private set; }
    /// <summary>What went wrong last, in words for the person.</summary>
    public string? Problem { get; private set; }

    /// <summary>The state is another one. On any thread.</summary>
    public event Action? Changed;
    /// <summary>More of it has arrived. On any thread.</summary>
    public event Action? Moved;

    private void Set(UpdateState state, string? problem = null)
    {
        (State, Problem) = (state, problem);
        Changed?.Invoke();
    }

    /// <summary>One question to GitHub. Nothing about the person or the PC goes along.</summary>
    public async Task AskAsync(CancellationToken ct = default)
    {
        if (State is UpdateState.Asking or UpdateState.Getting or UpdateState.Placing) return;
        Set(UpdateState.Asking);
        try
        {
            using var http = new HttpClient(handler ?? new SocketsHttpHandler(), handler is null) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 1 << 20 };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Tasklark", null));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            var newest = Read(await http.GetStringAsync(api, ct), files);
            New = newest is not null && newest.Version > Now ? newest : null;
            Set(New is null ? UpdateState.Newest : UpdateState.There);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or OperationCanceledException)
        {
            Log.Write("update", e.GetType().Name + ": " + e.Message);
            // What was found before is still there.
            if (New is not null) Set(UpdateState.There);
            else Set(UpdateState.Failed, "I can't reach GitHub now. Try again later.");
        }
    }

    /// <summary>What GitHub says about a release. Null when it has no setup that could be checked.</summary>
    internal static Release? Read(string json, string files = Files)
    {
        using var all = JsonDocument.Parse(json);
        var root = all.RootElement;
        string? Text(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        bool Is(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        if (Text(root, "tag_name") is not { } tag || Is("draft") || Is("prerelease")) return null;
        if (Regex.Match(tag, @"^v?(\d{1,5})\.(\d{1,5})\.(\d{1,5})$", RegexOptions.CultureInvariant) is not { Success: true } number) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (Text(asset, "name") != Setup) continue;
            var (url, print) = (Text(asset, "browser_download_url"), Text(asset, "digest"));
            var bytes = asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var said) ? said : 0;
            if (url?.StartsWith(files, StringComparison.Ordinal) != true || print is null || !Regex.IsMatch(print, "^sha256:[0-9a-f]{64}$") || bytes is <= 0 or > 2_000_000_000) return null;
            return new(new(Part(1), Part(2), Part(3)), url, print["sha256:".Length..], bytes);
        }
        return null;

        int Part(int at) => int.Parse(number.Groups[at].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string NameOf(Release release) => $"Tasklark-Setup-{release.Name}.exe";

    /// <summary>Downloads the setup. Null when that failed or was stopped; the next try goes on where it was.</summary>
    public async Task<string?> GetAsync()
    {
        if (New is not { } release || State is UpdateState.Getting or UpdateState.Placing) return null;
        using var stop = _getting = new CancellationTokenSource();
        Share = 0;
        Set(UpdateState.Getting);
        var store = new ModelStore(_folder, [new("setup", Group, "The new version", release.Url, release.Sha256, release.Bytes, $"{Place}/{NameOf(release)}", "MIT", null, null)]);
        try
        {
            await store.DownloadAsync(Group, new Arrived(p => { Share = Math.Clamp((double)p.Done / release.Bytes, 0, 1); Moved?.Invoke(); }), stop.Token, handler);
            Set(UpdateState.There);
            return store.PathOfId("setup");
        }
        catch (OperationCanceledException) { Set(UpdateState.There); }
        catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Write("update", e.GetType().Name + ": " + e.Message);
            Set(UpdateState.There, e is HttpRequestException ? "The download broke off. Try again, and it goes on where it was." : e.Message);
        }
        finally { _getting = null; }
        return null;
    }

    /// <summary>Breaks off the download.</summary>
    public void Stop()
    {
        try { _getting?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>
    /// Starts the setup: it closes this Tasklark, puts the new one in its place and starts that. Whoever is still here
    /// afterwards goes on with the old one, and `Problem` says so.
    /// </summary>
    public async Task PlaceAsync(string setup)
    {
        if (New is not { } release || State is UpdateState.Placing) return;
        Set(UpdateState.Placing);
        try
        {
            using var running = await Task.Run(() => Start(setup, release));
            await running.WaitForExitAsync();
            Set(UpdateState.There, "The new version could not be put in place. This one goes on.");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Log.Write("update", e.GetType().Name + ": " + e.Message);
            Set(UpdateState.There, e is InvalidDataException ? Damaged : "Windows did not let the new version start. Download it from the releases page.");
        }
    }

    private static Process Start(string setup, Release release)
    {
        // Held from the last look at it until it runs, so that nothing can take its place in between.
        using (var held = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
            if (Convert.ToHexStringLower(SHA256.HashData(held)) == release.Sha256)
                return Process.Start(new ProcessStartInfo(setup, "--quiet") { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })!;
        File.Delete(setup);
        throw new InvalidDataException(Damaged);
    }

    /// <summary>The setups that have done their work, and what is left of downloads for a version that is here by now.</summary>
    public void Tidy()
    {
        try
        {
            var place = new DirectoryInfo(Path.Combine(_folder, Place));
            if (!place.Exists) return;
            foreach (var file in place.EnumerateFiles("Tasklark-Setup-*"))
                if (!Version.TryParse(Regex.Match(file.Name, @"\d+\.\d+\.\d+").Value, out var version) || version <= Now) file.Delete();
            if (!place.EnumerateFileSystemInfos().Any()) place.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("update", "not tidied: " + e.GetType().Name); }
    }

    private sealed class Arrived(Action<DownloadProgress> tell) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => tell(value);
    }
}
