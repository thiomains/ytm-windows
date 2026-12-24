using System.IO;
using Microsoft.Win32;

namespace YtmWindows.Setup;

/// <summary>
/// What Windows starts when the app is uninstalled. Velopack enters its own Update.exe there, with every installation and
/// every update, and that one asks and reports with plain system dialogs. This puts our window in its place. Also compiled
/// into the app, which does it after an update.
/// </summary>
internal static class UninstallEntry
{
    public const string FileName = "Uninstall.exe";
    public const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

    /// <param name="folder">Of the installation, with Update.exe in it.</param>
    public static void Register(string folder, string packId)
    {
        var program = Path.Combine(folder, "current", FileName);
        if (!File.Exists(program)) return;
        using var entry = Registry.CurrentUser.OpenSubKey($@"{KeyPath}\{packId}", writable: true);
        // QuietUninstallString stays: that is Velopack without any window
        entry?.SetValue("UninstallString", $"\"{program}\"");
    }
}
