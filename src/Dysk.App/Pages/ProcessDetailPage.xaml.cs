using System.Windows;
using System.Windows.Controls;
using Dysk.Core.Actions;
using Dysk.Core.Collection;
using Dysk.Core.Rules;

namespace Dysk.App.Pages;

public partial class ProcessDetailPage : Page
{
    private ProcessDetailViewModel? _vm;

    public ProcessDetailPage()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Bind();
        Loaded += (_, _) => Bind();
    }

    private string Exe => _vm?.ExePath ?? "";

    private void Bind()
    {
        if (DataContext is not ProcessDetailViewModel vm || ReferenceEquals(vm, _vm)) return;
        _vm = vm;
        NameText.Text = vm.Name;
        PathText.Text = vm.ExePath;
        var known = KnownOffenders.Find(vm.Name);
        KnownText.Visibility = known is null ? Visibility.Collapsed : Visibility.Visible;
        if (known is not null) KnownText.Text = $"Known offender ({known.Vendor}): {known.Notes}" + (known.FixHint is null ? "" : $"\nFix: {known.FixHint}");

        var critical = CriticalProcesses.IsCritical(vm.ExePath, Live().Select(p => p.Pid));
        foreach (var b in new[] { LowerButton, CapButton, SuspendButton, KillButton }) b.IsEnabled = !critical;
        CapButton.Visibility = AppServices.Monitor.Actions.Native.CapRateSupported ? Visibility.Visible : Visibility.Collapsed;
        if (critical) ResultText.Text = "This is a core Windows process (or Dysk itself). Dysk only reports on it and never acts on it.";
        RefreshPersistent();
        Reload();
    }

    private void Reload()
    {
        if (_vm is null) return;
        _vm.Load();
        Chart.Values = _vm.WritePoints;
        SummaryText.Text = _vm.Summary;
        var live = AppServices.Monitor.Live.FirstOrDefault(s => string.Equals(s.ExePath, Exe, StringComparison.OrdinalIgnoreCase));
        var liveFiles = live?.TopFiles(IoDirection.Write, 15).Select(f => new FileRow(f.File, Formatting.Bytes(f.Bytes))) ?? [];
        FilesGrid.ItemsSource = _vm.TopFiles.Count > 0 ? _vm.TopFiles : liveFiles.ToList();
    }

    private IReadOnlyCollection<ProcessInfo> Live() =>
        AppServices.Monitor.Live.FirstOrDefault(s => string.Equals(s.ExePath, Exe, StringComparison.OrdinalIgnoreCase))?.LiveProcesses ?? [];

    private void RefreshPersistent()
    {
        var p = AppServices.Monitor.Actions.Persistent.GetValueOrDefault(Exe);
        PersistentText.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        PersistentText.Text = p?.Kind == ActionKind.CapRate ? $"Capped at {p.CapMBps:0.#} MB/s (reapplied when it restarts)." : "Disk priority lowered (reapplied when it restarts).";
        UndoButton.IsEnabled = p is not null;
    }

    private async Task Run(RuleAction action, string verb)
    {
        var results = await AppServices.Monitor.RunActionAsync(Exe, action);
        ResultText.Text = results.Count == 0 ? "No running process to act on."
            : string.Join("\n", results.Select(r => r.R.Ok ? $"{verb} (pid {r.P.Pid})." : $"pid {r.P.Pid}: {r.R.Error}"));
        RefreshPersistent();
    }

    private static bool Confirm(string text) =>
        System.Windows.MessageBox.Show(text, "Dysk", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    private async void Lower_Click(object sender, RoutedEventArgs e) => await Run(new RuleAction(ActionKind.LowerIoPriority), "Disk priority lowered");
    private async void Cap_Click(object sender, RoutedEventArgs e) => await Run(new RuleAction(ActionKind.CapRate, 1), "Capped at 1 MB/s");

    private async void Suspend_Click(object sender, RoutedEventArgs e)
    {
        if (Confirm($"Suspend {_vm?.Name}? It will freeze until you resume it.")) await Run(new RuleAction(ActionKind.Suspend), "Suspended");
    }

    private async void Kill_Click(object sender, RoutedEventArgs e)
    {
        if (Confirm($"End {_vm?.Name}? Unsaved work in it will be lost.")) await Run(new RuleAction(ActionKind.Kill), "Ended");
    }

    private void Resume_Click(object sender, RoutedEventArgs e)
    {
        var suspended = AppServices.Monitor.Actions.Suspended.Where(p => string.Equals(p.ExePath, Exe, StringComparison.OrdinalIgnoreCase)).ToList();
        ResultText.Text = suspended.Count == 0 ? "Nothing suspended by Dysk."
            : string.Join("\n", suspended.Select(p => AppServices.Monitor.Actions.Resume(p) is { Ok: true } ? $"Resumed (pid {p.Pid})." : $"pid {p.Pid}: could not resume."));
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        AppServices.Monitor.Actions.ClearPersistent(Exe);
        ResultText.Text = "Back to normal.";
        RefreshPersistent();
    }

    private void Rule_Click(object sender, RoutedEventArgs e) => AppServices.Main?.MakeRuleFor(Exe, null);

    private void Range_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_vm is null || RangeBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        _vm.Range = Enum.Parse<DetailRange>(tag);
        Reload();
    }

    private void Back_Click(object sender, RoutedEventArgs e) => AppServices.Main?.NavigateTo(typeof(DashboardPage));
}
