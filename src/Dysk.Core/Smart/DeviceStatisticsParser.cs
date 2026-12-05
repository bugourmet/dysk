using System.Buffers.Binary;

namespace Dysk.Core.Smart;

/// <summary>
/// ATA Device Statistics log (GP log 0x04), page 1 "General Statistics". Many drives without SMART attribute 241
/// (incl. most HDDs) report lifetime writes here.
/// </summary>
public static class DeviceStatisticsParser
{
    private const int SectorsWrittenOffset = 0x18;
    private const ulong Supported = 1UL << 63, Valid = 1UL << 62;

    public static double? LogicalSectorsWrittenToTB(ReadOnlySpan<byte> page, int sectorSize = 512)
    {
        if (page.Length < SectorsWrittenOffset + 8 || page[2] != 1) return null;
        var q = BinaryPrimitives.ReadUInt64LittleEndian(page[SectorsWrittenOffset..]);
        if ((q & Supported) == 0 || (q & Valid) == 0) return null;
        return (q & 0xFFFF_FFFF_FFFFUL) * (double)sectorSize / 1e12;
    }
}
