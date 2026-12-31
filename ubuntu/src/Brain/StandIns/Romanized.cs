using System.Reflection;
using System.Runtime.InteropServices;

namespace Tasklark;

/// <summary>Any script in Latin letters, by the ICU that comes with Ubuntu: "ミトゥ" as "mitu". To compare sounds, not to be read.</summary>
public static class Romanized
{
    // Its functions carry the number of the version in their names, such as utrans_openU_76.
    private unsafe delegate nint OpenU(char* id, int idLength, int direction, nint rules, int rulesLength, nint parseError, out int status);
    private unsafe delegate void TransUChars(nint trans, char* text, ref int length, int capacity, int start, ref int limit, out int status);

    private static readonly Lock One = new();
    private static TransUChars? _turn;

    private static readonly Lazy<nint> Rules = new(() =>
    {
        const string id = "Any-Latin; NFD; [:Nonspacing Mark:] Remove; Latin-ASCII; Lower";
        foreach (var version in Versions())
        {
            if (!NativeLibrary.TryLoad($"libicui18n.so.{version}", typeof(Romanized).Assembly, DllImportSearchPath.System32, out var library)) continue;
            if (!NativeLibrary.TryGetExport(library, $"utrans_openU_{version}", out var open) || !NativeLibrary.TryGetExport(library, $"utrans_transUChars_{version}", out var turn)) continue;
            _turn = Marshal.GetDelegateForFunctionPointer<TransUChars>(turn);
            unsafe
            {
                fixed (char* at = id)
                {
                    var rules = Marshal.GetDelegateForFunctionPointer<OpenU>(open)(at, id.Length, 0, 0, -1, 0, out var status);
                    if (status <= 0) return rules;
                }
            }
        }
        // Without it, names are only found where they are written in Latin letters.
        return 0;
    });

    private static IEnumerable<int> Versions()
    {
        // The one that .NET itself uses comes first, then any that is there.
        var used = 0;
        try { used = (typeof(string).Assembly.GetType("Interop+Globalization")?.GetMethod("GetICUVersion", BindingFlags.NonPublic | BindingFlags.Static)?.Invoke(null, null) as int? ?? 0) >> 24; }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException) { }
        return (used > 0 ? new[] { used } : []).Concat(Enumerable.Range(60, 40).Reverse());
    }

    /// <summary>Letters that Urdu, Persian and Pashto have more than Arabic; ICU leaves them as they are.</summary>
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
        lock (One) fixed (char* at = room) _turn!(Rules.Value, at, ref length, room.Length, 0, ref limit, out status);
        return status <= 0 && length <= room.Length ? new string(room, 0, length) : text;
    }
}
