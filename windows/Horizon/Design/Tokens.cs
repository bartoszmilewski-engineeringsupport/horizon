using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;

namespace Horizon.Design;

public sealed record CardTokens(double Width, double Height, double Radius,
    Color Background, double ShadowBlur, double ShadowOffsetY, double ShadowMargin);

public sealed record LayoutTokens(double SkyHeight, double DayStripHeight,
    double GlassLine, double DomeRadius, double DomeCenterY, double Padding,
    double WeekRowHeight);

public sealed record GlassTokens(Color Fill, Color TopHighlight, double BlurSigma);

public sealed record TypeTokens(double CitySize, int CityWeight, double DateSize,
    Color DateColor, double TempSize, int TempWeight, double ConditionSize,
    double DaySize, Color Ink);

public sealed record AnimationTokens(double TransitionMs, double RiseMs, double ExpandMs);

public sealed record ConditionTokens(string Key, string Label,
    Color DomeTop, Color DomeBottom, Color SkyTint);

public sealed record PaletteTokens(Color CardBackground, Color SkyTop, Color Ink,
    Color Muted, Color Faint, Color GlassFill, Color GlassHighlight, Color Pill,
    Color Track, Color RowLine, Color PillShadow, Color Shadow);

public sealed record AppearanceTokens(double Opacity, double BlurMin, double BlurMax,
    double OpacityMin);

/// <summary>
/// shared/design-tokens.json, deserialized. The Linux port reads the same file
/// at runtime; the contract in shared/SPEC.md is that neither port hard-codes a
/// colour or a size that appears here.
/// </summary>
public sealed class Tokens
{
    public required CardTokens Card { get; init; }
    public required LayoutTokens Layout { get; init; }
    public required GlassTokens Glass { get; init; }
    public required TypeTokens Type { get; init; }
    public required AnimationTokens Animation { get; init; }
    public required IReadOnlyDictionary<string, ConditionTokens> Conditions { get; init; }
    public required IReadOnlyDictionary<string, PaletteTokens> Themes { get; init; }
    public required AppearanceTokens Appearance { get; init; }

    public ConditionTokens Condition(string key) =>
        Conditions.TryGetValue(key, out var found) ? found : Conditions["cloudy"];

    public PaletteTokens Theme(string name) =>
        Themes.TryGetValue(name, out var found) ? found : Themes["light"];

    // -- loading -----------------------------------------------------------

    /// <summary>
    /// Next to the executable when installed (the csproj copies it there), and
    /// otherwise by walking up to the shared/ directory of the repository, so
    /// the app runs straight out of the build folder during development.
    /// </summary>
    public static string DefaultPath()
    {
        string beside = Path.Combine(AppContext.BaseDirectory, "design-tokens.json");
        if (File.Exists(beside)) return beside;

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "shared", "design-tokens.json");
            if (File.Exists(candidate)) return candidate;
            directory = directory.Parent;
        }
        throw new FileNotFoundException("design-tokens.json not found");
    }

    public static Tokens Load(double scale = 1.0) => Load(DefaultPath(), scale);

    public static Tokens Load(string path, double scale)
    {
        JsonNode root = JsonNode.Parse(File.ReadAllText(path))
                        ?? throw new InvalidDataException("design-tokens.json is empty");
        ApplyScale(root, scale);
        return From(root);
    }

    /// <summary>
    /// Every pixel measurement moves with the size of the card; colours, labels
    /// and font weights pass through untouched. Mirrors config.scaled() on
    /// Linux, so a Large card is the same card on both platforms.
    /// </summary>
    private static void ApplyScale(JsonNode root, double scale)
    {
        if (Math.Abs(scale - 1.0) < 0.001) return;

        foreach (string section in new[] { "card", "layout", "type" })
        {
            if (root[section] is not JsonObject values) continue;
            foreach (var pair in values.ToList())
            {
                if (pair.Key.EndsWith("Weight", StringComparison.Ordinal)) continue;
                if (pair.Value is not JsonValue value) continue;
                if (!value.TryGetValue(out double number)) continue;
                values[pair.Key] = Math.Round(number * scale);
            }
        }

        if (root["glass"]?["blurSigma"] is JsonValue sigma && sigma.TryGetValue(out double blur))
            root["glass"]!["blurSigma"] = Math.Round(blur * scale);
    }

    private static Tokens From(JsonNode root)
    {
        JsonNode card = root["card"]!;
        JsonNode layout = root["layout"]!;
        JsonNode glass = root["glass"]!;
        JsonNode type = root["type"]!;
        JsonNode animation = root["animation"]!;
        JsonNode appearance = root["appearance"]!;

        var conditions = new Dictionary<string, ConditionTokens>();
        foreach (var pair in root["conditions"]!.AsObject())
        {
            JsonNode node = pair.Value!;
            conditions[pair.Key] = new ConditionTokens(
                pair.Key,
                Text(node, "label"),
                Color(node, "domeTop"),
                Color(node, "domeBottom"),
                Color(node, "skyTint"));
        }

        var themes = new Dictionary<string, PaletteTokens>();
        foreach (var pair in root["themes"]!.AsObject())
        {
            JsonNode node = pair.Value!;
            themes[pair.Key] = new PaletteTokens(
                Color(node, "cardBackground"), Color(node, "skyTop"),
                Color(node, "ink"), Color(node, "muted"), Color(node, "faint"),
                Color(node, "glassFill"), Color(node, "glassHighlight"),
                Color(node, "pill"), Color(node, "track"), Color(node, "rowLine"),
                Color(node, "pillShadow"), Color(node, "shadow"));
        }

        return new Tokens
        {
            Card = new CardTokens(
                Number(card, "width"), Number(card, "height"), Number(card, "radius"),
                Color(card, "background"), Number(card, "shadowBlur"),
                Number(card, "shadowOffsetY"), Number(card, "shadowMargin")),
            Layout = new LayoutTokens(
                Number(layout, "skyHeight"), Number(layout, "dayStripHeight"),
                Number(layout, "glassLine"), Number(layout, "domeRadius"),
                Number(layout, "domeCenterY"), Number(layout, "padding"),
                Number(layout, "weekRowHeight")),
            Glass = new GlassTokens(
                Color(glass, "fill"), Color(glass, "topHighlight"),
                Number(glass, "blurSigma")),
            Type = new TypeTokens(
                Number(type, "citySize"), (int)Number(type, "cityWeight"),
                Number(type, "dateSize"), Color(type, "dateColor"),
                Number(type, "tempSize"), (int)Number(type, "tempWeight"),
                Number(type, "conditionSize"), Number(type, "daySize"),
                Color(type, "ink")),
            Animation = new AnimationTokens(
                Number(animation, "transitionMs"), Number(animation, "riseMs"),
                Number(animation, "expandMs")),
            Conditions = conditions,
            Themes = themes,
            Appearance = new AppearanceTokens(
                Number(appearance, "opacity"), Number(appearance, "blurMin"),
                Number(appearance, "blurMax"), Number(appearance, "opacityMin")),
        };
    }

    private static double Number(JsonNode node, string key) => node[key]!.GetValue<double>();

    private static string Text(JsonNode node, string key) => node[key]!.GetValue<string>();

    private static Color Color(JsonNode node, string key) =>
        Palette.Parse(node[key]!.GetValue<string>());
}
