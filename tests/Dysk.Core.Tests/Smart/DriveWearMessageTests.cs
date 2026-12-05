using Dysk.Core.Smart;
using Xunit;

namespace Dysk.Core.Tests.Smart;

public sealed class DriveWearMessageTests
{
    [Fact]
    public void Hard_drive_without_write_total_says_wear_does_not_apply()
    {
        Assert.Equal("Hard drive: write wear doesn't apply (no TBW limit).", DriveWearReader.NoTotalMessage(isHdd: true, readable: true, []));
        Assert.Equal("Hard drive: write wear doesn't apply (no TBW limit).", DriveWearReader.NoTotalMessage(isHdd: true, readable: false, ["pass-through error 1"]));
    }

    [Fact]
    public void Ssd_readable_but_without_total_says_so()
    {
        Assert.Equal("This drive does not report total bytes written.", DriveWearReader.NoTotalMessage(isHdd: false, readable: true, []));
    }

    [Fact]
    public void Ssd_unreadable_lists_errors_once()
    {
        var m = DriveWearReader.NoTotalMessage(isHdd: false, readable: false, ["pass-through error 50", "pass-through error 50", "SMART error 1"]);
        Assert.Contains("pass-through error 50, SMART error 1", m);
    }
}
