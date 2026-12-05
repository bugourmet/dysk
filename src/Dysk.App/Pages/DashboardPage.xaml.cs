using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Dysk.Core.Rules;

namespace Dysk.App.Pages;

public partial class DashboardPage : Page
{
    private readonly DashboardViewModel _vm;
    private readonly DispatcherTimer _timer;

    public DashboardPage()
    {
        InitializeComponent();
        var m = AppServices.Monitor;
        _vm = new DashboardViewModel(() => m.Live, () => DateTimeOffset.UtcNow,
            () => m.Aggregator.PhysicalDisks().Sum(d => m.Aggregator.PhysicalMBps(d, IoDirection.Write, TimeSpan.FromSeconds(1))));
        Grid.ItemsSource = _vm.Rows;
        DiskChart.Values = _vm.DiskHistory;
        _vm.HistoryChanged += () => { DiskChart.Redraw(); DiskNowText.Text = _vm.DiskNow; };

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Tick(), Dispatcher);
        Loaded += (_, _) =>
        {
            // Display settings may have changed on the Settings page.
            _vm.SampleInterval = _timer.Interval = TimeSpan.FromSeconds(AppServices.Settings.RefreshSeconds);
            _vm.ChartSpan = TimeSpan.FromMinutes(AppServices.Settings.ChartMinutes);
            DiskTitle.Text = $"Actual disk writes (all drives, last {AppServices.Settings.ChartMinutes} min)";
        };
        Loaded += (_, _) => { _timer.Start(); Tick(); RefreshDrives(); m.WearUpdated += OnWear; };
        Unloaded += (_, _) => { _timer.Stop(); m.WearUpdated -= OnWear; };
    }

    private void OnWear(IReadOnlyList<Core.Smart.DriveWear> _) => Dispatcher.BeginInvoke(RefreshDrives);

    private void Tick()
    {
        // Only work while the window is visible: Dysk must stay cheap in the tray.
        if (Window.GetWindow(this) is { IsVisible: true }) _vm.Refresh();
    }

    private void RefreshDrives()
    {
        var m = AppServices.Monitor;
        var now = DateTimeOffset.UtcNow;
        var cards = m.LastWear.Select(w => DriveCards.Build(w, m.Db.Wear(w.DriveId, now.AddHours(-26)),
            AppServices.Settings.RatedTbwByDrive.TryGetValue(w.DriveId, out var r) ? r : null, now)).ToList();
        DriveList.ItemsSource = cards;
        NoDrives.Visibility = cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || SortBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _vm.SortBy = Enum.Parse<DashboardSort>(tag);
        _vm.Refresh();
    }

    private void Grid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is ProcessRow row) AppServices.Main?.ShowProcess(row.ExePath);
    }

    private void Grid_KeyDown(object sender, KeyEventArgs e) =>
        e.Handled = GridActivation.Handle(e.Key, Grid.SelectedItem as ProcessRow, r => AppServices.Main?.ShowProcess(r.ExePath));
}
