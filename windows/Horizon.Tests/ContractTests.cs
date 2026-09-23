using System.Text.Json;
using System.Windows.Media;
using Horizon.Design;
using Horizon.Services;
using Xunit;

namespace Horizon.Tests;

/// <summary>
/// The parts of the app that are pure functions and that shared/SPEC.md makes
/// promises about. Nothing here needs a window, a network or a machine to run
/// on, which is why these are the parts worth testing: everything else is
/// checked by looking at the card.
/// </summary>
public class ContractTests
{
    // -- the WMO table, which both ports must agree on --------------------

    [Theory]
    [InlineData(0, "sunny")]
    [InlineData(1, "sunny")]
    [InlineData(2, "partly")]
    [InlineData(3, "cloudy")]
    [InlineData(45, "fog")]
    [InlineData(48, "fog")]
    [InlineData(51, "rain")]
    [InlineData(65, "rain")]
    [InlineData(82, "rain")]
    [InlineData(71, "snow")]
    [InlineData(86, "snow")]
    [InlineData(95, "storm")]
    [InlineData(99, "storm")]
    public void WmoCodesMapAsTheSpecSays(int code, string expected) =>
        Assert.Equal(expected, WeatherService.ConditionFor(code));

    [Fact]
    public void AnUnknownCodeIsCloudyRatherThanAnException() =>
        Assert.Equal("cloudy", WeatherService.ConditionFor(1234));

    // -- the consensus rule ------------------------------------------------

    [Theory]
    [InlineData(0, "sunny")]
    [InlineData(19.9, "sunny")]
    [InlineData(20, "partly")]
    [InlineData(59.9, "partly")]
    [InlineData(60, "cloudy")]
    [InlineData(100, "cloudy")]
    public void CloudCoverDecidesWhenNothingIsFalling(double cloud, string expected) =>
        Assert.Equal(expected, WeatherService.ConditionFrom([0, 1, 2], cloud, 0));

    [Fact]
    public void AMajorityOfWetModelsWins() =>
        Assert.Equal("rain", WeatherService.ConditionFrom([61, 63, 65, 0, 1], 10, 0));

    [Fact]
    public void AMinorityOfWetModelsDoesNot() =>
        Assert.Equal("sunny", WeatherService.ConditionFrom([61, 0, 1, 2, 0], 5, 0));

    [Fact]
    public void MeasuredRainBeatsAClearSky() =>
        Assert.Equal("rain", WeatherService.ConditionFrom([0, 0, 1], 5, 0.4));

    /// <summary>
    /// The case this whole mechanism exists for: one model saying 82% cloud
    /// while the rest say it is clear must not decide the card.
    /// </summary>
    [Fact]
    public void OneWrongModelDoesNotOvercastAClearMorning()
    {
        double cloud = WeatherService.Median([82, 6, 7, 0, 12]);
        Assert.Equal("sunny", WeatherService.ConditionFrom([3, 0, 0, 0, 0], cloud, 0));
    }

    [Theory]
    [InlineData(new double[] { 1, 2, 3 }, 2)]
    [InlineData(new double[] { 1, 2, 3, 4 }, 2.5)]
    [InlineData(new double[] { 5 }, 5)]
    public void MedianIsTheMiddle(double[] values, double expected) =>
        Assert.Equal(expected, WeatherService.Median(values), 3);

    [Fact]
    public void MedianOfNothingIsZeroRatherThanAThrow() =>
        Assert.Equal(0, WeatherService.Median([]));

    // -- units --------------------------------------------------------------

    [Theory]
    [InlineData(0, "C", 0)]
    [InlineData(21.4, "C", 21)]
    [InlineData(21.6, "C", 22)]
    [InlineData(0, "F", 32)]
    [InlineData(100, "F", 212)]
    [InlineData(-40, "F", -40)]
    public void TemperatureConvertsAndRounds(double celsius, string units, int expected) =>
        Assert.Equal(expected, WeatherService.ToDisplay(celsius, units));

    [Fact]
    public void WindFollowsTheTemperatureUnits()
    {
        Assert.Equal("14 km/h", WeatherService.Wind(14, "C"));
        Assert.Equal("9 mph", WeatherService.Wind(14, "F"));
    }

    // -- colour parsing, which reads a file written for another toolkit -----

    [Fact]
    public void HexParses()
    {
        Color colour = Palette.Parse("#F7F8FA");
        Assert.Equal(Color.FromRgb(0xF7, 0xF8, 0xFA), colour);
    }

