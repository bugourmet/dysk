using System.Windows;
using System.Windows.Controls;
using Dysk.Core.Rules;
using Wpf.Ui.Controls;

namespace Dysk.App.Onboarding;

public partial class OnboardingWindow : FluentWindow
{
    private readonly OnboardingViewModel _vm;

    public OnboardingWindow(OnboardingViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        PresetList.ItemsSource = vm.Presets;
        AutostartToggle.IsChecked = vm.Autostart;
        Loaded += (_, _) => Render();
    }

    public bool Finished { get; private set; }

    private void Preset_Checked(object sender, RoutedEventArgs e) => _vm.Selected = (PresetKind)((FrameworkElement)sender).Tag;

    private void Back_Click(object sender, RoutedEventArgs e) { _vm.Back(); Render(); }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsLastStep) { _vm.Next(); Render(); return; }
        _vm.Autostart = AutostartToggle.IsChecked == true;
        _vm.Finish();
        Finished = true;
        Close();
    }

    private void Render()
    {
        Step0.Visibility = _vm.Step == 0 ? Visibility.Visible : Visibility.Collapsed;
        Step1.Visibility = _vm.Step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2.Visibility = _vm.Step == 2 ? Visibility.Visible : Visibility.Collapsed;
        BackButton.IsEnabled = !_vm.IsFirstStep;
        NextButton.Content = _vm.IsLastStep ? "Finish" : "Next";
        if (_vm.Step == 1)
        {
            // Radios only exist once the step is visible and laid out.
            Step1.UpdateLayout();
            foreach (var rb in FindRadios(PresetList)) rb.IsChecked = (PresetKind)rb.Tag == _vm.Selected;
        }
    }

    private static IEnumerable<RadioButton> FindRadios(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (c is RadioButton rb) yield return rb;
            foreach (var x in FindRadios(c)) yield return x;
        }
    }
}
