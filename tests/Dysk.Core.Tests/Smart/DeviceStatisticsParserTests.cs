using System.Buffers.Binary;
using Dysk.Core.Smart;
using Xunit;

namespace Dysk.Core.Tests.Smart;

public sealed class DeviceStatisticsParserTests
{
    private static byte[] Page(ulong sectorsWrittenQword)
    {
        var p = new byte[512];
        p[2] = 1; // page number
        BinaryPrimitives.WriteUInt64LittleEndian(p.AsSpan(0x18), sectorsWrittenQword);
        return p;
    }

    private const ulong SupportedValid = 0xC000_0000_0000_0000;

    [Fact]
    public void Logical_sectors_written_converted_to_decimal_TB()
    {
        // 2e10 sectors × 512 B = 10.24 TB
        Assert.Equal(10.24, DeviceStatisticsParser.LogicalSectorsWrittenToTB(Page(SupportedValid | 20_000_000_000UL))!.Value, 6);
    }

    [Fact]
    public void Value_flag_bits_and_reserved_bytes_are_masked()
    {
        Assert.Equal(512 / 1e12, DeviceStatisticsParser.LogicalSectorsWrittenToTB(Page(SupportedValid | 0x00AB_0000_0000_0001UL))!.Value, 15);
    }

    [Fact]
    public void Unsupported_or_invalid_statistic_is_null()
    {
        Assert.Null(DeviceStatisticsParser.LogicalSectorsWrittenToTB(Page(0x8000_0000_0000_0005UL))); // supported, not valid
        Assert.Null(DeviceStatisticsParser.LogicalSectorsWrittenToTB(Page(5)));
    }

    [Fact]
    public void Wrong_page_or_short_buffer_is_null()
    {
        var p = Page(SupportedValid | 5);
        p[2] = 2;
        Assert.Null(DeviceStatisticsParser.LogicalSectorsWrittenToTB(p));
        Assert.Null(DeviceStatisticsParser.LogicalSectorsWrittenToTB(new byte[16]));
    }
}
