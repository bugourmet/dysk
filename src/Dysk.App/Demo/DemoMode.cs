using Dysk.App.Services;
using Dysk.Core;
using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Common;
using Dysk.Core.Rules;
using Dysk.Core.Storage;

namespace Dysk.App.Demo;

/// <summary>
/// DYSK_DEMO=1: synthetic data in a throwaway folder, no tracing, no admin, actions do nothing.
/// For screenshots and UI work. Never touches real processes or %LocalAppData%\Dysk.
/// </summary>
public static class DemoMode
{
    public static bool Enabled => Environment.GetEnvironmentVariable("DYSK_DEMO") == "1";

    /// <summary>
    /// New empty data folder for a demo run when DYSK_DATA_DIR isn't set. Old demo folders are removed
    /// best-effort; one still in use is left alone.
    /// </summary>
    public static string FreshDataDir()
    {
        var parent = Path.Combine(Path.GetTempPath(), "dysk-demo");
        if (Directory.Exists(parent))
            foreach (var old in Directory.GetDirectories(parent))
                try { Directory.Delete(old, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Path.Combine(parent, Guid.NewGuid().ToString("N")[..8]);
    }

    public static DyskMonitor CreateMonitor(MonitorOptions options)
    {
        var clock = SystemClock.Instance;
        var now = clock.UtcNow;
        var db = new DyskDb(DataPaths.Db);
        db.Migrate();
        db.WriteBatch(DemoData.History(now), DemoData.Alerts(now), DemoData.WearHistory(now));

        var rules = new RuleStore(DataPaths.Rules);
        if (rules.Load().Ok && rules.Current is null) rules.Save(PresetFactory.Build(PresetKind.Balanced));

        return new DyskMonitor(new DemoSource(), new IoAggregator(clock), new RuleEngine(clock), rules,
            new ActionCoordinator(new NoActions()), db, new DemoWear(), new BusyUser(), clock, options);
    }

    public static void Prepare(AppSettings s)
    {
        s.OnboardingDone = true;
        s.ChartMinutes = 1; // fills in a minute, for screenshots
        foreach (var (k, v) in DemoData.RatedTbw) s.RatedTbwByDrive[k] = v;
    }

    private sealed class BusyUser : IIdleProvider { public TimeSpan SinceLastInput => TimeSpan.Zero; }

    private sealed class NoActions : IProcessActions
    {
        private static ActionResult Ok(ProcessInfo _) => ActionResult.Success;
        public ActionResult LowerIoPriority(ProcessInfo p) => Ok(p);
        public ActionResult RestoreIoPriority(ProcessInfo p) => Ok(p);
        public ActionResult CapRate(ProcessInfo p, double mbps) => Ok(p);
        public ActionResult RemoveCap(ProcessInfo p) => Ok(p);
        public ActionResult Suspend(ProcessInfo p) => Ok(p);
        public ActionResult Resume(ProcessInfo p) => Ok(p);
        public ActionResult Kill(ProcessInfo p) => Ok(p);
        public bool CapRateSupported => true;
        public IoPriority? GetIoPriority(ProcessInfo p) => IoPriority.Normal;
    }
}
