using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PriceTracker.Wishlists.Controls;

/// <summary>Draws a decorative repeating pattern (dots, grid, stars …) over its bounds.</summary>
public sealed class PatternLayer : Control
{
    public static readonly StyledProperty<string?> PatternProperty = AvaloniaProperty.Register<PatternLayer, string?>(nameof(Pattern));
    public static readonly StyledProperty<Color> InkProperty = AvaloniaProperty.Register<PatternLayer, Color>(nameof(Ink), Colors.White);
    public static readonly StyledProperty<double> SpacingProperty = AvaloniaProperty.Register<PatternLayer, double>(nameof(Spacing), 22);

    static PatternLayer()
    {
        AffectsRender<PatternLayer>(PatternProperty, InkProperty, SpacingProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<PatternLayer>(false);
    }

    public string? Pattern { get => GetValue(PatternProperty); set => SetValue(PatternProperty, value); }
    public Color Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public double Spacing { get => GetValue(SpacingProperty); set => SetValue(SpacingProperty, value); }

    private static readonly Geometry Star = StreamGeometry.Parse("M0,-5 L1.2,-1.6 L4.8,-1.5 L1.9,0.7 L2.9,4.1 L0,2.1 L-2.9,4.1 L-1.9,0.7 L-4.8,-1.5 L-1.2,-1.6 Z");
    private static readonly Geometry Heart = StreamGeometry.Parse("M0,4 C-4.5,1 -5,-2.5 -3,-3.8 C-1.6,-4.6 -0.4,-3.8 0,-2.6 C0.4,-3.8 1.6,-4.6 3,-3.8 C5,-2.5 4.5,1 0,4 Z");

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        var s = Math.Max(8, Spacing);
        if (w <= 0 || h <= 0) return;
        var brush = new SolidColorBrush(Ink);
        var pen = new Pen(brush, 1.2, lineCap: PenLineCap.Round);
        using var clip = ctx.PushClip(new Rect(Bounds.Size));

        switch (Pattern)
        {
            case "Dots":
                for (double y = s / 2; y < h; y += s)
                    for (double x = s / 2 + ((int)(y / s) % 2 == 0 ? 0 : s / 2); x < w; x += s)
                        ctx.DrawEllipse(brush, null, new Point(x, y), 1.8, 1.8);
                break;
            case "Grid":
                for (double x = 0; x < w; x += s) ctx.DrawLine(pen, new Point(x, 0), new Point(x, h));
                for (double y = 0; y < h; y += s) ctx.DrawLine(pen, new Point(0, y), new Point(w, y));
                break;
            case "Stripes":
                var thick = new Pen(brush, s / 4);
                for (double x = -h; x < w; x += s) ctx.DrawLine(thick, new Point(x, h), new Point(x + h, 0));
                break;
            case "Waves":
                for (double y = s / 2; y < h + s; y += s * 0.9)
                {
                    var geo = new StreamGeometry();
                    using (var g = geo.Open())
                    {
                        g.BeginFigure(new Point(-s, y), false);
                        for (double x = -s; x < w + s; x += s)
                            g.CubicBezierTo(new Point(x + s * 0.25, y - s * 0.3), new Point(x + s * 0.75, y + s * 0.3), new Point(x + s, y));
                        g.EndFigure(false);
                    }
                    ctx.DrawGeometry(null, pen, geo);
                }
                break;
            case "Confetti":
                {
                    var rnd = new Random(7);
                    int count = (int)(w * h / (s * s) * 0.9);
                    var thickPen = new Pen(brush, 2.2, lineCap: PenLineCap.Round);
                    for (int i = 0; i < count; i++)
                    {
                        var p = new Point(rnd.NextDouble() * w, rnd.NextDouble() * h);
                        var a = rnd.NextDouble() * Math.PI;
                        var len = 3 + rnd.NextDouble() * 4;
                        if (i % 3 == 0) ctx.DrawEllipse(brush, null, p, 2, 2);
                        else ctx.DrawLine(thickPen, p, new Point(p.X + Math.Cos(a) * len, p.Y + Math.Sin(a) * len));
                    }
                    break;
                }
            case "Stars":
            case "Hearts":
                {
                    var shape = Pattern == "Stars" ? Star : Heart;
                    var rnd = new Random(3);
                    double step = s * 1.6;
                    for (double y = step / 2; y < h + step; y += step)
                        for (double x = step / 2 + ((int)(y / step) % 2 == 0 ? 0 : step / 2); x < w + step; x += step)
                        {
                            var scale = 0.7 + rnd.NextDouble() * 0.6;
                            using (ctx.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateRotation(rnd.NextDouble() - 0.5) * Matrix.CreateTranslation(x, y)))
                                ctx.DrawGeometry(brush, null, shape);
                        }
                    break;
                }
        }
    }
}
