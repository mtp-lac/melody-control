using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;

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
    private static DependencyProperty PlotBrush(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(BandPlot),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LineProperty = PlotBrush(nameof(Line));
    public static readonly DependencyProperty TextColorProperty = PlotBrush(nameof(TextColor));
    public static readonly DependencyProperty GridColorProperty = PlotBrush(nameof(GridColor));
    public static readonly DependencyProperty ZeroColorProperty = PlotBrush(nameof(ZeroColor));
    public static readonly DependencyProperty SurfaceProperty = PlotBrush(nameof(Surface));
    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public Brush TextColor { get => (Brush)GetValue(TextColorProperty); set => SetValue(TextColorProperty, value); }
    public Brush GridColor { get => (Brush)GetValue(GridColorProperty); set => SetValue(GridColorProperty, value); }
    public Brush ZeroColor { get => (Brush)GetValue(ZeroColorProperty); set => SetValue(ZeroColorProperty, value); }
    public Brush Surface { get => (Brush)GetValue(SurfaceProperty); set => SetValue(SurfaceProperty, value); }

    private readonly List<(Point Position, EqBandRow Band)> _points = [];
    private EqBandRow? _hover;
    public event Action<EqBandRow>? BandSelected;

    private EqBandRow? HitBand(Point cursor) => _points
        .Where(p => (p.Position - cursor).LengthSquared <= 225)
        .OrderBy(p => (p.Position - cursor).LengthSquared).Select(p => p.Band).FirstOrDefault();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var band = HitBand(e.GetPosition(this));
        if (band == _hover) return;
        _hover = band;
        Cursor = band is null ? Cursors.Arrow : Cursors.Hand;
        ToolTip = band is null ? null : $"Band {band.Number} · {band.Frequency} Hz · {band.GainText} dB";
        InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Cursor = null;
        InvalidateVisual();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (HitBand(e.GetPosition(this)) is { } row) BandSelected?.Invoke(row);
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _points.Clear();
        if (ActualWidth < 80 || ActualHeight < 50) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double width = ActualWidth - 56, height = ActualHeight - 36;
        double X(int hz) => 34 + Math.Log10(hz / 20.0) / 3 * width;
        double Y(double gain) => 10 + (12 - gain) / 24 * height;
        var grid = new Pen(GridColor, 1);
        foreach (int gain in new[] { -12, -6, 0, 6, 12 })
        {
            double y = Y(gain);
            dc.DrawLine(gain == 0 ? new Pen(ZeroColor, 1.2) : grid, new(34, y), new(width + 34, y));
            Text(dc, gain.ToString("+0;-0;0", CultureInfo.InvariantCulture), 12, y);
        }
        foreach (int hz in new[] { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000 })
        {
            double x = X(hz);
            dc.DrawLine(grid, new(x, 10), new(x, height + 10));
            Text(dc, hz >= 1000 ? $"{hz / 1000}k" : hz.ToString(), x, height + 26);
        }
        if (Bands is null) return;
        foreach (var band in Bands.OfType<EqBandRow>().Where(b => b.Available && !b.HasError).OrderBy(b => b.Frequency))
            _points.Add((new Point(X(band.Frequency), Y(band.Gain)), band));
        var outline = new Pen(Line, 2);
        for (int i = 1; i < _points.Count; i++) dc.DrawLine(outline, _points[i - 1].Position, _points[i].Position);
        foreach (var (point, row) in _points)
        {
            if (_hover == row)
            {
                dc.PushOpacity(0.23);
                dc.DrawEllipse(Line, null, point, 13, 13);
                dc.Pop();
            }
            dc.DrawEllipse(Surface, outline, point, 5, 5);
            if (row.IsDirty || _hover == row) dc.DrawEllipse(Line, null, point, 2.5, 2.5);
        }
    }
    private void Text(DrawingContext dc, string label, double x, double y)
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"),
            11, TextColor, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new(x - text.Width / 2, y - text.Height / 2));
    }
}
