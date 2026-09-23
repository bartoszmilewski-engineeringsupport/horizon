using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Horizon.Controls;
using Horizon.Design;
using Horizon.Interop;
using Horizon.Services;

namespace Horizon;

/// <summary>
/// The card. Two faces: today, and the seven-day forecast underneath it.
///
/// Built in code rather than XAML because every colour and measurement comes
/// from design-tokens.json at runtime - a XAML palette would be a second place
/// for the design to live, and the two ports would drift.
/// </summary>
public sealed class MainWindow : Window
{
    /// <summary>
    /// A day pill or a unit pill. Not a Button: the card swallows plain clicks
    /// to drag itself, and these have to take their click back by marking it
    /// handled, which a styled ButtonBase would do only after a fight.
    /// </summary>
    private sealed class Pill : Border
    {
        private readonly TextBlock _label;

        public Pill(string text, double fontSize)
        {
            _label = new TextBlock
            {
                Text = text,
                FontFamily = Card.Face,
                FontSize = fontSize,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Child = _label;
            CornerRadius = new CornerRadius(10);
            Padding = new Thickness(8, 4, 8, 4);
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            VerticalAlignment = VerticalAlignment.Center;

            MouseLeftButtonDown += (_, args) => args.Handled = true;
            MouseLeftButtonUp += (_, args) =>
            {
                args.Handled = true;
                Clicked?.Invoke();
            };
        }

        public event Action? Clicked;

        public bool IsSelected { get; private set; }

        public string Text
        {
            get => _label.Text;
            set => _label.Text = value;
        }

        public void Apply(PaletteTokens palette, bool selected)
        {
            // The selected day is tinted with the accent rather than painted
            // in it: a fully coloured pill in the middle of a weather card
            // reads as a button, and the sky behind it has to stay the subject.
            Color accent = SystemTheme.Accent;

            IsSelected = selected;
            _label.Foreground = Palette.Brush(
                selected ? Palette.Mix(palette.Ink, accent, 0.45) : palette.Faint);
            _label.FontWeight = selected ? FontWeights.Medium : FontWeights.Normal;
            Background = selected
                ? Palette.Brush(Palette.Mix(palette.Pill, accent, 0.12))
                : Brushes.Transparent;
            Effect = selected
                ? new DropShadowEffect
                {
                    BlurRadius = 3,
                    ShadowDepth = 1,
                    Direction = 270,
                    Color = palette.PillShadow,
                    Opacity = palette.PillShadow.A / 255.0,
                }
                : null;
        }
    }

    private static class Card
    {
        public static readonly FontFamily Face = new("Segoe UI");
    }

    private readonly App _app;
    private readonly Tokens _tokens;
    private readonly Config _config;
    private readonly DispatcherTimer _positionTimer;

    private PaletteTokens _palette;
    private string _theme;
    private Forecast? _forecast;
    private int _selected;
    private bool _reallyClosing;
    private bool _expanded;
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private DispatcherTimer? _frameTimer;
    private TimeSpan _lastFrame;

    // -- pieces of the card kept for repainting and refilling
    private readonly Grid _card;
    private Border? _cardFace, _shadow;
    private readonly SkyView _sky;
    private readonly GlassRain _rain;
    private Grid? _skyHost;
    private readonly TextBlock _cityLabel, _dateLabel, _tempLabel, _conditionLabel;
    private readonly WeatherGlyph _glyph;
    private readonly Border _unitsHost;
    private readonly Dictionary<string, Pill> _unitPills = [];
    private readonly StackPanel _dayBox;
    private readonly List<Pill> _dayPills = [];
    private readonly Border _weekHost;
    private Border? _statsHost, _statsHandle, _statsDivider;
    private StatsPanel? _statsPanel;
    private TextBlock? _handleGlyph;
    private bool _statsOpen;
    private string? _offlineReason;
    private bool _onBattery;
    private string _dateText = string.Empty;
    private double _closedLeft, _closedTop;
    private bool _weekWasOpen;
    private readonly StackPanel _weekPanel, _weekRows;
    private readonly Border _weekDivider;
    private readonly Dictionary<string, TextBlock> _statValues = [];
    private readonly List<TextBlock> _headings = [];
    private readonly HourlyStrip _hourly;
    private readonly TextBlock _sunriseLabel, _sunsetLabel;
    private readonly Grid _auroraRow;
    private readonly TextBlock _auroraLabel, _auroraValue;
    private readonly RangeBar _auroraBar;
    private readonly List<WeatherGlyph> _animated = [];

    public MainWindow(App app)
    {
        _app = app;
        _tokens = app.Tokens;
        _config = app.Config;
        _theme = app.EffectiveTheme();
        _palette = _tokens.Theme(_theme);

        Title = "Horizon";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;          // tray-only presence, as on Linux
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;

        _sky = new SkyView(_tokens, _theme, _config.Opacity, _config.Glass)
        { BlurSigma = _config.Blur };
        _rain = new GlassRain(_tokens, _theme, _config.Opacity);
        _glyph = new WeatherGlyph(Scaled(44), animated: true, _palette.Ink);
        _animated.Add(_glyph);

        _cityLabel = Label("...", _tokens.Type.CitySize, _palette.Ink,
            FontWeights.SemiBold);
        _dateLabel = Label(string.Empty, _tokens.Type.DateSize, _palette.Muted);
        _tempLabel = Label("--°", _tokens.Type.TempSize, _palette.Ink,
            FontWeights.SemiBold);
        _conditionLabel = Label(string.Empty, _tokens.Type.ConditionSize, _palette.Ink);
        _unitsHost = BuildUnits();
        _dayBox = new StackPanel { Orientation = Orientation.Horizontal };

        _hourly = new HourlyStrip(Scaled(62), _config.Scale);
        _weekRows = new StackPanel();
        _sunriseLabel = Label(string.Empty, Scaled(9), _palette.Muted);
        _sunsetLabel = Label(string.Empty, Scaled(9), _palette.Muted);
        _sunsetLabel.HorizontalAlignment = HorizontalAlignment.Right;
        _auroraLabel = Label(string.Empty, Scaled(9), _palette.Muted);
        _auroraValue = Label(string.Empty, Scaled(9), _palette.Muted);
        _auroraValue.HorizontalAlignment = HorizontalAlignment.Right;
        _auroraBar = new RangeBar(Scaled(44), Math.Max(4, Scaled(5)));
        _auroraRow = BuildAuroraRow();
        _weekDivider = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 8) };
        _weekPanel = BuildWeekPanel();
        _weekHost = new Border { Child = _weekPanel, ClipToBounds = true, Height = 0 };

