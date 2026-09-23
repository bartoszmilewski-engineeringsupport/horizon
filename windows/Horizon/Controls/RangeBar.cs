using System.Windows;
using System.Windows.Media;
using Horizon.Design;

namespace Horizon.Controls;

/// <summary>
/// The temperature range bar in each day row.
///
/// A pair of numbers tells you Tuesday is 8-14 degrees; the bar tells you at a
/// glance that Tuesday is the cold end of the week. Each segment is positioned
/// against the span of the whole week, so the row reads as a chart without
/// being one.
/// </summary>
public sealed class RangeBar : FrameworkElement
{
    // Absolute temperature colours, so the same reading always looks the same.
    private static readonly (double Celsius, Color Color)[] Stops =
    [
        (-8.0, Color.FromRgb(102, 143, 214)),
        (0.0, Color.FromRgb(115, 181, 219)),
        (8.0, Color.FromRgb(135, 201, 173)),
        (16.0, Color.FromRgb(240, 196, 107)),
        (24.0, Color.FromRgb(237, 156, 79)),
        (32.0, Color.FromRgb(227, 99, 61)),
    ];

    public static Color TempColor(double celsius)
    {
        if (celsius <= Stops[0].Celsius) return Stops[0].Color;
        if (celsius >= Stops[^1].Celsius) return Stops[^1].Color;

        for (int index = 0; index < Stops.Length - 1; index++)
        {
            (double low, Color lowColor) = Stops[index];
            (double high, Color highColor) = Stops[index + 1];
            if (celsius >= low && celsius <= high)
                return Palette.Mix(lowColor, highColor, (celsius - low) / (high - low));
        }
        return Stops[^1].Color;
    }

    private double _low, _high, _weekLow, _weekHigh = 1.0;
    private Color _track = Color.FromArgb(40, 128, 128, 128);

    public RangeBar(double width = 46, double height = 5)
    {
        Width = width;
        Height = height;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public void SetRange(double low, double high, double weekLow, double weekHigh)
    {
        (_low, _high, _weekLow, _weekHigh) = (low, high, weekLow, weekHigh);
        InvalidateVisual();
    }

    public void SetTrack(Color color)
    {
        _track = color;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        Geometry Pill(double x0, double x1)
        {
            x0 = Math.Max(0.0, x0);
            x1 = Math.Min(width, Math.Max(x1, x0 + height));
            return CardShapes.RoundedRect(new Rect(x0, 0, Math.Max(height, x1 - x0), height),
                height / 2);
        }

        dc.DrawGeometry(Palette.Brush(_track), null, Pill(0, width));

        double span = Math.Max(0.5, _weekHigh - _weekLow);
        double start = (_low - _weekLow) / span * width;
        double end = (_high - _weekLow) / span * width;

        var gradient = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(start, 0),
            EndPoint = new Point(Math.Max(end, start + height), 0),
            GradientStops =
            {
                new GradientStop(TempColor(_low), 0.0),
                new GradientStop(TempColor(_high), 1.0),
            },
        };
        gradient.Freeze();
        dc.DrawGeometry(gradient, null, Pill(start, end));
    }
}
