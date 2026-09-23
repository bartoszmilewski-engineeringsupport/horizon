using System.Windows;
using System.Windows.Media;
using Horizon.Design;

namespace Horizon.Controls;

/// <summary>
/// Animated weather glyphs.
///
/// Drawn rather than taken from an icon font: the reference design is thin line
/// art, and drawing it gets the animation and the correct weight in one move.
/// The geometry is the same as icons.py on Linux, so the two ports show the
/// same glyph - the sun turns, clouds drift, rain falls, lightning flashes.
/// </summary>
public sealed class WeatherGlyph : FrameworkElement
{
    private const double DesignSize = 44.0;

    private double _phase;
    private string _condition = "sunny";
    private Color _color = Colors.Black;
    private Pen _pen = new();

    public WeatherGlyph(double size = DesignSize, bool animated = true, Color? color = null)
    {
        Width = Height = size;
        Animated = animated;
        SetColor(color ?? Color.FromRgb(0x11, 0x18, 0x27));
    }

    public bool Animated { get; }

    public string Condition => _condition;

    public void SetCondition(string condition)
    {
        if (_condition == condition) return;
        _condition = condition;
        InvalidateVisual();
    }

    public void SetColor(Color color)
    {
        _color = color;
        _pen = NewPen(2.1, 1.0);
        InvalidateVisual();
    }

    /// <summary>Advance the glyph one frame. Driven by the single clock of the card.</summary>
    public void Advance(double dt)
    {
        if (!Animated || !IsVisible) return;
        _phase += dt;
        InvalidateVisual();
    }

