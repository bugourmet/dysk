using System.Buffers.Binary;

namespace Dysk.Core.Smart;

/// <summary>NVMe SMART / Health Information log page (0x02).</summary>
public static class NvmeHealthParser
{
    private const double BytesPerUnit = 512_000; // NVMe spec: one data unit = 1000 × 512 bytes
    private const double BytesPerTB = 1e12;      // decimal TB, as drive TBW ratings use

    /// <summary>Data Units Written: bytes 48..63, little-endian 128-bit.</summary>
    public static double DataUnitsWrittenToTB(ReadOnlySpan<byte> healthLog)
    {
        if (healthLog.Length < 64) throw new ArgumentException("NVMe health log must be at least 64 bytes.", nameof(healthLog));
        var units = BinaryPrimitives.ReadUInt128LittleEndian(healthLog.Slice(48, 16));
        return (double)units * BytesPerUnit / BytesPerTB;
    }
}
