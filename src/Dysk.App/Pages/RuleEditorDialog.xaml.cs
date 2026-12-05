using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dysk.Core.Rules;
using Wpf.Ui.Controls;

namespace Dysk.App.Pages;

public partial class RuleEditorDialog : FluentWindow
{
    private readonly RuleEditorModel _m;

    public RuleEditorDialog(RuleEditorModel model, bool capSupported)
    {
        InitializeComponent();
        _m = model;
        CapItem.Visibility = capSupported ? Visibility.Visible : Visibility.Collapsed;
        NameBox.Text = model.Name;
        Select(MatchBox, model.MatchKind.ToString());
        PatternBox.Text = model.Pattern ?? "";
        Select(DirectionBox, model.Direction.ToString());
        RateBox.Text = F(model.RateMBps);
        SustainBox.Text = F(model.SustainedMinutes);
        GbBox.Text = F(model.WindowGB);
        IdleBox.IsChecked = model.OnlyWhenIdle;
        Select(ActionBox, model.ActionKind.ToString());
        CapBox.Text = F(model.CapMBps);
        CooldownBox.Text = F(model.CooldownMinutes);
        EnabledBox.IsChecked = model.Enabled;
        Update();
    }

    public Rule? Result { get; private set; }

    private static void Select(ComboBox box, string tag) =>
        box.SelectedItem = box.Items.Cast<ComboBoxItem>().First(i => (string)i.Tag == tag);

    private static string? TagOf(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as string;

    private static string F(double? v) => v?.ToString("0.###", CultureInfo.CurrentCulture) ?? "";

    private static double? P(string s, List<string> errors, string field)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.CurrentCulture, out var v) ||
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
        errors.Add($"'{s}' is not a number ({field}).");
        return null;
    }

    private void Match_Changed(object sender, SelectionChangedEventArgs e) => Update();
    private void Action_Changed(object sender, SelectionChangedEventArgs e) => Update();

    private void Update()
    {
        if (PatternBox is null || CapBox is null) return;
        PatternBox.IsEnabled = TagOf(MatchBox) != "Any";
        CapBox.IsEnabled = TagOf(ActionBox) == "CapRate";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var errors = new List<string>();
        _m.Name = NameBox.Text;
        _m.MatchKind = Enum.Parse<MatchKind>(TagOf(MatchBox)!);
        _m.Pattern = PatternBox.Text;
        _m.Direction = Enum.Parse<IoDirection>(TagOf(DirectionBox)!);
        _m.RateMBps = P(RateBox.Text, errors, "rate");
        _m.SustainedMinutes = P(SustainBox.Text, errors, "minutes");
        _m.WindowGB = P(GbBox.Text, errors, "GB");
        _m.OnlyWhenIdle = IdleBox.IsChecked == true;
        _m.ActionKind = Enum.Parse<ActionKind>(TagOf(ActionBox)!);
        _m.CapMBps = P(CapBox.Text, errors, "cap");
        _m.CooldownMinutes = P(CooldownBox.Text, errors, "repeat") ?? 60;
        _m.Enabled = EnabledBox.IsChecked == true;

        if (errors.Count == 0)
        {
            var (rule, ruleErrors) = _m.Build();
            if (rule is not null) { Result = rule; DialogResult = true; return; }
            errors.AddRange(ruleErrors);
        }
        ErrorsText.Text = string.Join(Environment.NewLine, errors);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
