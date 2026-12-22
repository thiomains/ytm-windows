using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace YtmWindows.Core.Discord;

public enum IpcOpcode : uint { Handshake, Frame, Close, Ping, Pong }

/// <summary>
/// One message on Discord's local pipe: opcode and length (little-endian uint32 each), then JSON. A frame has to be
/// written in one piece.
/// </summary>
public sealed record IpcFrame(IpcOpcode Opcode, JsonNode? Json)
{
    private const int HeaderSize = 8;
    /// <summary>Answers are a few hundred bytes; anything far beyond is not Discord.</summary>
    private const int MaxLength = 64 * 1024;

    public async Task WriteAsync(Stream stream, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(Json);
        var bytes = new byte[HeaderSize + body.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)Opcode);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)body.Length);
        body.CopyTo(bytes, HeaderSize);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <exception cref="EndOfStreamException">Discord closed the pipe.</exception>
    /// <exception cref="InvalidDataException">The other side does not speak this protocol.</exception>
    public static async Task<IpcFrame> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[HeaderSize];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        var opcode = (IpcOpcode)BinaryPrimitives.ReadUInt32LittleEndian(header);
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
        if (!Enum.IsDefined(opcode) || length > MaxLength)
            throw new InvalidDataException($"Unexpected frame (opcode {(uint)opcode}, {length} bytes)");

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct).ConfigureAwait(false);
        try { return new IpcFrame(opcode, length == 0 ? null : JsonNode.Parse(body)); }
        catch (JsonException ex) { throw new InvalidDataException("Frame is not JSON", ex); }
    }
}
