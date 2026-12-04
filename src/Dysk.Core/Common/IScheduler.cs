namespace Dysk.Core.Common;

public interface IScheduler
{
    IDisposable Schedule(TimeSpan delay, Action action);
}

public sealed class TimerScheduler : IScheduler
{
    public static readonly TimerScheduler Instance = new();

    public IDisposable Schedule(TimeSpan delay, Action action)
    {
        Timer? t = null;
        t = new Timer(_ => { t?.Dispose(); action(); }, null, delay, Timeout.InfiniteTimeSpan);
        return t;
    }
}
