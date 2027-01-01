using System.Buffers.Binary;

namespace TufixCp.Domain.Diagnostics;

/// <summary>
/// A single CAN frame with a CRC-32 integrity trailer. Wire layout:
/// <c>[id:4 big-endian][dlc:1][data:0-8][crc32:4 big-endian over everything before it]</c>.
/// ISO-TP segmentation lives above this layer.
/// </summary>
public sealed record CanFrame
{
    public CanFrame(uint id, ReadOnlyMemory<byte> data, bool isExtendedId = false)
    {
        if (data.Length > MaxDataLength)
            throw new ArgumentException(
                $"CAN frame data exceeds {MaxDataLength} bytes; ISO-TP segmentation is handled above this layer.", nameof(data));
        Id = id;
        Data = data;
        IsExtendedId = isExtendedId;
    }

    public uint Id { get; init; }
    public ReadOnlyMemory<byte> Data { get; init; }
    public bool IsExtendedId { get; init; }

    public const int MaxDataLength = 8;
    private const int WireOverhead = 9; // 4 id + 1 dlc + 4 crc

    public byte[] ToWireBytes()
    {
        var data = Data.Span;
        if (data.Length > MaxDataLength)
            throw new ArgumentException(
                $"CAN frame data exceeds {MaxDataLength} bytes; ISO-TP segmentation is handled above this layer.", nameof(Data));

        var wire = new byte[WireOverhead + data.Length];
        BinaryPrimitives.WriteUInt32BigEndian(wire, Id);
        wire[4] = (byte)data.Length;
        data.CopyTo(wire.AsSpan(5));
        BinaryPrimitives.WriteUInt32BigEndian(wire.AsSpan(5 + data.Length), Crc32.Compute(wire.AsSpan(0, 5 + data.Length)));
        return wire;
    }

    /// <summary>Parses a wire frame and verifies its CRC-32 trailer.</summary>
    public static bool TryParse(ReadOnlySpan<byte> wire, out CanFrame frame, out string? error)
    {
        frame = new CanFrame(0, Array.Empty<byte>());
        error = null;

        if (wire.Length < WireOverhead)
        {
            error = "Frame shorter than minimum wire length.";
            return false;
        }

        uint id = BinaryPrimitives.ReadUInt32BigEndian(wire);
        var dlc = wire[4];
        if (dlc > MaxDataLength)
        {
            error = $"DLC {dlc} exceeds the {MaxDataLength}-byte classic CAN limit.";
            return false;
        }
        if (wire.Length != WireOverhead + dlc)
        {
            error = "Wire length does not match the declared DLC.";
            return false;
        }

        uint expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(wire[(5 + dlc)..]);
        uint actualCrc = Crc32.Compute(wire[..(5 + dlc)]);
        if (expectedCrc != actualCrc)
        {
            error = "CRC-32 mismatch; frame corrupted in transit.";
            return false;
        }

        frame = new CanFrame(id, wire.Slice(5, dlc).ToArray(), isExtendedId: id > 0x7FF);
        return true;
    }
}
