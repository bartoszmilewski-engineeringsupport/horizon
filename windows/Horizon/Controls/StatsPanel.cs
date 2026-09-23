using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Horizon.Design;
using Horizon.Services;

namespace Horizon.Controls;

/// <summary>
/// The machine, as the right-hand half of the dashboard.
///
/// It lives inside the weather card rather than in a window of its own: the
/// card opens sideways and this slides out beside the sky, so the two halves
/// are one object you place once. Everything it draws comes from the same
/// tokens as the weather half.
/// </summary>
public sealed class StatsPanel : Border
{
    private static readonly FontFamily Face = new("Segoe UI");

    private readonly StatsMonitor _monitor;
    private readonly double _scale;

    private readonly List<TextBlock> _captions = [];
    private readonly List<TextBlock> _values = [];
    private readonly List<TextBlock> _headings = [];

    private readonly TextBlock _cpuValue, _cpuDetail, _memoryValue, _memoryDetail;
    private readonly TextBlock _netDown, _netUp, _footer, _sensorNote;
    private readonly TextBlock _gpuValue, _gpuDetail;
    private readonly Gauge _cpuBar, _memoryBar;
    private readonly Sparkline _cpuGraph, _netGraph;
    private readonly CoreGrid _cores;
    private readonly StackPanel _drives, _thermals;
    private readonly Border _gpuBlock, _thermalBlock;
    private readonly List<Border> _panels = [];

    private PaletteTokens _palette;

    public StatsPanel(Tokens tokens, Config config, StatsMonitor monitor, PaletteTokens palette)
    {
        _monitor = monitor;
        _scale = config.Scale;
        _palette = palette;

        Width = tokens.Card.Width;
        double pad = tokens.Layout.Padding;

        _cpuValue = Value("--%", 22);
        _cpuDetail = Caption(string.Empty);
        _cpuBar = new Gauge(6);
        _cpuGraph = new Sparkline(40) { FixedPeak = 100 };
        _cores = new CoreGrid(_scale) { Margin = new Thickness(0, 6, 0, 0) };

        _memoryValue = Value("--%", 18);
        _memoryDetail = Caption(string.Empty);
        _memoryBar = new Gauge(6);

        _gpuValue = Value("--%", 18);
        _gpuDetail = Caption(string.Empty);
        _gpuBlock = new Border { Visibility = Visibility.Collapsed };
        _thermalBlock = new Border { Visibility = Visibility.Collapsed };

        _netDown = Value("--", 13);
        _netUp = Value("--", 13);
        _netGraph = new Sparkline(40);

        _drives = new StackPanel();
        _thermals = new StackPanel();
        _footer = Caption(string.Empty);
        _sensorNote = Caption(string.Empty);
        _sensorNote.TextWrapping = TextWrapping.Wrap;
        _sensorNote.Visibility = Visibility.Collapsed;

        Child = Build(pad);
        ApplyPalette(palette);
    }

    // -- construction ------------------------------------------------------

    private TextBlock Caption(string text) => Track(_captions, new TextBlock
    {
        Text = text,
        FontFamily = Face,
        FontSize = Math.Max(9, Math.Round(9 * _scale)),
    });

    private TextBlock Value(string text, double size) => Track(_values, new TextBlock
    {
        Text = text,
        FontFamily = Face,
        FontSize = Math.Round(size * _scale),
        FontWeight = FontWeights.SemiBold,
    });

