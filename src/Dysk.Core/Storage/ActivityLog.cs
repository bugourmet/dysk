using System.Globalization;
using System.Text;
using Dysk.Core.Collection;

namespace Dysk.Core.Storage;

/// <summary>
/// Optional per-app activity log: one CSV row per app per minute, one file per UTC day. Off by default;
/// appended once a minute from DyskMonitor.Flush so its own disk cost stays small.
/// </summary>
public sealed class ActivityLog(string directory)
{
    private const string Header = "minute_utc,app,path,read_mb,write_mb,top_file";
    private const double MB = 1024 * 1024;

    public string Directory => directory;

    public void Append(IEnumerable<MinuteRollup> rollups)
    {
        foreach (var day in rollups.GroupBy(r => r.Minute.UtcDateTime.Date))
        {
            System.IO.Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"activity-{day.Key:yyyy-MM-dd}.csv");
            var sb = new StringBuilder();
            if (!File.Exists(path)) sb.Append(Header).Append('\n');
            foreach (var r in day.OrderBy(r => r.Minute))
            {
                var top = r.TopFiles.Count > 0 ? r.TopFiles.MaxBy(f => f.Bytes).File : "";
                sb.Append(r.Minute.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).Append(',')
                  .Append(Csv(Path.GetFileName(r.ExePath))).Append(',')
                  .Append(Csv(r.ExePath)).Append(',')
                  .Append((r.LogicalRead / MB).ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                  .Append((r.LogicalWrite / MB).ToString("0.00", CultureInfo.InvariantCulture)).Append(',')
                  .Append(Csv(top)).Append('\n');
            }
            File.AppendAllText(path, sb.ToString());
        }
    }

    private static string Csv(string s) =>
        s.IndexOfAny([',', '"', '\n', '\r']) < 0 ? s : "\"" + s.Replace("\"", "\"\"") + "\"";
}
