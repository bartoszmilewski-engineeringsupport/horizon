using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Horizon.Design;
using Horizon.Services;

namespace Horizon.Controls;

/// <summary>
/// The next 24 hours, as one compact chart.
///
/// Rain chance sits behind as columns; temperature runs over it as a curve
/// coloured by the same absolute scale the day rows use. The point is to answer
/// "will it rain before I get home" without opening anything else.
/// </summary>
public sealed class HourlyStrip : FrameworkElement
{
    private static readonly Typeface Face = new("Segoe UI");
    private static readonly Color RainColor = Color.FromRgb(107, 148, 199);

    private readonly double _scale;
    private IReadOnlyList<Hour> _hours = [];
    private string _units = "C";
    private Color _ink = Color.FromRgb(0x11, 0x18, 0x27);
    private Color _faint = Color.FromRgb(0x9C, 0xA3, 0xAF);

    public HourlyStrip(double height = 62, double scale = 1.0)
    {
        _scale = scale;
        Height = height;
        HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    public void SetHours(IReadOnlyList<Hour> hours, string units)
    {
        _hours = hours;
        _units = units;
        InvalidateVisual();
    }

    public void SetColors(Color ink, Color faint)
    {
        _ink = ink;
        _faint = faint;
        InvalidateVisual();
    }

    private int Display(double celsius) => WeatherService.ToDisplay(celsius, _units);

    private FormattedText Text(string text, double size, Color color) => new(
        text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size,
        Palette.Brush(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0 || _hours.Count < 2) return;

        double labelBand = 13 * _scale;
        double chartBottom = height - labelBand;
        double topPad = 11 * _scale;

        double low = _hours.Min(hour => hour.TempC);
        double high = _hours.Max(hour => hour.TempC);
        double span = Math.Max(1.0, high - low);
        double step = width / (_hours.Count - 1);

        Point At(int index)
        {
            double y = chartBottom - 4 - (_hours[index].TempC - low) / span *
                (chartBottom - topPad - 4);
            return new Point(index * step, y);
        }

        // -- rain chance, as columns behind the curve
        double barWidth = Math.Max(1.6, step * 0.52);
        for (int index = 0; index < _hours.Count; index++)
        {
            int chance = _hours[index].RainChance;
            if (chance < 5) continue;
            double column = chance / 100.0 * (chartBottom * 0.62);
            dc.DrawRectangle(
                Palette.Brush(Palette.WithAlpha(RainColor, 0.14 + 0.24 * (chance / 100.0))),
                null,
                new Rect(index * step - barWidth / 2, chartBottom - column, barWidth, column));
        }

        // -- temperature curve: one stroked segment per hour, so the colour
        //    tracks the temperature along the line
        for (int index = 0; index < _hours.Count - 1; index++)
        {
            Point from = At(index), to = At(index + 1);
            var gradient = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = from,
                EndPoint = to,
                GradientStops =
                {
                    new GradientStop(RangeBar.TempColor(_hours[index].TempC), 0.0),
                    new GradientStop(RangeBar.TempColor(_hours[index + 1].TempC), 1.0),
                },
            };
            gradient.Freeze();
            var pen = new Pen(gradient, 1.9 * _scale)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            pen.Freeze();
            dc.DrawLine(pen, from, to);
        }

        // -- now marker
        Point now = At(0);
        dc.DrawEllipse(Palette.Brush(RangeBar.TempColor(_hours[0].TempC)), null,
            new Point(now.X + 1, now.Y), 2.4 * _scale, 2.4 * _scale);

        // -- warmest and coldest, labelled where they happen
        int highIndex = IndexOfTemp(high), lowIndex = IndexOfTemp(low);
        foreach ((double value, int index) in new[] { (high, highIndex), (low, lowIndex) })
        {
            if (high - low < 0.6 && Math.Abs(value - low) < double.Epsilon) continue;
            Point point = At(index);
            FormattedText label = Text($"{Display(value)}°", 9 * _scale, _ink);
            double x = Math.Clamp(point.X - label.Width / 2, 0, Math.Max(0, width - label.Width));
            dc.DrawText(label, new Point(x,
                Math.Max(0, Math.Min(point.Y - 5 * _scale - label.Height, chartBottom))));
        }

        // -- a few hour labels along the bottom
        var marks = new List<int> { 0 };
        for (int index = 6; index < _hours.Count; index += 6) marks.Add(index);
        foreach (int index in marks)
        {
            string caption = index == 0
                ? "Now"
                : _hours[index].Time.ToString("HH:mm", CultureInfo.InvariantCulture);
            FormattedText label = Text(caption, 8.5 * _scale, _faint);
            double x = Math.Clamp(index * step - label.Width / 2, 0,
                Math.Max(0, width - label.Width));
            dc.DrawText(label, new Point(x, height - label.Height));
        }
    }

    private int IndexOfTemp(double value)
    {
        for (int index = 0; index < _hours.Count; index++)
            if (Math.Abs(_hours[index].TempC - value) < double.Epsilon) return index;
        return 0;
    }
}
