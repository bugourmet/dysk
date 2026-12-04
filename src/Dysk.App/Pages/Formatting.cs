using System.Globalization;

namespace Dysk.App.Pages;

public static class Formatting
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(long bytes)
    {
        double v = bytes;
        int u = 0;
        while (Math.Abs(v) >= 1024 && u < Units.Length - 1) { v /= 1024; u++; }
        return $"{v.ToString("0.#", CultureInfo.InvariantCulture)} {Units[u]}";
    }

    public static string Gb(double gb) => gb >= 1 ? $"{gb.ToString("0.0", CultureInfo.InvariantCulture)} GB" : Bytes((long)(gb * 1024 * 1024 * 1024));

    public static string Rate(double mbps) => $"{mbps.ToString("0.##", CultureInfo.InvariantCulture)} MB/s";

    public static string Tb(double tb) => $"{tb.ToString("0.##", CultureInfo.InvariantCulture)} TB";

    /// <summary>GB in the last 24 h projected to a year, in TB (decimal-ish: 1 TB = 1000 GB, as drive ratings use).</summary>
    public static double ProjectedTBPerYear(double gb24h) => gb24h * 365 / 1000;
}
