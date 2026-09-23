using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Automation;
using System.Windows.Media.Effects;
using Horizon.Design;

namespace Horizon.Controls;

/// <summary>
/// The controls the settings window is built from.
///
/// WPF ships a checkbox, a combo box and a slider, and all three carry the
/// system theme with them - grey boxes and blue highlights next to a card made
/// of soft gradients and rounded pills. These are drawn from the same tokens as
/// the card, so the two windows look like parts of one application rather than
/// an app and its options dialog.
/// </summary>
public static class Chrome
{
    public static readonly FontFamily Face = new("Segoe UI");

    /// <summary>
    /// The colour the user picked in Personalisation, not the colour of the
    /// card. A settings window should look like settings.
    /// </summary>
    public static Color Accent => SystemTheme.Accent;

    public static TextBlock Heading(string text, PaletteTokens palette, double scale) => new()
    {
        Text = text.ToUpperInvariant(),
        FontFamily = Face,
        FontSize = Math.Max(9, Math.Round(9 * scale)),
        FontWeight = FontWeights.SemiBold,
        Foreground = Palette.Brush(palette.Faint),
        Margin = new Thickness(0, 18, 0, 8),
    };

    public static TextBlock Label(string text, PaletteTokens palette, double scale) => new()
    {
        Text = text,
        FontFamily = Face,
        FontSize = Math.Round(12 * scale),
        Foreground = Palette.Brush(palette.Ink),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Note(string text, PaletteTokens palette, double scale) => new()
    {
        Text = text,
        FontFamily = Face,
        FontSize = Math.Max(9, Math.Round(10 * scale)),
        Foreground = Palette.Brush(palette.Muted),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 0),
    };

    /// <summary>
    /// A thin scrollbar: a rounded thumb on nothing, no arrows, no track.
    /// The stock one is the last thing in the window still wearing the system
    /// theme, and it shows as a grey channel down the side of a soft card.
    ///
    /// Parsed from markup rather than assembled from FrameworkElementFactory:
    /// a Track wants parts wired to it that the factory API will not give it,
    /// and the first attempt took the process down on startup with nothing to
    /// show for it.
    /// </summary>
    public static Style ScrollBarStyle(PaletteTokens palette)
    {
        string thumb = palette.Faint.ToString();
        string markup = $$"""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                   TargetType="{x:Type ScrollBar}"
                   xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <Setter Property="Width" Value="7"/>
              <Setter Property="Background" Value="Transparent"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="{x:Type ScrollBar}">
                    <Track Name="PART_Track" IsDirectionReversed="True" Focusable="False">
                      <Track.Thumb>
                        <Thumb Focusable="False">
                          <Thumb.Template>
                            <ControlTemplate TargetType="{x:Type Thumb}">
                              <Border Background="{{thumb}}" CornerRadius="2"
                                      Width="4" Opacity="0.4"
                                      HorizontalAlignment="Center"/>
                            </ControlTemplate>
                          </Thumb.Template>
                        </Thumb>
                      </Track.Thumb>
                    </Track>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
            """;

        try
        {
            return (Style)System.Windows.Markup.XamlReader.Parse(markup);
        }
        catch (Exception)
        {
            // A styled scrollbar is not worth a window that will not open.
            return new Style(typeof(System.Windows.Controls.Primitives.ScrollBar));
        }
    }

    /// <summary>
    /// A row that leads somewhere outside the app. Same shape as a place row,
    /// with an arrow to say the click leaves for the browser.
    /// </summary>
    public static Border LinkRow(string text, PaletteTokens palette, double scale, Action go)
    {
        var label = new TextBlock
        {
            Text = text,
            FontFamily = Face,
            FontSize = Math.Round(12 * scale),
            Foreground = Palette.Brush(palette.Ink),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var arrow = new TextBlock
        {
            Text = "↗",
            FontFamily = Face,
            FontSize = Math.Round(11 * scale),
            Foreground = Palette.Brush(palette.Faint),
            VerticalAlignment = VerticalAlignment.Center,
        };

        var row = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        row.Children.Add(label);
        Grid.SetColumn(arrow, 1);
        row.Children.Add(arrow);

        var host = new Border
        {
            CornerRadius = new CornerRadius(Math.Round(10 * scale)),
            Padding = new Thickness(Math.Round(10 * scale), Math.Round(7 * scale),
                Math.Round(10 * scale), Math.Round(7 * scale)),
            Background = Palette.Brush(palette.Track),
            Cursor = Cursors.Hand,
            Margin = new Thickness(0, 2, 0, 0),
            Child = row,
        };
        host.MouseLeftButtonDown += (_, args) => args.Handled = true;
        host.MouseLeftButtonUp += (_, args) =>
        {
            args.Handled = true;
            go();
        };
        host.Focusable = true;
        AutomationProperties.SetName(host, text);
        host.KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Space or Key.Enter)) return;
            args.Handled = true;
            go();
        };
        return host;
    }

    /// <summary>A label on the left, a control hard against the right.</summary>
    public static Grid Row(UIElement left, UIElement right)
    {
        var row = new Grid
        {
            Margin = new Thickness(0, 5, 0, 5),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        row.Children.Add(left);
        if (right is FrameworkElement element)
            element.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        row.Children.Add(right);
        return row;
    }
}

