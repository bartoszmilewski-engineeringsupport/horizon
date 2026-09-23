using System.Windows;
using System.Windows.Media;
using Horizon.Design;
using Horizon.Services;

namespace Horizon.Controls;

/// <summary>
/// A short history, drawn as a filled curve.
///
/// The same shape the card already uses for the temperature curve: one stroked
/// line over a soft fill, no axes, no grid. A meter says what is happening now;
/// this says whether it has been happening for a while.
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    private History? _history;
    private History? _second;
    private Color _colour = Color.FromRgb(0x6B, 0x94, 0xC7);
    private Color _secondColour = Color.FromRgb(0xD6, 0x8A, 0x4E);
    private double _fixedPeak;

    public Sparkline(double height)
    {
        Height = height;
        HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    /// <summary>
    /// A ceiling for the vertical scale. Percentages pass 100 so the line sits
    /// where it belongs; throughput passes 0 and the graph scales to its own
    /// peak, because there is no meaningful maximum for a network link.
    /// </summary>
    public double FixedPeak
    {
        get => _fixedPeak;
        set { _fixedPeak = value; InvalidateVisual(); }
    }

    public void SetSource(History history, History? second = null)
    {
        _history = history;
        _second = second;
        InvalidateVisual();
    }

    public void SetColours(Color colour, Color? second = null)
    {
        _colour = colour;
        if (second is Color other) _secondColour = other;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_history is null || ActualWidth <= 0 || ActualHeight <= 0) return;

        double peak = _fixedPeak > 0
            ? _fixedPeak
            : Math.Max(1, Math.Max(_history.Peak(), _second?.Peak() ?? 0));

        Draw(dc, _history, _colour, peak);
        if (_second is not null) Draw(dc, _second, _secondColour, peak);
    }

    private void Draw(DrawingContext dc, History history, Color colour, double peak)
    {
        if (history.Count < 2) return;

        double width = ActualHeight > 0 ? ActualWidth : 0, height = ActualHeight;

        // The samples are spread across the whole width rather than pinned to
        // the right edge of a ninety-second window. Right-alignment was more
        // honest about elapsed time, but for the first minute and a half of
        // every session it drew a thumbnail-sized squiggle in the corner of
        // the card, which reads as a broken graph rather than a young one.
        // There is no time axis on a sparkline to contradict the stretch, and
        // no value is misreported either way.
        double step = width / Math.Max(1, history.Count - 1);
        double x = 0;

        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (StreamGeometryContext stroke = line.Open())
        using (StreamGeometryContext fill = area.Open())
        {
            bool started = false;
            double first = x, last = x;
            foreach (double value in history.Values())
            {
                double y = height - Math.Clamp(value / peak, 0, 1) * (height - 1) - 0.5;
                var point = new Point(x, y);
                if (!started)
                {
                    stroke.BeginFigure(point, false, false);
                    fill.BeginFigure(new Point(x, height), true, true);
                    fill.LineTo(point, false, false);
                    started = true;
                    first = x;
                }
                else
                {
                    stroke.LineTo(point, true, false);
                    fill.LineTo(point, false, false);
                }
                last = x;
                x += step;
            }
            fill.LineTo(new Point(last, height), false, false);
            fill.LineTo(new Point(first, height), false, false);
        }
        line.Freeze();
        area.Freeze();

        dc.DrawGeometry(Palette.Brush(Palette.WithAlpha(colour, 0.18)), null, area);
        var pen = new Pen(Palette.Brush(colour), 1.4)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}
