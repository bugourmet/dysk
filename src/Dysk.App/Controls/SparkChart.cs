using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Dysk.App.Controls;

/// <summary>Minimal area chart (no chart library): draws Values scaled to the control, plus a max label.</summary>
public sealed class SparkChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(SparkChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(SparkChart),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x4C, 0xA3, 0xF5)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(SparkChart), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values { get => (IReadOnlyList<double>?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    /// <summary>Call after mutating the same list instance.</summary>
    public void Redraw() => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        var values = Values;
        var grid = new Pen(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), 1);
        dc.DrawLine(grid, new Point(0, h - 0.5), new Point(w, h - 0.5));
        if (values is null || values.Count < 2 || w <= 0 || h <= 0) return;

        double max = Math.Max(values.Max(), 0.01);
        double top = 18; // room for the label
        double step = w / (values.Count - 1);
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(new Point(0, h), true, true);
            for (int i = 0; i < values.Count; i++)
                g.LineTo(new Point(i * step, h - (values[i] / max) * (h - top)), true, true);
            g.LineTo(new Point(w, h), true, true);
        }
        geo.Freeze();
        var fill = Stroke.Clone();
        fill.Opacity = 0.25;
        dc.DrawGeometry(fill, new Pen(Stroke, 1.5), geo);
        dc.DrawLine(grid, new Point(0, top), new Point(w, top));

        var label = new FormattedText($"max {max.ToString("0.##", CultureInfo.InvariantCulture)} {Unit}", CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, new SolidColorBrush(Color.FromArgb(170, 160, 160, 160)), 1.0);
        dc.DrawText(label, new Point(4, 1));
    }
}