/// <summary>
/// The toggle from the Settings app, rebuilt.
///
/// Same geometry as WinUI's: a 40 by 20 track with a 12 pixel knob inset by
/// four, an outline when off and the accent colour when on, and a knob that
/// swells a little under the pointer. People have a switch they already know
/// how to read; there is nothing to gain from inventing another one.
/// </summary>
public sealed class Switch : Border
{
    private readonly Border _knob;
    private readonly double _travel;
    private readonly double _resting;
    private readonly double _hovered;
    private PaletteTokens _palette;
    private bool _on;
    private bool _over;

    public Switch(Tokens tokens, PaletteTokens palette, double scale, bool on)
    {
        _palette = palette;
        _on = on;

        double height = Math.Round(20 * scale);
        double width = Math.Round(40 * scale);
        double inset = Math.Round(4 * scale);
        _resting = Math.Round(12 * scale);
        _hovered = Math.Round(14 * scale);
        _travel = width - inset * 2 - _resting;

        Width = width;
        Height = height;
        CornerRadius = new CornerRadius(height / 2);

        // No outline, in either state. Windows outlines an off switch and this
        // one used to as well, measured off a real toggle - but nothing else in
        // either window has a border: not the segmented control, not the search
        // field, not the place rows, not the cards in the dashboard. An
        // outlined pill in the middle of them reads as the one control that
        // came from somewhere else, which is the opposite of what matching the
        // system was for.
        BorderThickness = new Thickness(0);
        Cursor = Cursors.Hand;
        VerticalAlignment = VerticalAlignment.Center;

        _knob = new Border
        {
            Width = _resting,
            Height = _resting,
            CornerRadius = new CornerRadius(_resting / 2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(inset, 0, 0, 0),
            RenderTransform = new TranslateTransform(on ? _travel : 0, 0),
        };
        Child = _knob;

        MouseEnter += (_, _) => { _over = true; Swell(); };
        MouseLeave += (_, _) => { _over = false; Swell(); };
        MouseLeftButtonDown += (_, args) => args.Handled = true;
        MouseLeftButtonUp += (_, args) =>
        {
            args.Handled = true;
            SetOn(!_on, notify: true);
        };

        // Reachable by tab, operable by space, and announced as a switch.
        Focusable = true;
        KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Space or Key.Enter)) return;
            args.Handled = true;
            SetOn(!_on, notify: true);
        };

        Paint();
    }

    public event Action<bool>? Toggled;

    public bool IsOn => _on;

    /// <summary>Set the state without telling anyone - for reverting a refused change.</summary>
    public void SetOn(bool on, bool notify)
    {
        if (_on != on)
        {
            _on = on;
            if (_knob.RenderTransform is TranslateTransform slide)
            {
                slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation
                {
                    To = _on ? _travel : 0,
                    Duration = TimeSpan.FromMilliseconds(150),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.HoldEnd,
                });
            }
            Paint();
        }
        if (notify) Toggled?.Invoke(_on);
    }

    public void Repaint(PaletteTokens palette)
    {
        _palette = palette;
        Paint();
    }

    private void Swell()
    {
        double size = _over ? _hovered : _resting;
        foreach (DependencyProperty property in new[] { WidthProperty, HeightProperty })
        {
            _knob.BeginAnimation(property, new DoubleAnimation
            {
                To = size,
                Duration = TimeSpan.FromMilliseconds(110),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.HoldEnd,
            });
        }
        _knob.CornerRadius = new CornerRadius(size / 2);
    }

    /// <summary>
    /// Which way round the neutral for the off state runs. Taken from the
    /// palette rather than the config so the control needs nothing but the
    /// palette it is already given.
    /// </summary>
    private bool Dark => _palette.Ink.R + _palette.Ink.G + _palette.Ink.B > 383;

    private void Paint()
    {
        if (_on)
        {
            Background = Palette.Brush(SystemTheme.Accent);
            _knob.Background = Brushes.White;
        }
        else
        {
            // Off is an outline, not a filled pill: that is the whole visual
            // difference in the system control, and filling it makes a switch
            // that is off look like one that is on in a different colour.
            //
            // With no outline the track has to carry the shape by itself, so
            // the fill is stronger than the one Windows uses under its border.
            // The knob keeps the value measured off a real toggle, #5E5D5D,
            // because that part was never the problem: neutral black or white,
            // not the card's blue-grey Muted.
            Color ink = Dark ? Colors.White : Colors.Black;
            Background = Palette.Brush(Palette.WithAlpha(ink, Dark ? 0.14 : 0.09));
            _knob.Background = Palette.Brush(Palette.WithAlpha(ink, Dark ? 0.773 : 0.618));
        }
    }
}

