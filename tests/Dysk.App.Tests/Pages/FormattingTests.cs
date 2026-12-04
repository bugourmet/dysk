using Dysk.App.Pages;
using Xunit;

namespace Dysk.App.Tests.Pages;

public sealed class FormattingTests
{
    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1536L, "1.5 KB")]
    [InlineData(5L * 1024 * 1024, "5 MB")]
    [InlineData(3L * 1024 * 1024 * 1024 + 512L * 1024 * 1024, "3.5 GB")]
    public void Bytes_formats_binary_units(long bytes, string expected) => Assert.Equal(expected, Formatting.Bytes(bytes));

    [Fact]
    public void Rate_formats_two_significant_decimals() => Assert.Equal("0.25 MB/s", Formatting.Rate(0.25));

    [Fact]
    public void ProjectedTBPerYear_10GB_day_is_3_65() => Assert.Equal(3.65, Formatting.ProjectedTBPerYear(10), 6);
}
