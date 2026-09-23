using System.Windows;
using System.Windows.Media;
using Horizon.Design;

namespace Horizon.Controls;

/// <summary>
/// A percentage, as a pill that fills.
///
/// The same shape as the temperature range bar on the weather card, and for the
/// same reason: a number tells you the disk is 33% full, the bar tells you at a
/// glance across six rows which one is about to be a problem.
/// </summary>
public sealed class Gauge : FrameworkElement
{
    private double _percent;
    private Color _colour = Color.FromRgb(0x6B, 0x94, 0xC7);
    private Color _track = Color.FromArgb(40, 128, 128, 128);

    public Gauge(double height = 5)
    {
        Height = height;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public void SetPercent(double percent)
    {
        _percent = Math.Clamp(percent, 0, 100);
        InvalidateVisual();
    }

    public void SetColours(Color colour, Color track)
    {
        _colour = colour;
        _track = track;
        InvalidateVisual();
    }

    /// <summary>
    /// Cool while there is room, warm as it runs out. The thresholds are the
    /// ones people already read that way: fine, busy, and about to hurt.
    /// </summary>
    public static Color LoadColour(double percent) => percent switch
    {
        >= 90 => Color.FromRgb(0xE3, 0x63, 0x3D),
        >= 70 => Color.FromRgb(0xED, 0x9C, 0x4F),
        >= 40 => Color.FromRgb(0xF0, 0xC4, 0x6B),
        _ => Color.FromRgb(0x87, 0xC9, 0xAD),
    };

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        Geometry track = CardShapes.RoundedRect(new Rect(0, 0, width, height), height / 2);
        dc.DrawGeometry(Palette.Brush(_track), null, track);

        double filled = width * _percent / 100.0;
        if (filled < height) filled = _percent > 0 ? height : 0;
        if (filled <= 0) return;

        Geometry bar = CardShapes.RoundedRect(new Rect(0, 0, filled, height), height / 2);
        dc.DrawGeometry(Palette.Brush(_colour), null, bar);
    }
}
