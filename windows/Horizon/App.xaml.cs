using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Threading;
using Horizon.Design;
using Horizon.Services;
using Horizon.Tools;
using Horizon.Tray;
using Microsoft.Win32;

namespace Horizon;

/// <summary>
/// Horizon - a weather card for the Windows desktop.
///
/// The tray icon owns the lifetime of the app: left click shows or hides the
/// card, right click opens the menu, and the card itself is a frameless
/// transparent window the user drags where they want it.
/// </summary>
public partial class App : Application
{
    private const int RefreshMinutes = 15;

    private Mutex? _single;
    private TrayIcon? _tray;
    private MainWindow? _card;
    private SettingsWindow? _settings;
    private DispatcherTimer? _refreshTimer;
    private CancellationTokenSource? _inFlight;
    private string? _previewDirectory;
    private bool _dumpStats;
    private bool _openSettings;
    private bool _openStats;
    private bool _loadStrip;
    private string? _sensorSwitch;
    private DispatcherTimer? _retryTimer;
    private int _failures;
    private bool _onBattery;
    private bool _firstRun;

    public Config Config { get; private set; } = new();
    public Tokens Tokens { get; private set; } = null!;
    public Forecast? Forecast { get; private set; }
    public Aurora? Aurora { get; private set; }
    public StatsMonitor Monitor { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Config = Services.Config.Load();
        SystemTheme.Use(Config.Accent);
        bool startHidden = ReadArguments(e.Args);
        Log.Session(Version(), Services.Config.LoadNote);
        _firstRun = Services.Config.LoadNote.StartsWith("no file", StringComparison.Ordinal);

        // The one-shot switches run before the single-instance guard on
        // purpose: printing a sample or rendering previews while the card is
        // already up is exactly when you want them, and being silently shut
        // down instead looks like the switch did nothing.
        if (_dumpStats)
        {
            Console.WriteLine($"config       {Services.Config.LoadNote}");
            Console.WriteLine($"place        {Config.City} " +
                              $"({Config.Latitude?.ToString() ?? "-"}, " +
                              $"{Config.Longitude?.ToString() ?? "-"})");
            Console.WriteLine($"saved places {Config.Places.Count}");
            Console.WriteLine($"sensors      {(Config.Sensors ? "wanted" : "off in settings")}, " +
                              $"running {(Elevation.IsElevated ? "elevated" : "unelevated")}");
            Console.WriteLine();
            DumpStats(Config.Sensors);
            Shutdown(0);
            return;
        }

        Tokens = Design.Tokens.Load(Config.Scale);

        if (_previewDirectory is not null)
        {
            PreviewRenderer.WriteAll(this, _previewDirectory);
            Shutdown(0);
            return;
        }

        // One card, one tray icon: a second copy would fight the first over the
        // position file and leave two icons behind.
        _single = new Mutex(initiallyOwned: true, "Horizon.SingleInstance", out bool first);
        if (!first)
        {
            // Wait rather than give up at once: relaunching elevated means the
            // old instance is on its way out, and the handover would otherwise
            // be a race the new process usually loses.
            try
            {
                first = _single.WaitOne(TimeSpan.FromSeconds(4));
            }
            catch (AbandonedMutexException)
            {
                first = true;
            }
            if (!first)
            {
                Shutdown();
                return;
            }
        }

        _tray = new TrayIcon();
        _tray.ToggleRequested += ToggleCard;
        _tray.WeekRequested += ShowWeek;
        _tray.RefreshRequested += () => _ = RefreshAsync();
        _tray.SettingsRequested += OpenSettings;
        _tray.QuitRequested += QuitApp;
        _tray.PlaceChosen += ShowPlace;
        _tray.StatsRequested += ShowStats;

        if (_sensorSwitch is not null) ApplySensorSwitch();

        // The sampler is built before the config is read, so it starts with
        // the sensors off and is told what the user actually asked for here.
        Monitor.UseSensors(Config.Sensors);

        _card = new MainWindow(this);
        if (!startHidden) _card.Show();
        _tray.SetCardVisible(!startHidden);

        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // A card that shows yesterday's weather because the lid was shut is
        // worse than one that says it cannot reach the service. Three things
        // mean the reading is probably stale: waking up, unlocking, and the
        // network coming back.
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        _onBattery = OnBattery();
        Monitor.Updated += _ => PublishToTray();
        ApplyTrayMeters();

        PublishPlaces();
        if (_openSettings) OpenSettings();
        if (_openStats) ShowStats();

        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(RefreshMinutes) };
        _refreshTimer.Tick += (_, _) => _ = RefreshAsync();
        _refreshTimer.Start();

