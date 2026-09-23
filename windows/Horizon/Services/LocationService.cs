using System.IO;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using Windows.Devices.Geolocation;

namespace Horizon.Services;

/// <summary>
/// Where the user is.
///
/// The Linux port asks GeoClue2 over D-Bus; Windows has the same thing behind
/// Windows.Devices.Geolocation, including the same one-off consent prompt. Both
/// are optional - the card falls back to the configured city whenever a fix
/// cannot be had.
/// </summary>
public static class LocationService
{
    private const string ReverseUrl = "https://nominatim.openstreetmap.org/reverse";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
        DefaultRequestHeaders = { { "User-Agent", "Horizon/0.1 (hobby weather widget)" } },
    };

    /// <summary>
    /// Resolve the current position. Call from the UI thread: the consent
    /// prompt is shown by the system and wants a foreground caller.
    /// </summary>
    public static async Task<(double Latitude, double Longitude)> LocateAsync(
        CancellationToken token = default)
    {
        GeolocationAccessStatus status = await Geolocator.RequestAccessAsync();
        if (status != GeolocationAccessStatus.Allowed)
            throw new UnauthorizedAccessException(
                "Location is off in Windows Settings, Privacy and security, Location");

        // City-level accuracy is all a weather card needs, and asking for less
        // precision means the system can answer without waking the GPS.
        var locator = new Geolocator
        {
            DesiredAccuracy = PositionAccuracy.Default,
            DesiredAccuracyInMeters = 5000,
        };
        Geoposition position = await locator.GetGeopositionAsync().AsTask(token);
        BasicGeoposition point = position.Coordinate.Point.Position;
        return (point.Latitude, point.Longitude);
    }

    /// <summary>Coordinates to a place name - the geocoder at Open-Meteo is forward-only.</summary>
    public static async Task<string> ReverseGeocodeAsync(double latitude, double longitude,
        CancellationToken token = default)
    {
        try
        {
            string query = string.Join("&",
                $"lat={latitude.ToString(CultureInfo.InvariantCulture)}",
                $"lon={longitude.ToString(CultureInfo.InvariantCulture)}",
                "format=json", "zoom=10");
            await using Stream body = await Http.GetStreamAsync($"{ReverseUrl}?{query}", token)
                .ConfigureAwait(false);
            using JsonDocument document = await JsonDocument
                .ParseAsync(body, cancellationToken: token).ConfigureAwait(false);

            if (document.RootElement.TryGetProperty("address", out JsonElement address))
            {
                foreach (string key in new[]
                         { "city", "town", "village", "municipality", "county", "state" })
                {
                    if (address.TryGetProperty(key, out JsonElement value) &&
                        value.GetString() is { Length: > 0 } name)
                        return name;
                }
            }
        }
        catch (Exception error) when (error is HttpRequestException or JsonException
                                      or TaskCanceledException)
        {
            // Falls through to the generic label.
        }
        return "Current location";
    }
}
