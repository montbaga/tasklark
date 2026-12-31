using System.Formats.Tar;
using System.IO.Compression;

namespace Tasklark.Models;

/// <summary>What Linux programs come in. Nothing in it may land outside of its folder, and links stay inside too.</summary>
internal static class Tarball
{
    public static bool Is(string archive)
    {
        using var file = File.OpenRead(archive);
        return file.ReadByte() == 0x1F && file.ReadByte() == 0x8B;
    }

    public static void Unpack(string archive, string root)
    {
        using var unzipped = new GZipStream(File.OpenRead(archive), CompressionMode.Decompress);
        using var tar = new TarReader(unzipped);
        var links = new List<(string Path, string To)>();
        // All of it lies in one folder with the name of the version; that one is left out.
        while (tar.GetNextEntry() is { } entry)
        {
            var name = entry.Name.TrimStart('.', '/');
            name = name.Contains('/') ? name[(name.IndexOf('/') + 1)..] : entry.EntryType == TarEntryType.Directory ? "" : name;
            if (name.Length == 0) continue;
            var path = Within(root, name);
            if (entry.EntryType == TarEntryType.Directory) { Directory.CreateDirectory(path); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (entry.EntryType == TarEntryType.SymbolicLink) { links.Add((path, entry.LinkName)); continue; }
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)) continue;
            entry.ExtractToFile(path, true);
        }
        foreach (var (path, to) in links)
        {
            if (Path.IsPathRooted(to)) throw new InvalidDataException("The archive names a place outside its folder.");
            Within(root, Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, to))));
            File.Delete(path);
            File.CreateSymbolicLink(path, to);
        }
    }

    private static string Within(string root, string name)
    {
        var path = Path.GetFullPath(Path.Combine(root, name));
        return path.StartsWith(root, StringComparison.Ordinal) ? path : throw new InvalidDataException("The archive names a place outside its folder.");
    }
}
