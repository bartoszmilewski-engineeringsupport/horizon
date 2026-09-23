using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Horizon.Services;

/// <summary>One entry in the list of places the user keeps.</summary>
public sealed class SavedPlace
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("detail")] public string Detail { get; set; } = string.Empty;
    [JsonPropertyName("latitude")] public double Latitude { get; set; }
    [JsonPropertyName("longitude")] public double Longitude { get; set; }

    [JsonIgnore]
    public string Label => string.IsNullOrEmpty(Detail) ? Name : $"{Name} - {Detail}";

    /// <summary>Two places are the same place if they are within about a kilometre.</summary>
    public bool SameAs(double latitude, double longitude) =>
        Math.Abs(Latitude - latitude) < 0.01 && Math.Abs(Longitude - longitude) < 0.01;
}

/// <summary>
/// User settings, persisted to %APPDATA%\Horizon\config.json.
/// The JSON shape is the one shared/SPEC.md fixes for both ports, down to the
/// snake_case keys, so a config file copied from the Linux machine still works.
/// </summary>
public sealed class Config
{
    [JsonPropertyName("city")] public string City { get; set; } = "Warsaw";
    [JsonPropertyName("units")] public string Units { get; set; } = "C";
    [JsonPropertyName("scale")] public double Scale { get; set; } = 1.0;
    [JsonPropertyName("use_system_location")] public bool UseSystemLocation { get; set; }
    [JsonPropertyName("latitude")] public double? Latitude { get; set; }
    [JsonPropertyName("longitude")] public double? Longitude { get; set; }
    [JsonPropertyName("theme")] public string Theme { get; set; } = "system";

    /// <summary>
    /// The highlight colour: "system" to follow Personalisation, or a hex
    /// "#RRGGBB" the user picked. Default is to follow the system, because an
    /// app that arrives wearing its own colour over the one the user chose for
    /// everything else is an app that has decided it is special.
    /// </summary>
    [JsonPropertyName("accent")] public string Accent { get; set; } = "system";
    [JsonPropertyName("opacity")] public double Opacity { get; set; } = 1.0;
    [JsonPropertyName("blur")] public double Blur { get; set; } = 26;
    /// <summary>
    /// How milky the frosted panel is, 0 to 1, multiplying the glassFill of the
    /// palette. Blur says how smeared the sky behind the glass is; this says
    /// how much of it survives.
    /// </summary>
    [JsonPropertyName("glass")] public double Glass { get; set; } = 1.0;

    /// <summary>
    /// Saved places. The active one is mirrored into city/latitude/longitude
    /// above, which is the shape shared/SPEC.md fixes for both ports - so a
    /// config written here still reads correctly on the Linux card, which
    /// simply ignores this list.
    /// </summary>
    [JsonPropertyName("places")] public List<SavedPlace> Places { get; set; } = [];

    [JsonPropertyName("always_on_desktop")] public bool AlwaysOnDesktop { get; set; }

    /// <summary>
    /// Whether the user has asked for temperatures and fan speeds, which means
    /// the kernel driver and so an elevated logon task instead of a Run value.
    /// </summary>
    [JsonPropertyName("sensors")] public bool Sensors { get; set; }

    /// <summary>Which live meters sit in the tray: cpu, memory, network.</summary>
    [JsonPropertyName("tray_meters")] public List<string> TrayMeters { get; set; } = [];

    [JsonPropertyName("stats_position")] public double[]? StatsPosition { get; set; }
    [JsonPropertyName("position")] public double[]? Position { get; set; }
    [JsonPropertyName("settings_position")] public double[]? SettingsPosition { get; set; }

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string FolderPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Horizon");

    public static string FilePath => System.IO.Path.Combine(FolderPath, "config.json");

    /// <summary>Where an unreadable config is put aside rather than overwritten.</summary>
    private static string BrokenPath =>
        System.IO.Path.Combine(FolderPath, "config.broken.json");

    /// <summary>
    /// Why the last load did not produce the file on disk, if it did not.
    /// Settings that silently revert to defaults are maddening to diagnose from
    /// the outside, so the reason is kept and printed by --stats.
    /// </summary>
    public static string LoadNote { get; private set; } = "not loaded yet";

