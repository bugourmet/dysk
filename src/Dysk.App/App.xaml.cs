using System.Windows;
using System.Windows.Threading;
using Dysk.App.Services;
using Dysk.App.Tray;
using Dysk.Core;
using Dysk.Core.Rules;
using Dysk.Core.Storage;
using Serilog;
using Wpf.Ui.Appearance;

namespace Dysk.App;

public partial class App : Application
{
    private SingleInstance? _single;
    internal static bool OpenRulesAfterOnboarding { get; private set; }
    private DispatcherTimer? _trayTimer;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool startHidden = e.Args.Contains("--tray");

        _single = new SingleInstance();
        if (!_single.IsFirst)
        {
            _single.SignalFirst();
            Shutdown();
            return;
        }

        bool demo = Demo.DemoMode.Enabled; // only after the lock: never touch a running copy's files
        if (demo && Environment.GetEnvironmentVariable("DYSK_DATA_DIR") is not { Length: > 0 })
            Environment.SetEnvironmentVariable("DYSK_DATA_DIR", Demo.DemoMode.FreshDataDir());

        if (Environment.GetEnvironmentVariable("DYSK_DATA_DIR") is { Length: > 0 } dataDir) DataPaths.Root = dataDir; // dev/testing
        Directory.CreateDirectory(DataPaths.Logs);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(Path.Combine(DataPaths.Logs, "dysk-.log"), fileSizeLimitBytes: 1_000_000, rollOnFileSizeLimit: true, retainedFileCountLimit: 5)
            .CreateLogger();
        DispatcherUnhandledException += (_, ex) => { Log.Error(ex.Exception, "Unhandled UI exception"); ex.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            Log.Fatal(ex.ExceptionObject as Exception, "Unhandled exception");
            try { AppServices.Monitor?.Actions.ResumeAll(); } catch { /* best effort: never leave apps frozen */ }
        };

        AppServices.SettingsStore = new SettingsStore(DataPaths.Settings);
        AppServices.Settings = AppServices.SettingsStore.Load();
        if (demo) Demo.DemoMode.Prepare(AppServices.Settings);
        ApplyTheme(AppServices.Settings.Theme);

        if (!demo && Environment.GetEnvironmentVariable("DYSK_DATA_DIR") is not { Length: > 0 }) UseAdminOnlyRules();

        var options = new MonitorOptions(RetentionDays: AppServices.Settings.RetentionDays);
        var monitor = demo ? Demo.DemoMode.CreateMonitor(options) : DyskMonitor.CreateDefault(options);
        AppServices.Monitor = monitor;
        if (AppServices.Settings.ActivityLog) monitor.ActivityLog = new ActivityLog(DataPaths.Activity);
        if (monitor.Collector is Dysk.Core.Collection.KernelIoCollector kc)
            kc.SpillRestarted += () => Log.Warning("ETW was spilling events to disk (Dysk fell behind); trace session restarted ({Count} so far)", kc.SpillRestarts);

        var load = monitor.Rules.Load();
        if (load.Ok && monitor.Rules.Current is { } loaded && PresetFactory.Refresh(loaded) is { } fresh)
        {
            monitor.Rules.Save(fresh); // shipped preset updated (new known offenders/folders)
            Log.Information("Updated {Preset} preset rules to the shipped version", fresh.Preset);
        }
        if (!load.Ok)
        {
            Log.Warning("rules.json invalid: {Error}; moved to {Path}", load.Error, load.QuarantinedPath);
            System.Windows.MessageBox.Show(
                $"Your rules file could not be read, so Dysk moved it aside and kept going:\n\n{load.Error}\n\nThe file is now: {load.QuarantinedPath}",
                "Dysk", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        if (!AppServices.Settings.OnboardingDone || monitor.Rules.Current is null)
        {
            if (!RunOnboarding()) { Shutdown(); return; }
        }

        var handler = new Alerts.ToastActionHandler(new Pages.RulesViewModel(monitor.Rules), monitor.RunActionAsync,
            p => { ShowMain(); AppServices.Main?.MakeRuleFor(p.ExePath, p.Condition); },
            exe => CriticalProcesses.IsCritical(exe, monitor.Live.FirstOrDefault(s => string.Equals(s.ExePath, exe, StringComparison.OrdinalIgnoreCase))?.LiveProcesses.Select(x => x.Pid) ?? []));
        var toasts = new Alerts.ToastService(handler, a => Dispatcher.BeginInvoke(a));
        monitor.Alert += a => Dispatcher.BeginInvoke(() =>
        {
            AppServices.LastAlertAt = a.Record.At;
            Log.Information("Alert {Rule} {Exe}: {Reason} ({Result})", a.Record.RuleName, a.Record.ExePath, a.Record.Reason, a.Record.Result);
            toasts.ShowAlert(a);
        });
        monitor.ActionReapplied += (p, act, r) => Log.Information("Reapplied {Action} to {Exe} pid {Pid}: {Ok} {Error}", act.Kind, p.ExePath, p.Pid, r.Ok, r.Error);
        monitor.Start();
        Log.Information("Dysk started");

        AppServices.Tray = new TrayIcon(ShowMain, () => monitor.Paused = !monitor.Paused, () => monitor.Paused, ExitApp);
        _trayTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => UpdateTray(), Dispatcher);
        _trayTimer.Start();
        UpdateTray();

        AppServices.Main = new MainWindow();
        if (OpenRulesAfterOnboarding) startHidden = false;
        _single.ActivationRequested += () => Dispatcher.BeginInvoke(ShowMain);
        _single.Listen();
        if (!startHidden) ShowMain();
    }

