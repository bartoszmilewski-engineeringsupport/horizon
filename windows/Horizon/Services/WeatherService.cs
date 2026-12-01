using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Horizon.Services;

public sealed record Day(
    DateTime Date, string Condition, double HighC, double LowC,
    int RainChance, double PrecipitationMm, double WindKmh, double UvIndex,
    DateTime? Sunrise, DateTime? Sunset)
{
    /// <summary>Mon 3 - weekday plus day-of-month, as in the reference design.</summary>
    public string ShortLabel => $"{Date.ToString("ddd", CultureInfo.InvariantCulture)} {Date.Day}";
}

public sealed record Hour(DateTime Time, double TempC, int RainChance, string Condition);

public sealed record Forecast(
    string Place, double CurrentC, string CurrentCondition,
    double FeelsLikeC, int Humidity, double WindKmh, int WindDirection,
    IReadOnlyList<Day> Days, IReadOnlyList<Hour> Hours,
    double PrecipitationMm = 0)
{
    /// <summary>Compass arrow for the direction the wind is blowing toward.</summary>
    public string WindArrow
    {
        get
        {
            const string points = "↓↙←↖↑↗→↘";
            int index = ((int)Math.Round(WindDirection / 45.0) % 8 + 8) % 8;
            return points[index].ToString();
        }
    }
}

public sealed record Place(string Name, string Detail, double Latitude, double Longitude);

