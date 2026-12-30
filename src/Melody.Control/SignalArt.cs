using System.Windows;
using System.Windows.Media;

namespace Melody.Control;

/// <summary>Decorative wave lines for the device banner, independent of device measurements.</summary>
public sealed class SignalArt : FrameworkElement
{
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(nameof(Ink), typeof(Brush), typeof(SignalArt),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        dc.PushClip(new RectangleGeometry(new Rect(-12, 0, w + 12, h), 12, 12));
        dc.PushOpacity(0.13);
        for (double x = w - 12; x > 0.22 * w; x -= 16)
            for (double y = h / 2 % 16; y < h; y += 16)
                dc.DrawEllipse(Ink, null, new(x, y), 0.8, 0.8);

        dc.Pop();
        dc.PushOpacityMask(new LinearGradientBrush(Colors.Transparent, Colors.Black, 0));
        // Cross two crests in the right half, letting the tails fade into the copy side.
        for (int i = 0; i < 34; i++)
        {
            double t = i / 33.0;
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                Point P(double x, double y) => new(w * x, h * y);
                g.BeginFigure(P(0, 0.57 - 0.09 * t), false, false);
                g.BezierTo(P(0.2, 0.55 - 0.35 * t), P(0.24, 0.26 + 0.6 * t), P(0.4, 0.48 + 0.13 * t), true, true);
                g.BezierTo(P(0.56, 0.79 - 0.43 * t), P(0.53, 0.08 + 0.25 * t), P(0.65, 0.2 + 0.44 * t), true, true);
                g.BezierTo(P(0.77, 0.34 + 0.62 * t), P(0.72, 0.93 - 0.42 * t), P(0.86, 0.78 - 0.43 * t), true, true);
                g.BezierTo(P(0.96, 0.67 - 0.41 * t), P(0.96, 0.28 + 0.15 * t), P(1.05, 0.21 + 0.35 * t), true, true);
            }
            path.Freeze();
            dc.PushOpacity(0.13 + 0.40 * Math.Pow(Math.Abs(2 * t - 1), 1.5));
            dc.DrawGeometry(null, new Pen(Ink, 1.1), path);
            dc.Pop();
        }
        dc.Pop();
        dc.Pop();
    }
}
