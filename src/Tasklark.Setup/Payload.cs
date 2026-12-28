using System.Buffers.Binary;

namespace Tasklark.Setup;

/// <summary>The app inside of the setup: a zip after the program, then the length of the zip and a mark. See tools/publish.ps1.</summary>
internal static class Payload
{
    private static ReadOnlySpan<byte> Mark => "TLSETUP1"u8;
    private const string Damaged = "This file is incomplete. Download Tasklark-Setup.exe again.";
    private const int Tail = 16;

    public static Stream In(FileStream file)
    {
        var end = Signature(file) ?? file.Length;
        // A signature starts at a multiple of eight, so up to seven empty bytes may stand before it.
        Span<byte> tail = stackalloc byte[Tail];
        for (var gap = 0; gap < 8 && end - gap >= Tail; gap++)
        {
            file.Position = end - gap - Tail;
            file.ReadExactly(tail);
            if (!tail[8..].SequenceEqual(Mark)) continue;
            var length = BinaryPrimitives.ReadInt64LittleEndian(tail);
            if (length > 0 && length <= end - gap - Tail) return new Part(file, end - gap - Tail - length, length);
        }
        throw new InvalidDataException(Damaged);
    }

    /// <summary>Where the signature of a signed program starts, which is always its end. Null without one.</summary>
    private static long? Signature(FileStream file)
    {
        var head = new byte[4096];
        file.Position = 0;
        var read = file.ReadAtLeast(head, head.Length, false);
        // "MZ", the place of "PE", 20 bytes about the file, then the optional header with its list of tables; the fifth is for signatures.
        if (read < 0x40 || head[0] != 'M' || head[1] != 'Z') return null;
        var optional = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(0x3C)) + 24;
        if (optional < 24 || optional + 152 > read) return null;
        var table = optional + (BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(optional)) == 0x20B ? 144 : 128);
        var (start, size) = (BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(table)), BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(table + 4)));
        return start > 0 && size > 0 && start + (long)size <= file.Length ? start : null;
    }
}

/// <summary>A piece of a longer stream, from `start` on: the zip at the end of the setup.</summary>
internal sealed class Part(Stream inner, long start, long length) : Stream
{
    private long _at;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => length;
    public override long Position { get => _at; set => _at = value; }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var count = (int)Math.Min(buffer.Length, Math.Max(0, length - _at));
        if (count == 0) return 0;
        inner.Position = start + _at;
        var read = inner.Read(buffer[..count]);
        _at += read;
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin) => _at = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _at + offset,
        _ => length + offset,
    };

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
