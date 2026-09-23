using System.Diagnostics;
using System.IO;
using System.Text;

namespace Horizon.Services;

/// <summary>
/// A small rolling log beside the config.
///
/// `Debug.WriteLine` is invisible in a release build, which meant that when a
/// card came back up showing the default city there was nothing to look at:
/// the failure had already happened and left no trace. Anything worth a
/// Debug.WriteLine is worth a line here.
///
/// Capped and rolled by hand rather than pulling in a logging framework - this
/// is a weather widget, and one file of a quarter of a megabyte answers every
/// question anyone will ask of it.
/// </summary>
public static class Log
{
    private const long MaxBytes = 256 * 1024;
    private static readonly object Gate = new();
    private static bool _rolled;

    public static string FilePath => Path.Combine(Config.FolderPath, "horizon.log");

    private static string OldPath => Path.Combine(Config.FolderPath, "horizon.log.old");

    public static void Write(string message) => Append("     ", message);

    public static void Warn(string message) => Append("WARN ", message);

    public static void Error(string message, Exception? error = null) =>
        Append("ERROR", error is null ? message : $"{message}: {error.GetType().Name}: {error.Message}");

    /// <summary>The header every session starts with, so a log has a shape.</summary>
    public static void Session(string version, string note)
    {
        Append("     ", new string('-', 60));
        Append("     ", $"Horizon {version} starting, {Environment.OSVersion.VersionString}, " +
                        $"{(Elevation.IsElevated ? "elevated" : "normal")}");
        Append("     ", note);
    }

    private static void Append(string level, string message)
    {
        Debug.WriteLine($"horizon {level} {message}");
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Config.FolderPath);
                Roll();
                File.AppendAllText(FilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A log that cannot be written is not a reason to stop.
            Debug.WriteLine($"horizon: could not write the log: {error.Message}");
        }
    }

    /// <summary>
    /// One roll per session is enough. Checking the length on every line would
    /// stat the file hundreds of times an hour for a limit reached once.
    /// </summary>
    private static void Roll()
    {
        if (_rolled) return;
        _rolled = true;

        try
        {
            var file = new FileInfo(FilePath);
            if (!file.Exists || file.Length < MaxBytes) return;
            File.Move(FilePath, OldPath, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"horizon: could not roll the log: {error.Message}");
        }
    }
}
