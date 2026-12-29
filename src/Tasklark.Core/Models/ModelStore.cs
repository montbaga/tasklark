using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Tasklark.Win;

namespace Tasklark.Models;

public sealed record ModelFile(string Id, string Group, string Name, string Url, string Sha256, long Bytes, string Dest, string License, string? Archive, string? Check);

public sealed record DownloadProgress(string Name, long Done, long Total);

/// <summary>
/// The files Tasklark downloads: each from one fixed address, checked against the SHA-256 in models.json
/// before it is used. A broken download goes on where it stopped.
/// </summary>
public sealed class ModelStore
{
    public string Root { get; }
    public IReadOnlyList<ModelFile> Files { get; }

    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private sealed record Manifest(List<ModelFile> Files);

    /// <summary>What came along with the app, and is never downloaded: the program that runs the model, in the one from the Store.</summary>
    private readonly string? _shipped;

    public ModelStore(string? root = null, IReadOnlyList<ModelFile>? files = null, string? shipped = null)
    {
        Root = root ?? Log.Folder;
        _shipped = shipped ?? StorePackage.Shipped;
        if (files is null)
        {
            using var stream = typeof(ModelStore).Assembly.GetManifestResourceStream("Tasklark.models.json")!;
            files = JsonSerializer.Deserialize<Manifest>(stream, Json)!.Files;
        }
        Files = files;
    }

    public string PathOf(string dest) => Shipped(dest) ?? Path.Combine(Root, dest.Replace('/', Path.DirectorySeparatorChar));
    private string? Shipped(string dest) => _shipped is not null && Path.Combine(_shipped, dest.Replace('/', Path.DirectorySeparatorChar)) is var path && Path.Exists(path) ? path : null;
    public string PathOfId(string id) => PathOf(Files.First(f => f.Id == id) is { Check: { } check } ? check : Files.First(f => f.Id == id).Dest);

    public bool Has(ModelFile file)
    {
        var path = PathOf(file.Check ?? file.Dest);
        return File.Exists(path) && (file.Archive is not null || new FileInfo(path).Length == file.Bytes);
    }

    public bool HasGroup(string group) => Files.Where(f => f.Group == group).All(Has);
    public long BytesOf(string group) => Files.Where(f => f.Group == group).Sum(f => f.Bytes);
    public long MissingBytes(string group) => Files.Where(f => f.Group == group && !Has(f)).Sum(f => f.Bytes);

    public async Task DownloadAsync(string group, IProgress<DownloadProgress>? progress, CancellationToken ct, HttpMessageHandler? handler = null)
    {
        var missing = Files.Where(f => f.Group == group && !Has(f)).ToList();
        var needed = missing.Sum(f => f.Bytes);
        Directory.CreateDirectory(Root);
        var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Root))!).AvailableFreeSpace;
        if (free < needed + 500_000_000) throw new IOException($"Not enough room: {(needed + 500_000_000) / 1e9:0.0} GB are needed, {free / 1e9:0.0} GB are free.");
        using var http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = true }, handler is null) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("downloader", "1.0"));
        long before = 0;
        foreach (var file in missing)
        {
            var start = before;
            await DownloadAsync(http, file, done => progress?.Report(new DownloadProgress(file.Name, start + done, needed)), ct);
            before += file.Bytes;
        }
    }

    private async Task DownloadAsync(HttpClient http, ModelFile file, Action<long> report, CancellationToken ct)
    {
        var dest = PathOf(file.Dest);
        var part = file.Archive is null ? dest + ".part" : PathOf(file.Dest) + ".archive.part";
        Directory.CreateDirectory(Path.GetDirectoryName(part)!);
        for (var attempt = 1; ; attempt++)
        {
            try { await FetchAsync(http, file, part, report, ct); break; }
            catch (Exception e) when (e is HttpRequestException or IOException && attempt < 5 && !ct.IsCancellationRequested)
            {
                Log.Write("download", $"{file.Id} attempt {attempt}: {e.GetType().Name}");
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }
        string hash;
        await using (var stream = File.OpenRead(part)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
        if (hash != file.Sha256)
        {
            File.Delete(part);
            throw new InvalidDataException($"{file.Name} did not arrive as expected, so it was thrown away. Please try again.");
        }
        if (file.Archive is null) File.Move(part, dest, true);
        else
        {
            Unpack(part, dest);
            File.Delete(part);
        }
    }

    private static async Task FetchAsync(HttpClient http, ModelFile file, string part, Action<long> report, CancellationToken ct)
    {
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > file.Bytes) { File.Delete(part); have = 0; }
        if (have == file.Bytes) return;
        using var request = new HttpRequestMessage(HttpMethod.Get, file.Url);
        if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        // A server that ignores the range sends the file from its start.
        if (response.StatusCode != HttpStatusCode.PartialContent) have = 0;
        await using var target = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[1 << 18];
        long last = 0;
        while (true)
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(TimeSpan.FromSeconds(40));
            int read;
            try { read = await source.ReadAsync(buffer, stall.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("The connection went quiet."); }
            if (read == 0) break;
            await target.WriteAsync(buffer.AsMemory(0, read), ct);
            have += read;
            if (have > file.Bytes) throw new InvalidDataException($"{file.Name} is larger than expected.");
            if (have - last > 2_000_000) { report(have); last = have; }
        }
        report(have);
        if (have < file.Bytes) throw new IOException("The download ended early.");
    }

    /// <summary>Nothing in the archive may land outside of `folder`.</summary>
    private static void Unpack(string archive, string folder)
    {
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        using var zip = ZipFile.OpenRead(archive);
        foreach (var entry in zip.Entries)
        {
            var path = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The archive names a place outside its folder.");
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            entry.ExtractToFile(path, true);
        }
    }

    public void Remove(string group)
    {
        foreach (var file in Files.Where(f => f.Group == group && Shipped(f.Dest) is null))
        {
            var path = PathOf(file.Dest);
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".part")) File.Delete(path + ".part");
            if (file.Archive is not null && Directory.Exists(path)) Directory.Delete(path, true);
        }
    }
}