/// <summary>
/// A segmented control: a rounded panel with one cell raised.
///
/// Rounded rectangles, not lozenges. Everything else in the window - the search
/// field, the place rows, the day pills on the card - is a rounded rectangle at
/// roughly ten pixels, and a fully rounded track reads as a different family of
/// object sitting in the middle of them. The cells are also given a common
/// width, so the control is a row of equal segments rather than three blobs of
/// whatever size their labels happen to be.
/// </summary>
public sealed class Segment : Border
{
    private readonly List<Border> _cells = [];
    private readonly List<TextBlock> _labels = [];
    private PaletteTokens _palette;
    private int _selected;

    public Segment(IReadOnlyList<string> options, int selected, PaletteTokens palette, double scale)
    {
        _palette = palette;
        _selected = Math.Max(0, selected);

        double outer = Math.Round(10 * scale);
        CornerRadius = new CornerRadius(outer);
        Padding = new Thickness(Math.Round(3 * scale));
        VerticalAlignment = VerticalAlignment.Center;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        for (int index = 0; index < options.Count; index++)
        {
            int position = index;
            var label = new TextBlock
            {
                Text = options[index],
                FontFamily = Chrome.Face,
                FontSize = Math.Max(9, Math.Round(11 * scale)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var cell = new Border
            {
                CornerRadius = new CornerRadius(Math.Round(7 * scale)),
                Padding = new Thickness(Math.Round(10 * scale), Math.Round(4 * scale),
                    Math.Round(10 * scale), Math.Round(4 * scale)),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Child = label,
            };
            cell.MouseLeftButtonDown += (_, args) => args.Handled = true;
            cell.MouseLeftButtonUp += (_, args) =>
            {
                args.Handled = true;
                Select(position, notify: true);
            };
            cell.Focusable = true;
            AutomationProperties.SetName(cell, options[index]);
            cell.KeyDown += (_, args) =>
            {
                if (args.Key is not (Key.Space or Key.Enter)) return;
                args.Handled = true;
                Select(position, notify: true);
            };
            _cells.Add(cell);
            _labels.Add(label);
            row.Children.Add(cell);
        }
        Child = row;

        // Equalise once the labels have been measured: a fixed width guessed
        // from the character count is wrong the moment the font or the scale
        // changes.
        Loaded += (_, _) => Equalise();
        Paint();
    }

    public event Action<int>? Picked;

    public int Selected => _selected;

    public void Select(int index, bool notify)
    {
        if (index < 0 || index >= _cells.Count) return;
        bool changed = index != _selected;
        _selected = index;
        Paint();
        if (changed && notify) Picked?.Invoke(index);
    }

    public void Repaint(PaletteTokens palette)
    {
        _palette = palette;
        Paint();
    }

    private void Equalise()
    {
        double widest = 0;
        foreach (Border cell in _cells)
        {
            cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, cell.DesiredSize.Width);
        }
        foreach (Border cell in _cells) cell.MinWidth = widest;
    }

    private void Paint()
    {
        Background = Palette.Brush(_palette.Track);
        for (int index = 0; index < _cells.Count; index++)
        {
            bool on = index == _selected;
            _cells[index].Background = on
                ? Palette.Brush(Palette.Mix(_palette.Pill, Chrome.Accent, 0.12))
                : Brushes.Transparent;
            _cells[index].Effect = on
                ? new DropShadowEffect
                {
                    BlurRadius = 3,
                    ShadowDepth = 1,
                    Direction = 270,
                    Color = _palette.PillShadow,
                    Opacity = _palette.PillShadow.A / 255.0,
                }
                : null;
            _labels[index].Foreground = Palette.Brush(
                on ? Palette.Mix(_palette.Ink, Chrome.Accent, 0.45) : _palette.Faint);
            _labels[index].FontWeight = on ? FontWeights.Medium : FontWeights.Normal;
        }
    }
}

/// <summary>
/// A slider drawn rather than templated: a thin track, a filled run, and a
/// round thumb. Dragging is handled here because the whole point is that it
/// does not bring the system slider's chrome with it.
/// </summary>
public sealed class Dial : FrameworkElement
{
    private readonly double _minimum, _maximum, _scale;
    private readonly Tokens _tokens;
    private PaletteTokens _palette;
    private double _value;
    private bool _dragging;

