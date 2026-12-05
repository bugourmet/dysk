using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Dysk.Core.Collection;
using Dysk.Core.Rules;

namespace Dysk.App.Pages;

public enum DashboardSort { Last24h, WriteRate, ReadRate, Projected }

public sealed partial class ProcessRow : ObservableObject
{
    public ProcessRow(string exePath) => ExePath = exePath;
    public string ExePath { get; }
    public string Name => Path.GetFileName(ExePath);
    [ObservableProperty] private double _writeMBps;
    [ObservableProperty] private double _readMBps;
    [ObservableProperty] private double _last24hGB;
    [ObservableProperty] private double _projectedTBPerYear;
    [ObservableProperty] private bool _isCritical;
    [ObservableProperty] private int _processCount;

    public string WriteText => Formatting.Rate(WriteMBps);
    public string ReadText => Formatting.Rate(ReadMBps);
    public string Last24hText => Formatting.Gb(Last24hGB);
    public string ProjectedText => Formatting.Tb(ProjectedTBPerYear) + "/yr";

    partial void OnWriteMBpsChanged(double value) => OnPropertyChanged(nameof(WriteText));
    partial void OnReadMBpsChanged(double value) => OnPropertyChanged(nameof(ReadText));
    partial void OnLast24hGBChanged(double value) => OnPropertyChanged(nameof(Last24hText));
    partial void OnProjectedTBPerYearChanged(double value) => OnPropertyChanged(nameof(ProjectedText));
}

/// <summary>Live process table + physical disk history. Rows are updated in place so the grid keeps selection and scroll.</summary>
public sealed partial class DashboardViewModel(Func<IEnumerable<IExeStats>> live, Func<DateTimeOffset> now, Func<double> physicalWriteMBps) : ObservableObject
{
    private TimeSpan _sampleInterval = TimeSpan.FromSeconds(1);
    private TimeSpan _chartSpan = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RateWindow = TimeSpan.FromSeconds(5);
    private readonly List<double> _history = [];

    public ObservableCollection<ProcessRow> Rows { get; } = [];
    public IReadOnlyList<double> DiskHistory => _history;

    [ObservableProperty] private DashboardSort _sortBy = DashboardSort.Last24h;
    [ObservableProperty] private string _diskNow = Formatting.Rate(0);

    public event Action? HistoryChanged;

    /// <summary>How often Refresh is called; with ChartSpan sets how many samples the chart keeps.</summary>
    public TimeSpan SampleInterval
    {
        get => _sampleInterval;
        set { _sampleInterval = value; TrimHistory(); }
    }

    public TimeSpan ChartSpan
    {
        get => _chartSpan;
        set { _chartSpan = value; TrimHistory(); }
    }

    public int HistoryLength => Math.Max(2, (int)Math.Round(_chartSpan / _sampleInterval));

    private void TrimHistory()
    {
        if (_history.Count > HistoryLength) _history.RemoveRange(0, _history.Count - HistoryLength);
    }

    public void Refresh()
    {
        var t = now();
        var stats = live()
            .Select(s => new
            {
                s.ExePath,
                W = s.AverageMBps(IoDirection.Write, RateWindow, t),
                R = s.AverageMBps(IoDirection.Read, RateWindow, t),
                Gb = s.TotalGB(IoDirection.Write, TimeSpan.FromHours(24), t),
                ReadGb = s.TotalGB(IoDirection.Read, TimeSpan.FromHours(24), t),
                Critical = CriticalProcesses.IsCritical(s.ExePath, s.LiveProcesses.Select(p => p.Pid)),
                Count = s.LiveProcesses.Count,
            })
            .Where(x => x.W > 0.001 || x.R > 0.001 || x.Gb > 0.0001 || x.ReadGb > 0.0001) // anything in the last 24 h
            .ToList();

        var sorted = SortBy switch
        {
            DashboardSort.WriteRate => stats.OrderByDescending(x => x.W),
            DashboardSort.ReadRate => stats.OrderByDescending(x => x.R),
            _ => stats.OrderByDescending(x => x.Gb),
        };

        int i = 0;
        foreach (var x in sorted.ThenBy(x => x.ExePath, StringComparer.OrdinalIgnoreCase))
        {
            int at = IndexOf(x.ExePath);
            ProcessRow row;
            if (at < 0) { row = new ProcessRow(x.ExePath); Rows.Insert(i, row); }
            else { row = Rows[at]; if (at != i) Rows.Move(at, i); }
            row.WriteMBps = x.W;
            row.ReadMBps = x.R;
            row.Last24hGB = x.Gb;
            row.ProjectedTBPerYear = Formatting.ProjectedTBPerYear(x.Gb);
            row.IsCritical = x.Critical;
            row.ProcessCount = x.Count;
            i++;
        }
        while (Rows.Count > i) Rows.RemoveAt(Rows.Count - 1);

        var disk = physicalWriteMBps();
        DiskNow = Formatting.Rate(disk);
        _history.Add(disk);
        TrimHistory();
        HistoryChanged?.Invoke();
    }

    private int IndexOf(string exe)
    {
        for (int k = 0; k < Rows.Count; k++)
            if (string.Equals(Rows[k].ExePath, exe, StringComparison.OrdinalIgnoreCase)) return k;
        return -1;
    }
}
