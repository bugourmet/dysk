using System.Windows;
using System.Windows.Controls;
using Dysk.Core.Rules;
using Microsoft.Win32;

namespace Dysk.App.Pages;

public partial class RulesPage : Page
{
    private readonly RulesViewModel _vm = new(AppServices.Monitor.Rules);
    private bool _syncing;

    public RulesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { _vm.Reload(); Render(); HandlePrefill(); };
        DataContextChanged += (_, _) => HandlePrefill();
    }

    private void HandlePrefill()
    {
        if (DataContext is not RulePrefill p || !IsLoaded) return;
        DataContext = null;
        OpenEditor(RuleEditorModel.FromPrefill(p));
    }

    private void Render()
    {
        _syncing = true;
        PresetBox.SelectedItem = PresetBox.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == _vm.Preset.ToString());
        _syncing = false;
        RulesGrid.ItemsSource = _vm.Rules;
        ErrorBar.IsOpen = _vm.Error is not null;
        ErrorBar.Message = _vm.Error ?? "";
    }

    private void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || PresetBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var kind = Enum.Parse<PresetKind>(tag);
        if (kind == _vm.Preset) return;
        if (kind == PresetKind.Custom) { _vm.MarkCustom(); Render(); return; } // keep rules, mark custom
        var ok = System.Windows.MessageBox.Show($"Replace all rules with the {tag} preset? Your custom changes will be lost.", "Dysk",
            MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        if (ok) _vm.SwitchPreset(kind);
        Render();
    }

    private void Add_Click(object sender, RoutedEventArgs e) =>
        OpenEditor(new RuleEditorModel { Name = "New rule", WindowGB = 5 });

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (RulesGrid.SelectedItem is Rule r) OpenEditor(RuleEditorModel.FromRule(r));
    }

    private void Rules_KeyDown(object sender, System.Windows.Input.KeyEventArgs e) =>
        e.Handled = GridActivation.Handle(e.Key, RulesGrid.SelectedItem as Rule, r => OpenEditor(RuleEditorModel.FromRule(r)));

    private void EditRow_Click(object sender, RoutedEventArgs e)
    {
        var r = Find(sender);
        if (r is not null) OpenEditor(RuleEditorModel.FromRule(r));
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var r = Find(sender);
        if (r is null) return;
        if (System.Windows.MessageBox.Show($"Delete rule \"{r.Name}\"?", "Dysk", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _vm.Delete(r.Id);
        Render();
    }

    private void Enabled_Click(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { Tag: string id } cb) { _vm.SetEnabled(id, cb.IsChecked == true); Render(); }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Dysk rules (*.json)|*.json" };
        if (dlg.ShowDialog() == true) { _vm.Import(dlg.FileName); Render(); }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "Dysk rules (*.json)|*.json", FileName = "dysk-rules.json" };
        if (dlg.ShowDialog() == true) { _vm.Export(dlg.FileName); Render(); }
    }

    private Rule? Find(object sender) => sender is FrameworkElement { Tag: string id } ? _vm.Rules.FirstOrDefault(r => r.Id == id) : null;

    private void OpenEditor(RuleEditorModel model)
    {
        var dlg = new RuleEditorDialog(model, AppServices.Monitor.Actions.Native.CapRateSupported) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true && dlg.Result is { } rule) { _vm.Upsert(rule); Render(); }
    }
}