    private TextBlock Heading(string text) => Track(_headings, new TextBlock
    {
        Text = text,
        FontFamily = Face,
        FontSize = Math.Max(9, Math.Round(10 * _scale)),
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 10, 0, 4),
    });

    private static TextBlock Track(List<TextBlock> list, TextBlock block)
    {
        list.Add(block);
        return block;
    }

    /// <summary>
    /// One section of the panel, as a rounded card.
    ///
    /// The flat list this replaced put every heading, meter and graph on the
    /// same plane, so the two history graphs read as lines floating in the
    /// margin rather than as part of the thing above them. A card per section
    /// is also the shape Windows itself uses for a settings page, which is the
    /// nearest thing this half of the dashboard has to a convention.
    /// </summary>
    private Border Section(string title, TextBlock? detail, params UIElement[] rows)
    {
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };

        TextBlock heading = Heading(title.ToUpperInvariant());
        heading.Margin = new Thickness(0);
        header.Children.Add(heading);

        if (detail is not null)
        {
            detail.HorizontalAlignment = HorizontalAlignment.Right;
            detail.VerticalAlignment = VerticalAlignment.Center;
            detail.TextTrimming = TextTrimming.CharacterEllipsis;
            detail.Margin = new Thickness(Math.Round(8 * _scale), 0, 0, 0);
            Grid.SetColumn(detail, 1);
            header.Children.Add(detail);
        }

        var body = new StackPanel();
        body.Children.Add(header);
        foreach (UIElement row in rows)
        {
            if (row is FrameworkElement element)
                element.Margin = new Thickness(0, Math.Round(6 * _scale), 0, 0);
            body.Children.Add(row);
        }

        var panel = new Border
        {
            CornerRadius = new CornerRadius(Math.Round(10 * _scale)),
            Padding = new Thickness(Math.Round(10 * _scale)),
            Margin = new Thickness(0, 0, 0, Math.Round(6 * _scale)),
            Child = body,
        };
        _panels.Add(panel);
        return panel;
    }

    private StackPanel Build(double pad)
    {
        var body = new StackPanel
        {
            Margin = new Thickness(pad, Math.Round(pad * 0.8), pad, pad),

            // Centred rather than top-aligned: the weather half is taller once
            // the week is open, and a column of cards that stops two thirds of
            // the way down reads as unfinished. Splitting the leftover space
            // reads as a margin.
            VerticalAlignment = VerticalAlignment.Center,
        };

        body.Children.Add(Section("Processor", _cpuDetail,
            _cpuValue, _cpuBar, _cpuGraph, _cores));

        body.Children.Add(Section("Memory", _memoryDetail, _memoryValue, _memoryBar));

        _gpuBlock.Child = Section("Graphics", _gpuDetail, _gpuValue);
        body.Children.Add(_gpuBlock);

        var rates = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };
        var down = new StackPanel();
        down.Children.Add(Caption("Down"));
        down.Children.Add(_netDown);
        var up = new StackPanel();
        up.Children.Add(Caption("Up"));
        up.Children.Add(_netUp);
        rates.Children.Add(down);
        Grid.SetColumn(up, 1);
        rates.Children.Add(up);

        body.Children.Add(Section("Network", null, rates, _netGraph));
        body.Children.Add(Section("Storage", null, _drives));

        _thermalBlock.Child = Section("Temperatures", null, _thermals);
        body.Children.Add(_thermalBlock);

        // The footer is not a section: it is one line about the machine as a
        // whole, and boxing it would make it look like a reading of its own.
        _footer.Margin = new Thickness(Math.Round(10 * _scale), Math.Round(4 * _scale), 0, 0);
        body.Children.Add(_footer);
        _sensorNote.Margin = new Thickness(Math.Round(10 * _scale), Math.Round(4 * _scale), 0, 0);
        body.Children.Add(_sensorNote);

        return body;
    }

    private static Grid Split(UIElement left, UIElement right)
    {
        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };
        row.Children.Add(left);
        if (right is FrameworkElement element)
        {
            element.HorizontalAlignment = HorizontalAlignment.Right;
            element.VerticalAlignment = VerticalAlignment.Bottom;
            element.Margin = new Thickness(0, 0, 0, 3);
        }
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return row;
    }

    // -- filling -----------------------------------------------------------

    public void Show(SystemSample sample)
    {
        double cpu = sample.CpuLoad ?? 0;
        _cpuValue.Text = $"{cpu:0}%";
        _cpuDetail.Text = sample.CpuName ?? string.Empty;
        _cpuBar.SetPercent(cpu);
        _cpuBar.SetColours(Gauge.LoadColour(cpu), _palette.Track);
        _cpuGraph.SetSource(_monitor.Cpu);
        _cores.SetCores(sample.Cores);

        _memoryValue.Text = $"{sample.MemoryPercent:0}%";
        _memoryDetail.Text =
            $"{StatsMonitor.Size(sample.MemoryUsedBytes)} of {StatsMonitor.Size(sample.MemoryTotalBytes)}";
        _memoryBar.SetPercent(sample.MemoryPercent);
        _memoryBar.SetColours(Gauge.LoadColour(sample.MemoryPercent), _palette.Track);

        if (sample.GpuName is null)
        {
            _gpuBlock.Visibility = Visibility.Collapsed;
        }
        else
        {
            _gpuBlock.Visibility = Visibility.Visible;
            _gpuValue.Text = sample.GpuLoad is double load ? $"{load:0}%" : "—";
            _gpuDetail.Text = sample.GpuTemperature is double temperature
                ? $"{sample.GpuName}  {temperature:0}°C"
                : sample.GpuName;
        }

        _netDown.Text = StatsMonitor.Rate(sample.NetworkDownBytesPerSecond);
        _netUp.Text = StatsMonitor.Rate(sample.NetworkUpBytesPerSecond);
        _netGraph.SetSource(_monitor.Down, _monitor.Up);

        FillDrives(sample);
        FillThermals(sample);

        string battery = sample.BatteryPercent is int percent
            ? $"  ·  battery {percent}%{(sample.OnMains ? "" : ", on battery")}"
            : string.Empty;
        _footer.Text =
            $"Up {sample.Uptime.Days}d {sample.Uptime.Hours:00}h {sample.Uptime.Minutes:00}m{battery}";

        _sensorNote.Visibility = sample.SensorsAvailable ? Visibility.Collapsed : Visibility.Visible;
        _sensorNote.Text = Elevation.IsElevated
            ? "Temperatures and fans are not reported by this machine."
            : "Temperatures and fans need administrator rights. Turn them on in Settings.";
    }

    private void FillDrives(SystemSample sample)
    {
        if (_drives.Children.Count != sample.Drives.Count)
        {
            _drives.Children.Clear();
            foreach (DriveUsage _ in sample.Drives)
            {
                var block = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                block.Children.Add(Split(Caption(string.Empty), Caption(string.Empty)));
                block.Children.Add(new Gauge(5));
                _drives.Children.Add(block);
            }
            ApplyPalette(_palette);
        }

        for (int index = 0; index < sample.Drives.Count; index++)
        {
            if (_drives.Children[index] is not StackPanel block) continue;
            DriveUsage drive = sample.Drives[index];
            if (block.Children[0] is Grid row &&
                row.Children[0] is TextBlock name && row.Children[1] is TextBlock detail)
            {
                name.Text = drive.Name;
                detail.Text = $"{StatsMonitor.Size(drive.TotalBytes - drive.UsedBytes)} free";
            }
            if (block.Children[1] is Gauge bar)
            {
                bar.SetPercent(drive.Percent);
                bar.SetColours(Gauge.LoadColour(drive.Percent), _palette.Track);
            }
        }
    }

    private void FillThermals(SystemSample sample)
    {
        var lines = new List<string>();
        if (sample.CpuTemperature is double cpu) lines.Add($"CPU  {cpu:0}°C");
        if (sample.CpuPower is double power and > 0) lines.Add($"Package  {power:0.0} W");
        if (sample.StorageTemperature is double disk) lines.Add($"Disk  {disk:0}°C");
        foreach ((string name, double rpm) in sample.Fans) lines.Add($"{name}  {rpm:0} rpm");

        _thermals.Children.Clear();
        _thermalBlock.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (lines.Count == 0) return;

        foreach (string line in lines)
        {
            TextBlock block = Caption(line);
            block.Foreground = Palette.Brush(_palette.Ink);
            _thermals.Children.Add(block);
        }
    }

    // -- appearance --------------------------------------------------------

    public void ApplyPalette(PaletteTokens palette)
    {
        _palette = palette;
        foreach (TextBlock caption in _captions) caption.Foreground = Palette.Brush(palette.Muted);
        foreach (TextBlock value in _values) value.Foreground = Palette.Brush(palette.Ink);
        // The section labels carry the accent, lightly. The meters below them
        // must not: a gauge at ninety per cent is that red on both platforms
        // and in every accent, because the colour is the reading.
        Color accent = SystemTheme.Accent;
        foreach (TextBlock heading in _headings)
            heading.Foreground = Palette.Brush(Palette.Mix(palette.Faint, accent, 0.5));

        // The cards are a shade of the panel behind them, not a border: the
        // weather half has no outlines in it anywhere.
        foreach (Border panel in _panels)
            panel.Background = Palette.Brush(Palette.ScaleAlpha(palette.Track, 0.75));

        _cores.SetTrack(Palette.ScaleAlpha(palette.Track, 0.55));

        // The two history graphs were an arbitrary orange and an arbitrary
        // blue: decoration rather than a reading, so they follow the accent.
        // Network needs two distinguishable lines, so up is a darker shade of
        // the same colour rather than a second hue.
        _cpuGraph.SetColours(accent);
        _netGraph.SetColours(accent, Palette.Shade(accent, 0.62));

        if (_monitor.Latest is SystemSample sample) Show(sample);
    }
}
