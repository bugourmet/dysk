using System.Globalization;
using Dysk.Core.Smart;
using Dysk.Core.Storage;

namespace Dysk.App.Pages;

public sealed record DriveCard(string DriveId, string Model, string Written, string? Delta, string? Rated);

public static class DriveCards
{
    /// <param name="history">Stored samples for this drive; the oldest one within the last ~25 h is the delta baseline.</param>
    public static DriveCard Build(DriveWear wear, IReadOnlyList<DriveWearSample> history, double? ratedTbw, DateTimeOffset now)
    {
        if (wear.TotalWrittenTB is not { } tb)
            return new DriveCard(wear.DriveId, wear.Model, wear.Unavailable ?? "Not available.", null, null);

        string? delta = null;
        var baseline = history.Where(h => h.At >= now - TimeSpan.FromHours(25) && h.At <= now - TimeSpan.FromHours(1))
                              .OrderBy(h => h.At).FirstOrDefault();
        if (baseline is not null)
        {
            var d = Math.Max(0, tb - baseline.TotalWrittenTB);
            var hours = Math.Round((now - baseline.At).TotalHours);
            delta = $"+{(d < 1 ? (d * 1000).ToString("0", CultureInfo.InvariantCulture) + " GB" : d.ToString("0.##", CultureInfo.InvariantCulture) + " TB")} in the last {hours:0} h";
        }

        string? rated = ratedTbw is > 0 ? $"{(tb / ratedTbw.Value * 100).ToString("0", CultureInfo.InvariantCulture)}% of rated {ratedTbw.Value.ToString("0", CultureInfo.InvariantCulture)} TBW" : null;
        return new DriveCard(wear.DriveId, wear.Model, $"{tb.ToString("0.0#", CultureInfo.InvariantCulture)} TB written", delta, rated);
    }
}
