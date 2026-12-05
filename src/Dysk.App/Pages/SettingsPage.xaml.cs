using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dysk.App.Services;
using Dysk.Core.Storage;

namespace Dysk.App.Pages;

public sealed class DriveTbwRow
{
    public required string DriveId { get; init; }
    public required string Label { get; init; }
    public string Tbw { get; set; } = "";
}

public partial class SettingsPage : Page
{
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Load();
    }

    private static AppSettings S => AppServices.Settings;

    private void Load()
    {
        _loading = true;
        AutostartToggle.IsChecked = Autostart.IsEnabled();
        RetentionBox.Text = S.RetentionDays.ToString(CultureInfo.CurrentCulture);
        ThemeBox.SelectedItem = ThemeBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == S.Theme);
        RefreshBox.SelectedItem = RefreshBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == S.RefreshSeconds.ToString(CultureInfo.InvariantCulture));
        ChartBox.SelectedItem = ChartBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == S.ChartMinutes.ToString(CultureInfo.InvariantCulture));
        ActivityToggle.IsChecked = S.ActivityLog;
        DrivesList.ItemsSource = AppServices.Monitor.LastWear.Select(d => new DriveTbwRow
        {
            DriveId = d.DriveId,
            Label = $"{d.Model} ({d.DriveId})",
            Tbw = S.RatedTbwByDrive.TryGetValue(d.DriveId, out var v) ? v.ToString("0", CultureInfo.CurrentCulture) : "",
        }).ToList();
        RenderPersistent();
        _loading = false;
    }

    private void RenderPersistent()
    {
        var p = AppServices.Monitor.Actions.Persistent;
        PersistentText.Text = p.Count == 0 ? "None." : string.Join("\n", p.Select(kv => $"{Path.GetFileName(kv.Key)}: {kv.Value.Kind}"));
    }

    private void Autostart_Click(object sender, RoutedEventArgs e)
    {
        var on = AutostartToggle.IsChecked == true;
        var ok = on ? Autostart.Enable(Environment.ProcessPath!) : Autostart.Disable();
        S.Autostart = on && ok;
        AppServices.SaveSettings();
        StatusText.Text = ok ? (on ? "Dysk will start when you sign in." : "Dysk won't start with Windows.") : "Could not change the scheduled task.";
        AutostartToggle.IsChecked = Autostart.IsEnabled();
    }

    private void Retention_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading || !int.TryParse(RetentionBox.Text, out var days)) { RetentionBox.Text = S.RetentionDays.ToString(CultureInfo.CurrentCulture); return; }
        S.RetentionDays = Math.Clamp(days, 7, 365);
        RetentionBox.Text = S.RetentionDays.ToString(CultureInfo.CurrentCulture);
        AppServices.SaveSettings();
        StatusText.Text = "Saved. The new history length applies after Dysk restarts.";
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || ThemeBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        S.Theme = tag;
        AppServices.SaveSettings();
        App.ApplyTheme(tag);
    }

    private void Display_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (RefreshBox.SelectedItem is ComboBoxItem { Tag: string r }) S.RefreshSeconds = int.Parse(r, CultureInfo.InvariantCulture);
        if (ChartBox.SelectedItem is ComboBoxItem { Tag: string c }) S.ChartMinutes = int.Parse(c, CultureInfo.InvariantCulture);
        AppServices.SaveSettings();
    }

    private void Activity_Click(object sender, RoutedEventArgs e)
    {
        S.ActivityLog = ActivityToggle.IsChecked == true;
        AppServices.Monitor.ActivityLog = S.ActivityLog ? new ActivityLog(DataPaths.Activity) : null;
        AppServices.SaveSettings();
        StatusText.Text = S.ActivityLog ? $"Logging app activity to {DataPaths.Activity} (written once a minute)." : "Activity logging is off.";
    }

    private void OpenActivity_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(DataPaths.Activity);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataPaths.Activity}\"") { UseShellExecute = true });
    }

    private void Tbw_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not FrameworkElement { DataContext: DriveTbwRow row }) return;
        if (double.TryParse(row.Tbw, NumberStyles.Float, CultureInfo.CurrentCulture, out var tbw) && tbw > 0) S.RatedTbwByDrive[row.DriveId] = tbw;
        else S.RatedTbwByDrive.Remove(row.DriveId);
        AppServices.SaveSettings();
    }

    private void ClearPersistent_Click(object sender, RoutedEventArgs e)
    {
        foreach (var exe in AppServices.Monitor.Actions.Persistent.Keys.ToList()) AppServices.Monitor.Actions.ClearPersistent(exe);
        RenderPersistent();
        StatusText.Text = "All apps are back to normal disk priority.";
    }

    private void OpenData_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataPaths.Root}\"") { UseShellExecute = true });
}
