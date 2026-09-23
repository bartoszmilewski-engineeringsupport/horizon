using System.Globalization;
using System.Windows.Media;

namespace Horizon.Design;

/// <summary>
/// Colour arithmetic shared by every drawn surface.
/// design-tokens.json writes colours two ways - "#RRGGBB" and
/// "rgba(r,g,b,a)" - because the Linux port reads them through Gdk.RGBA,
/// which accepts both. Parse() accepts both too, so neither port has to
/// rewrite the file.
/// </summary>
public static class Palette
{
    public static Color Parse(string value)
    {
        value = value.Trim();

        if (value.StartsWith("rgba", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            int open = value.IndexOf('(');
            int close = value.IndexOf(')');
            string[] parts = value[(open + 1)..close].Split(',');
            byte r = (byte)Math.Clamp(ParseNumber(parts[0]), 0, 255);
            byte g = (byte)Math.Clamp(ParseNumber(parts[1]), 0, 255);
            byte b = (byte)Math.Clamp(ParseNumber(parts[2]), 0, 255);
            double a = parts.Length > 3 ? ParseNumber(parts[3]) : 1.0;
            return Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), r, g, b);
        }

        if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase))
            return Colors.Transparent;

        string hex = value.TrimStart('#');
        if (hex.Length == 3)
            hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
        byte hr = Convert.ToByte(hex.Substring(0, 2), 16);
        byte hg = Convert.ToByte(hex.Substring(2, 2), 16);
        byte hb = Convert.ToByte(hex.Substring(4, 2), 16);
        byte ha = hex.Length >= 8 ? Convert.ToByte(hex.Substring(6, 2), 16) : (byte)255;
        return Color.FromArgb(ha, hr, hg, hb);
    }

    private static double ParseNumber(string text) =>
        double.Parse(text.Trim(), CultureInfo.InvariantCulture);

    public static double Lerp(double a, double b, double t) => a + (b - a) * t;

    /// <summary>Mix two colours in straight RGB, the way the GTK port does.</summary>
    public static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(
            (byte)Math.Round(Lerp(a.A, b.A, t)),
            (byte)Math.Round(Lerp(a.R, b.R, t)),
            (byte)Math.Round(Lerp(a.G, b.G, t)),
            (byte)Math.Round(Lerp(a.B, b.B, t)));
    }

    /// <summary>Multiply every channel - the scene's lit tops and dark bellies.</summary>
    public static Color Shade(Color color, double factor) => Color.FromArgb(
        color.A,
        (byte)Math.Clamp(Math.Round(color.R * factor), 0, 255),
        (byte)Math.Clamp(Math.Round(color.G * factor), 0, 255),
        (byte)Math.Clamp(Math.Round(color.B * factor), 0, 255));

    public static Color WithAlpha(Color color, double alpha) => Color.FromArgb(
        (byte)Math.Clamp(Math.Round(alpha * 255), 0, 255), color.R, color.G, color.B);

    /// <summary>Scale the alpha a colour already carries (the card's opacity slider).</summary>
    public static Color ScaleAlpha(Color color, double factor) => Color.FromArgb(
        (byte)Math.Clamp(Math.Round(color.A * factor), 0, 255), color.R, color.G, color.B);

    public static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static double EaseOutCubic(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return 1 - Math.Pow(1 - t, 3);
    }
}
