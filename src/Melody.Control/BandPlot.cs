using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using Melody.Core;

namespace Melody.Control;

public sealed class BandPlot : FrameworkElement
{
    public static readonly DependencyProperty BandsProperty = DependencyProperty.Register(nameof(Bands), typeof(IEnumerable), typeof(BandPlot), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, Changed));
    public IEnumerable? Bands { get => (IEnumerable?)GetValue(BandsProperty); set => SetValue(BandsProperty, value); }
    private static void Changed(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var plot = (BandPlot)d;
        plot.EndGesture();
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
    public static readonly DependencyProperty EditableProperty = DependencyProperty.Register(nameof(Editable), typeof(bool), typeof(BandPlot),
        new FrameworkPropertyMetadata(false, (d, _) => ((BandPlot)d).EndGesture()));
    public static readonly DependencyProperty MasterGainProperty = DependencyProperty.Register(nameof(MasterGain), typeof(double), typeof(BandPlot),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public bool Editable { get => (bool)GetValue(EditableProperty); set => SetValue(EditableProperty, value); }
    public double MasterGain { get => (double)GetValue(MasterGainProperty); set => SetValue(MasterGainProperty, value); }
    private EqBandRow? _hover, _pressed;
    private Point _origin;
    private int _initialHz;
    private double _initialGain;
    private bool _dragging;
    public event Action<EqBandRow>? BandSelected;
    private Rect Chart => new(34, 10, Math.Max(1, ActualWidth - 56), Math.Max(1, ActualHeight - 36));

    private EqBandRow? HitBand(Point cursor) => _points
        .Where(p => (p.Position - cursor).LengthSquared <= 225)
        .OrderBy(p => (p.Position - cursor).LengthSquared).Select(p => p.Band).FirstOrDefault();

    private static string Description(EqBandRow row) => row.Filter <= 2
        ? $"Band {row.Number} · {row.Frequency} Hz · {row.GainText} dB"
        : $"Band {row.Number} · {row.Frequency} Hz · Frequency only";

    private void Hover(EqBandRow? band)
    {
        _hover = band;
        Cursor = band is null ? null : Editable ? band.Filter <= 2 ? Cursors.SizeAll : Cursors.SizeWE : Cursors.Hand;
        ToolTip = band is null || _dragging ? null : Description(band);
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed != null && e.LeftButton != MouseButtonState.Pressed) EndGesture();
        MovePointer(e.GetPosition(this));
    }

    internal void MovePointer(Point cursor)
    {
        if (_pressed is not { } row)
        {
            var band = HitBand(cursor);
            if (band != _hover) Hover(band);
            return;
        }
        Vector delta = cursor - _origin;
        if (!_dragging && Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragging = true;
        if (!Editable || !row.Available || row.HasError) return;
        ToolTip = null;
        // Apply deltas from the initial values, preserving the pointer's offset within the hit area.
        int hz = (int)Math.Round(Math.Clamp(_initialHz * Math.Pow(1000, delta.X / Chart.Width), 20, 20000));
        double gain = row.Filter <= 2 ? Math.Round(Math.Clamp(_initialGain - 24 * delta.Y / Chart.Height, -12, 12), 1,
            MidpointRounding.AwayFromZero) : _initialGain;
        row.MovePoint(hz, gain);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_pressed is null) Hover(null);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!BeginGesture(e.GetPosition(this))) return;
        if (CaptureMouse()) { Focus(); e.Handled = true; }
        else EndGesture();
    }

    internal bool BeginGesture(Point cursor)
    {
        if (HitBand(cursor) is not { Available: true, HasError: false } row) return false;
        _origin = cursor;
        _initialHz = row.Frequency;
        _initialGain = row.Gain;
        _pressed = row;
        Hover(row);
        return true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressed is null) return;
        FinishGesture(e.GetPosition(this));
        e.Handled = true;
    }

    internal void FinishGesture(Point cursor)
    {
        MovePointer(cursor);
        var clicked = _dragging ? null : _pressed;
        EndGesture();
        if (clicked != null) BandSelected?.Invoke(clicked);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _pressed is { } row)
        {
            if (_dragging && Editable) row.MovePoint(_initialHz, _initialGain);
            EndGesture();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pressed != null) EndGesture();
    }

    private void EndGesture()
    {
        _pressed = null;
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Hover(null);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        _points.Clear();
        if (ActualWidth < 80 || ActualHeight < 50) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var chart = Chart;
        double X(int hz) => chart.Left + Math.Log10(hz / 20.0) / 3 * chart.Width;
        double Y(double gain) => chart.Top + (12 - gain) / 24 * chart.Height;
        var grid = new Pen(GridColor, 1);
        foreach (int gain in new[] { -12, -6, 0, 6, 12 })
        {
            double y = Y(gain);
            dc.DrawLine(gain == 0 ? new Pen(ZeroColor, 1.2) : grid, new(chart.Left, y), new(chart.Right, y));
            Text(dc, gain.ToString("+0;-0;0", CultureInfo.InvariantCulture), 12, y);
        }
        foreach (int hz in new[] { 20, 50, 100, 200, 500, 1000, 2000, 5000, 10000, 20000 })
        {
            double x = X(hz);
            dc.DrawLine(grid, new(x, chart.Top), new(x, chart.Bottom));
            Text(dc, hz >= 1000 ? $"{hz / 1000}k" : hz.ToString(), x, chart.Bottom + 16);
        }
        if (Bands is null) return;
        var filters = new List<EqBand>();
        bool valid = double.IsFinite(MasterGain);
        foreach (var row in Bands.OfType<EqBandRow>())
        {
            if (!row.Available || !row.TryBuild(out var band, out _)) { valid = false; continue; }
            filters.Add(band!);
            _points.Add((new Point(X(row.Frequency), Y(row.Filter <= 2 ? row.Gain : 0)), row));
        }
        var outline = new Pen(Line, 2);
        if (valid && filters.Count > 0) DrawCurve(dc, chart, outline, new EqResponse(filters, MasterGain));
        // Draw the active point and readout last, even when crossing another band.
        foreach (var (point, row) in _points.OrderBy(p => p.Band == _hover))
        {
            if (_hover == row)
            {
                dc.PushOpacity(0.23);
                dc.DrawEllipse(Line, null, point, 13, 13);
                dc.Pop();
            }
            dc.DrawEllipse(Surface, outline, point, 5, 5);
            if (row.IsDirty || _hover == row) dc.DrawEllipse(Line, null, point, 2.5, 2.5);
            if (_dragging && _pressed == row && Editable)
            {
                double x = Math.Clamp(point.X, 110, Math.Max(110, ActualWidth - 110));
                double y = point.Y < 48 ? point.Y + 25 : point.Y - 25;
                dc.DrawRoundedRectangle(Surface, grid, new Rect(x - 105, y - 12, 210, 24), 6, 6);
                Text(dc, Description(row), x, y);
            }
        }
    }

    private void DrawCurve(DrawingContext dc, Rect chart, Pen pen, EqResponse response)
    {
        int steps = Math.Max(512, (int)Math.Ceiling(chart.Width));
        var curve = new StreamGeometry();
        int overflow = 0;
        double start = 0;
        void MarkOverflow(double end)
        {
            double x = (start + end) / 2;
            double y = overflow > 0 ? chart.Top - 6 : chart.Bottom + 6;
            dc.DrawLine(pen, new(x - 4, y + overflow * 4), new(x, y));
            dc.DrawLine(pen, new(x + 4, y + overflow * 4), new(x, y));
        }
        using (var path = curve.Open())
        {
            for (int i = 0; i <= steps; i++)
            {
                double fraction = (double)i / steps;
                double gain = response.GainAt(20 * Math.Pow(1000, fraction));
                double x = chart.Left + chart.Width * fraction;
                int side = gain > 12.000001 ? 1 : gain < -12.000001 ? -1 : 0;
                if (overflow != side)
                {
                    if (overflow != 0) MarkOverflow(x);
                    overflow = side;
                    start = x;
                }
                var point = new Point(x, chart.Top + (12 - gain) / 24 * chart.Height);
                if (i == 0) path.BeginFigure(point, false, false);
                else path.LineTo(point, true, true);
            }
        }
        if (overflow != 0) MarkOverflow(chart.Right);
        dc.PushClip(new RectangleGeometry(new Rect(chart.Left, chart.Top - 1, chart.Width, chart.Height + 2)));
        dc.DrawGeometry(null, pen, curve);
        dc.Pop();
    }
    private void Text(DrawingContext dc, string label, double x, double y)
    {
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"),
            11, TextColor, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new(x - text.Width / 2, y - text.Height / 2));
    }
}
