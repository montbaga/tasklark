using System.Runtime.InteropServices;

namespace Tasklark;

/// <summary>Any script in Latin letters, by the ICU that comes with Windows: "ミトゥ" as "mitu". To compare sounds, not to be read.</summary>
public static partial class Romanized
{
    [LibraryImport("icu.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint utrans_openU(string id, int idLength, int direction, nint rules, int rulesLength, nint parseError, out int status);

    [LibraryImport("icu.dll")]
    private static unsafe partial void utrans_transUChars(nint trans, char* text, ref int length, int capacity, int start, ref int limit, out int status);

    private static readonly Lock One = new();
    private static readonly Lazy<nint> Rules = new(() =>
    {
        const string id = "Any-Latin; NFD; [:Nonspacing Mark:] Remove; Latin-ASCII; Lower";
        try { return utrans_openU(id, id.Length, 0, 0, -1, 0, out var status) is var rules && status <= 0 ? rules : 0; }
        // Windows without it: names are then only found where they are written in Latin letters.
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return 0; }
    });

    /// <summary>Letters that Urdu, Persian and Pashto have more than Arabic; Windows leaves them as they are.</summary>
    private static readonly (string From, string To)[] More =
    [
        ("\u0679", "t"), ("\u0688", "d"), ("\u0691", "r"), ("\u06BE", "h"), ("\u06C1", "h"), ("\u06D2", "e"), ("\u06CC", "i"), ("\u06A9", "k"), ("\u06AF", "g"), ("\u06BA", "n"), ("\u067E", "p"), ("\u0686", "ch"), ("\u0698", "zh"),
    ];

    public static unsafe string Of(string text)
    {
        foreach (var (from, to) in More) text = text.Replace(from, to, StringComparison.Ordinal);
        if (text.All(char.IsAscii) || Rules.Value == 0) return text;
        var room = new char[text.Length * 6 + 32];
        text.CopyTo(room);
        var (length, limit) = (text.Length, text.Length);
        int status;
        lock (One) fixed (char* at = room) utrans_transUChars(Rules.Value, at, ref length, room.Length, 0, ref limit, out status);
        return status <= 0 && length <= room.Length ? new string(room, 0, length) : text;
    }
}
