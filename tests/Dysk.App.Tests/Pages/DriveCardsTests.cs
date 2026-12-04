using Dysk.App.Pages;
using Dysk.Core.Smart;
using Dysk.Core.Storage;
using Xunit;

namespace Dysk.App.Tests.Pages;

public sealed class DriveCardsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Card_shows_written_daily_delta_and_rated_percent()
    {
        var wear = new DriveWear("disk0", "Samsung 990", true, 120.5, null);
        var history = new[] { new DriveWearSample(Now.AddHours(-24), "disk0", "Samsung 990", 120.0) };
        var card = DriveCards.Build(wear, history, ratedTbw: 600, Now);
        Assert.Equal("Samsung 990", card.Model);
        Assert.Equal("120.5 TB written", card.Written);
        Assert.Equal("+500 GB in the last 24 h", card.Delta);
        Assert.Equal("20% of rated 600 TBW", card.Rated);
    }

    [Fact]
    public void Unavailable_drive_shows_reason()
    {
        var card = DriveCards.Build(new DriveWear("disk1", "WD Blue", false, null, "needs admin"), [], null, Now);
        Assert.Equal("Unavailable: needs admin", card.Written);
        Assert.Null(card.Delta);
        Assert.Null(card.Rated);
    }

    [Fact]
    public void No_history_means_no_delta()
    {
        var card = DriveCards.Build(new DriveWear("disk0", "X", true, 1, null), [], null, Now);
        Assert.Null(card.Delta);
        Assert.Null(card.Rated);
    }
}