        _card = BuildCard();
        Content = _card;

        // Polled rather than event-driven for the same reason as on Linux:
        // there is no "the user finished dragging" signal to hang this on.
        _positionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _positionTimer.Tick += (_, _) => RememberPosition();

        // Keyboard, because the card was mouse-only: nothing on it could be
        // reached without a pointer, and a screen reader saw an unnamed window
        // full of unnamed rectangles.
        Focusable = true;
        AutomationProperties.SetName(this, "Horizon weather card");
        KeyDown += OnCardKey;

        MouseLeftButtonDown += OnCardPressed;
        IsVisibleChanged += OnVisibleChanged;
        SourceInitialized += OnSourceInitialized;
        Closing += OnClosing;

        ApplyPalette();
    }

    private double Scaled(double value) => Math.Round(value * _config.Scale);

    private static TextBlock Label(string text, double size, Color color,
        FontWeight? weight = null) => new()
    {
        Text = text,
        FontFamily = Card.Face,
        FontSize = size,
        Foreground = Palette.Brush(color),
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    // -- construction ------------------------------------------------------

    /// <summary>
    /// The sky is the backdrop of the whole card, not just of its top.
    ///
    /// It used to stop at the bottom of the sky area, which left the day strip
    /// and the week panel sitting on flat card colour while the readout sat on
    /// glass - two different materials in one card. Stretched behind
    /// everything, the frosted band runs from the glass line to the bottom
    /// edge, and the whole widget is one piece of glass.
    /// </summary>
    private Grid BuildCard()
    {
        var content = new StackPanel { Width = _tokens.Card.Width };
        content.Children.Add(BuildToday());
        content.Children.Add(_weekHost);

        var weather = new Grid { Width = _tokens.Card.Width };
        weather.Children.Add(_sky);
        weather.Children.Add(content);
        // Over everything, including the week list: the weather half is one
        // sheet of glass, so the water runs the full height of it.
        weather.Children.Add(_rain);

        // Two expansions, two directions. Down is the forecast; right is the
        // machine. Each has its own gesture and neither disturbs the other, so
        // the card can be showing both at once.
        _statsHost = new Border
        {
            Width = 0,
            ClipToBounds = true,
            // Collapsed, not merely zero-width: a clipped Border still reports
            // the height of what is inside it, so a closed dashboard left the
            // weather card as tall as the panel it was hiding.
            Visibility = Visibility.Collapsed,
            Child = BuildStatsColumn(),
        };

        var dashboard = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        dashboard.Children.Add(weather);
        Grid.SetColumn(_statsHost, 1);
        dashboard.Children.Add(_statsHost);

        // Spanning both columns keeps the tab on the outer edge of whatever is
        // currently open, instead of stranding it against the divider.
        _statsHandle = BuildStatsHandle();
        Grid.SetColumnSpan(_statsHandle, 2);
        dashboard.Children.Add(_statsHandle);

        _shadow = new Border
        {
            CornerRadius = new CornerRadius(_tokens.Card.Radius),
        };

        var card = new Border
        {
            MinHeight = _tokens.Card.Height,
            CornerRadius = new CornerRadius(_tokens.Card.Radius),
            Child = dashboard,
        };

        // The shadow is its own element behind the card, with nothing in it.
        // Hung on the card itself, a blurred drop shadow is re-rendered every
        // frame the contents move - which, with a sun that turns, is every
        // frame there is.
        var stack = new Grid { Margin = new Thickness(_tokens.Card.ShadowMargin) };
        stack.Children.Add(_shadow);
        stack.Children.Add(card);

        _cardFace = card;
        return stack;
    }

    private Border BuildStatsColumn()
    {
        _statsPanel = new StatsPanel(_tokens, _config, _app.Monitor, _palette);
        _statsDivider = new Border
        {
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = _statsPanel,
        };
        return _statsDivider;
    }

    /// <summary>
    /// The grip on the right edge. A tab rather than a button: it reads as the
    /// seam the card opens along, and it is the only thing on the face that is
    /// not weather, so it cannot be mistaken for part of the forecast.
    /// </summary>
    private Border BuildStatsHandle()
    {
        _handleGlyph = new TextBlock
        {
            Text = "›",
            FontFamily = Card.Face,
            FontSize = Math.Round(13 * _config.Scale),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };

        var handle = new Border
        {
            Width = Math.Round(14 * _config.Scale),
            Height = Math.Round(38 * _config.Scale),
            CornerRadius = new CornerRadius(7, 0, 0, 7),
            HorizontalAlignment = HorizontalAlignment.Right,
            // Halfway down the sky, not down the card: the card grows when the
            // week opens and when the dashboard does, and a tab that wanders
            // with it ends up over the day strip or the forecast.
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, Math.Round(_tokens.Layout.SkyHeight / 2 - 19 * _config.Scale), 0, 0),
            Cursor = Cursors.Hand,
            Child = _handleGlyph,
            ToolTip = "System stats",
        };
        AutomationProperties.SetName(handle, "Show or hide the system dashboard");
        handle.MouseLeftButtonDown += (_, args) => args.Handled = true;
        handle.MouseLeftButtonUp += (_, args) =>
        {
            args.Handled = true;
            ToggleStats();
        };
        return handle;
    }

    private UIElement BuildToday()
    {
        // The whole face expands the card, not just the disc: the header and
        // the readout sit over the sky, and on Linux the gesture is on that
        // overlay, so a click on the city name counts too. Transparent rather
        // than no background, because a panel without one is not hit-testable
        // and the empty sky between the header and the readout would do nothing.
        var skyHost = new Grid
        {
            Height = _tokens.Layout.SkyHeight,
            Background = Brushes.Transparent,
        };
        _skyHost = skyHost;

        double pad = _tokens.Layout.Padding;
        var overlay = new Grid
        {
            Height = _tokens.Layout.SkyHeight,
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto },
                new RowDefinition { Height = new GridLength(1, GridUnitType.Star) },
                new RowDefinition
                {
                    Height = new GridLength(_tokens.Layout.SkyHeight - _tokens.Layout.GlassLine),
                },
            },
        };

        var header = new Grid
        {
            Margin = new Thickness(pad, Math.Round(pad * 0.9), Math.Round(pad * 0.9), 0),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        var titles = new StackPanel();
        titles.Children.Add(_cityLabel);
        titles.Children.Add(_dateLabel);
        header.Children.Add(titles);
        Grid.SetColumn(_unitsHost, 1);
        header.Children.Add(_unitsHost);
        Grid.SetRow(header, 0);
        overlay.Children.Add(header);

        var glassRow = new Grid
        {
            Margin = new Thickness(pad, 0, pad, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        var readout = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        readout.Children.Add(_tempLabel);
        readout.Children.Add(_conditionLabel);
        glassRow.Children.Add(readout);
        Grid.SetColumn(_glyph, 1);
        glassRow.Children.Add(_glyph);
        Grid.SetRow(glassRow, 2);
        overlay.Children.Add(glassRow);

        skyHost.Children.Add(overlay);

        var page = new StackPanel();
        page.Children.Add(skyHost);
        page.Children.Add(BuildDayStrip());
        return page;
    }

    /// <summary>
    /// The °F/°C toggle. Same object as the segmented control in Settings and
    /// the same object as the day pills below it: a rounded rectangle at ten
    /// with a cell at seven inside it. It used to be a lozenge, which made the
    /// one control in the corner of the card a different family of thing from
    /// every other control in the app.
    /// </summary>
    private Border BuildUnits()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (string unit in new[] { "F", "C" })
        {
            var pill = new Pill($"°{unit}", Scaled(10))
            {
                CornerRadius = new CornerRadius(Scaled(7)),
                Padding = new Thickness(Scaled(7), Scaled(2), Scaled(7), Scaled(2)),
            };
            pill.Clicked += () => SetUnits(unit);
            AutomationProperties.SetName(pill, unit == "C" ? "Celsius" : "Fahrenheit");
            _unitPills[unit] = pill;
            row.Children.Add(pill);
        }

        var host = new Border
        {
            CornerRadius = new CornerRadius(Scaled(10)),
            Padding = new Thickness(Scaled(3)),
            VerticalAlignment = VerticalAlignment.Top,
            Child = row,
        };

        // Equal cells, measured rather than guessed: "°F" and "°C" are not the
        // same width in Segoe UI and two different-sized cells read as a slip.
        host.Loaded += (_, _) =>
        {
            double widest = 0;
            foreach (Pill pill in _unitPills.Values)
            {
                pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widest = Math.Max(widest, pill.DesiredSize.Width);
            }
            foreach (Pill pill in _unitPills.Values) pill.MinWidth = widest;
        };
        return host;
    }

    private ScrollViewer BuildDayStrip()
    {
        // The seven pills would otherwise dictate the width of the card; the
        // reference design clips the strip after about five days instead.
        return new ScrollViewer
        {
            Height = _tokens.Layout.DayStripHeight,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(Scaled(10), Scaled(6), Scaled(10), Scaled(6)),
            Content = _dayBox,
        };
    }

    private StackPanel BuildWeekPanel()
    {
        double pad = _tokens.Layout.Padding;
        var panel = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };

        // The panel is transparent, so the card keeps painting its own rounded
        // bottom corners behind it; the seam is this one line, not a background.
        panel.Children.Add(_weekDivider);

        panel.Children.Add(Heading("Right now", pad, Math.Round(pad * 0.25)));

        var stats = new Grid
        {
            Margin = new Thickness(pad, 0, pad, Math.Round(pad * 0.55)),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
            RowDefinitions = { new RowDefinition(), new RowDefinition() },
        };
        (string Key, string Caption)[] cells =
        [
            ("feels", "Feels like"), ("wind", "Wind"),
            ("humidity", "Humidity"), ("rain", "Rain chance"),
        ];
        for (int index = 0; index < cells.Length; index++)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 2, 6, 2) };
            TextBlock caption = Label(cells[index].Caption, Scaled(9), _palette.Muted);
            TextBlock value = Label("—", Scaled(12), _palette.Ink, FontWeights.SemiBold);
            cell.Children.Add(caption);
            cell.Children.Add(value);
            _statValues[cells[index].Key] = value;
            _headings.Add(caption);
            Grid.SetColumn(cell, index % 2);
            Grid.SetRow(cell, index / 2);
            stats.Children.Add(cell);
        }
        panel.Children.Add(stats);

        panel.Children.Add(Heading("Next 24 hours", pad, Math.Round(pad * 0.15)));
        _hourly.Margin = new Thickness(pad, 0, pad, Math.Round(pad * 0.5));
        panel.Children.Add(_hourly);

        panel.Children.Add(Heading("Next 7 days", pad, Math.Round(pad * 0.25)));
        _weekRows.Margin = new Thickness(pad, 0, pad, 0);
        panel.Children.Add(_weekRows);

        var sunRow = new Grid
        {
            Margin = new Thickness(pad, Math.Round(pad * 0.45), pad, 0),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        sunRow.Children.Add(_sunriseLabel);
        Grid.SetColumn(_sunsetLabel, 1);
        sunRow.Children.Add(_sunsetLabel);
        panel.Children.Add(sunRow);

        _auroraRow.Margin = new Thickness(pad, Math.Round(pad * 0.25), pad,
            Math.Round(pad * 0.7));
        panel.Children.Add(_auroraRow);

        return panel;
    }

    private Grid BuildAuroraRow()
    {
        var row = new Grid
        {
            Visibility = Visibility.Collapsed,
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };
        row.Children.Add(_auroraLabel);
        _auroraBar.Margin = new Thickness(6, 0, 6, 0);
        Grid.SetColumn(_auroraBar, 1);
        row.Children.Add(_auroraBar);
        Grid.SetColumn(_auroraValue, 2);
        row.Children.Add(_auroraValue);
        return row;
    }

    private TextBlock Heading(string text, double pad, double below)
    {
        TextBlock heading = Label(text, Scaled(10), _palette.Faint, FontWeights.SemiBold);
        heading.Margin = new Thickness(pad, 0, pad, below);
        _headings.Add(heading);
        return heading;
    }

    // -- faces -------------------------------------------------------------

    public bool Expanded => _expanded;

    public void ShowWeek()
    {
        if (_forecast is null || _expanded) return;
        FillWeek();
        _expanded = true;
        AnimateWeek(expand: true);
    }

    public void ShowToday()
    {
        if (!_expanded) return;
        _expanded = false;
        AnimateWeek(expand: false);
    }

    public void ToggleWeek()
    {
        if (_expanded) ShowToday(); else ShowWeek();
    }

    // -- the dashboard, sideways -------------------------------------------

    public bool StatsOpen => _statsOpen;

    public void ToggleStats() => SetStatsOpen(!_statsOpen);

    /// <summary>
    /// Slide the machine out beside the sky. The width is known ahead of time
    /// - the panel is one card wide - so unlike the week there is nothing to
    /// measure, and the corner rounding of the sky has to change with it or a
    /// notch appears where the two halves meet.
    /// </summary>
    public void SetStatsOpen(bool open)
    {
        if (_statsHost is null || _statsOpen == open) return;
        _statsOpen = open;

        if (open)
        {
            _app.Monitor.Attach();
            _app.Monitor.Updated += OnSample;
            if (_app.Monitor.Latest is SystemSample sample) _statsPanel?.Show(sample);
            _closedLeft = Left;
            _closedTop = Top;

            // The dashboard is the whole picture: the machine on the right and
            // the week on the left, not the machine beside a card still showing
            // one day. Remember whether the week was already open, so closing
            // the dashboard puts things back the way they were. The week is
            // opened after the measurement below, not before, or its own
            // animation is cancelled by the measuring.
            _weekWasOpen = _expanded;
        }
        else
        {
            _app.Monitor.Updated -= OnSample;
            _app.Monitor.Detach();
        }

        _sky.SetRoundRight(!open);
        _rain.SetRoundRight(!open);
        if (_handleGlyph is not null)
            _handleGlyph.RenderTransform = new RotateTransform(open ? 180 : 0);

        double from = _statsHost.ActualWidth;
        double to = open ? _tokens.Card.Width : 0;

        if (open)
        {
            // Measure the finished frame before anything moves, by opening the
            // panel for one layout pass. The window sizes itself to its
            // content, so this is the only way to know where the middle of the
            // screen is going to be.
            _statsHost.Visibility = Visibility.Visible;
            _statsHost.BeginAnimation(WidthProperty, null);
            _statsHost.Width = to;

            // The week is about to open too, so its height belongs in this
            // measurement or the card centres itself on a frame that is going
            // to grow underneath it a moment later.
            double weekFrom = _weekHost.ActualHeight;
            if (!_expanded)
            {
                FillWeek();
                _weekHost.BeginAnimation(HeightProperty, null);
                _weekHost.Height = double.NaN;
            }
            UpdateLayout();
            double width = ActualWidth, height = ActualHeight;

            _statsHost.Width = from;
            if (!_expanded) _weekHost.Height = weekFrom;
            UpdateLayout();

            Rect work = SystemParameters.WorkArea;
            MoveTo(work.Left + (work.Width - width) / 2,
                   work.Top + (work.Height - height) / 2);
        }
        else
        {
            MoveTo(_closedLeft, _closedTop);
        }

        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(_tokens.Animation.ExpandMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd,
        };
        if (!open)
        {
            animation.Completed += (_, _) =>
            {
                if (!_statsOpen) _statsHost.Visibility = Visibility.Collapsed;
            };
        }
        _statsHost.BeginAnimation(WidthProperty, animation);

        // Now the week, so the two slide out together and neither measurement
        // stands on the other's animation.
        if (open && !_expanded) ShowWeek();
        else if (!open && !_weekWasOpen && _expanded) ShowToday();
    }

    /// <summary>
    /// Slide the window itself, alongside whatever is growing inside it. The
    /// dashboard is twice the width of the card, so opening it against the
    /// right edge of a screen would push half of it off; travelling to the
    /// middle first is both tidier and the only thing that always fits.
    /// </summary>
    private void MoveTo(double left, double top)
    {
        var duration = new Duration(TimeSpan.FromMilliseconds(_tokens.Animation.ExpandMs));
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

        foreach ((DependencyProperty property, double target, double current) in
                 new[] { (LeftProperty, left, Left), (TopProperty, top, Top) })
        {
            if (double.IsNaN(current)) continue;
            BeginAnimation(property, new DoubleAnimation
            {
                From = current,
                To = target,
                Duration = duration,
                EasingFunction = easing,
                FillBehavior = FillBehavior.HoldEnd,
            });
        }
    }

    private void OnSample(SystemSample sample) => _statsPanel?.Show(sample);

    /// <summary>
    /// The week is not a second page - it slides in underneath, and the window,
    /// which sizes itself to its content, grows with it.
    ///
    /// The target height is taken by letting the host size to its content for
    /// one layout pass and reading what it came to. Measuring the panel while
    /// the host is pinned to an animated height does not survive a later call:
    /// once the week is open and something inside it changes - the aurora row
    /// arriving a few seconds after the reading - the answer comes back near
    /// zero and the card snaps shut on its own.
    /// </summary>
    private void AnimateWeek(bool expand)
    {
        double from = _weekHost.ActualHeight;
        _weekHost.BeginAnimation(HeightProperty, null);

        _weekHost.Height = double.NaN;
        _weekHost.UpdateLayout();
        double to = expand ? _weekHost.ActualHeight : 0;
        _weekHost.Height = from;

        var animation = new DoubleAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromMilliseconds(_tokens.Animation.ExpandMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd,
        };
        _weekHost.BeginAnimation(HeightProperty, animation);
    }

    // -- data --------------------------------------------------------------

    public void Apply(Forecast forecast)
    {
        _offlineReason = null;
        _dateLabel.Foreground = Palette.Brush(_palette.Muted);
        _forecast = forecast;
        _cityLabel.Text = forecast.Place;
        RebuildDays();
        SelectDay(0, animate: false);
        _sky.Rise();
        if (_expanded) FillWeek();

        // The dashboard can be opened before the first reading arrives - the
        // --show-stats switch does exactly that - and the week cannot open
        // without a forecast to put in it. Catch it up now that there is one.
        if (_statsOpen && !_expanded) ShowWeek();
    }

    /// <summary>
    /// Say that the reading could not be refreshed, without throwing away the
    /// one already on screen. A card showing yesterday's fourteen degrees and
    /// the word "offline" is more use than a blank one, and far more use than
    /// an exception type in the date line.
    /// </summary>
    public void ShowOffline(string reason, bool haveReading)
    {
        _offlineReason = reason;
        if (haveReading)
        {
            _dateLabel.Text = $"{_dateText}  ·  {reason}";
            _dateLabel.Foreground = Palette.Brush(_palette.Faint);
            return;
        }

        _cityLabel.Text = _config.City;
        _conditionLabel.Text = reason;
        _dateLabel.Text = "Tap the tray icon to try again";
    }

    private void RebuildDays()
    {
        _dayBox.Children.Clear();
        _dayPills.Clear();
        if (_forecast is null) return;

        for (int index = 0; index < _forecast.Days.Count; index++)
        {
            int day = index;
            var pill = new Pill(_forecast.Days[index].ShortLabel, _tokens.Type.DaySize)
            {
                Margin = new Thickness(1, 0, 1, 0),
            };
            pill.Clicked += () => SelectDay(day);
            AutomationProperties.SetName(pill,
                $"{_forecast.Days[index].ShortLabel}, {_tokens.Condition(_forecast.Days[index].Condition).Label}");
            pill.Apply(_palette, selected: index == _selected);
            _dayPills.Add(pill);
            _dayBox.Children.Add(pill);
        }
    }

    public void SelectDay(int index, bool animate = true)
    {
        if (_forecast is null || index < 0 || index >= _forecast.Days.Count) return;
        _selected = index;
        Day day = _forecast.Days[index];
        bool isToday = index == 0;

        double celsius = isToday ? _forecast.CurrentC : day.HighC;
        string condition = isToday ? _forecast.CurrentCondition : day.Condition;

        _tempLabel.Text = $"{WeatherService.ToDisplay(celsius, _config.Units)}°";
        _conditionLabel.Text = _tokens.Condition(condition).Label;
        _glyph.SetCondition(condition);
        _dateText = day.Date.ToString("ddd, MMM d", CultureInfo.InvariantCulture);
        _dateLabel.Text = _offlineReason is null
            ? _dateText
            : $"{_dateText}  ·  {_offlineReason}";
        _sky.SetCondition(condition, animate);
        // After the sky, not before: the tint comes from the dome, and asking
        // for it first hands back the colour of the condition being replaced.
        UpdateRain(condition);

        for (int pill = 0; pill < _dayPills.Count; pill++)
            _dayPills[pill].Apply(_palette, selected: pill == index);

        if (_expanded)
        {
            FillStats();
            AnimateWeek(expand: true);
        }
    }

    /// <summary>
    /// Water on the glass follows the sky, and picks up the colour of the
    /// bottom of the dome so the drops look like they are refracting the card
    /// rather than sitting on top of a photograph of it.
    /// </summary>
    private void UpdateRain(string condition)
    {
        bool wet = condition is "rain" or "storm";
        _rain.SetTint(_sky.SceneColors().Bottom);

        // How hard it is actually raining, not just that it is. Open-Meteo
        // gives millimetres in the last hour; drizzle is a few tenths and
        // heavy rain is several, so the useful range is narrow and the
        // response has to be gentle or a shower looks like a hurricane.
        double millimetres = _forecast?.PrecipitationMm ?? 0;
        double intensity = Math.Clamp(0.7 + millimetres * 0.55, 0.7, 2.0);
        if (condition == "storm") intensity = Math.Max(intensity, 1.45);
        _rain.SetActive(wet, intensity);
    }

    private void SetUnits(string unit)
    {
        if (_config.Units == unit) return;
        _config.Units = unit;
        _config.Save();
        foreach ((string key, Pill pill) in _unitPills) pill.Apply(_palette, key == unit);
        SelectDay(_selected, animate: false);
        if (_expanded) FillWeek();
        _app.PublishToTray();
    }

    private void FillWeek()
    {
        if (_forecast is null) return;
        _weekRows.Children.Clear();
        _animated.RemoveAll(glyph => glyph != _glyph);

        string units = _config.Units;
        // Every bar is drawn against the same span, so the week compares.
        double weekLow = _forecast.Days.Min(day => day.LowC);
        double weekHigh = _forecast.Days.Max(day => day.HighC);
        Color track = Palette.WithAlpha(_palette.Faint, 0.22);

        foreach (Day day in _forecast.Days)
        {
            var row = new Grid
            {
                Margin = new Thickness(2, 0, 2, 0),
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = new GridLength(Scaled(30)) },
                    new ColumnDefinition { Width = new GridLength(Scaled(26)) },
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = new GridLength(Scaled(26)) },
                },
            };

            TextBlock name = Label(day.ShortLabel, Scaled(11), _palette.Muted);
            name.VerticalAlignment = VerticalAlignment.Center;

            var icon = new WeatherGlyph(Scaled(18), animated: false, _palette.Muted);
            icon.SetCondition(day.Condition);
            icon.Margin = new Thickness(5, 0, 5, 0);

            TextBlock chance = Label(day.RainChance >= 10 ? $"{day.RainChance}%" : string.Empty,
                Scaled(10), _palette.Faint);
            chance.TextAlignment = TextAlignment.Right;
            chance.VerticalAlignment = VerticalAlignment.Center;

            TextBlock low = Label($"{WeatherService.ToDisplay(day.LowC, units)}°",
                Scaled(11), _palette.Faint);
            low.TextAlignment = TextAlignment.Right;
            low.VerticalAlignment = VerticalAlignment.Center;

            var bar = new RangeBar(Scaled(44), Math.Max(4, Scaled(5)))
            {
                Margin = new Thickness(5, 0, 5, 0),
            };
            bar.SetRange(day.LowC, day.HighC, weekLow, weekHigh);
            bar.SetTrack(track);

            TextBlock high = Label($"{WeatherService.ToDisplay(day.HighC, units)}°",
                Scaled(11), _palette.Ink, FontWeights.SemiBold);
            high.TextAlignment = TextAlignment.Right;
            high.VerticalAlignment = VerticalAlignment.Center;

            var cells = new UIElement[] { name, icon, chance, low, bar, high };
            for (int column = 0; column < cells.Length; column++)
            {
                Grid.SetColumn(cells[column], column);
                row.Children.Add(cells[column]);
            }

            _weekRows.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, 0, 0, 1),
                BorderBrush = Palette.Brush(_palette.RowLine),
                Padding = new Thickness(0, Scaled(5), 0, Scaled(5)),
                Child = row,
            });
        }

        _hourly.SetHours(_forecast.Hours, units);
        _hourly.SetColors(_palette.Ink, _palette.Faint);
        FillStats();
        ShowAurora(_app.Aurora);
    }

    private void FillStats()
    {
        if (_forecast is null) return;
        string units = _config.Units;
        Day? today = _forecast.Days.Count > _selected ? _forecast.Days[_selected] : null;

        _statValues["feels"].Text =
            $"{WeatherService.ToDisplay(_forecast.FeelsLikeC, units)}°";
        _statValues["wind"].Text =
            $"{WeatherService.Wind(_forecast.WindKmh, units)} {_forecast.WindArrow}";
        _statValues["humidity"].Text = $"{_forecast.Humidity}%";
        _statValues["rain"].Text = today is null ? "—" : $"{today.RainChance}%";

        if (today?.Sunrise is DateTime sunrise && today.Sunset is DateTime sunset)
        {
            TimeSpan daylight = sunset - sunrise;
            _sunriseLabel.Text = $"Sunrise {sunrise:HH:mm}";
            _sunsetLabel.Text = $"{(int)daylight.TotalHours}h {daylight.Minutes:00}m " +
                                $"daylight · sunset {sunset:HH:mm}";
        }
        else
        {
            _sunriseLabel.Text = string.Empty;
            _sunsetLabel.Text = string.Empty;
        }
    }

    /// <summary>Aurora is a nice-to-have: hidden entirely where it cannot be seen.</summary>
    public void ShowAurora(Aurora? reading)
    {
        if (reading is null)
        {
            _auroraRow.Visibility = Visibility.Collapsed;
            return;
        }
        _auroraLabel.Text = $"Aurora · {reading.Verdict}";
        _auroraValue.Text = $"{reading.Probability}% · Kp {reading.Kp:0.0}";
        // The range bar doubles as a strength meter: 0 to 1 of the same track.
        _auroraBar.SetRange(0.0, reading.Level * 30 - 8, -8.0, 22.0);
        _auroraBar.SetTrack(Palette.WithAlpha(_palette.Faint, 0.22));
        _auroraRow.Visibility = Visibility.Visible;
        if (_expanded) AnimateWeek(expand: true);
    }

    // -- appearance --------------------------------------------------------

    public void ApplyAppearance()
    {
        _theme = _app.EffectiveTheme();
        _palette = _tokens.Theme(_theme);
        _sky.SetTheme(_theme);
        _sky.SetOpacityLevel(_config.Opacity);
        _sky.SetFrost(_config.Glass);
        _sky.BlurSigma = _config.Blur;
        _glyph.SetColor(_palette.Ink);
        _rain.SetOpacityLevel(_config.Opacity);
        _rain.SetDark(_theme == "dark");
        _rain.SetTint(_sky.SceneColors().Bottom);
        ApplyPalette();
        if (_expanded) FillWeek();
    }

    private void ApplyPalette()
    {
        if (_cardFace is not null)
        {
            _cardFace.Background = Palette.Brush(
                Palette.WithAlpha(_palette.CardBackground, _config.Opacity));
        }
        if (_shadow is not null)
        {
            _shadow.Background = Palette.Brush(
                Palette.WithAlpha(_palette.CardBackground, _config.Opacity));
            _shadow.Effect = new DropShadowEffect
            {
                BlurRadius = _tokens.Card.ShadowBlur,
                ShadowDepth = _tokens.Card.ShadowOffsetY,
                Direction = 270,
                Color = _palette.Shadow,
                Opacity = _palette.Shadow.A / 255.0,
            };
        }

        _cityLabel.Foreground = Palette.Brush(_palette.Ink);
        _dateLabel.Foreground = Palette.Brush(_palette.Muted);
        _tempLabel.Foreground = Palette.Brush(_palette.Ink);
        _conditionLabel.Foreground = Palette.Brush(_palette.Ink);
        _unitsHost.Background = Palette.Brush(_palette.Track);
        _sunriseLabel.Foreground = Palette.Brush(_palette.Muted);
        _sunsetLabel.Foreground = Palette.Brush(_palette.Muted);
        _auroraLabel.Foreground = Palette.Brush(_palette.Muted);
        _auroraValue.Foreground = Palette.Brush(_palette.Muted);
        // Section labels carry the accent the same way the dashboard's do, so
        // opening the card does not open a half of it the setting cannot reach.
        Color accent = SystemTheme.Accent;
        foreach (TextBlock heading in _headings)
            heading.Foreground = Palette.Brush(Palette.Mix(_palette.Faint, accent, 0.5));
        foreach (TextBlock value in _statValues.Values)
            value.Foreground = Palette.Brush(_palette.Ink);

        _weekPanel.Background = Brushes.Transparent;
        _weekDivider.Background = Palette.Brush(_palette.RowLine);

        if (_statsDivider is not null)
            _statsDivider.BorderBrush = Palette.Brush(_palette.RowLine);
        if (_statsHandle is not null)
            _statsHandle.Background = Palette.Brush(_palette.Track);
        if (_handleGlyph is not null)
        {
            _handleGlyph.Foreground = Palette.Brush(Palette.Mix(_palette.Muted, accent, 0.45));
        }
        _statsPanel?.ApplyPalette(_palette);
        foreach ((string unit, Pill pill) in _unitPills)
            pill.Apply(_palette, unit == _config.Units);
        for (int index = 0; index < _dayPills.Count; index++)
            _dayPills[index].Apply(_palette, index == _selected);
        _hourly.SetColors(_palette.Ink, _palette.Faint);
    }

    public void SetPinned(bool pinned) => Win32.PinToDesktop(this, pinned);

    // -- the frame ---------------------------------------------------------

    /// <summary>
    /// Drag the card by its face, and treat a press that did not move as a
    /// click on the sky. DragMove does not come back until the mouse is
    /// released, so the two cannot be told apart any earlier than this.
    /// </summary>
    private void OnCardPressed(object sender, MouseButtonEventArgs e)
    {
        bool onSky = _skyHost is not null && e.OriginalSource is Visual source &&
                     _skyHost.IsAncestorOf(source);
        double beforeLeft = Left, beforeTop = Top;
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            return;     // the button was already up
        }

        bool moved = Math.Abs(Left - beforeLeft) > 3 || Math.Abs(Top - beforeTop) > 3;
        if (moved) RememberPosition();
        else if (onSky) ToggleWeek();
    }

    /// <summary>
    /// The two gestures, from the keyboard. Down and up for the forecast,
    /// left and right for the dashboard, which is the direction each of them
    /// opens in.
    /// </summary>
    private void OnCardKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space or Key.Enter or Key.Down:
                ShowWeek();
                break;
            case Key.Up:
                ShowToday();
                break;
            case Key.Right:
                SetStatsOpen(true);
                break;
            case Key.Left:
                SetStatsOpen(false);
                break;
            case Key.Escape:
                RememberPosition();
                Hide();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        RestorePosition();
        if (_config.AlwaysOnDesktop) SetPinned(true);
    }

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsVisible)
        {
            _lastFrame = TimeSpan.Zero;
            _clock.Restart();
            _frameTimer ??= NewFrameTimer();
            _frameTimer.Start();
            _positionTimer.Start();
        }
        else
        {
            _frameTimer?.Stop();
            _clock.Stop();
            _positionTimer.Stop();
        }
    }

    /// <summary>
    /// How often the card is worth redrawing, by what is actually moving.
    ///
    /// The window is per-pixel transparent, so every frame is a full copy of it
    /// to the desktop whether one pixel changed or all of them. Running that
    /// sixty times a second for a sun that turns at a fifth of a degree per
    /// frame cost nine per cent of a core; falling rain earns thirty, drifting
    /// cloud twenty, and a still sky ten.
    /// </summary>
    private double FrameInterval()
    {
        double interval = _rain.Active || _sky.InTransition ? 1.0 / 30
            : _sky.SceneAnimates ? 1.0 / 20
            : 1.0 / 10;
        // Half the frames on battery. A weather widget should not be a reason
        // to reach for the charger.
        return _onBattery ? interval * 2 : interval;
    }

    /// <summary>Told by the app when the machine changes power source.</summary>
    public void PowerChanged(bool onBattery) => _onBattery = onBattery;

    /// <summary>
    /// One clock for the whole card: the sky, and every glyph on it.
    ///
    /// A timer rather than CompositionTarget.Rendering. Subscribing to
    /// Rendering keeps WPF's render loop awake for every display frame whether
    /// the handler does anything or not, so throttling inside it saved almost
    /// nothing - the cost was the subscription itself.
    /// </summary>
    private DispatcherTimer NewFrameTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromSeconds(FrameInterval()),
        };
        timer.Tick += (_, _) => OnFrame(timer);
        return timer;
    }

    private void OnFrame(DispatcherTimer timer)
    {
        TimeSpan now = _clock.Elapsed;
        double dt = (now - _lastFrame).TotalSeconds;
        _lastFrame = now;
        if (dt <= 0) return;

        _sky.Tick(Math.Min(dt, 0.25));
        _rain.Tick(Math.Min(dt, 0.25));
        foreach (WeatherGlyph glyph in _animated) glyph.Advance(dt);

        var wanted = TimeSpan.FromSeconds(FrameInterval());
        if (Math.Abs((timer.Interval - wanted).TotalSeconds) > 0.005) timer.Interval = wanted;
    }

    // -- where the card sits ----------------------------------------------

    /// <summary>
    /// A window the system has not placed yet reports the origin. Storing that
    /// and restoring it later moves the card into the corner, so (0, 0) is
    /// treated as "not placed" - at the cost of not remembering a card left in
    /// the very corner, which is the better trade.
    /// </summary>
    private static bool Placed(double x, double y) => Math.Abs(x) > 1 || Math.Abs(y) > 1;

    /// <summary>
    /// Whether a saved position still lands on a screen that is plugged in.
    /// Unplug the monitor the card was on and the remembered coordinates put
    /// it somewhere with no desktop under it and no way to drag it back.
    /// </summary>
    private static bool OnAScreen(double left, double top, double width, double height)
    {
        var card = new Rect(left, top, Math.Max(1, width), Math.Max(1, height));
        foreach (System.Windows.Forms.Screen screen in System.Windows.Forms.Screen.AllScreens)
        {
            System.Drawing.Rectangle area = screen.WorkingArea;
            var bounds = new Rect(area.X, area.Y, area.Width, area.Height);
            bounds.Intersect(card);
            // A sliver hanging off an edge is fine; a card entirely elsewhere
            // is not. Ask for a quarter of it to be reachable.
            if (bounds.Width * bounds.Height >= card.Width * card.Height * 0.25) return true;
        }
        return false;
    }

    private void RestorePosition()
    {
        double width = _tokens.Card.Width + _tokens.Card.ShadowMargin * 2;
        double height = _tokens.Card.Height + _tokens.Card.ShadowMargin * 2;

        if (_config.Position is { Length: 2 } saved && Placed(saved[0], saved[1]))
        {
            if (OnAScreen(saved[0], saved[1], width, height))
            {
                Left = saved[0];
                Top = saved[1];
                return;
            }
            Services.Log.Warn(
                $"saved position {saved[0]:0},{saved[1]:0} is off every screen, starting fresh");
        }

        // No remembered position: sit near the bottom right of the work area,
        // which is where a desktop widget belongs and where the tray is.
        Rect work = SystemParameters.WorkArea;
        Left = work.Right - width - 24;
        Top = work.Bottom - height - 24;
    }

    public void RememberPosition()
    {
        // Not while the dashboard is out: the card is parked in the middle of
        // the screen on its way to somewhere it did not choose, and closing it
        // puts it back where the user actually left it.
        if (_statsOpen) return;
        if (!Placed(Left, Top) || double.IsNaN(Left) || double.IsNaN(Top)) return;
        if (_config.Position is { Length: 2 } saved &&
            Math.Abs(saved[0] - Left) < 0.5 && Math.Abs(saved[1] - Top) < 0.5) return;
        _config.Position = [Left, Top];
        _config.Save();
    }

    /// <summary>Closing the card only hides it; only Quit from the tray exits.</summary>
    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_reallyClosing) return;
        e.Cancel = true;
        RememberPosition();
        Hide();
    }

    /// <summary>
    /// Run the launch animation out and drop any in-flight expand, so a
    /// rendered preview shows the settled card rather than a frame of it
    /// halfway through rising. Only the preview renderer needs this.
    /// </summary>
    public void SettleForPreview(bool expanded)
    {
        for (int frame = 0; frame < 40; frame++)
        {
            _sky.Tick(0.05);
            // Let the glass wet itself, or a rain preview shows a dry card.
            _rain.Tick(0.05);
        }
        _glyph.Advance(0.6);
        if (expanded)
        {
            _weekHost.BeginAnimation(HeightProperty, null);
            _weekHost.Height = double.NaN;
        }
        if (_statsOpen && _statsHost is not null)
        {
            _statsHost.BeginAnimation(WidthProperty, null);
            _statsHost.Width = _tokens.Card.Width;
        }
        UpdateLayout();
    }

    public void CloseForReal()
    {
        if (_statsOpen)
        {
            _app.Monitor.Updated -= OnSample;
            _app.Monitor.Detach();
            _statsOpen = false;
        }
        _reallyClosing = true;
        Close();
    }
}
