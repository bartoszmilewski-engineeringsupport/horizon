using System.Diagnostics;
using System.Windows.Media;
using Microsoft.Win32;

namespace Horizon.Design;

/// <summary>
/// What Windows is wearing.
///
/// The card takes its colours from design-tokens.json, because it is a picture
/// of the sky and has to look the same on both platforms. The settings window
/// is a different thing: it is a settings window, and the controls in it should
/// be the ones the user already knows, in the accent colour they chose.
/// </summary>
public static class SystemTheme
{
    private static Color? _accent;
    private static Color? _chosen;

    /// <summary>
    /// The highlight colour the app draws with: the one the user picked in
    /// Horizon's settings, or - by default, and this is the default on purpose
    /// - the one they picked in Personalisation.
    /// </summary>
    public static Color Accent => _chosen ?? SystemAccent;

    /// <summary>
    /// The accent colour from Personalisation, whatever the app is set to use.
    /// WinRT answers with exactly what the Settings app uses; the DWM registry
    /// value is the fallback for when that is unavailable.
    /// </summary>
    public static Color SystemAccent
    {
        get
        {
            _accent ??= Read();
            return _accent.Value;
        }
    }

    /// <summary>Whether the app is following Windows rather than a chosen colour.</summary>
    public static bool FollowsSystem => _chosen is null;

    /// <summary>
    /// Take the accent from config: "system", empty or anything unparseable
    /// means follow Windows. Unparseable falls back rather than throwing
    /// because this value comes out of a file a user can edit.
    /// </summary>
    public static void Use(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting) ||
            setting.Trim().Equals("system", StringComparison.OrdinalIgnoreCase))
        {
            _chosen = null;
            return;
        }

        try
        {
            Color colour = Palette.Parse(setting);
            _chosen = Color.FromRgb(colour.R, colour.G, colour.B);
        }
        catch (Exception error)
        {
            Debug.WriteLine($"horizon: accent \"{setting}\" is not a colour: {error.Message}");
            _chosen = null;
        }
    }

    /// <summary>The setting that would reproduce the current accent.</summary>
    public static string Setting =>
        _chosen is { } colour ? $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}" : "system";

    /// <summary>
    /// Forget the accent Windows reported, after the user has changed it in
    /// Personalisation. A colour chosen here is not a system reading and
    /// survives.
    /// </summary>
    public static void Forget() => _accent = null;

    private static Color Read()
    {
        try
        {
            Windows.UI.Color accent = new Windows.UI.ViewManagement.UISettings()
                .GetColorValue(Windows.UI.ViewManagement.UIColorType.Accent);
            return Color.FromArgb(accent.A, accent.R, accent.G, accent.B);
        }
        catch (Exception error)
        {
            Debug.WriteLine($"horizon: no accent from WinRT: {error.Message}");
        }

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("ColorizationColor") is int packed)
            {
                // Stored as 0xAARRGGBB, which is the order we want anyway.
                return Color.FromRgb(
                    (byte)((packed >> 16) & 0xFF),
                    (byte)((packed >> 8) & 0xFF),
                    (byte)(packed & 0xFF));
            }
        }
        catch (Exception error)
        {
            Debug.WriteLine($"horizon: no accent from the registry: {error.Message}");
        }

        // The Windows default, for a machine that will not say.
        return Color.FromRgb(0x00, 0x78, 0xD4);
    }
}
