using System.ComponentModel;
using System.Windows;
using Dysk.Core.Collection;
using Wpf.Ui.Controls;

namespace Dysk.App;

public partial class MainWindow : FluentWindow
{
    public MainWindow()
    {
        InitializeComponent();
        // Fit small or portrait screens.
        var area = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(Width, area.Width - 40));
        Height = Math.Max(MinHeight, Math.Min(Height, area.Height - 40));
        Loaded += (_, _) => RootNavigation.Navigate(App.OpenRulesAfterOnboarding ? typeof(Pages.RulesPage) : typeof(Pages.DashboardPage));
        AppServices.Monitor.CollectorStateChanged += (s, reason) => Dispatcher.BeginInvoke(() => ShowFault(s, reason));
        ShowFault(AppServices.Monitor.Collector.State, AppServices.Monitor.Collector.FaultReason);
    }

    public void NavigateTo(Type page, object? dataContext = null) =>
        RootNavigation.Navigate(page, dataContext);

    public void ShowProcess(string exePath)
    {
        var db = AppServices.Monitor.Db;
        var vm = new Pages.ProcessDetailViewModel(exePath, db.Rollups, db.TopFiles, () => DateTimeOffset.UtcNow);
        NavigateTo(typeof(Pages.ProcessDetailPage), vm);
    }

    /// <summary>Opens the rule editor prefilled for an exe (Rules page, Task 14).</summary>
    public void MakeRuleFor(string exePath, Dysk.Core.Rules.RuleCondition? condition) =>
        NavigateTo(typeof(Pages.RulesPage), new Pages.RulePrefill(exePath, condition));

    private void ShowFault(CollectorState state, string? reason)
    {
        FaultBar.IsOpen = state == CollectorState.Faulted;
        FaultBar.Message = $"{reason} Dysk retries every 30 seconds.";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Close = minimize to tray. Exit lives in the tray menu.
        e.Cancel = true;
        Hide();
        base.OnClosing(e);
    }
}