        if (_firstRun) _ = FirstRunAsync();
        else _ = RefreshAsync();
    }

    /// <summary>
    /// A first start has no place to show. Ask Windows where it is rather than
    /// opening on a city the user has never been to - the consent prompt is
    /// the system's own, and a refusal just falls through to the default.
    /// </summary>
    private async Task FirstRunAsync()
    {
        try
        {
            Log.Write("first run, asking the system where we are");
            (double latitude, double longitude) = await LocationService.LocateAsync();
            string name = await LocationService.ReverseGeocodeAsync(latitude, longitude);

            Config.Remember(new SavedPlace
            {
                Name = name,
                Latitude = latitude,
                Longitude = longitude,
            });
            Config.UseSystemLocation = true;
            Config.Save();
            PublishPlaces();
            Log.Write($"first run located {name}");
        }
        catch (Exception error)
        {
            Log.Warn($"first run could not locate: {error.Message}; using {Config.City}");
        }

        await RefreshAsync();
    }

    /// <summary>--tray starts in the tray with no card; --city is a one-off that sticks.</summary>
    private bool ReadArguments(IReadOnlyList<string> args)
    {
        bool startHidden = false;
        for (int index = 0; index < args.Count; index++)
        {
            string argument = args[index];
            if (argument is "--tray" or "-t")
            {
                startHidden = true;
            }
            else if (argument is "--settings" or "-s")
            {
                _openSettings = true;
            }
            else if (argument == "--show-stats")
            {
                _openStats = true;
            }
            else if (argument == "--stats")
            {
                _dumpStats = true;
            }
            else if (argument is "--sensors-on" or "--sensors-off")
            {
                _sensorSwitch = argument;
            }
            else if (argument == "--render-previews" && index + 1 < args.Count)
            {
                _previewDirectory = args[++index];
            }
            else if ((argument is "--city" or "-c") && index + 1 < args.Count)
            {
                Config.City = args[++index];
                Config.Latitude = Config.Longitude = null;
                Config.UseSystemLocation = false;
                Config.Save();
            }
        }
        return startHidden;
    }

    /// <summary>
    /// Print one sample and leave. A diagnostic, not a feature: reading
    /// temperatures depends on a kernel driver and on rights the app may not
    /// have, and there is no way to know what a given machine will answer
    /// without asking it.
    /// </summary>
    private static void DumpStats(bool sensors)
    {
        using var stats = new SystemStats(sensors);
        stats.Sample();                     // prime the deltas
        Thread.Sleep(1000);
        SystemSample sample = stats.Sample();

        var lines = new List<string>
        {
            $"cpu          {sample.CpuName}",
            $"  load       {Show(sample.CpuLoad, "%")}   cores: {sample.Cores.Count}",
            $"  temp       {Show(sample.CpuTemperature, " C")}",
            $"  power      {Show(sample.CpuPower, " W")}",
            $"gpu          {sample.GpuName}",
            $"  load       {Show(sample.GpuLoad, "%")}",
            $"  temp       {Show(sample.GpuTemperature, " C")}",
            $"memory       {sample.MemoryUsedBytes / 1024 / 1024 / 1024.0:0.0} of " +
            $"{sample.MemoryTotalBytes / 1024 / 1024 / 1024.0:0.0} GB ({sample.MemoryPercent:0}%)",
            $"network      down {Show(sample.NetworkDownBytesPerSecond, " B/s")}  " +
            $"up {Show(sample.NetworkUpBytesPerSecond, " B/s")}",
            $"storage      load {Show(sample.StorageLoad, "%")}  temp {Show(sample.StorageTemperature, " C")}",
            $"fans         {(sample.Fans.Count == 0 ? "none" : string.Join(", ", sample.Fans.Select(fan => $"{fan.Name} {fan.Rpm:0} rpm")))}",
            $"uptime       {sample.Uptime.Days}d {sample.Uptime.Hours:00}:{sample.Uptime.Minutes:00}",
            $"battery      {(sample.BatteryPercent is int percent ? percent + "%" : "none")}" +
            $"  {(sample.OnMains ? "on mains" : "on battery")}",
            $"sensors      {(sample.SensorsAvailable ? "available" : "NOT available - needs the driver and admin rights")}",
        };
        foreach (DriveUsage drive in sample.Drives)
            lines.Add($"drive {drive.Name,-4}   {drive.UsedBytes / 1024 / 1024 / 1024.0:0} of " +
                      $"{drive.TotalBytes / 1024 / 1024 / 1024.0:0} GB ({drive.Percent:0}%)");

        lines.Add(string.Empty);
        lines.Add("cost of one update, by device:");
        foreach ((string name, string kind, double ms) in stats.Profile())
            lines.Add($"  {ms,7:0.0} ms  {kind,-10}  {name}");

        Console.WriteLine(string.Join(Environment.NewLine, lines));

        static string Show(double? value, string unit) =>
            value is double number ? $"{number:0.0}{unit}" : "-";
    }

    public static string Version() =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version is { } version
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : "0.1.0";

    // -- appearance --------------------------------------------------------

    /// <summary>light or dark - "system" asks the shell which one it is wearing.</summary>
    public string EffectiveTheme()
    {
        if (Config.Theme is "light" or "dark") return Config.Theme;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0
                ? "dark" : "light";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return "light";
        }
    }

    /// <summary>Whether the machine is running on its battery right now.</summary>
    public static bool OnBattery() =>
        System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus ==
        System.Windows.Forms.PowerLineStatus.Offline;

    public bool RunningOnBattery => _onBattery;

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Log.Write("resumed from sleep, refreshing");
            _ = RefreshAsync();
        }
        else if (e.Mode == PowerModes.StatusChange)
        {
            bool battery = OnBattery();
            if (battery == _onBattery) return;
            _onBattery = battery;
            Log.Write(battery ? "on battery, easing off" : "on mains");
            _card?.PowerChanged(battery);
            Monitor.SetBatterySaving(battery);
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
        {
            Log.Write("session unlocked, refreshing");
            _ = RefreshAsync();
        }
    }

    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (!e.IsAvailable) return;
        Log.Write("network came back, refreshing");
        // On the dispatcher: this arrives on a pool thread.
        Dispatcher.InvokeAsync(() => _ = RefreshAsync());
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color)
        {
            // The accent may have moved with the theme, and everything the app
            // highlights with follows it unless the user picked a colour of
            // their own - which Forget() leaves alone.
            SystemTheme.Forget();
            ApplyAppearance();
        }
    }

    public void ApplyAppearance()
    {
        _card?.ApplyAppearance();
        PublishToTray();
    }

    /// <summary>Rebuild the card after a change that alters its geometry, such as the size.</summary>
    public void RebuildCard()
    {
        Tokens = Design.Tokens.Load(Config.Scale);
        bool wasVisible = _card?.IsVisible ?? true;
        _card?.CloseForReal();
        _card = new MainWindow(this);
        if (wasVisible) _card.Show();
        if (Forecast is not null) _card.Apply(Forecast);
        _card.ShowAurora(Aurora);
    }

    // -- data --------------------------------------------------------------

    public async Task RefreshAsync()
    {
        _inFlight?.Cancel();
        _inFlight = new CancellationTokenSource();
        CancellationToken token = _inFlight.Token;

        try
        {
            double latitude, longitude;
            string place;
            if (Config.Latitude is double savedLat && Config.Longitude is double savedLon)
            {
                (latitude, longitude, place) = (savedLat, savedLon, Config.City);
            }
            else
            {
                Place hit = await WeatherService.GeocodeAsync(Config.City, token);
                (latitude, longitude, place) = (hit.Latitude, hit.Longitude, hit.Name);
            }

            // A place that resolved is a place worth keeping: a card started
            // with --city, or a config written before the list existed, ends up
            // in the list rather than being the one place with no entry in it.
            Config.Remember(new SavedPlace
            {
                Name = place,
                Latitude = latitude,
                Longitude = longitude,
            });
            PublishPlaces();

            Forecast forecast = await WeatherService.FetchAsync(latitude, longitude, place, token);
            if (token.IsCancellationRequested) return;

            Forecast = forecast;
            _failures = 0;
            _retryTimer?.Stop();
            _card?.Apply(forecast);
            PublishToTray();

            // Aurora is a nice-to-have and must never fail a weather refresh.
            // It runs after the card already has its reading, and it gets its
            // own catch: sharing the one below would paint a good reading with
            // "Offline" because a space-weather feed changed shape.
            try
            {
                Aurora = await AuroraService.FetchAsync(latitude, longitude, token);
                _card?.ShowAurora(Aurora);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                Aurora = null;
                _card?.ShowAurora(null);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh.
        }
        catch (Exception error)
        {
            Log.Error("weather refresh failed", error);
            _failures++;
            _card?.ShowOffline(Explain(error), Forecast is not null);
            ScheduleRetry();
        }
    }

    /// <summary>
    /// What went wrong, in words the person looking at the card can use. The
    /// exception message is for the log; "System.Net.Http.HttpRequestException"
    /// in the date line of a weather card is not information, it is noise.
    /// </summary>
    private static string Explain(Exception error) => error switch
    {
        KeyNotFoundException => "No such place",
        HttpRequestException => "No connection",
        TaskCanceledException => "The service did not answer",
        _ => "Weather unavailable",
    };

    /// <summary>
    /// Back off, rather than waiting a full refresh cycle. A dropped
    /// connection usually comes back in seconds, and fifteen minutes of a
    /// stale card is the wrong answer to it.
    /// </summary>
    private void ScheduleRetry()
    {
        double seconds = Math.Min(300, 20 * Math.Pow(2, Math.Min(4, _failures - 1)));
        _retryTimer ??= new DispatcherTimer();
        _retryTimer.Stop();
        _retryTimer.Interval = TimeSpan.FromSeconds(seconds);
        _retryTimer.Tick -= OnRetry;
        _retryTimer.Tick += OnRetry;
        _retryTimer.Start();
        Log.Write($"retrying in {seconds:0} s (attempt {_failures})");
    }

    private void OnRetry(object? sender, EventArgs e)
    {
        _retryTimer?.Stop();
        _ = RefreshAsync();
    }

    public void PublishToTray()
    {
        if (_tray is null) return;

        SystemSample? sample = _loadStrip ? Monitor.Latest : null;
        double? load = sample?.CpuLoad;

        if (Forecast is null)
        {
            _tray.Publish(null, "Horizon", load);
            return;
        }

        string degrees = $"{WeatherService.ToDisplay(Forecast.CurrentC, Config.Units)}°";
        string label = Tokens.Condition(Forecast.CurrentCondition).Label;
        string tooltip = $"{Forecast.Place}  {degrees}  {label}";
        if (sample is not null)
            tooltip += $"  ·  CPU {sample.CpuLoad ?? 0:0}%  RAM {sample.MemoryPercent:0}%";
        _tray.Publish(degrees, tooltip, load);
    }

    // -- tray commands -----------------------------------------------------

    public void ToggleCard()
    {
        if (_card is null) return;
        if (_card.IsVisible)
        {
            _card.RememberPosition();
            _card.Hide();
        }
        else
        {
            _card.Show();
            _card.Activate();
        }
        _tray?.SetCardVisible(_card.IsVisible);
    }

    private void ShowWeek()
    {
        if (_card is null) return;
        if (!_card.IsVisible) _card.Show();
        _card.ShowWeek();
        _card.Activate();
        _tray?.SetCardVisible(true);
    }

    // -- system stats ------------------------------------------------------

    /// <summary>Slide the dashboard out beside the weather, and show the card if hidden.</summary>
    public void ShowStats()
    {
        if (_card is null) return;
        if (!_card.IsVisible) _card.Show();
        _card.SetStatsOpen(true);
        _card.Activate();
        _tray?.SetCardVisible(true);
    }

    /// <summary>
    /// One tray icon, not four. The temperature is the headline and the load
    /// strip along its foot is the glance; everything else is in the tooltip
    /// and, a click away, on the dashboard.
    /// </summary>
    public void ApplyTrayMeters()
    {
        bool wanted = Config.TrayMeters.Count > 0;
        if (wanted == _loadStrip) return;

        _loadStrip = wanted;
        if (wanted) Monitor.Attach(); else Monitor.Detach();
        PublishToTray();
    }

    public void ToggleStats()
    {
        if (_card is null) return;
        if (!_card.IsVisible) _card.Show();
        _card.ToggleStats();
    }

    /// <summary>
    /// Turning sensors on or off needs the rights to register or delete the
    /// logon task, so an unelevated instance hands over to an elevated one
    /// rather than failing quietly.
    /// </summary>
    /// <summary>
    /// Turn the thermal sensors on or off. Returns false if the change did not
    /// happen, and the switch in Settings puts itself back.
    /// </summary>
    public bool SetSensors(bool wanted)
    {
        if (!wanted)
        {
            // Switching off is not a privileged operation. It used to relaunch
            // elevated for this too, so refusing the prompt left the switch
            // stuck on and accepting it asked for administrator rights in
            // order to use less of the machine.
            Config.Sensors = false;
            Config.Save();
            Monitor.UseSensors(false);
            if (Elevation.IsElevated) ApplyAutostart(Config.AutostartEnabled);
            Log.Write("sensors off");
            return true;
        }

        if (Elevation.IsElevated)
        {
            Config.Sensors = true;
            Config.Save();
            Monitor.UseSensors(true);
            ApplyAutostart(Config.AutostartEnabled);
            Log.Write("sensors on, already elevated");
            return true;
        }

        Log.Write("sensors on: restarting elevated");
        if (!Elevation.Relaunch("--sensors-on"))
        {
            Log.Warn("elevation was refused or failed; sensors stay off");
            return false;
        }
        Shutdown();
        return true;
    }

    private void ApplySensorSwitch()
    {
        Config.Sensors = _sensorSwitch == "--sensors-on";
        Config.Save();
        Log.Write($"sensors {(Config.Sensors ? "on" : "off")} after restarting " +
                  $"{(Elevation.IsElevated ? "elevated" : "unelevated")}");
        ApplyAutostart(Config.AutostartEnabled);
    }

    /// <summary>
    /// Autostart has two shapes. Without sensors it is a Run value, which is
    /// what an ordinary app uses. With them the app has to come up elevated,
    /// and a Run value pointing at an elevated app prompts for UAC at every
    /// sign-in, so it becomes a logon task with highest privileges instead.
    /// </summary>
    public void ApplyAutostart(bool enabled)
    {
        if (!enabled)
        {
            Services.Config.SetAutostart(false);
            if (Elevation.IsElevated) Elevation.RemoveTask();
            return;
        }

        if (Config.Sensors && Elevation.IsElevated)
        {
            Services.Config.SetAutostart(false);
            Elevation.CreateTask();
        }
        else
        {
            if (Elevation.IsElevated) Elevation.RemoveTask();
            Services.Config.SetAutostart(true);
        }
    }

    public void SetCardPinned(bool pinned) => _card?.SetPinned(pinned);

    /// <summary>Switch the card to one of the saved places.</summary>
    public void ShowPlace(SavedPlace place)
    {
        Config.Activate(place);
        PublishPlaces();
        _ = RefreshAsync();
    }

    public void PublishPlaces() => _tray?.SetPlaces(Config.Places, Config.ActivePlace);

    public void OpenSettings()
    {
        if (_settings is { IsLoaded: true })
        {
            _settings.Activate();
            return;
        }
        _settings = new SettingsWindow(this);
        _settings.Closed += (_, _) => _settings = null;
        _settings.Show();
    }

    private void QuitApp()
    {
        _card?.RememberPosition();
        Config.Save();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        _retryTimer?.Stop();
        _refreshTimer?.Stop();
        _inFlight?.Cancel();
        Monitor.Dispose();
        _tray?.Dispose();
        _single?.Dispose();
        base.OnExit(e);
    }
}
