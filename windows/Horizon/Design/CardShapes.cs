using System.Windows;
using System.Windows.Media;

namespace Horizon.Design;

/// <summary>
/// Geometry helpers. WPF only offers one corner radius per rectangle, and the
/// card needs two different ones: the sky rounds its top corners and leaves the
/// bottom pair to the day strip below it.
/// </summary>
public static class CardShapes
{
    public static Geometry RoundedRect(Rect bounds, double topLeft, double topRight,
        double bottomRight, double bottomLeft)
    {
        double limit = Math.Min(bounds.Width, bounds.Height) / 2;
        topLeft = Math.Clamp(topLeft, 0, limit);
        topRight = Math.Clamp(topRight, 0, limit);
        bottomRight = Math.Clamp(bottomRight, 0, limit);
        bottomLeft = Math.Clamp(bottomLeft, 0, limit);

        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            double left = bounds.Left, top = bounds.Top;
            double right = bounds.Right, bottom = bounds.Bottom;

            context.BeginFigure(new Point(left + topLeft, top), isFilled: true, isClosed: true);
            context.LineTo(new Point(right - topRight, top), true, false);
            Corner(context, new Point(right, top + topRight), topRight);
            context.LineTo(new Point(right, bottom - bottomRight), true, false);
            Corner(context, new Point(right - bottomRight, bottom), bottomRight);
            context.LineTo(new Point(left + bottomLeft, bottom), true, false);
            Corner(context, new Point(left, bottom - bottomLeft), bottomLeft);
            context.LineTo(new Point(left, top + topLeft), true, false);
            Corner(context, new Point(left + topLeft, top), topLeft);
        }
        geometry.Freeze();
        return geometry;
    }

    public static Geometry RoundedRect(Rect bounds, double radius) =>
        RoundedRect(bounds, radius, radius, radius, radius);

    private static void Corner(StreamGeometryContext context, Point to, double radius)
    {
        if (radius <= 0)
        {
            context.LineTo(to, true, false);
            return;
        }
        context.ArcTo(to, new Size(radius, radius), 0, false,
            SweepDirection.Clockwise, true, false);
    }

    /// <summary>
    /// An arc the way Cairo draws one: centre, radius, start and end angle in
    /// radians, sweeping in the direction of increasing angle. The drawn
    /// weather glyphs are ports of Cairo paths, so they are far easier to keep
    /// honest when the primitive matches.
    /// </summary>
    public static void ArcTo(StreamGeometryContext context, double centerX, double centerY,
        double radius, double startAngle, double endAngle, bool started,
        bool closeFigure = false)
    {
        Point At(double angle) => new(
            centerX + Math.Cos(angle) * radius,
            centerY + Math.Sin(angle) * radius);

        double sweep = endAngle - startAngle;
        while (sweep < 0) sweep += Math.Tau;

        // closeFigure is what Cairo's close_path() does at the end of the
        // figure: without it the last arc simply stops, and a shape built from
        // arcs - the cloud - renders as loose fragments rather than an outline.
        // isFilled matters even though these paths are only ever stroked: a
        // figure begun with false contributes nothing to the fill region, so
        // the shape cannot be used as a mask for what is drawn behind it.
        if (started) context.LineTo(At(startAngle), true, false);
        else context.BeginFigure(At(startAngle), true, closeFigure);

        // WPF cannot draw an arc of a full turn in one segment: the start and
        // end points coincide and it degenerates into nothing.
        if (sweep > Math.PI)
        {
            double middle = startAngle + sweep / 2;
            context.ArcTo(At(middle), new Size(radius, radius), 0, false,
                SweepDirection.Clockwise, true, false);
            context.ArcTo(At(endAngle), new Size(radius, radius), 0, false,
                SweepDirection.Clockwise, true, false);
        }
        else
        {
            context.ArcTo(At(endAngle), new Size(radius, radius), 0, false,
                SweepDirection.Clockwise, true, false);
        }
    }
}
