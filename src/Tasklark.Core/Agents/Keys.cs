using System.Runtime.InteropServices;
using System.Text;

namespace Tasklark.Agents;

/// <summary>Where the keys of the person are kept: never in the settings file, the history or the log.</summary>
public interface IKeys
{
    string? Get(string id);
    void Set(string id, string? key);
}

/// <summary>The Credential Manager of Windows, which locks them to this Windows user on this PC.</summary>
public sealed class WindowsKeys(string prefix = "Tasklark AI key: ") : IKeys
{
    /// <summary>With a data folder of its own, Tasklark has keys of its own too.</summary>
    public static WindowsKeys Here() => Environment.GetEnvironmentVariable("TASKLARK_HOME") is { Length: > 0 } own ? new($"Tasklark AI key in {own}: ") : new();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags, Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public uint BlobSize;
        public nint Blob;
        public uint Persist, AttributeCount;
        public nint Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    private const uint Generic = 1, ThisPc = 2;
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredWriteW(ref Credential credential, uint flags);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CredDeleteW(string target, uint type, uint flags);
    [DllImport("advapi32.dll")] private static extern void CredFree(nint credential);

    public string? Get(string id)
    {
        if (!CredReadW(prefix + id, Generic, 0, out var at)) return null;
        try
        {
            var found = Marshal.PtrToStructure<Credential>(at);
            return found.BlobSize == 0 ? null : Marshal.PtrToStringUni(found.Blob, (int)found.BlobSize / 2);
        }
        finally { CredFree(at); }
    }

    public void Set(string id, string? key)
    {
        if (string.IsNullOrEmpty(key)) { CredDeleteW(prefix + id, Generic, 0); return; }
        var bytes = Encoding.Unicode.GetBytes(key);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential { Type = Generic, TargetName = prefix + id, BlobSize = (uint)bytes.Length, Blob = blob, Persist = ThisPc, UserName = "Tasklark" };
            if (!CredWriteW(ref credential, 0)) throw new IOException($"Windows did not keep the key (error {Marshal.GetLastPInvokeError()}).");
        }
        finally
        {
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
            Marshal.FreeHGlobal(blob);
        }
    }
}
