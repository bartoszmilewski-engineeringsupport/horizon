using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Horizon.Services;

namespace Horizon.Tools;

/// <summary>
/// Every weather state, straight to PNG.
///
/// The Linux port has linux/tools/render_preview.py for this, and shared/SPEC.md
/// asks the Windows port to grow an equivalent: same tokens in, same picture
/// out, so the two can be compared frame to frame rather than by memory.
///
///     Horizon.exe --render-previews ..\docs\previews\windows
/// </summary>
public static class PreviewRenderer
{
    public static void WriteAll(App app, string directory)
    {
        Directory.CreateDirectory(directory);
        string[] conditions = [.. app.Tokens.Conditions.Keys];
        string original = app.Config.Theme;

        foreach (string theme in new[] { "light", "dark" })
        {
            app.Config.Theme = theme;
            foreach (string condition in conditions)
            {
                string name = theme == "dark" ? $"card-dark-{condition}.png" : $"card-{condition}.png";
                Write(app, condition, Path.Combine(directory, name), expanded: false);
            }
            string expandedName = theme == "dark" ? "card-dark-expanded.png" : "card-expanded.png";
            Write(app, "partly", Path.Combine(directory, expandedName), expanded: true);

            string dashboardName = theme == "dark" ? "dashboard-dark.png" : "dashboard.png";
            Write(app, "partly", Path.Combine(directory, dashboardName),
                expanded: false, stats: true);
        }

        app.Config.Theme = original;
    }

    private static void Write(App app, string condition, string path,
        bool expanded, bool stats = false)
    {
        var window = new MainWindow(app)
        {
            // Off screen rather than hidden: the visual tree has to be live for
            // the layout to run and for RenderTargetBitmap to have anything to
            // draw, but nobody needs to watch seven cards flash past.
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
        };
        window.Show();
        window.Apply(Synthetic(condition));
        if (expanded) window.ShowWeek();
        if (stats) window.SetStatsOpen(true);
        window.SettleForPreview(expanded);
        Pump();

        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(window.ActualWidth), (int)Math.Ceiling(window.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (FileStream file = File.Create(path)) encoder.Save(file);

        window.CloseForReal();
        Console.WriteLine(path);
    }

    /// <summary>Let the dispatcher finish layout before anything is measured or drawn.</summary>
    private static void Pump() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    /// <summary>
    /// A fixed week, so two runs of the tool differ only where the code does.
    /// The temperatures are spread across the range bar colours on purpose.
    /// </summary>
    private static Forecast Synthetic(string condition)
    {
        var start = new DateTime(2026, 9, 22);
        double[] highs = [21, 24, 18, 14, 11, 16, 19];
        double[] lows = [12, 15, 10, 7, 4, 8, 11];
        int[] chances = [10, 0, 45, 80, 30, 5, 20];
        string[] week = ["partly", "sunny", "rain", "storm", "cloudy", "fog", "snow"];

        var days = new List<Day>();
        for (int index = 0; index < 7; index++)
        {
            DateTime date = start.AddDays(index);
            days.Add(new Day(
                date, index == 0 ? condition : week[index], highs[index], lows[index],
                chances[index], 0.0, 12.0, 3.0,
                date.AddHours(6).AddMinutes(41), date.AddHours(19).AddMinutes(12)));
        }

        var hours = new List<Hour>();
        for (int index = 0; index < 24; index++)
        {
            double temperature = 16 + Math.Sin(index / 24.0 * Math.Tau - 1.6) * 6;
            hours.Add(new Hour(start.AddHours(9 + index), temperature,
                (int)(30 + Math.Sin(index / 5.0) * 28), condition));
        }

        return new Forecast("Glasgow", 17.4, condition, 15.8, 71, 14.0, 225, days, hours);
    }
}
