using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

// The shared `AgentServer` says in the words of Windows who may come in. These are the same names, closer by than
// those of .NET, and they mean what Ubuntu has for it: a socket in a folder of this person, and nobody else let in.
namespace Tasklark.Agents;

internal sealed class WindowsIdentity
{
    public static WindowsIdentity GetCurrent() => new();
    public SecurityIdentifier? User { get; } = new(Win.Native.User.ToString(System.Globalization.CultureInfo.InvariantCulture));
}

internal enum WellKnownSidType { NetworkSid }

internal sealed class SecurityIdentifier
{
    public SecurityIdentifier(string value) => Value = value;
    public SecurityIdentifier(WellKnownSidType kind, SecurityIdentifier? domain) => Value = kind.ToString();
    public string Value { get; }
}

internal enum PipeAccessRights { FullControl }
internal enum AccessControlType { Allow, Deny }

internal sealed record PipeAccessRule(SecurityIdentifier Who, PipeAccessRights Rights, AccessControlType Type);

internal sealed class PipeSecurity
{
    public void AddAccessRule(PipeAccessRule rule) { }
}

internal static class NamedPipeServerStreamAcl
{
    /// <summary>`CurrentUserOnly`: the socket is for its owner, and .NET turns away whoever else gets to it.</summary>
    public static NamedPipeServerStream Create(string name, PipeDirection direction, int most, PipeTransmissionMode mode, PipeOptions options, int inBuffer, int outBuffer, PipeSecurity security) =>
        new(name, direction, most, mode, options | PipeOptions.CurrentUserOnly, inBuffer, outBuffer);
}