/// <summary>
/// Weather data for Horizon.
///
/// Open-Meteo replaces WeatherKit (Apple-only): no API key, no account, free
/// for non-commercial use. The WMO code to condition mapping below is the
/// contract shared/SPEC.md fixes, so both platforms pick the same dome colour
/// for the same sky.
/// </summary>
public static class WeatherService
{
    private const string ForecastUrl = "https://api.open-meteo.com/v1/forecast";
    private const string GeocodeUrl = "https://geocoding-api.open-meteo.com/v1/search";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15),
        DefaultRequestHeaders = { { "User-Agent", "Horizon/0.1 (+hobby weather widget)" } },
    };

    // WMO weather interpretation codes -> condition keys in design-tokens.json
    private static readonly Dictionary<int, string> Wmo = new()
    {
        [0] = "sunny", [1] = "sunny", [2] = "partly", [3] = "cloudy",
        [45] = "fog", [48] = "fog",
        [51] = "rain", [53] = "rain", [55] = "rain", [56] = "rain", [57] = "rain",
        [61] = "rain", [63] = "rain", [65] = "rain", [66] = "rain", [67] = "rain",
        [71] = "snow", [73] = "snow", [75] = "snow", [77] = "snow",
        [80] = "rain", [81] = "rain", [82] = "rain",
        [85] = "snow", [86] = "snow",
        [95] = "storm", [96] = "storm", [99] = "storm",
    };

    public static string ConditionFor(int code) =>
        Wmo.TryGetValue(code, out string? key) ? key : "cloudy";

    /// <summary>
    /// Global models, polled together so no single one can be wrong on its own.
    ///
    /// Open-Meteo picks a regional model per location, which is usually the
    /// right call and occasionally badly wrong: on a clear morning in South
    /// Lanarkshire the UK model reported 82% cloud while ECMWF, GFS and MET
    /// Norway all said under 12%, and the card drew an overcast sky over a
    /// sunny one. Every model here covers the whole planet, so the same
    /// consensus works from Glasgow to Tasmania.
    ///
    /// The `models=` parameter collapses `current` to one of them, but it
    /// suffixes 15-minute and hourly fields per model, so all five come back
    /// in one request for the current 15-minute slot.
    /// </summary>
    private static readonly string[] ConsensusModels =
    [
        "ecmwf_ifs025",     // ECMWF
        "gfs_seamless",     // NOAA
        "icon_seamless",    // DWD
        "gem_seamless",     // Environment Canada
        "ukmo_seamless",    // Met Office
    ];

    public sealed record Consensus(double TemperatureC, string Condition,
        double CloudCover, double Precipitation, int Models);

    /// <summary>
    /// What the sky is doing now, agreed across the models.
    ///
    /// Cloud cover decides between clear, partly cloudy and overcast rather
    /// than the WMO code, which lumps "mainly clear" and "partly cloudy"
    /// together and cannot tell a few fair-weather cumulus from a grey lid.
    /// Rain, snow, storms and fog stay with the codes, which describe them
    /// better than any single number can.
    /// </summary>
    public static async Task<Consensus?> ConsensusNowAsync(double latitude, double longitude,
        CancellationToken token = default)
    {
        // One request for all five models. `current` would collapse to a single
        // model, so this asks for the current 15-minute slot, where Open-Meteo
        // suffixes every field with its model. Five requests at once tripped
        // Open-Meteo's limit on concurrent requests (HTTP 429).
        JsonDocument document;
        try
        {
            document = await GetJsonAsync(ForecastUrl, new Dictionary<string, string>
            {
                ["latitude"] = latitude.ToString(CultureInfo.InvariantCulture),
                ["longitude"] = longitude.ToString(CultureInfo.InvariantCulture),
                ["minutely_15"] = "temperature_2m,weather_code,cloud_cover,precipitation",
                ["models"] = string.Join(",", ConsensusModels),
                ["forecast_minutely_15"] = "1",
                ["timezone"] = "auto",
            }, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException
                                      || !token.IsCancellationRequested)
        {
            // The vote is a refinement; without it the card keeps the single model.
            Debug.WriteLine($"horizon: consensus request failed: {error.Message}");
            return null;
        }

        using (document)
        {
            if (!document.RootElement.TryGetProperty("minutely_15", out JsonElement slot))
                return null;

            var got = new List<(double Temperature, int Code, double Cloud, double Rain)>();
            foreach (string model in ConsensusModels)
            {
                // A model with no data for this point is left out of the vote.
                double temperature = FirstNumber(slot, $"temperature_2m_{model}");
                double cloud = FirstNumber(slot, $"cloud_cover_{model}");
                if (double.IsNaN(temperature) || double.IsNaN(cloud)) continue;
                double code = FirstNumber(slot, $"weather_code_{model}");
                double rain = FirstNumber(slot, $"precipitation_{model}");
                got.Add((temperature, double.IsNaN(code) ? 3 : (int)code, cloud,
                    double.IsNaN(rain) ? 0 : rain));
            }
            if (got.Count == 0) return null;

            double cloudCover = Median(got.Select(answer => answer.Cloud));
            double precipitation = Median(got.Select(answer => answer.Rain));
            double temperatureC = Median(got.Select(answer => answer.Temperature));
            string condition = ConditionFrom(
                got.Select(answer => answer.Code).ToList(), cloudCover, precipitation);
            return new Consensus(temperatureC, condition, cloudCover, precipitation, got.Count);
        }
    }

    /// <summary>The first value of a column, or NaN if it is missing or null.</summary>
    private static double FirstNumber(JsonElement node, string key) =>
        node.TryGetProperty(key, out JsonElement column)
        && column.ValueKind == JsonValueKind.Array && column.GetArrayLength() > 0
        && column[0].ValueKind == JsonValueKind.Number
            ? column[0].GetDouble() : double.NaN;

    /// <summary>
    /// The rule the consensus applies, on its own so it can be tested without
    /// a network. A majority has to agree that something is falling out of the
    /// sky before the card says so; otherwise the split is on cloud cover,
    /// because the WMO code cannot tell a few cumulus from a grey lid.
    /// </summary>
    public static string ConditionFrom(IReadOnlyList<int> codes, double cloudCover,
        double precipitation)
    {
        var wet = codes.Select(ConditionFor)
            .Where(condition => condition is "rain" or "snow" or "storm" or "fog")
            .ToList();

        if (codes.Count > 0 && wet.Count * 2 > codes.Count)
        {
            return wet.GroupBy(name => name)
                .OrderByDescending(group => group.Count())
                .First().Key;
        }

        if (precipitation >= 0.1) return "rain";
        return cloudCover < 20 ? "sunny" : cloudCover < 60 ? "partly" : "cloudy";
    }

    /// <summary>The middle value, or the mean of the middle two.</summary>
    public static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.Where(value => !double.IsNaN(value)).OrderBy(value => value).ToArray();
        if (sorted.Length == 0) return 0;
        int middle = sorted.Length / 2;
        return sorted.Length % 2 == 1
            ? sorted[middle]
            : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>
    /// Wind in the units that go with the temperature. Nobody reads degrees
    /// Fahrenheit next to kilometres per hour.
    /// </summary>
    public static string Wind(double kilometresPerHour, string units) =>
        units == "F"
            ? $"{Math.Round(kilometresPerHour * 0.621371)} mph"
            : $"{Math.Round(kilometresPerHour)} km/h";

    public static int ToDisplay(double celsius, string units) =>
        (int)Math.Round(units == "F" ? celsius * 9 / 5 + 32 : celsius,
            MidpointRounding.AwayFromZero);

    // -- requests ----------------------------------------------------------

    private const int MaxAttempts = 4;

    /// <summary>
    /// GET with retries. Open-Meteo answers 429 when one address has too many
    /// requests running and normally a moment later, so a refused request is
    /// tried again after 1, 2 and 4 seconds (or the Retry-After it sends).
    /// </summary>
    private static async Task<JsonDocument> GetJsonAsync(string url,
        IEnumerable<KeyValuePair<string, string>> parameters, CancellationToken token)
    {
        string query = string.Join("&", parameters.Select(pair =>
            $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        TimeSpan delay = TimeSpan.FromSeconds(1);

        for (int attempt = 1; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await Http.GetAsync($"{url}?{query}", token).ConfigureAwait(false);
            }
            catch (Exception error) when (attempt < MaxAttempts && !token.IsCancellationRequested
                                          && error is HttpRequestException or TaskCanceledException)
            {
                // A dropped connection or a timeout, not the caller cancelling.
                await Task.Delay(delay, token).ConfigureAwait(false);
                delay *= 2;
                continue;
            }

            using (response)
            {
                int status = (int)response.StatusCode;
                if ((status == 429 || status >= 500) && attempt < MaxAttempts)
                {
                    TimeSpan wait = response.Headers.RetryAfter?.Delta ?? delay;
                    if (wait > TimeSpan.FromSeconds(8)) wait = TimeSpan.FromSeconds(8);
                    Debug.WriteLine($"horizon: HTTP {status}, attempt {attempt}, retrying in {wait.TotalSeconds}s");
                    await Task.Delay(wait, token).ConfigureAwait(false);
                    delay *= 2;
                    continue;
                }

                response.EnsureSuccessStatusCode();
                await using Stream body = await response.Content.ReadAsStreamAsync(token)
                    .ConfigureAwait(false);
                return await JsonDocument.ParseAsync(body, cancellationToken: token)
                    .ConfigureAwait(false);
            }
        }
    }

    public static async Task<Place> GeocodeAsync(string city, CancellationToken token = default)
    {
        using JsonDocument document = await GetJsonAsync(GeocodeUrl, new Dictionary<string, string>
        {
            ["name"] = city, ["count"] = "1", ["language"] = "en", ["format"] = "json",
        }, token).ConfigureAwait(false);

        if (!document.RootElement.TryGetProperty("results", out JsonElement results) ||
            results.GetArrayLength() == 0)
            throw new KeyNotFoundException($"no such place: {city}");

        JsonElement hit = results[0];
        return new Place(hit.GetProperty("name").GetString() ?? city, string.Empty,
            hit.GetProperty("latitude").GetDouble(), hit.GetProperty("longitude").GetDouble());
    }

    /// <summary>Type-ahead search for the settings window.</summary>
    public static async Task<IReadOnlyList<Place>> SearchPlacesAsync(string query,
        int limit = 6, CancellationToken token = default)
    {
        using JsonDocument document = await GetJsonAsync(GeocodeUrl, new Dictionary<string, string>
        {
            ["name"] = query, ["count"] = limit.ToString(CultureInfo.InvariantCulture),
            ["language"] = "en", ["format"] = "json",
        }, token).ConfigureAwait(false);

        var places = new List<Place>();
        if (!document.RootElement.TryGetProperty("results", out JsonElement results))
            return places;

        foreach (JsonElement hit in results.EnumerateArray())
        {
            string detail = string.Join(", ", new[] { Text(hit, "admin1"), Text(hit, "country") }
                .Where(part => !string.IsNullOrEmpty(part)));
            places.Add(new Place(hit.GetProperty("name").GetString() ?? query, detail,
                hit.GetProperty("latitude").GetDouble(),
                hit.GetProperty("longitude").GetDouble()));
        }
        return places;
    }

    public static async Task<Forecast> FetchAsync(double latitude, double longitude,
        string place, CancellationToken token = default)
    {
        using JsonDocument document = await GetJsonAsync(ForecastUrl, new Dictionary<string, string>
        {
            ["latitude"] = latitude.ToString(CultureInfo.InvariantCulture),
            ["longitude"] = longitude.ToString(CultureInfo.InvariantCulture),
            ["current"] = "temperature_2m,weather_code,apparent_temperature," +
                          "relative_humidity_2m,wind_speed_10m,wind_direction_10m," +
                          "precipitation",
            ["daily"] = "weather_code,temperature_2m_max,temperature_2m_min," +
                        "precipitation_probability_max,precipitation_sum," +
                        "wind_speed_10m_max,uv_index_max,sunrise,sunset",
            ["hourly"] = "temperature_2m,precipitation_probability,weather_code",
            ["timezone"] = "auto",
            ["forecast_days"] = "7",
        }, token).ConfigureAwait(false);

        JsonElement root = document.RootElement;
        JsonElement current = root.GetProperty("current");
        JsonElement daily = root.GetProperty("daily");
        JsonElement times = daily.GetProperty("time");

        var days = new List<Day>();
        for (int index = 0; index < times.GetArrayLength(); index++)
        {
            days.Add(new Day(
                Date: ParseTime(times[index].GetString()) ?? DateTime.Today,
                Condition: ConditionFor(Column(daily, "weather_code", index, 3)),
                HighC: ColumnDouble(daily, "temperature_2m_max", index, 0),
                LowC: ColumnDouble(daily, "temperature_2m_min", index, 0),
                RainChance: Column(daily, "precipitation_probability_max", index, 0),
                PrecipitationMm: ColumnDouble(daily, "precipitation_sum", index, 0),
                WindKmh: ColumnDouble(daily, "wind_speed_10m_max", index, 0),
                UvIndex: ColumnDouble(daily, "uv_index_max", index, 0),
                Sunrise: ParseTime(ColumnText(daily, "sunrise", index)),
                Sunset: ParseTime(ColumnText(daily, "sunset", index))));
        }

        root.TryGetProperty("hourly", out JsonElement hourly);
        IReadOnlyList<Hour> hours = NextHours(hourly, Text(current, "time"));

        double currentC = current.GetProperty("temperature_2m").GetDouble();
        string condition = ConditionFor((int)Number(current, "weather_code", 3));
        double rainfall = Number(current, "precipitation", 0);

        // The daily rows and the hourly chart stay with the model Open-Meteo
        // picks for this place; only the reading on the face of the card, which
        // is the one anybody checks against the window, goes to a vote.
        Consensus? agreed = await ConsensusNowAsync(latitude, longitude, token)
            .ConfigureAwait(false);
        if (agreed is not null)
        {
            condition = agreed.Condition;
            currentC = agreed.TemperatureC;
            rainfall = agreed.Precipitation;
        }

        return new Forecast(
            Place: place,
            CurrentC: currentC,
            CurrentCondition: condition,
            FeelsLikeC: Number(current, "apparent_temperature", currentC),
            Humidity: (int)Number(current, "relative_humidity_2m", 0),
            WindKmh: Number(current, "wind_speed_10m", 0),
            WindDirection: (int)Number(current, "wind_direction_10m", 0),
            Days: days,
            Hours: hours,
            PrecipitationMm: rainfall);
    }

    /// <summary>The next <paramref name="count"/> hours starting from now, not from midnight.</summary>
    private static IReadOnlyList<Hour> NextHours(JsonElement hourly, string? currentTime,
        int count = 24)
    {
        var hours = new List<Hour>();
        if (hourly.ValueKind != JsonValueKind.Object ||
            !hourly.TryGetProperty("time", out JsonElement times) ||
            times.GetArrayLength() == 0)
            return hours;

        int start = 0;
        if (!string.IsNullOrEmpty(currentTime) && currentTime.Length >= 13)
        {
            // Hourly stamps are on the hour; the current stamp may be :15, :30...
            string prefix = currentTime[..13];
            for (int index = 0; index < times.GetArrayLength(); index++)
            {
                string stamp = times[index].GetString() ?? string.Empty;
                if (stamp.Length >= 13 &&
                    string.CompareOrdinal(stamp[..13], prefix) >= 0)
                {
                    start = index;
                    break;
                }
            }
        }

        int last = Math.Min(start + count, times.GetArrayLength());
        for (int index = start; index < last; index++)
        {
            DateTime? time = ParseTime(times[index].GetString());
            if (time is null) continue;
            hours.Add(new Hour(
                time.Value,
                ColumnDouble(hourly, "temperature_2m", index, double.NaN),
                Column(hourly, "precipitation_probability", index, 0),
                ConditionFor(Column(hourly, "weather_code", index, 3))));
        }
        return hours.Where(hour => !double.IsNaN(hour.TempC)).ToList();
    }

    // -- JSON helpers ------------------------------------------------------

    private static DateTime? ParseTime(string? stamp) =>
        DateTime.TryParse(stamp, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out DateTime parsed) ? parsed : null;

    private static string? Text(JsonElement node, string key) =>
        node.TryGetProperty(key, out JsonElement found) && found.ValueKind == JsonValueKind.String
            ? found.GetString() : null;

    private static double Number(JsonElement node, string key, double fallback) =>
        node.TryGetProperty(key, out JsonElement found) && found.ValueKind == JsonValueKind.Number
            ? found.GetDouble() : fallback;

    private static JsonElement? Cell(JsonElement node, string key, int index)
    {
        if (!node.TryGetProperty(key, out JsonElement column) ||
            column.ValueKind != JsonValueKind.Array || index >= column.GetArrayLength())
            return null;
        JsonElement value = column[index];
        return value.ValueKind == JsonValueKind.Null ? null : value;
    }

    private static int Column(JsonElement node, string key, int index, int fallback) =>
        Cell(node, key, index) is { } value && value.ValueKind == JsonValueKind.Number
            ? (int)Math.Round(value.GetDouble()) : fallback;

    private static double ColumnDouble(JsonElement node, string key, int index, double fallback) =>
        Cell(node, key, index) is { } value && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble() : fallback;

    private static string? ColumnText(JsonElement node, string key, int index) =>
        Cell(node, key, index) is { } value && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