    [Fact]
    public void RgbaParsesIncludingItsAlpha()
    {
        Color colour = Palette.Parse("rgba(255,255,255,0.55)");
        Assert.Equal(255, colour.R);
        Assert.Equal(140, colour.A);     // 0.55 * 255, rounded
    }

    [Fact]
    public void TransparentParses() =>
        Assert.Equal(0, Palette.Parse("transparent").A);

    [Fact]
    public void MixIsLinearAndClamped()
    {
        Color black = Color.FromRgb(0, 0, 0);
        Color white = Color.FromRgb(255, 255, 255);
        Assert.Equal(128, Palette.Mix(black, white, 0.5).R);
        Assert.Equal(0, Palette.Mix(black, white, -1).R);
        Assert.Equal(255, Palette.Mix(black, white, 2).R);
    }

    // -- the accent, which defaults to the one Windows already chose --------

    /// <summary>
    /// The setting is a string a user can edit by hand, so every way of
    /// writing "follow Windows" has to mean it - and so does every way of
    /// writing nonsense.
    /// </summary>
    [Theory]
    [InlineData("system")]
    [InlineData("System")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("chartreuse")]
    [InlineData("#nothex")]
    public void TheseAllMeanFollowWindows(string? setting)
    {
        SystemTheme.Use(setting);
        Assert.True(SystemTheme.FollowsSystem);
        Assert.Equal("system", SystemTheme.Setting);
        Assert.Equal(SystemTheme.SystemAccent, SystemTheme.Accent);
    }

    [Fact]
    public void AChosenColourIsUsedInsteadOfTheSystemOne()
    {
        try
        {
            SystemTheme.Use("#E5664F");

            Assert.False(SystemTheme.FollowsSystem);
            Assert.Equal(Color.FromRgb(0xE5, 0x66, 0x4F), SystemTheme.Accent);
            Assert.Equal("#E5664F", SystemTheme.Setting);
        }
        finally
        {
            SystemTheme.Use("system");
        }
    }

    /// <summary>
    /// Windows changing its accent must not quietly throw away the colour the
    /// user picked here - the two are different settings.
    /// </summary>
    [Fact]
    public void ForgettingTheSystemAccentLeavesAChosenOneAlone()
    {
        try
        {
            SystemTheme.Use("#3F8CFF");
            SystemTheme.Forget();

            Assert.Equal(Color.FromRgb(0x3F, 0x8C, 0xFF), SystemTheme.Accent);
        }
        finally
        {
            SystemTheme.Use("system");
        }
    }

    [Fact]
    public void EveryPresetSwatchIsAColour()
    {
        foreach ((string name, string hex) in Horizon.Controls.Swatches.Presets)
        {
            Color colour = Palette.Parse(hex);
            Assert.Equal(255, colour.A);
            Assert.False(string.IsNullOrWhiteSpace(name));
        }
    }

    // -- the tokens file itself --------------------------------------------

    [Fact]
    public void TheSharedTokensLoad()
    {
        Tokens tokens = Tokens.Load(1.0);

        Assert.Equal(260, tokens.Card.Width);
        Assert.Equal(286, tokens.Card.Height);
        Assert.Equal(150, tokens.Layout.GlassLine);
        Assert.Equal(7, tokens.Conditions.Count);
        Assert.Contains("light", tokens.Themes.Keys);
        Assert.Contains("dark", tokens.Themes.Keys);
    }

    [Fact]
    public void ScalingMovesGeometryAndLeavesWeightsAlone()
    {
        Tokens plain = Tokens.Load(1.0);
        Tokens large = Tokens.Load(1.5);

        Assert.Equal(plain.Card.Width * 1.5, large.Card.Width);
        Assert.Equal(plain.Layout.GlassLine * 1.5, large.Layout.GlassLine);
        Assert.Equal(plain.Type.CityWeight, large.Type.CityWeight);
        Assert.Equal(plain.Conditions["sunny"].DomeTop, large.Conditions["sunny"].DomeTop);
    }

    [Fact]
    public void EveryConditionInTheSpecHasTokens()
    {
        Tokens tokens = Tokens.Load(1.0);
        foreach (string key in new[]
                 { "sunny", "partly", "cloudy", "fog", "rain", "snow", "storm" })
        {
            Assert.True(tokens.Conditions.ContainsKey(key), $"no tokens for {key}");
        }
    }
}
