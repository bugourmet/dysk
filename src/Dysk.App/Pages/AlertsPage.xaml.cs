using System.Windows.Controls;
using System.Windows.Input;

namespace Dysk.App.Pages;

public sealed record AlertRow(string When, string App, string ExePath, string Reason, string Action, string Result);

public partial class AlertsPage : Page
{
    public AlertsPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            AppServices.AcknowledgedAt = DateTimeOffset.UtcNow;
            AlertsGrid.ItemsSource = AppServices.Monitor.Db.Alerts(500).Select(a => new AlertRow(
                a.At.ToLocalTime().ToString("g"), Path.GetFileName(a.ExePath), a.ExePath, a.Reason, a.Action.ToString(), a.Result ?? "")).ToList();
        };
    }

    private void Alerts_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AlertsGrid.SelectedItem is AlertRow r) AppServices.Main?.ShowProcess(r.ExePath);
    }

    private void Alerts_KeyDown(object sender, KeyEventArgs e) =>
        e.Handled = GridActivation.Handle(e.Key, AlertsGrid.SelectedItem as AlertRow, r => AppServices.Main?.ShowProcess(r.ExePath));
}