    public Dial(Tokens tokens, PaletteTokens palette, double scale,
        double minimum, double maximum, double value)
    {
        _tokens = tokens;
        _palette = palette;
        _scale = scale;
        _minimum = minimum;
        _maximum = maximum;
        _value = Math.Clamp(value, minimum, maximum);

        Height = Math.Round(22 * scale);
        Width = Math.Round(140 * scale);
        Cursor = Cursors.Hand;
        VerticalAlignment = VerticalAlignment.Center;

        // Arrow keys move it in twentieths, which is how every other slider
        // on the system behaves.
        Focusable = true;
        KeyDown += (_, args) =>
        {
            double step = (_maximum - _minimum) / 20;
            double next = args.Key switch
            {
                Key.Left or Key.Down => _value - step,
                Key.Right or Key.Up => _value + step,
                Key.Home => _minimum,
                Key.End => _maximum,
                _ => _value,
            };
            if (Math.Abs(next - _value) < double.Epsilon) return;
            args.Handled = true;
            _value = Math.Clamp(next, _minimum, _maximum);
            InvalidateVisual();
            Changed?.Invoke(_value);
        };
    }

    public event Action<double>? Changed;

    public double Value => _value;

    public void Repaint(PaletteTokens palette)
    {
        _palette = palette;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        _dragging = true;
        CaptureMouse();
        Track(e.GetPosition(this).X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) Track(e.GetPosition(this).X);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        _dragging = false;
        ReleaseMouseCapture();
    }

    private void Track(double x)
    {
        double thumb = Math.Round(7 * _scale);
        double span = Math.Max(1, ActualWidth - thumb * 2);
        double fraction = Math.Clamp((x - thumb) / span, 0, 1);
        double next = _minimum + fraction * (_maximum - _minimum);
        if (Math.Abs(next - _value) < (_maximum - _minimum) / 1000.0) return;

        _value = next;
        InvalidateVisual();
        Changed?.Invoke(_value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        double thumb = Math.Round(7 * _scale);
        double track = Math.Max(3, Math.Round(4 * _scale));
        double middle = height / 2;
        double span = Math.Max(1, width - thumb * 2);
        double at = thumb + span * (_value - _minimum) / Math.Max(0.0001, _maximum - _minimum);

        dc.DrawGeometry(Palette.Brush(_palette.Track), null,
            CardShapes.RoundedRect(
                new Rect(thumb, middle - track / 2, span, track), track / 2));

        dc.DrawGeometry(Palette.Brush(Chrome.Accent), null,
            CardShapes.RoundedRect(
                new Rect(thumb, middle - track / 2, Math.Max(track, at - thumb), track),
                track / 2));

        var shadow = new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = new Point(at, middle + 1),
            GradientOrigin = new Point(at, middle + 1),
            RadiusX = thumb * 1.6,
            RadiusY = thumb * 1.6,
            GradientStops =
            {
                new GradientStop(Palette.ScaleAlpha(_palette.PillShadow, 0.9), 0.4),
                new GradientStop(Palette.WithAlpha(_palette.PillShadow, 0), 1.0),
            },
        };
        shadow.Freeze();
        dc.DrawEllipse(shadow, null, new Point(at, middle + 1), thumb * 1.6, thumb * 1.6);
        dc.DrawEllipse(Palette.Brush(_palette.Pill), null, new Point(at, middle), thumb, thumb);
    }
}

/// <summary>
/// The accent picker: a row of round chips, one of them ringed.
///
/// The first chip is Windows' own accent and is where the app starts, because
/// the colour the user chose for everything else is the right default for one
/// more thing. The rest are a short list that sits well beside the card's
/// palette, and the last opens the system colour picker for anything else -
/// the system's picker rather than one drawn here, because choosing a colour
/// from a wheel is a job Windows already does properly.
/// </summary>
public sealed class Swatches : StackPanel
{
    /// <summary>
    /// Six colours rather than a wheel. A wheel in a settings row invites
    /// picking a colour that fights the card; these were chosen against it.
    /// </summary>
    public static readonly (string Name, string Hex)[] Presets =
    [
        ("Blue", "#3F8CFF"),
        ("Teal", "#2FB5A8"),
        ("Green", "#4CAF6E"),
        ("Amber", "#E0A33E"),
        ("Coral", "#E5664F"),
        ("Violet", "#8A6BE0"),
    ];

