using System.Buffers.Binary;

namespace Invensys.Bmw.Protocol.Hsfz;

public enum Control : ushort { Diagnostic = 1, Acknowledgement = 2, Terminal15 = 16, Identification = 17, Alive = 18, Status = 19 }

public sealed record Frame(Control Control, byte[] Body)
{
    public const int HeaderSize = 6;
    public const int MaxBody = 64 * 1024;

    public byte[] Encode()
    {
        ValidateLength((uint)Body.Length);
        var bytes = new byte[HeaderSize + Body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)Body.Length);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), (ushort)Control);
        Body.CopyTo(bytes, HeaderSize);
        return bytes;
    }

    public static Frame Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < HeaderSize)
            throw new InvalidDataException("Incomplete HSFZ header.");
        var length = Length(bytes);
        if (bytes.Length != HeaderSize + length)
            throw new InvalidDataException("HSFZ datagram length does not match its header.");
        return new Frame(ReadControl(bytes), bytes[HeaderSize..].ToArray());
    }

    public static async ValueTask<Frame> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var header = new byte[HeaderSize];
        await stream.ReadExactlyAsync(header, cancellationToken);
        var body = new byte[Length(header)];
        await stream.ReadExactlyAsync(body, cancellationToken);
        return new Frame(ReadControl(header), body);
    }

    private static int Length(ReadOnlySpan<byte> header)
    {
        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        ValidateLength(length);
        return (int)length;
    }

    private static Control ReadControl(ReadOnlySpan<byte> bytes) =>
        (Control)BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]);

    private static void ValidateLength(uint length)
    {
        if (length > MaxBody)
            throw new InvalidDataException("HSFZ body exceeds the configured wire limit.");
    }
}