    private Pen NewPen(double thickness, double alpha)
    {
        var pen = new Pen(Palette.Brush(Palette.WithAlpha(_color, alpha)), thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        double scale = Math.Min(width, height) / DesignSize;
        dc.PushTransform(new TranslateTransform(width / 2, height / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));

        switch (_condition)
        {
            case "sunny": Sun(dc); break;
            case "partly": Partly(dc); break;
            case "rain": Rain(dc); break;
            case "snow": Snow(dc); break;
            case "storm": Storm(dc); break;
            case "fog": Fog(dc); break;
            default: Cloudy(dc); break;
        }

        dc.Pop();
        dc.Pop();
    }

    // -- pieces ------------------------------------------------------------

    private void SunDisc(DrawingContext dc, double cx, double cy, double r) =>
        dc.DrawEllipse(null, _pen, new Point(cx, cy), r, r);

    private void Rays(DrawingContext dc, double cx, double cy, double inner,
        double outer, int count = 8, double spin = 0.0)
    {
        for (int index = 0; index < count; index++)
        {
            double angle = spin + index * Math.Tau / count;
            dc.DrawLine(_pen,
                new Point(cx + Math.Cos(angle) * inner, cy + Math.Sin(angle) * inner),
                new Point(cx + Math.Cos(angle) * outer, cy + Math.Sin(angle) * outer));
        }
    }

    /// <summary>
    /// Three lobes and a base. The two side lobes end at the same height on
    /// purpose: in icons.py they do not, which leaves the closing line running
    /// downhill and the whole glyph reading as if it had been sheared. Here the
    /// left lobe sits at 0.25r with radius 0.70r and the right at 0.33r with
    /// 0.62r, so both bottom out at 0.95r and the base is level.
    /// </summary>
    private static Geometry CloudPath(double cx, double cy, double scale = 1.0)
    {
        double r = 7.0 * scale;
        // Nonzero, not the default: the three lobes overlap, and under EvenOdd
        // the overlaps count as outside, punching holes in the region used to
        // mask whatever is drawn behind the cloud.
        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (StreamGeometryContext context = geometry.Open())
        {
            CardShapes.ArcTo(context, cx - r * 0.75, cy + r * 0.25, r * 0.70,
                Math.PI * 0.5, Math.PI * 1.5, started: false, closeFigure: true);
            CardShapes.ArcTo(context, cx - r * 0.1, cy - r * 0.45, r * 0.80,
                Math.PI * 1.05, Math.PI * 1.95, started: true);
            CardShapes.ArcTo(context, cx + r * 0.95, cy + r * 0.33, r * 0.62,
                Math.PI * 1.6, Math.PI * 0.5, started: true);
        }
        geometry.Freeze();
        return geometry;
    }

    private void Cloud(DrawingContext dc, double dx, double dy, double scale) =>
        dc.DrawGeometry(null, _pen, CloudPath(dx, dy, scale));

    /// <summary>
    /// Everything except the inside of <paramref name="shape"/>, grown by the
    /// width of the stroke plus a hair. Whatever is drawn under this clip stops
    /// at the cloud instead of running through it - line art reads as depth
    /// only when the near shape actually cuts the far one, and a sun ray
    /// crossing the cloud is what made the glyph look unfinished.
    /// </summary>
    private static Geometry Behind(Geometry shape)
    {
        Geometry widened = shape.GetWidenedPathGeometry(new Pen(Brushes.Black, 3.6));
        Geometry mask = Geometry.Combine(shape, widened, GeometryCombineMode.Union, null);
        Geometry everything = new RectangleGeometry(new Rect(-40, -40, 80, 80));
        Geometry clip = Geometry.Combine(everything, mask, GeometryCombineMode.Exclude, null);
        clip.Freeze();
        return clip;
    }

    // -- conditions --------------------------------------------------------

    private void Sun(DrawingContext dc)
    {
        // slow turn, with a gentle breathing of the rays
        double spin = _phase * 0.35;
        double breathe = 1 + Math.Sin(_phase * 1.6) * 0.06;
        SunDisc(dc, 0, 0, 7.4);
        Rays(dc, 0, 0, 11.0 * breathe, 15.4 * breathe, 8, spin);
    }

    private void Partly(DrawingContext dc)
    {
        // The sun sits high and the cloud low, so the pair spans from -16.7 to
        // 10.7 about the origin and hangs above the middle of its box. Drop the
        // whole composition by 3 to put it back in the centre.
        const double lift = 3.0;
        double drift = Math.Sin(_phase * 0.7) * 1.1;
        double spin = _phase * 0.3;

        Geometry cloud = CloudPath(drift - 2.0, lift + 4.0, 1.0);
        dc.PushClip(Behind(cloud));
        SunDisc(dc, 3.5, lift - 6.5, 5.2);
        Rays(dc, 3.5, lift - 6.5, 7.6, 10.2, 8, spin);
        dc.Pop();
        dc.DrawGeometry(null, _pen, cloud);
    }

    private void Cloudy(DrawingContext dc)
    {
        double front = Math.Sin(_phase * 0.55) * 1.4;
        double back = Math.Sin(_phase * 0.4 + 1.2) * 2.0;

        Geometry near = CloudPath(front - 1.5, 2.5, 1.05);
        dc.PushClip(Behind(near));
        Cloud(dc, back + 2.5, -5.0, 0.72);
        dc.Pop();
        dc.DrawGeometry(null, _pen, near);
    }

    private void Falling(DrawingContext dc, int count, double speed, double length,
        bool snow = false)
    {
        for (int index = 0; index < count; index++)
        {
            double offset = (_phase * speed + (double)index / count) % 1.0;
            double x = -7.0 + index * (14.0 / Math.Max(1, count - 1));
            double y = 6.0 + offset * 11.0;
            double fade = Math.Max(0.15, 1 - Math.Abs(offset - 0.5) * 1.2);

            if (snow)
            {
                Pen pen = NewPen(1.5, fade);
                double sx = x + Math.Sin(offset * Math.Tau) * 1.6;
                for (int arm = 0; arm < 3; arm++)
                {
                    double angle = arm * Math.PI / 3;
                    dc.DrawLine(pen,
                        new Point(sx - Math.Cos(angle) * 1.7, y - Math.Sin(angle) * 1.7),
                        new Point(sx + Math.Cos(angle) * 1.7, y + Math.Sin(angle) * 1.7));
                }
            }
            else
            {
                dc.DrawLine(NewPen(2.0, fade), new Point(x, y),
                    new Point(x - 0.8, y + length));
            }
        }
    }

    private void Rain(DrawingContext dc)
    {
        Cloud(dc, Math.Sin(_phase * 0.5) * 0.8, -3.5, 1.05);
        Falling(dc, 4, 0.9, 3.4);
    }

    private void Snow(DrawingContext dc)
    {
        Cloud(dc, Math.Sin(_phase * 0.4) * 0.7, -3.5, 1.05);
        Falling(dc, 3, 0.35, 0, snow: true);
    }

    private void Storm(DrawingContext dc)
    {
        // flash every ~3 s, with a quick double blink
        double cycle = _phase % 3.0;
        double flash = cycle < 0.12 || (cycle > 0.22 && cycle < 0.30) ? 1.0 : 0.55;
        Cloud(dc, 0, -4.0, 1.05);

        var bolt = new StreamGeometry();
        using (StreamGeometryContext context = bolt.Open())
        {
            context.BeginFigure(new Point(1.5, 4.0), false, false);
            context.LineTo(new Point(-2.5, 10.0), true, false);
            context.LineTo(new Point(1.0, 10.0), true, false);
            context.LineTo(new Point(-1.5, 15.5), true, false);
        }
        bolt.Freeze();
        dc.DrawGeometry(null, NewPen(2.1, flash), bolt);
    }

    private void Fog(DrawingContext dc)
    {
        Cloud(dc, 0, -5.0, 0.95);
        Pen pen = NewPen(2.0, 1.0);
        for (int index = 0; index < 3; index++)
        {
            double slide = Math.Sin(_phase * 0.8 + index * 0.9) * 2.6;
            double y = 5.0 + index * 4.2;
            dc.DrawLine(pen, new Point(-8.5 + slide, y), new Point(8.5 + slide, y));
        }
    }
}
