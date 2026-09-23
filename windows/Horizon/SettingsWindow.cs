using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Horizon.Controls;
using Horizon.Design;
using Horizon.Services;

namespace Horizon;

/// <summary>
/// Where the card lives, how big it is and what it is wearing.
///
/// Built from the same tokens and the same drawn controls as the card, in a
/// frameless rounded window with no title bar: a settings dialog wearing the
/// system chrome next to a card made of gradients and pills looks like a
/// different application. Everything writes straight through to config.json and
/// takes effect at once, so there is nothing to press.
/// </summary>
public sealed class SettingsWindow : Window
{
    /// <summary>
    /// Where the sponsor button goes. The account has to be enrolled in GitHub
    /// Sponsors for this to resolve to anything; until then it lands on a page
    /// saying so, which is a better failure than a dead link inside the app.
    /// </summary>
    private const string SponsorUrl =
        "https://github.com/sponsors/bartoszmilewski-engineeringsupport";

    private const string ProjectUrl =
        "https://github.com/bartoszmilewski-engineeringsupport/horizon";

    private static readonly (string Label, double Scale)[] Sizes =
    [
        ("S", 0.85), ("M", 1.0), ("L", 1.2), ("XL", 1.45),
    ];

    private readonly App _app;
    private readonly Config _config;
    private readonly Tokens _tokens;
    private readonly double _scale;
    private readonly DispatcherTimer _searchDebounce;

    private PaletteTokens _palette;
    private readonly Border _card;
    private readonly StackPanel _left, _right;
    private readonly TextBox _searchBox;
    private readonly Border _searchField;
    private readonly StackPanel _results, _saved;
    private readonly List<TextBlock> _headings = [];
    private readonly List<TextBlock> _labels = [];
    private readonly List<TextBlock> _notes = [];
    private readonly List<Switch> _switches = [];
    private readonly List<Segment> _segments = [];
    private readonly List<Dial> _dials = [];
    private Swatches? _swatches;
    private Switch? _systemLocation;
    private TextBlock? _closeGlyph;
    private Border? _closeButton;
    private ScrollViewer? _scroller;
    private readonly List<Border> _links = [];
    private CancellationTokenSource? _search;
    private bool _loading = true;

    public SettingsWindow(App app)
    {
        _app = app;
        _config = app.Config;
        _tokens = app.Tokens;
        _scale = _config.Scale;
        _palette = _tokens.Theme(app.EffectiveTheme());

        Title = "Horizon settings";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = Math.Round(640 * _scale) + _tokens.Card.ShadowMargin * 2;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;

        _searchBox = new TextBox
        {
            FontFamily = Chrome.Face,
            FontSize = Math.Round(12 * _scale),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        _searchField = new Border
        {
            CornerRadius = new CornerRadius(Math.Round(10 * _scale)),
            Padding = new Thickness(Math.Round(10 * _scale), Math.Round(7 * _scale),
                Math.Round(10 * _scale), Math.Round(7 * _scale)),
            Child = _searchBox,
        };
        _results = new StackPanel { Visibility = Visibility.Collapsed };
        _saved = new StackPanel();
        _left = new StackPanel();
        _right = new StackPanel();

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _searchDebounce.Tick += (_, _) =>
        {
            _searchDebounce.Stop();
            _ = SearchAsync(_searchBox.Text);
        };

        _card = BuildCard();
        Content = _card;

        MouseLeftButtonDown += (_, _) =>
        {
            try
            {
                DragMove();
            }
            catch (InvalidOperationException)
            {
                // The button was already up.
            }
            RememberPosition();
        };
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape) Close();
        };

