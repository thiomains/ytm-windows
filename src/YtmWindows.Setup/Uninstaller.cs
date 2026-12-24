using System.Diagnostics;
using System.IO;

namespace YtmWindows.Setup;

/// <summary>Removes the app with Velopack's Update.exe, without its dialogs, and the data of the user if they agree.</summary>
internal static class Uninstaller
{
    private static string TempPrefix => Package.Id + "-uninstall-";

    /// <summary>Same rule as <c>App.DataDirectory</c>.</summary>
    public static string DataFolder { get; } = Environment.GetEnvironmentVariable("YTM_DATA_DIR") is { Length: > 0 } custom
        ? Path.GetFullPath(custom)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YtmWindows");

    /// <summary>
    /// Goes on in a copy outside of the installation, because the folder with this program is about to be deleted. The copy
    /// cannot delete itself; the next one does it.
    /// </summary>
    public static void ContinueInCopy()
    {
        var program = Process.GetCurrentProcess().MainModule.FileName;
        var folder = Path.GetDirectoryName(Path.GetDirectoryName(program))!; // above "current"
        var temp = Path.GetTempPath();
        foreach (var old in Directory.GetDirectories(temp, TempPrefix + "*")) Installer.Delete(old);
        var copy = Path.Combine(Directory.CreateDirectory(Path.Combine(temp, TempPrefix + Guid.NewGuid().ToString("N"))).FullName, UninstallEntry.FileName);
        File.Copy(program, copy);
        // Nobody may work in a folder that has to go
        Process.Start(new ProcessStartInfo(copy, $"--uninstall \"{folder}\"") { UseShellExecute = false, WorkingDirectory = temp });
    }

    /// <summary>Returns false if the app is gone but not all of the data.</summary>
    public static async Task<bool> RunAsync(string folder, bool deleteData)
    {
        await Task.Run(() =>
        {
            // Every app made with Velopack has an Update.exe that would uninstall it
            if (InstallTarget.Inspect(folder, Package.Id).State != TargetState.Installed) throw new InstallException(Texts.NothingToUninstall(folder));
            using var process = Installer.Start(Path.Combine(folder, "Update.exe"), $"--uninstall --silent --log \"{Installer.LogFile}\"");
            process.WaitForExit();
            if (process.ExitCode != 0 || InstallTarget.Inspect(folder, Package.Id).State == TargetState.Installed)
                throw new InstallException(Texts.UninstallFailed(Installer.LastError()));
        });
        return !deleteData || await DeleteDataAsync();
    }

    private static async Task<bool> DeleteDataAsync()
    {
        // The browser of the sign-in and yt-dlp notice a moment later that the app is gone
        for (var attempt = 0; attempt < 10 && Directory.Exists(DataFolder); attempt++)
        {
            if (attempt > 0) await Task.Delay(500);
            await Task.Run(() => Installer.Delete(DataFolder));
        }
        return !Directory.Exists(DataFolder);
    }
}
