using System.Buffers.Binary;
using Dysk.Core.Smart;
using Xunit;

namespace Dysk.Core.Tests.Smart;

public sealed class ParserTests
{
    private static byte[] NvmeLog(ulong unitsWrittenLow, ulong unitsWrittenHigh = 0)
    {
        var log = new byte[512];
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(48), unitsWrittenLow);
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(56), unitsWrittenHigh);
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(32), 999_999); // data units read: must be ignored
        return log;
    }

    /// <summary>SMART READ DATA: 2-byte version, then 30 × 12-byte attribute entries (id, flags[2], cur, worst, raw[6], reserved).</summary>
    private static byte[] AtaSmart(params (byte Id, ulong Raw)[] attrs)
    {
        var data = new byte[512];
        data[0] = 0x10;
        for (int i = 0; i < attrs.Length; i++)
        {
            int o = 2 + i * 12;
            data[o] = attrs[i].Id;
            data[o + 3] = 100;
            data[o + 4] = 100;
            for (int b = 0; b < 6; b++) data[o + 5 + b] = (byte)(attrs[i].Raw >> (8 * b));
        }
        return data;
    }

    [Fact]
    public void Nvme_parses_known_units()
    {
        Assert.Equal(1.024, NvmeHealthParser.DataUnitsWrittenToTB(NvmeLog(2_000_000)), 6);
    }

    [Fact]
    public void Nvme_uses_high_qword()
    {
        // 2^64 units × 512 000 bytes ≈ 9.44e12 TB
        Assert.True(NvmeHealthParser.DataUnitsWrittenToTB(NvmeLog(0, 1)) > 9e12);
    }

    [Fact]
    public void Nvme_rejects_short_buffer()
    {
        Assert.Throws<ArgumentException>(() => NvmeHealthParser.DataUnitsWrittenToTB(new byte[63]));
    }

    [Fact]
    public void Ata_reads_attr241()
    {
        // 2_000_000_000 LBAs × 512 B = 1.024 TB
        Assert.Equal(1.024, AtaSmartParser.TotalLbasWrittenToTB(AtaSmart((9, 1234), (241, 2_000_000_000))) ?? 0, 6);
    }

    [Fact]
    public void Ata_falls_back_to_246()
    {
        Assert.Equal(1.024, AtaSmartParser.TotalLbasWrittenToTB(AtaSmart((9, 1), (246, 2_000_000_000))) ?? 0, 6);
    }

    [Fact]
    public void Ata_prefers_241_over_246()
    {
        Assert.Equal(1.024, AtaSmartParser.TotalLbasWrittenToTB(AtaSmart((246, 5), (241, 2_000_000_000))) ?? 0, 6);
    }

    [Fact]
    public void Ata_uses_full_48bit_raw()
    {
        Assert.Equal(0xFFFF_FFFF_FFFFUL * 512 / 1e12, AtaSmartParser.TotalLbasWrittenToTB(AtaSmart((241, 0xFFFF_FFFF_FFFF))) ?? 0, 3);
    }

    [Fact]
    public void Ata_without_attrs_returns_null()
    {
        Assert.Null(AtaSmartParser.TotalLbasWrittenToTB(AtaSmart((9, 1), (194, 40))));
    }

    [Fact]
    public void Ata_sector_size_applies()
    {
        Assert.Equal(8.192, AtaSmartParser.TotalLbasWrittenToTB(AtaSmart((241, 2_000_000_000)), sectorSize: 4096) ?? 0, 6);
    }
}
