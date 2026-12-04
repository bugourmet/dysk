using CommunityToolkit.Mvvm.ComponentModel;
using Dysk.Core.Collection;

namespace Dysk.App.Pages;

public enum DetailRange { Hour, Day, Week, Month }

public sealed record FileRow(string File, string Size);

/// <summary>History for one exe from SQLite (flushed minutes), bucketed for the chart.</summary>
public sealed partial class ProcessDetailViewModel(
    string exePath,
    Func<string, DateTimeOffset, DateTimeOffset, IReadOnlyList<MinuteRollup>> rollups,
    Func<string, DateTimeOffset, DateTimeOffset, int, IReadOnlyList<(string File, long Bytes)>> topFiles,
    Func<DateTimeOffset> now) : ObservableObject
{
    public string ExePath { get; } = exePath;
    public string Name => Path.GetFileName(ExePath);

    [ObservableProperty] private DetailRange _range = DetailRange.Day;
    [ObservableProperty] private IReadOnlyList<double> _writePoints = [];
    [ObservableProperty] private IReadOnlyList<FileRow> _topFiles = [];
    [ObservableProperty] private long _totalWriteBytes;
    [ObservableProperty] private string _summary = "";

    public static (TimeSpan Span, int Buckets) Shape(DetailRange r) => r switch
    {
        DetailRange.Hour => (TimeSpan.FromHours(1), 60),
        DetailRange.Day => (TimeSpan.FromHours(24), 96),
        DetailRange.Week => (TimeSpan.FromDays(7), 84),
        _ => (TimeSpan.FromDays(30), 120),
    };

    public void Load()
    {
        var (span, count) = Shape(Range);
        var to = now();
        var from = to - span;
        var bucket = span / count;
        var points = new double[count];
        long total = 0;
        foreach (var r in rollups(ExePath, from, to))
        {
            int i = (int)Math.Floor((r.Minute - from) / bucket);
            if (i < 0 || i >= count) continue;
            points[i] += r.LogicalWrite / (1024d * 1024);
            total += r.LogicalWrite;
        }
        WritePoints = points;
        TotalWriteBytes = total;
        Summary = $"{Formatting.Bytes(total)} written in the last {Label(Range)} (y-axis: MB per {Label(bucket)})";
        TopFiles = topFiles(ExePath, from, to, 15).Select(f => new FileRow(f.File, Formatting.Bytes(f.Bytes))).ToList();
    }

    partial void OnRangeChanged(DetailRange value) => Load();

    private static string Label(DetailRange r) => r switch { DetailRange.Hour => "hour", DetailRange.Day => "24 hours", DetailRange.Week => "7 days", _ => "30 days" };

    private static string Label(TimeSpan t) => t.TotalHours >= 1 ? $"{t.TotalHours:0} h" : $"{t.TotalMinutes:0} min";
}
