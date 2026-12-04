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
        Loaded += (_, _) => RootNavigation.Navigate(typeof(Pages.DashboardPage));
        AppServices.Monitor.CollectorStateChanged += (s, reason) => Dispatcher.BeginInvoke(() => ShowFault(s, reason));
        ShowFault(AppServices.Monitor.Collector.State, AppServices.Monitor.Collector.FaultReason);
    }

    public void NavigateTo(Type page, object? dataContext = null) =>
        RootNavigation.Navigate(page, dataContext);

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
