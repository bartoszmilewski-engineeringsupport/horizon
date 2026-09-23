using System.Diagnostics;
using System.Security.Principal;

namespace Horizon.Services;

/// <summary>
/// Reading temperatures, fan speeds and package power means the
/// LibreHardwareMonitor kernel driver, and that means administrator rights.
///
/// Asking for them at every sign-in is not acceptable for a widget, and a Run
/// key entry pointing at an elevated app does exactly that: Windows shows a UAC
/// prompt each time. The way round it is a scheduled task that runs at logon
/// with highest privileges, which the Task Scheduler starts elevated without
/// prompting. Creating the task needs elevation once; after that, nothing.
/// </summary>
public static class Elevation
{
    public const string TaskName = "Horizon";

    public static bool IsElevated
    {
        get
        {
            try
            {
                using WindowsIdentity identity = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception error)
            {
                Debug.WriteLine($"horizon: could not read the token: {error.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// Start a second copy elevated and let this one go. The UAC prompt is the
    /// user's to accept; a refusal returns false and changes nothing.
    /// </summary>
    public static bool Relaunch(params string[] arguments)
    {
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable)) return false;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                Arguments = string.Join(' ', arguments),
                UseShellExecute = true,
                Verb = "runas",
            });
            return true;
        }
        catch (Exception error)
        {
            // Cancelling the prompt raises Win32Exception 1223. This used to
            // go to Debug.WriteLine, which is nowhere at all in a running
            // build - so a refused prompt looked exactly like a dead switch.
            Log.Warn($"elevation refused: {error.Message}");
            return false;
        }
    }

    // -- the logon task ----------------------------------------------------

    public static bool TaskExists() => Schtasks("/query", "/tn", TaskName) == 0;

    /// <summary>
    /// Create the logon task. Needs to be running elevated already, since a
    /// task asking for highest privileges cannot be registered without them.
    /// </summary>
    public static bool CreateTask()
    {
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable)) return false;

        return Schtasks(
            "/create",
            "/tn", TaskName,
            "/tr", $"\"{executable}\" --tray",
            "/sc", "onlogon",
            "/rl", "highest",
            "/f") == 0;
    }

    public static bool RemoveTask() => Schtasks("/delete", "/tn", TaskName, "/f") == 0;

    private static int Schtasks(params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("schtasks.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);

            using Process? process = Process.Start(start);
            if (process is null) return -1;
            process.WaitForExit(15000);
            return process.HasExited ? process.ExitCode : -1;
        }
        catch (Exception error)
        {
            Log.Warn($"schtasks failed: {error.Message}");
            return -1;
        }
    }
}
