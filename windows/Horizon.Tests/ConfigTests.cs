using System.Text.Json;
using Horizon.Services;
using Xunit;

namespace Horizon.Tests;

/// <summary>
/// The config file, which is the one thing in the app that both ports read and
/// that a user can lose. A card that came back up showing the default city is
/// what these are here to stop happening twice.
/// </summary>
public class ConfigTests
{
    /// <summary>A real file from the machine, exactly as it sits on disk.</summary>
    private const string Real = """
        {
          "city": "South Lanarkshire",
          "units": "C",
          "scale": 1,
          "use_system_location": true,
          "latitude": 55.74994275,
          "longitude": -4.165279250000001,
          "theme": "system",
          "accent": "#E5664F",
          "opacity": 1,
          "blur": 14,
          "glass": 0.5412698412698412,
          "places": [
            { "name": "Glasgow", "detail": "", "latitude": 55.86515, "longitude": -4.25763 },
            { "name": "South Lanarkshire", "detail": "", "latitude": 55.750171, "longitude": -4.165154 }
          ],
          "always_on_desktop": true,
          "sensors": true,
          "tray_meters": [ "cpu" ],
          "position": [ 1225.6, 27.2 ],
          "settings_position": [ 435.2, 90.4 ]
        }
        """;

    [Fact]
    public void ARealConfigReadsBack()
    {
        Config? config = JsonSerializer.Deserialize<Config>(Real);

        Assert.NotNull(config);
        Assert.Equal("South Lanarkshire", config!.City);
        Assert.Equal(55.74994275, config.Latitude);
        Assert.True(config.UseSystemLocation);
        Assert.Equal(2, config.Places.Count);
        Assert.Equal("Glasgow", config.Places[0].Name);
        Assert.True(config.Sensors);
        Assert.Equal(["cpu"], config.TrayMeters);
        Assert.Equal("#E5664F", config.Accent);
        Assert.Equal(1225.6, config.Position![0], 3);
    }

    [Fact]
    public void AConfigFromBeforeTheNewKeysStillReads()
    {
        // What the Linux card writes: none of the Windows-only keys.
        const string older = """
            { "city": "Oslo", "units": "F", "scale": 1.2, "theme": "dark",
              "opacity": 0.8, "blur": 26, "always_on_desktop": false }
            """;

        Config config = JsonSerializer.Deserialize<Config>(older)!;

        Assert.Equal("Oslo", config.City);
        Assert.Equal("F", config.Units);
        Assert.Equal(1.2, config.Scale);
        Assert.Empty(config.Places);            // absent, not broken
        Assert.Equal(1.0, config.Glass);        // the default, not zero
        Assert.Equal("system", config.Accent);  // follow Windows, not a guess
    }

    [Fact]
    public void RoundTripKeepsEverything()
    {
        Config before = JsonSerializer.Deserialize<Config>(Real)!;
        Config after = JsonSerializer.Deserialize<Config>(JsonSerializer.Serialize(before))!;

        Assert.Equal(before.City, after.City);
        Assert.Equal(before.Latitude, after.Latitude);
        Assert.Equal(before.Glass, after.Glass);
        Assert.Equal(before.Accent, after.Accent);
        Assert.Equal(before.Places.Count, after.Places.Count);
        Assert.Equal(before.Places[1].Longitude, after.Places[1].Longitude);
        Assert.Equal(before.TrayMeters, after.TrayMeters);
        Assert.Equal(before.Position, after.Position);
    }

    /// <summary>
    /// The keys are the contract with the Linux port, so a rename here is a
    /// silently broken config there.
    /// </summary>
    [Fact]
    public void TheKeysAreTheOnesTheSpecFixes()
    {
        string json = JsonSerializer.Serialize(new Config());

        foreach (string key in new[]
                 {
                     "city", "units", "scale", "use_system_location", "latitude",
                     "longitude", "theme", "opacity", "blur", "always_on_desktop",
                     "position", "settings_position", "glass", "places",
                     "sensors", "tray_meters", "accent",
                 })
        {
            Assert.Contains($"\"{key}\"", json);
        }
    }

    /// <summary>
    /// Computed properties used to be written into the file. Harmless to read
    /// back, but they made the config look like it had state it does not.
    /// </summary>
    [Fact]
    public void ComputedPropertiesStayOutOfTheFile()
    {
        var config = new Config();
        config.Remember(new SavedPlace { Name = "Glasgow", Latitude = 55.86, Longitude = -4.25 });

        string json = JsonSerializer.Serialize(config);

        Assert.DoesNotContain("ActivePlace", json);
        Assert.DoesNotContain("Label", json);
    }

    // -- the places list ---------------------------------------------------

    [Fact]
    public void RememberingAPlaceMakesItActive()
    {
        var config = new Config();
        var glasgow = new SavedPlace { Name = "Glasgow", Latitude = 55.86515, Longitude = -4.25763 };

        config.Remember(glasgow);

        Assert.Single(config.Places);
        Assert.Equal("Glasgow", config.City);
        Assert.Equal(55.86515, config.Latitude);
        Assert.NotNull(config.ActivePlace);
    }

    [Fact]
    public void RememberingTheSamePlaceTwiceAddsItOnce()
    {
        var config = new Config();
        config.Remember(new SavedPlace { Name = "Glasgow", Latitude = 55.86515, Longitude = -4.25763 });
        config.Remember(new SavedPlace { Name = "Glasgow", Latitude = 55.86520, Longitude = -4.25760 });

        Assert.Single(config.Places);
    }

    [Fact]
    public void ForgettingTheActivePlaceFallsBackToAnother()
    {
        var config = new Config();
        var glasgow = new SavedPlace { Name = "Glasgow", Latitude = 55.86515, Longitude = -4.25763 };
        var oslo = new SavedPlace { Name = "Oslo", Latitude = 59.91, Longitude = 10.75 };
        config.Remember(glasgow);
        config.Remember(oslo);

        config.Forget(oslo);

        Assert.Single(config.Places);
        Assert.Equal("Glasgow", config.City);
    }

    [Fact]
    public void PlacesWithinAKilometreAreTheSamePlace()
    {
        var place = new SavedPlace { Latitude = 55.86515, Longitude = -4.25763 };

        Assert.True(place.SameAs(55.86520, -4.25760));
        Assert.False(place.SameAs(55.90000, -4.25763));
    }
}
