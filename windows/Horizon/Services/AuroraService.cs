using System.IO;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace Horizon.Services;

public sealed record Aurora(int Probability, double Kp, DateTime? ObservedAt)
{
    public string Verdict => Probability >= 50 || Kp >= 7 ? "Strong"
        : Probability >= 20 || Kp >= 5 ? "Likely"
        : Probability >= 5 || Kp >= 4 ? "Possible"
        : "Unlikely";

    /// <summary>
    /// 0-1, for the strength bar. Blends the local probability with global
    /// activity, so a quiet local cell under a big storm still reads as active.
    /// </summary>
    public double Level => Math.Max(
        Math.Min(Probability / 60.0, 1.0),
        Math.Min(Kp / 9.0, 1.0) * 0.75);
}

/// <summary>
/// Aurora probability, from the Space Weather Prediction Center at NOAA.
///
/// Two free public feeds, no key: OVATION (a 1-degree grid of aurora
/// probability for the next ~30 minutes) and the planetary K-index. The OVATION
/// payload is about 900 KB, so it is only fetched where aurora is plausible at
/// all, and every failure returns null - this is a nice-to-have panel, never a
/// reason to fail a refresh.
/// </summary>
public static class AuroraService
{
    private const string OvationUrl = "https://services.swpc.noaa.gov/json/ovation_aurora_latest.json";
    private const string KpUrl = "https://services.swpc.noaa.gov/products/noaa-planetary-k-index.json";
    private const double MinLatitude = 45.0;

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(25),
        DefaultRequestHeaders = { { "User-Agent", "Horizon/0.1 (hobby weather widget)" } },
    };

    public static bool Relevant(double latitude) => Math.Abs(latitude) >= MinLatitude;

    public static async Task<Aurora?> FetchAsync(double latitude, double longitude,
        CancellationToken token = default)
    {
        if (!Relevant(latitude)) return null;

        token.ThrowIfCancellationRequested();

        double kp = 0.0;
        try
        {
            kp = await KpNowAsync(token).ConfigureAwait(false);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // A missing Kp still leaves a usable local probability.
        }

        try
        {
            (int probability, DateTime? observed) =
                await ProbabilityAtAsync(latitude, longitude, token).ConfigureAwait(false);
            return new Aurora(probability, kp, observed);
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            // Deliberately every exception, not a list of the ones seen so far:
            // these are two feeds nobody here controls, and the panel hiding
            // itself is always a better outcome than the card going offline
            // over a number that arrived as 2.0 instead of 2.
            return null;
        }
    }

    private static async Task<JsonDocument> GetAsync(string url, CancellationToken token)
    {
        await using Stream body = await Http.GetStreamAsync(url, token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, cancellationToken: token).ConfigureAwait(false);
    }

    private static async Task<double> KpNowAsync(CancellationToken token)
    {
        using JsonDocument document = await GetAsync(KpUrl, token).ConfigureAwait(false);
        JsonElement rows = document.RootElement;
        if (rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0) return 0.0;

        // A list of {time_tag, Kp, ...} objects, three hours apart. Walk back
        // from the end for the most recent one that carries a value; the last
        // few rows can be present with nothing in them yet.
        for (int index = rows.GetArrayLength() - 1; index >= 0; index--)
        {
            JsonElement row = rows[index];
            if (row.ValueKind != JsonValueKind.Object) continue;
            if (!row.TryGetProperty("Kp", out JsonElement kp) &&
                !row.TryGetProperty("kp_index", out kp)) continue;
            if (Number(kp) is double value) return value;
        }
        return 0.0;

        static double? Number(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String => double.TryParse(value.GetString(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double parsed) ? parsed : null,
            _ => null,
        };
    }

    private static async Task<(int Probability, DateTime? Observed)> ProbabilityAtAsync(
        double latitude, double longitude, CancellationToken token)
    {
        using JsonDocument document = await GetAsync(OvationUrl, token).ConfigureAwait(false);
        JsonElement root = document.RootElement;

        int targetLon = (int)Math.Round(((longitude % 360) + 360) % 360);
        int targetLat = (int)Math.Round(latitude);

        int best = 0;
        if (root.TryGetProperty("coordinates", out JsonElement cells))
        {
            // A flat list of [lon, lat, value]. Take the strongest cell in a
            // small neighbourhood: aurora sits in a band, and the edge of it a
            // degree away still means it is worth looking up.
            foreach (JsonElement cell in cells.EnumerateArray())
            {
                if (cell.GetArrayLength() < 3) continue;
                double cellLon = cell[0].GetDouble();
                double cellLat = cell[1].GetDouble();
                if (Math.Abs(cellLat - targetLat) > 1 || Math.Abs(cellLon - targetLon) > 2)
                    continue;
                best = Math.Max(best, (int)Math.Round(cell[2].GetDouble()));
            }
        }

        DateTime? observed = null;
        if (root.TryGetProperty("Observation Time", out JsonElement stamp) &&
            DateTime.TryParse(stamp.GetString(), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out DateTime parsed))
            observed = parsed;

        return (best, observed);
    }
}
