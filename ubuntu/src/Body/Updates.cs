using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tasklark.Body;
using Tasklark.Win;

// Under the names that the shared parts of the app have for it.
namespace Tasklark.Models;

/// <summary>A version for Ubuntu that GitHub has, with its package.</summary>
public sealed record Release(Version Version, string Url, string Sha256, long Bytes)
{
    public string Name => Version.ToString(3);
    public string Page => $"{Updates.Project}/releases/tag/ubuntu-v{Name}";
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
    /// <summary>Ubuntu puts it in place, and may ask for the password.</summary>
    Placing,
    Failed,
}

/// <summary>
/// New versions of Tasklark for Ubuntu. They are on the same page as those for Windows, under names of their own
/// ("ubuntu-v0.2.0"), and neither looks at those of the other. A package is only put in place when it has the
/// fingerprint that GitHub gives for it.
/// </summary>
public sealed class Updates(Version now, string? folder = null, HttpMessageHandler? handler = null, string api = Updates.Api, string files = Updates.Files, Func<string, string, Task<int>>? place = null)
{
    public const string Project = "https://github.com/montbaga/tasklark";
    private const string Api = "https://api.github.com/repos/montbaga/tasklark/releases?per_page=100", Files = Project + "/releases/download/ubuntu-v";
    private const string Group = "update", Place = "updates";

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
    /// <summary>The new one is in place: this one has to make room for it.</summary>
    public event Action? Placed;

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
            using var http = new HttpClient(handler ?? new SocketsHttpHandler(), handler is null) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 8 << 20 };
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

    /// <summary>The newest one for Ubuntu among all releases. Null when there is none whose package could be checked.</summary>
    internal static Release? Read(string json, string files = Files)
    {
        using var all = JsonDocument.Parse(json);
        if (all.RootElement.ValueKind != JsonValueKind.Array) return null;
        return all.RootElement.EnumerateArray().Select(r => One(r, files)).OfType<Release>().MaxBy(r => r.Version);
    }

    private static Release? One(JsonElement root, string files)
    {
        string? Text(JsonElement of, string name) => of.ValueKind == JsonValueKind.Object && of.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        bool Is(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        if (Text(root, "tag_name") is not { } tag || Is("draft") || Is("prerelease")) return null;
        if (Regex.Match(tag, @"^ubuntu-v(\d{1,5})\.(\d{1,5})\.(\d{1,5})$", RegexOptions.CultureInvariant) is not { Success: true } number) return null;
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        var version = new Version(Part(1), Part(2), Part(3));
        foreach (var asset in assets.EnumerateArray())
        {
            if (Text(asset, "name") != Package(version)) continue;
            var (url, print) = (Text(asset, "browser_download_url"), Text(asset, "digest"));
            var bytes = asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var said) ? said : 0;
            if (url?.StartsWith(files, StringComparison.Ordinal) != true || print is null || !Regex.IsMatch(print, "^sha256:[0-9a-f]{64}$") || bytes is <= 0 or > 2_000_000_000) return null;
            return new(version, url, print["sha256:".Length..], bytes);
        }
        return null;

        int Part(int at) => int.Parse(number.Groups[at].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal static string Package(Version version) => $"tasklark_{version.ToString(3)}_amd64.deb";

    /// <summary>Downloads the package. Null when that failed or was stopped; the next try goes on where it was.</summary>
    public async Task<string?> GetAsync()
    {
        if (New is not { } release || State is UpdateState.Getting or UpdateState.Placing) return null;
        using var stop = _getting = new CancellationTokenSource();
        Share = 0;
        Set(UpdateState.Getting);
        var store = new ModelStore(_folder, [new("package", Group, "The new version", release.Url, release.Sha256, release.Bytes, $"{Place}/{Package(release.Version)}", "MIT", null, null)]);
        try
        {
            await store.DownloadAsync(Group, new Arrived(p => { Share = Math.Clamp((double)p.Done / release.Bytes, 0, 1); Moved?.Invoke(); }), stop.Token, handler);
            Set(UpdateState.There);
            return store.PathOfId("package");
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
    /// Ubuntu asks for the password of the person, because a package is for everybody on the PC. The little program that
    /// puts it in place looks at the fingerprint once more, where nobody else can change the file.
    /// </summary>
    public async Task PlaceAsync(string package)
    {
        if (New is not { } release || State is UpdateState.Placing) return;
        Set(UpdateState.Placing);
        var code = await (place ?? Install)(package, release.Sha256);
        if (code == 0) { Placed?.Invoke(); return; }
        Log.Write("update", $"not placed: {code}");
        Set(UpdateState.There, code switch
        {
            // 126 the window was closed, 127 not allowed: both are what pkexec says.
            126 => "Not updated: Ubuntu needs your password for that.",
            127 => "Ubuntu did not allow it. Download the new version from the releases page.",
            3 => "The new version did not arrive as expected, so it was thrown away. Please try again.",
            _ => "The new version could not be put in place. This one goes on.",
        });
        if (code == 3) File.Delete(package);
    }

    private static Task<int> Install(string package, string print) => Task.Run(() => Run.Read("pkexec", ["/usr/lib/tasklark/tasklark-update", package, print], 600_000)?.Code ?? 127);

    /// <summary>The packages that have done their work, and what is left of downloads for a version that is here by now.</summary>
    public void Tidy()
    {
        try
        {
            var place = new DirectoryInfo(Path.Combine(_folder, Place));
            if (!place.Exists) return;
            foreach (var file in place.EnumerateFiles("tasklark_*"))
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