    private readonly List<Border> _rings = [];
    private readonly List<Border> _chips = [];
    private readonly double _scale;
    private readonly TextBlock _plus;
    private PaletteTokens _palette;
    private string _value;

    public Swatches(string value, PaletteTokens palette, double scale)
    {
        _palette = palette;
        _scale = scale;
        _value = string.IsNullOrWhiteSpace(value) ? "system" : value.Trim();

        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;

        Add("System colour", () => Pick("system"));
        foreach ((string name, string hex) in Presets) Add(name, () => Pick(hex));
        Add("Another colour…", Custom);

        // The last chip is a slot until something is put in it, so it says so.
        _plus = new TextBlock
        {
            Text = "+",
            FontFamily = Chrome.Face,
            FontSize = Math.Max(9, Math.Round(11 * scale)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _chips[^1].Child = _plus;

        Paint();
    }

    public event Action<string>? Picked;

    public string Value => _value;

    public void Repaint(PaletteTokens palette)
    {
        _palette = palette;
        Paint();
    }

    private void Add(string name, Action go)
    {
        double size = Math.Round(16 * _scale);
        var chip = new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            BorderThickness = new Thickness(1),
        };
        var ring = new Border
        {
            Padding = new Thickness(Math.Round(2 * _scale)),
            BorderThickness = new Thickness(Math.Round(1.5 * _scale)),
            CornerRadius = new CornerRadius(size),
            Margin = new Thickness(0, 0, Math.Round(3 * _scale), 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = chip,
            Focusable = true,
        };
        AutomationProperties.SetName(ring, name);
        ring.ToolTip = name;
        ring.MouseLeftButtonDown += (_, args) => args.Handled = true;
        ring.MouseLeftButtonUp += (_, args) => { args.Handled = true; go(); };
        ring.KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Space or Key.Enter)) return;
            args.Handled = true;
            go();
        };

        _rings.Add(ring);
        _chips.Add(chip);
        Children.Add(ring);
    }

    private void Pick(string next)
    {
        _value = next;
        Paint();
        Picked?.Invoke(next);
    }

    /// <summary>
    /// Windows' colour picker. It is a WinForms dialog, which is the only one
    /// the framework offers and the one the user has met before.
    /// </summary>
    private void Custom()
    {
        Color start = Resolve(_value);
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = System.Drawing.Color.FromArgb(start.R, start.G, start.B),
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        Pick($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
    }

    private static Color Resolve(string value)
    {
        if (value.Equals("system", StringComparison.OrdinalIgnoreCase))
            return SystemTheme.SystemAccent;
        try { return Palette.Parse(value); }
        catch (Exception) { return SystemTheme.SystemAccent; }
    }

    /// <summary>Which chip the current value lands on: system, a preset, or the last.</summary>
    private int Chosen()
    {
        if (_value.Equals("system", StringComparison.OrdinalIgnoreCase)) return 0;
        for (int index = 0; index < Presets.Length; index++)
        {
            if (Presets[index].Hex.Equals(_value, StringComparison.OrdinalIgnoreCase))
                return index + 1;
        }
        return _chips.Count - 1;
    }

    private void Paint()
    {
        int chosen = Chosen();
        int last = _chips.Count - 1;

        _chips[0].Background = Palette.Brush(SystemTheme.SystemAccent);
        for (int index = 0; index < Presets.Length; index++)
            _chips[index + 1].Background = Palette.Brush(Palette.Parse(Presets[index].Hex));

        // The last chip shows the custom colour once there is one, and reads as
        // an empty slot until then.
        _chips[last].Background = chosen == last
            ? Palette.Brush(Resolve(_value))
            : Palette.Brush(Palette.ScaleAlpha(_palette.Track, 0.9));
        _plus.Visibility = chosen == last ? Visibility.Collapsed : Visibility.Visible;
        _plus.Foreground = Palette.Brush(_palette.Faint);

        foreach (Border chip in _chips)
            chip.BorderBrush = Palette.Brush(Palette.WithAlpha(_palette.Faint, 0.35));

        for (int index = 0; index < _rings.Count; index++)
        {
            _rings[index].BorderBrush = index == chosen
                ? Palette.Brush(Palette.WithAlpha(_palette.Ink, 0.55))
                : Brushes.Transparent;
        }
    }
}
