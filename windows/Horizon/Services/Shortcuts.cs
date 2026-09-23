using System.Diagnostics;
using System.IO;

namespace Horizon.Services;

/// <summary>
/// Start menu and Desktop shortcuts.
///
/// The presence of the .lnk *is* the setting, the same way the registry value
/// is the autostart setting and the .desktop file is on Linux: it survives a
/// wiped config, and the user can see and delete it with Explorer.
///
/// Built through the shell's own scripting object rather than hand-rolled
/// IShellLink interop - it is three properties and a Save, and a shortcut is
/// not worth a page of COM declarations.
/// </summary>
public static class Shortcuts
{
    public enum Where
    {
        StartMenu,
        Desktop,
    }

    public static string PathFor(Where where)
    {
        string folder = where == Where.StartMenu
            ? Environment.GetFolderPath(Environment.SpecialFolder.Programs)
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(folder, "Horizon.lnk");
    }

    public static bool Exists(Where where) => File.Exists(PathFor(where));

    public static bool Set(Where where, bool wanted)
    {
        string path = PathFor(where);
        try
        {
            if (!wanted)
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }

            string? executable = Environment.ProcessPath;
            if (string.IsNullOrEmpty(executable)) return false;

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return false;

            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = executable;
            link.WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty;
            link.IconLocation = executable + ",0";
            link.Description = "Horizon - a weather card for the desktop";
            link.Save();

            // Save() reports nothing. A Desktop folder redirected somewhere
            // the process cannot write is the case that matters, and the only
            // way to know is to look.
            return File.Exists(path);
        }
        catch (Exception error)
        {
            Debug.WriteLine($"horizon: could not update {where} shortcut: {error.Message}");
            return false;
        }
    }
}
