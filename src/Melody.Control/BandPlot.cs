using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Melody.Control;

public sealed class BandPlot : FrameworkElement
{
    public static readonly DependencyProperty BandsProperty = DependencyProperty.Register(nameof(Bands), typeof(IEnumerable), typeof(BandPlot), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, Changed));
    public IEnumerable? Bands { get => (IEnumerable?)GetValue(BandsProperty); set => SetValue(BandsProperty, value); }
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var plot = (BandPlot)d;
        if (e.OldValue is IEnumerable old) foreach (var row in old.OfType<INotifyPropertyChanged>()) row.PropertyChanged -= plot.RowChanged;
        if (e.NewValue is IEnumerable current) foreach (var row in current.OfType<INotifyPropertyChanged>()) row.PropertyChanged += plot.RowChanged;
    }
    private void RowChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var width = Math.Max(1, ActualWidth - 38); var height = Math.Max(1, ActualHeight - 28);
        var gridPen = new Pen(new SolidColorBrush(Color.FromRgb(46, 63, 78)), 1);
        var muted = new SolidColorBrush(Color.FromRgb(151, 172, 187));
        var accent = new SolidColorBrush(Color.FromRgb(141, 224, 186));
        foreach (int gain in new[] { -12, -6, 0, 6, 12 })
        {
            double y = 6 + (12 - gain) / 24.0 * height;
            dc.DrawLine(gridPen, new(32, y), new(width + 32, y));
            Text(dc, gain.ToString(CultureInfo.InvariantCulture), new(0, y - 6), muted);
        }
        foreach (int frequency in new[] { 20, 100, 1000, 10000, 20000 })
        {
            double x = 32 + Math.Log10(frequency / 20.0) / 3 * width;
            dc.DrawLine(gridPen, new(x, 6), new(x, height + 6));
            Text(dc, frequency >= 1000 ? $"{frequency / 1000}k" : frequency.ToString(), new(Math.Min(x - 8, ActualWidth - 28), height + 12), muted);
        }
        var points = Bands?.OfType<EqBandRow>().Where(b => b.Available && b.Frequency >= 20 && b.Frequency <= 20000 && double.IsFinite(b.Gain)).OrderBy(b => b.Frequency)
            .Select(b => new Point(32 + Math.Log10(b.Frequency / 20.0) / 3 * width, 6 + (12 - Math.Clamp(b.Gain, -12, 12)) / 24 * height)).ToArray() ?? [];
        for (int i = 1; i < points.Length; i++) dc.DrawLine(new Pen(accent, 1.5), points[i - 1], points[i]);
        foreach (var point in points) dc.DrawEllipse(accent, new Pen(new SolidColorBrush(Color.FromRgb(16, 25, 35)), 2), point, 5, 5);
    }
    private void Text(DrawingContext dc, string text, Point point, Brush brush) => dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip), point);
}
