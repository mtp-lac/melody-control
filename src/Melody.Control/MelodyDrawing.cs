using System.Windows;
using System.Windows.Media;

namespace Melody.Control;

/// <summary>Scalable artwork for the overview and finish samples. No image files or device connection required.</summary>
public sealed class MelodyDrawing : FrameworkElement
{
    public static readonly DependencyProperty FinishProperty = DependencyProperty.Register(nameof(Finish), typeof(ProductFinish),
        typeof(MelodyDrawing), new FrameworkPropertyMetadata(ProductFinish.Walnut, FrameworkPropertyMetadataOptions.AffectsRender));
    public ProductFinish Finish { get => (ProductFinish)GetValue(FinishProperty); set => SetValue(FinishProperty, value); }
    public bool IsSample { get; set; }

    private static readonly DrawingGroup Walnut = DrawDevice(false);
    private static readonly DrawingGroup Maple = DrawDevice(true);

    protected override void OnRender(DrawingContext dc)
    {
        bool light = Finish == ProductFinish.Maple;
        var bounds = new Rect(RenderSize);
        if (IsSample)
        {
            dc.PushClip(new RectangleGeometry(bounds, 7, 7));
            dc.DrawRectangle(Metal(light), null, bounds);
            dc.PushTransform(new TranslateTransform(0, 5));
            dc.PushTransform(new ScaleTransform(ActualWidth / 112, (ActualHeight - 10) / 110));
            dc.DrawRectangle(Wood(light), null, new Rect(0, 0, 112, 110));
            Grain(dc, 110);
            dc.Pop(); dc.Pop(); dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(Brush("#40000000"), 1), bounds, 7, 7);
            return;
        }

        double scale = Math.Min(ActualHeight / 284, ActualWidth / 198);
        dc.PushTransform(new TranslateTransform(ActualWidth * 0.52, ActualHeight / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.PushTransform(new RotateTransform(14));
        dc.PushTransform(new TranslateTransform(-56, -113));
        dc.DrawDrawing(light ? Maple : Walnut);
        dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    private static LinearGradientBrush FinishGradient(params string[] colors)
    {
        var brush = new LinearGradientBrush { StartPoint = new(0, 0.5), EndPoint = new(1, 0.5) };
        double[] positions = [0, 0.035, 0.105, 0.46, 0.73, 0.81, 0.87, 1];
        for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop(Brush(colors[i]).Color, positions[i]));
        return brush;
    }
    private static LinearGradientBrush Wood(bool light) => light
        ? FinishGradient("#A68667", "#D5B89A", "#E6D0B2", "#F1DCBD", "#E0C3A1", "#EAD3B3", "#AB8864", "#BD9C77")
        : FinishGradient("#291F1A", "#685448", "#786355", "#5E493E", "#432F27", "#513E35", "#2B1F1A", "#3A2922");
    private static LinearGradientBrush Metal(bool light) => light
        ? FinishGradient("#827E77", "#D9D5D0", "#FFFEF6", "#D4CEC6", "#F0EDE7", "#FCF9F1", "#B7B1A7", "#8A857F")
        : FinishGradient("#A37B4F", "#E9C994", "#FFF6D8", "#DAC08E", "#EFCD8C", "#FFF0C5", "#B5905C", "#95744A");

    private static void Grain(DrawingContext dc, double height)
    {
        var random = new Random(47);
        Brush dark = Brush("#1C251203"), sheen = Brush("#21FFF3D6");
        for (int i = 0; i < 420; i++)
        {
            double x = random.NextDouble() * 112, y = random.NextDouble() * height;
            var from = new Point(x, y);
            var to = new Point(x + Math.Sin(x / 8 + y / 40) * 2, y + random.NextDouble() * 92);
            var curve = new StreamGeometry();
            using (var g = curve.Open())
            {
                g.BeginFigure(from, false, false);
                g.QuadraticBezierTo(new(x + Math.Cos(x / 5) * 1.2, (y + to.Y) / 2), to, true, false);
            }
            dc.DrawGeometry(null, new Pen(i % 3 == 0 ? sheen : dark, 0.15 + random.NextDouble() * 0.5), curve);
        }
    }

    private static DrawingGroup DrawDevice(bool light)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var metal = Metal(light);
            var rim = new Pen(Brush("#900F0905"), 1);
            for (int i = 0; i < 14; i++)
                dc.DrawRoundedRectangle(Brush("#07150800"), null, new Rect(5 - i, 6 - i, 112 + 2 * i, 226 + 2 * i), 9 + i, 9 + i);

            var body = new Rect(0, 8, 112, 210);
            dc.PushClip(new RectangleGeometry(body));
            dc.DrawRectangle(Wood(light), null, body);
            Grain(dc, 218);
            var bevel = Geometry.Parse("M 1,6 H 84 V 95 Q84,131 48,121 Q3,111 1,79 Z");
            dc.DrawGeometry(new LinearGradientBrush(Brush("#34FFFFFF").Color, Brush("#06000000").Color, 80), new Pen(Brush("#2922120A"), 2), bevel);
            dc.DrawGeometry(null, new Pen(Brush("#42FFEBC5"), 1.5), Geometry.Parse("M 2,81 Q5,112 48,122 Q82,130 84,99"));
            dc.Pop();
            foreach (double y in new double[] { 0, 215 })
            {
                dc.DrawRoundedRectangle(metal, rim, new Rect(-0.5, y, 113, 11), 2, 2);
                dc.DrawLine(new Pen(Brush("#ADFFFFF6"), 1), new(1, y + 1), new(110, y + 1));
            }
            foreach (double y in new double[] { 51, 108 })
            {
                dc.DrawRoundedRectangle(Brush("#2C221D"), rim, new Rect(99, y, 11, 47), 5, 5);
                dc.DrawRoundedRectangle(metal, null, new Rect(101, y, 10, 45), 5, 5);
            }
            dc.DrawEllipse(Brush("#367CC1"), new Pen(Brush("#EEE9DE"), 0.8), new(106, 89), 2.25, 3.5);
            var mark = new Pen(Brush(light ? "#76553A" : "#211714"), 4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.PushTransform(new TranslateTransform(42, 48));
            for (int i = 0; i < 4; i++)
            {
                dc.PushTransform(new RotateTransform(90 * i));
                dc.DrawGeometry(null, mark, Geometry.Parse("M -6,-7 L0,-3 V-14"));
                dc.Pop();
            }
            dc.Pop();
        }
        drawing.Freeze();
        return drawing;
    }
}