    public static Config Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                LoadNote = $"no file at {FilePath}, using defaults";
                return new Config();
            }

            Config? loaded = JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath));
            if (loaded is null)
            {
                LoadNote = $"{FilePath} parsed to nothing, using defaults";
                return new Config();
            }

            LoadNote = $"loaded {FilePath}";
            return loaded;
        }
        catch (Exception error) when (error is IOException or JsonException
                                      or UnauthorizedAccessException)
        {
            // A corrupt or unreadable config is not worth refusing to start,
            // but it must not be quietly replaced either: the next Save would
            // write defaults over a file that only failed to parse because it
            // was read mid-write. Put it aside so it can be recovered.
            LoadNote = $"{FilePath} could not be read: {error.Message}";
            Debug.WriteLine($"horizon: {LoadNote}");
            try
            {
                if (File.Exists(FilePath)) File.Move(FilePath, BrokenPath, overwrite: true);
                LoadNote += $" - kept as {BrokenPath}";
            }
            catch (Exception move) when (move is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"horizon: could not set the bad config aside: {move.Message}");
            }
        }
        return new Config();
    }

    /// <summary>
    /// Write through a temporary file and move it into place.
    ///
    /// Settings are saved on nearly every interaction - a slider drag writes
    /// several times a second - and the card reads the file again on every
    /// start. A plain WriteAllText leaves a window in which the file on disk is
    /// half a config, and anything reading it then gets a parse error and falls
    /// back to defaults, which is how a card that knew where it was came back
    /// up showing Warsaw. A move is atomic; a write is not.
    /// </summary>
    public void Save()
    {
        try
        {
            System.IO.Directory.CreateDirectory(FolderPath);
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, Format));
            File.Move(temporary, FilePath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"horizon: could not save config: {error.Message}");
        }
    }

    // -- places ------------------------------------------------------------

    /// <summary>The saved place the card is currently showing, if it is one of them.</summary>
    [JsonIgnore]
    public SavedPlace? ActivePlace =>
        Latitude is double latitude && Longitude is double longitude
            ? Places.FirstOrDefault(place => place.SameAs(latitude, longitude))
            : null;

    /// <summary>Add a place to the list if it is new, and show it.</summary>
    public void Remember(SavedPlace place)
    {
        if (!Places.Any(saved => saved.SameAs(place.Latitude, place.Longitude)))
            Places.Add(place);
        Activate(place);
    }

    public void Activate(SavedPlace place)
    {
        City = place.Name;
        Latitude = place.Latitude;
        Longitude = place.Longitude;
        Save();
    }

    /// <summary>
    /// Drop a place. Removing the one on screen falls back to the first of
    /// what is left, rather than leaving the card pointing at nothing.
    /// </summary>
    public void Forget(SavedPlace place)
    {
        bool wasActive = Latitude is double latitude && Longitude is double longitude &&
                         place.SameAs(latitude, longitude);
        Places.RemoveAll(saved => saved.SameAs(place.Latitude, place.Longitude));

        if (wasActive && Places.Count > 0) Activate(Places[0]);
        else Save();
    }

    // -- autostart ---------------------------------------------------------
    // Not stored in config.json, for the same reason the Linux port uses a
    // .desktop file: the registry value *is* the setting, so it survives a
    // wiped config and can be seen and removed with ordinary tools.

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "Horizon";

    /// <summary>
    /// Either shape counts: the Run value for an ordinary start, or the logon
    /// task when sensors are on and the app has to come up elevated.
    /// </summary>
    public static bool AutostartEnabled
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is not null || Elevation.TaskExists();
        }
    }

    public static void SetAutostart(bool enabled)
    {
        try
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!enabled)
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
                return;
            }
            string executable = Environment.ProcessPath ?? string.Empty;
            if (string.IsNullOrEmpty(executable)) return;
            key.SetValue(RunValue, $"\"{executable}\" --tray");
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            Debug.WriteLine($"horizon: could not set autostart: {error.Message}");
        }
    }
}
