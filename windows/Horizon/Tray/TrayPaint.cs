using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using Horizon.Interop;
using Microsoft.Win32;

namespace Horizon.Tray;

/// <summary>
/// Drawing for the tray, shared by the weather icon and the meters.
///
/// Windows does not tint tray icons the way it tints its own, so anything drawn
/// here has to pick its own colour and read against whatever the taskbar is
/// wearing.
/// </summary>
public static class TrayPaint
{
    public const int Size = 32;

    public static bool LightTaskbar
    {
        get
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public static Color Ink() => LightTaskbar
        ? Color.FromArgb(230, 17, 24, 39)
        : Color.FromArgb(240, 255, 255, 255);

    public static Bitmap Canvas()
    {
        var bitmap = new Bitmap(Size, Size);
        using Graphics graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        graphics.Clear(Color.Transparent);
        return bitmap;
    }

    /// <summary>
    /// A bitmap becomes an icon through an unmanaged handle that GDI will not
    /// collect on its own. The meters redraw once a second, so leaking one per
    /// tick would matter within the hour.
    /// </summary>
    public static Icon ToIcon(Bitmap bitmap)
    {
        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            Win32.DestroyIconHandle(handle);
        }
    }

    /// <summary>Centre a number in the icon, shrinking it to fit the digits.</summary>
    public static void DrawNumber(Graphics graphics, string text, Color ink,
        RectangleF bounds, float size)
    {
        using var font = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(ink);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        graphics.DrawString(text, font, brush, bounds, format);
    }

    /// <summary>
    /// A history as a filled curve across the icon. Values are already scaled
    /// to 0-1; anything above the top is clamped rather than rescaling the
    /// graph under the user mid-glance.
    /// </summary>
    public static void DrawGraph(Graphics graphics, IReadOnlyList<double> values,
        Color colour, RectangleF bounds)
    {
        if (values.Count < 2) return;

        float step = bounds.Width / (values.Count - 1);
        var points = new PointF[values.Count + 2];
        for (int index = 0; index < values.Count; index++)
        {
            double value = Math.Clamp(values[index], 0, 1);
            points[index] = new PointF(
                bounds.Left + index * step,
                bounds.Bottom - (float)value * bounds.Height);
        }
        points[^2] = new PointF(bounds.Right, bounds.Bottom);
        points[^1] = new PointF(bounds.Left, bounds.Bottom);

        try
        {
            using var fill = new SolidBrush(Color.FromArgb(90, colour));
            graphics.FillPolygon(fill, points);
            using var pen = new Pen(colour, 1.6f) { LineJoin = LineJoin.Round };
            graphics.DrawLines(pen, points[..values.Count]);
        }
        catch (Exception error) when (error is ArgumentException or OverflowException)
        {
            Debug.WriteLine($"horizon: meter graph failed: {error.Message}");
        }
    }
}