        ApplyPalette();
        RestorePosition();
        _loading = false;
    }

    // -- frame -------------------------------------------------------------

    private Border BuildCard()
    {
        double pad = Math.Round(_tokens.Layout.Padding * _scale);
        var page = new StackPanel { Margin = new Thickness(pad, pad, pad, pad) };
        page.Children.Add(BuildTitleBar());

        BuildBody();

        // Two columns, so the window fits a screen rather than asking to be
        // scrolled. One column of eighteen rows is taller than a laptop.
        double gap = Math.Round(22 * _scale);
        var columns = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = new GridLength(gap) },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
            },
        };
        columns.Children.Add(_left);
        Grid.SetColumn(_right, 2);
        columns.Children.Add(_right);

        // A scroller is still in the way of a very short screen, but with the
        // two columns it should never have anything to do.
        _scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = Math.Max(320, SystemParameters.WorkArea.Height - 90),
            Content = columns,
        };
        page.Children.Add(_scroller);

        return new Border
        {
            CornerRadius = new CornerRadius(_tokens.Card.Radius),
            Margin = new Thickness(_tokens.Card.ShadowMargin),
            Child = page,
        };
    }

    private Grid BuildTitleBar()
    {
        var bar = new Grid
        {
            Margin = new Thickness(0, 0, 0, 4),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                new ColumnDefinition { Width = GridLength.Auto },
            },
        };

        var title = new TextBlock
        {
            Text = "Settings",
            FontFamily = Chrome.Face,
            FontSize = Math.Round(16 * _scale),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _labels.Add(title);
        bar.Children.Add(title);

        _closeGlyph = new TextBlock
        {
            Text = "✕",
            FontFamily = Chrome.Face,
            FontSize = Math.Round(11 * _scale),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _closeButton = new Border
        {
            Width = Math.Round(24 * _scale),
            Height = Math.Round(24 * _scale),
            CornerRadius = new CornerRadius(999),
            Cursor = Cursors.Hand,
            Child = _closeGlyph,
        };
        _closeButton.MouseLeftButtonDown += (_, args) => args.Handled = true;
        _closeButton.MouseLeftButtonUp += (_, args) =>
        {
            args.Handled = true;
            Close();
        };
        Grid.SetColumn(_closeButton, 1);
        bar.Children.Add(_closeButton);
        return bar;
    }

    // -- the settings ------------------------------------------------------

    private void BuildBody()
    {
        TextBlock places = Heading("Places");
        places.Margin = new Thickness(0, 0, 0, 8);
        _left.Children.Add(places);
        _left.Children.Add(Note("Search to add a place. Saved places are in the tray menu too."));

        _searchField.Margin = new Thickness(0, 8, 0, 0);
        _searchBox.TextChanged += (_, _) =>
        {
            if (_loading) return;
            _searchDebounce.Stop();
            _searchDebounce.Start();
        };
        _left.Children.Add(_searchField);
        _left.Children.Add(_results);
        _saved.Margin = new Thickness(0, 6, 0, 0);
        _left.Children.Add(_saved);

        _systemLocation = Toggle(_config.UseSystemLocation, on =>
        {
            if (on)
            {
                _ = UseSystemLocationAsync();
            }
            else
            {
                _config.UseSystemLocation = false;
                _config.Save();
            }
        });
        _left.Children.Add(Chrome.Row(Label("Use the location service"), _systemLocation));

        TextBlock appearance = Heading("Appearance");
        appearance.Margin = new Thickness(0, 0, 0, 8);
        _right.Children.Add(appearance);

        _right.Children.Add(Chrome.Row(Label("Theme"), Choice(
            ["System", "Light", "Dark"],
            Array.IndexOf(new[] { "system", "light", "dark" }, _config.Theme),
            index =>
            {
                _config.Theme = new[] { "system", "light", "dark" }[index];
                _config.Save();
                _app.ApplyAppearance();
                ApplyPalette();
            })));

        _swatches = new Swatches(_config.Accent, _palette, _scale);
        _swatches.Picked += value =>
        {
            if (_loading) return;
            _config.Accent = value;
            _config.Save();
            SystemTheme.Use(value);
            _app.ApplyAppearance();
            ApplyPalette();
        };
        _right.Children.Add(Chrome.Row(Label("Accent"), _swatches));

        _right.Children.Add(Chrome.Row(Label("Card size"), Choice(
            Sizes.Select(size => size.Label).ToArray(),
            Math.Max(0, Array.FindIndex(Sizes, size => Math.Abs(size.Scale - _config.Scale) < 0.01)),
            index =>
            {
                _config.Scale = Sizes[index].Scale;
                _config.Save();
                _app.RebuildCard();
            })));

        _right.Children.Add(Chrome.Row(Label("Units"), Choice(
            ["°C", "°F"],
            _config.Units == "F" ? 1 : 0,
            index =>
            {
                _config.Units = index == 1 ? "F" : "C";
                _config.Save();
                _app.RebuildCard();
                _app.PublishToTray();
            })));

        _right.Children.Add(Chrome.Row(Label("Opacity"), Knob(
            _tokens.Appearance.OpacityMin, 1.0, _config.Opacity, value =>
            {
                _config.Opacity = value;
                _config.Save();
                _app.ApplyAppearance();
            })));

        // Blur and milkiness are the same material seen from two angles, so one
        // control drives both.
        _right.Children.Add(Chrome.Row(Label("Glass"), Knob(
            0.0, 1.0, _config.Glass, value =>
            {
                _config.Glass = value;
                _config.Blur = Math.Round(value * _tokens.Glass.BlurSigma);
                _config.Save();
                _app.ApplyAppearance();
            })));

        _left.Children.Add(Heading("Behaviour"));
        _left.Children.Add(Chrome.Row(Label("Keep on the desktop"),
            Toggle(_config.AlwaysOnDesktop, SetPinned)));
        _left.Children.Add(Chrome.Row(Label("Start with Windows"),
            Toggle(Config.AutostartEnabled, on => _app.ApplyAutostart(on))));
        _left.Children.Add(Chrome.Row(Label("Show in the Start menu"),
            Shortcut(Shortcuts.Where.StartMenu)));
        _left.Children.Add(Chrome.Row(Label("Shortcut on the Desktop"),
            Shortcut(Shortcuts.Where.Desktop)));

        _right.Children.Add(Heading("System"));
        _right.Children.Add(Chrome.Row(Label("Load on the tray icon"),
            Toggle(_config.TrayMeters.Count > 0, SetLoadStrip)));

        Switch sensors = Toggle(_config.Sensors, _ => { });
        sensors.Toggled += wanted =>
        {
            if (_loading) return;
            if (!_app.SetSensors(wanted)) sensors.SetOn(!wanted, notify: false);
        };
        _right.Children.Add(Chrome.Row(Label("Temperatures and fans"), sensors));
        _right.Children.Add(Note(
            "Needs administrator rights and a kernel driver. Horizon restarts elevated, " +
            "and autostart becomes a logon task so Windows does not ask every morning."));

        _right.Children.Add(Heading("About"));

        var identity = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        TextBlock name = Label("Horizon " + Version());
        name.FontWeight = FontWeights.SemiBold;
        identity.Children.Add(name);
        identity.Children.Add(Note(
            $"Build {Build()}  ·  {Author()}" + Environment.NewLine +
            "Free, and staying that way."));
        _right.Children.Add(identity);

        foreach ((string caption, string url) in new[]
                 {
                     ("Sponsor on GitHub", SponsorUrl),
                     ("Project on GitHub", ProjectUrl),
                 })
        {
            string target = url;
            Border row = Chrome.LinkRow(caption, _palette, _scale, () => Open(target));
            _links.Add(row);
            _right.Children.Add(row);
        }

        Border folder = Chrome.LinkRow("Settings folder", _palette, _scale,
            () => Open(Config.FolderPath));
        _links.Add(folder);
        _right.Children.Add(folder);

        _right.Children.Add(Note(
            "Weather from Open-Meteo. Aurora from NOAA SWPC. Hardware sensors " +
            "via LibreHardwareMonitor. Design after a widget by Raul Dronca."));

        // -- support, at the foot of the left column where it is findable and
        //    out of the way. One row, no nagging: the app is free either way.

    }

    // -- small builders ----------------------------------------------------

    private TextBlock Heading(string text)
    {
        TextBlock block = Chrome.Heading(text, _palette, _scale);
        _headings.Add(block);
        return block;
    }

    private TextBlock Label(string text)
    {
        TextBlock block = Chrome.Label(text, _palette, _scale);
        _labels.Add(block);
        return block;
    }

    private TextBlock Note(string text)
    {
        TextBlock block = Chrome.Note(text, _palette, _scale);
        _notes.Add(block);
        return block;
    }

    private Switch Toggle(bool on, Action<bool> onChange)
    {
        var toggle = new Switch(_tokens, _palette, _scale, on);
        toggle.Toggled += value =>
        {
            if (_loading) return;
            onChange(value);
        };
        _switches.Add(toggle);
        return toggle;
    }

    private Segment Choice(IReadOnlyList<string> options, int selected, Action<int> onPick)
    {
        var segment = new Segment(options, selected, _palette, _scale);
        segment.Picked += index =>
        {
            if (_loading) return;
            onPick(index);
        };
        _segments.Add(segment);
        return segment;
    }

    private Dial Knob(double minimum, double maximum, double value, Action<double> onChange)
    {
        var dial = new Dial(_tokens, _palette, _scale, minimum, maximum, value);
        dial.Changed += next =>
        {
            if (_loading) return;
            onChange(next);
        };
        _dials.Add(dial);
        return dial;
    }

    /// <summary>The .lnk on disk is the state, so the toggle reads it rather than a setting.</summary>
    private Switch Shortcut(Shortcuts.Where where)
    {
        Switch toggle = Toggle(Shortcuts.Exists(where), _ => { });
        toggle.Toggled += wanted =>
        {
            if (_loading) return;
            if (Shortcuts.Set(where, wanted)) return;

            toggle.SetOn(!wanted, notify: false);
            MessageBox.Show(this,
                "Could not write the shortcut to" + Environment.NewLine + Shortcuts.PathFor(where),
                "Horizon", MessageBoxButton.OK, MessageBoxImage.Information);
        };
        return toggle;
    }

    private static string Version() =>
        Assembly.GetEntryAssembly()?.GetName().Version is { } version
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : "0.1.0";

    /// <summary>
    /// The date stamped in at compile time, from SourceRevisionId. Everything
    /// after the plus in the informational version is that stamp.
    /// </summary>
    private static string Build()
    {
        string? informational = Assembly.GetEntryAssembly()
            ?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion;
        int plus = informational?.IndexOf('+') ?? -1;
        return plus >= 0 && plus + 1 < informational!.Length
            ? informational[(plus + 1)..]
            : "unknown";
    }

    private static string Author() =>
        Assembly.GetEntryAssembly()
            ?.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company
        ?? "Bartosz Milewski";

    /// <summary>
    /// Hand the link to the shell. The app never opens a payment page itself,
    /// and never sees anything that happens on the other side of it.
    /// </summary>
    private void Open(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception error)
        {
            MessageBox.Show(this, error.Message, "Horizon",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void SetPinned(bool pinned)
    {
        _config.AlwaysOnDesktop = pinned;
        _config.Save();
        _app.SetCardPinned(pinned);
    }

    private void SetLoadStrip(bool wanted)
    {
        _config.TrayMeters.Clear();
        if (wanted) _config.TrayMeters.Add("cpu");
        _config.Save();
        _app.ApplyTrayMeters();
    }

    // -- places ------------------------------------------------------------

    /// <summary>One place, as a row that can be picked or dropped.</summary>
    private Border PlaceRow(SavedPlace place, bool active, bool removable)
    {
        var label = new TextBlock
        {
            Text = place.Label,
            FontFamily = Chrome.Face,
            FontSize = Math.Round(12 * _scale),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Palette.Brush(active ? _palette.Ink : _palette.Muted),
            FontWeight = active ? FontWeights.Medium : FontWeights.Normal,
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

        if (removable)
        {
            var remove = new TextBlock
            {
                Text = "✕",
                FontFamily = Chrome.Face,
                FontSize = Math.Round(10 * _scale),
                Foreground = Palette.Brush(_palette.Faint),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Padding = new Thickness(6, 2, 2, 2),
            };
            remove.MouseLeftButtonDown += (_, args) => args.Handled = true;
            remove.MouseLeftButtonUp += (_, args) =>
            {
                args.Handled = true;
                Forget(place);
            };
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
        }

        var host = new Border
        {
            CornerRadius = new CornerRadius(Math.Round(9 * _scale)),
            Padding = new Thickness(Math.Round(10 * _scale), Math.Round(6 * _scale),
                Math.Round(8 * _scale), Math.Round(6 * _scale)),
            Margin = new Thickness(0, 0, 0, 3),
            Background = active ? Palette.Brush(_palette.Track) : Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = row,
        };
        host.MouseLeftButtonDown += (_, args) => args.Handled = true;
        return host;
    }

    private void RefreshPlaces()
    {
        bool wasLoading = _loading;
        _loading = true;

        _saved.Children.Clear();
        SavedPlace? active = _config.ActivePlace;
        foreach (SavedPlace entry in _config.Places)
        {
            SavedPlace place = entry;
            bool isActive = active is not null && place.SameAs(active.Latitude, active.Longitude);
            Border row = PlaceRow(place, isActive, _config.Places.Count > 1);
            if (!isActive)
            {
                row.MouseLeftButtonUp += (_, args) =>
                {
                    args.Handled = true;
                    Pick(place);
                };
            }
            _saved.Children.Add(row);
        }

        _loading = wasLoading;
    }

    private void Pick(SavedPlace place)
    {
        _systemLocation?.SetOn(false, notify: false);
        _config.UseSystemLocation = false;
        _app.ShowPlace(place);
        RefreshPlaces();
    }

    /// <summary>
    /// The last place cannot be dropped: the card has to be pointed somewhere,
    /// and an empty list would leave it showing nothing at all.
    /// </summary>
    private void Forget(SavedPlace place)
    {
        if (_config.Places.Count <= 1) return;
        bool wasActive = place.SameAs(_config.Latitude ?? double.NaN,
            _config.Longitude ?? double.NaN);
        _config.Forget(place);
        RefreshPlaces();
        _app.PublishPlaces();
        if (wasActive) _ = _app.RefreshAsync();
    }

    private async Task SearchAsync(string query)
    {
        query = query.Trim();
        if (query.Length < 2)
        {
            _results.Visibility = Visibility.Collapsed;
            return;
        }

        _search?.Cancel();
        _search = new CancellationTokenSource();
        try
        {
            IReadOnlyList<Place> places =
                await WeatherService.SearchPlacesAsync(query, 6, _search.Token);

            _results.Children.Clear();
            foreach (Place hit in places)
            {
                var place = new SavedPlace
                {
                    Name = hit.Name,
                    Detail = hit.Detail,
                    Latitude = hit.Latitude,
                    Longitude = hit.Longitude,
                };
                Border row = PlaceRow(place, active: false, removable: false);
                row.MouseLeftButtonUp += (_, args) =>
                {
                    args.Handled = true;
                    Add(place);
                };
                _results.Children.Add(row);
            }
            _results.Margin = new Thickness(0, 6, 0, 0);
            _results.Visibility = places.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _results.Visibility = Visibility.Collapsed;
        }
    }

    private void Add(SavedPlace place)
    {
        _config.Remember(place);
        _config.UseSystemLocation = false;
        _config.Save();

        _systemLocation?.SetOn(false, notify: false);
        _results.Visibility = Visibility.Collapsed;
        _searchBox.Text = string.Empty;
        RefreshPlaces();
        _app.PublishPlaces();
        _ = _app.RefreshAsync();
    }

    private async Task UseSystemLocationAsync()
    {
        try
        {
            (double latitude, double longitude) = await LocationService.LocateAsync();
            string name = await LocationService.ReverseGeocodeAsync(latitude, longitude);

            _config.Remember(new SavedPlace
            {
                Name = name,
                Latitude = latitude,
                Longitude = longitude,
            });
            _config.UseSystemLocation = true;
            _config.Save();

            RefreshPlaces();
            _app.PublishPlaces();
            _ = _app.RefreshAsync();
        }
        catch (Exception error)
        {
            _systemLocation?.SetOn(false, notify: false);
            MessageBox.Show(this, error.Message, "Horizon",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    // -- appearance --------------------------------------------------------

    private void ApplyPalette()
    {
        _palette = _tokens.Theme(_app.EffectiveTheme());

        _card.Background = Palette.Brush(_palette.CardBackground);
        _card.Effect = new DropShadowEffect
        {
            BlurRadius = _tokens.Card.ShadowBlur,
            ShadowDepth = _tokens.Card.ShadowOffsetY,
            Direction = 270,
            Color = _palette.Shadow,
            Opacity = _palette.Shadow.A / 255.0,
        };

        foreach (TextBlock heading in _headings) heading.Foreground = Palette.Brush(_palette.Faint);
        foreach (TextBlock label in _labels) label.Foreground = Palette.Brush(_palette.Ink);
        foreach (TextBlock note in _notes) note.Foreground = Palette.Brush(_palette.Muted);
        foreach (Switch toggle in _switches) toggle.Repaint(_palette);
        foreach (Segment segment in _segments) segment.Repaint(_palette);
        foreach (Dial dial in _dials) dial.Repaint(_palette);
        _swatches?.Repaint(_palette);

        _searchField.Background = Palette.Brush(_palette.Track);
        _searchBox.Foreground = Palette.Brush(_palette.Ink);
        _searchBox.CaretBrush = Palette.Brush(_palette.Ink);
        if (_closeButton is not null) _closeButton.Background = Palette.Brush(_palette.Track);
        if (_closeGlyph is not null) _closeGlyph.Foreground = Palette.Brush(_palette.Muted);
        foreach (Border link in _links) link.Background = Palette.Brush(_palette.Track);
        if (_scroller is not null)
        {
            _scroller.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] =
                Chrome.ScrollBarStyle(_palette);
        }

        RefreshPlaces();
    }

    // -- position ----------------------------------------------------------

    private void RestorePosition()
    {
        if (_config.SettingsPosition is not { Length: 2 } saved) return;
        if (Math.Abs(saved[0]) < 1 && Math.Abs(saved[1]) < 1) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = saved[0];
        Top = saved[1];
    }

    private void RememberPosition()
    {
        if (double.IsNaN(Left) || double.IsNaN(Top)) return;
        if (Math.Abs(Left) < 1 && Math.Abs(Top) < 1) return;
        _config.SettingsPosition = [Left, Top];
        _config.Save();
    }
}