    /// <summary>
    /// Rules decide what elevated Dysk does to processes, so they live where only admins can write
    /// (%ProgramData%\Dysk). Moves an older rules.json from %LocalAppData% once. Without admin, nothing changes.
    /// </summary>
    private static void UseAdminOnlyRules()
    {
        if (!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)) return;
        var legacy = DataPaths.Rules;
        if (!AdminOnlyFolder.Secure(DataPaths.AdminData))
        {
            Log.Warning("Could not secure {Dir}; rules stay in {Legacy}", DataPaths.AdminData, legacy);
            return;
        }
        DataPaths.RulesDir = DataPaths.AdminData;
        try
        {
            if (RuleStore.MoveLegacy(legacy, DataPaths.Rules)) Log.Information("Moved rules to {Path}", DataPaths.Rules);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning(e, "Could not move {Legacy} to {Path}", legacy, DataPaths.Rules);
        }
    }

    /// <summary>Returns false if the user closed onboarding without finishing.</summary>
    private static bool RunOnboarding()
    {
        var exe = Environment.ProcessPath!;
        var vm = new Onboarding.OnboardingViewModel(AppServices.Monitor.Rules, AppServices.SettingsStore, AppServices.Settings,
            on => on ? Autostart.Enable(exe) : Autostart.Disable() || true);
        var w = new Onboarding.OnboardingWindow(vm);
        w.ShowDialog();
        OpenRulesAfterOnboarding = vm.OpenRulesAfter;
        return w.Finished;
    }

    /// <summary>Same blue as the dashboard chart.</summary>
    public static readonly System.Windows.Media.Color Accent = System.Windows.Media.Color.FromRgb(0x4C, 0xA3, 0xF5);

    public static void ApplyTheme(string theme)
    {
        switch (theme)
        {
            case "Light": ApplicationThemeManager.Apply(ApplicationTheme.Light); break;
            case "Dark": ApplicationThemeManager.Apply(ApplicationTheme.Dark); break;
            default: ApplicationThemeManager.ApplySystemTheme(); break;
        }
        ApplicationAccentColorManager.Apply(Accent, ApplicationThemeManager.GetAppTheme());
    }

    public static void ShowMain()
    {
        var w = AppServices.Main;
        if (w is null) return;
        AppServices.AcknowledgedAt = DateTimeOffset.UtcNow;
        w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
    }

    private static void UpdateTray()
    {
        var m = AppServices.Monitor;
        var now = DateTimeOffset.UtcNow;
        var window = TimeSpan.FromSeconds(5);
        var top = m.Live.Select(s => (s.ExePath, Rate: s.AverageMBps(IoDirection.Write, window, now)))
                        .OrderByDescending(x => x.Rate).FirstOrDefault();
        var state = TrayStateRules.Compute(m.Collector.State == Core.Collection.CollectorState.Faulted, AppServices.LastAlertAt, AppServices.AcknowledgedAt, now);
        AppServices.Tray?.Update(state, TrayStateRules.Tooltip(state, top.Rate > 0.05 ? top.ExePath : null, top.Rate));
    }

    private void ExitApp()
    {
        _trayTimer?.Stop();
        AppServices.Tray?.Dispose();
        AppServices.Monitor.Dispose();
        AppServices.Monitor.Db.Dispose();
        _single?.Dispose();
        Log.Information("Dysk exited");
        Log.CloseAndFlush();
        Shutdown();
    }
}
