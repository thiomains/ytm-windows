using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace YtmWindows.Setup;

internal sealed class InstallException(string message, bool isAboutFolder = false) : Exception(message)
{
    /// <summary>Another folder would help.</summary>
    public bool IsAboutFolder { get; } = isAboutFolder;
}

/// <summary>
/// Runs Velopack's Setup.exe, which this program carries, without its own window. Velopack does the installation itself:
/// files, shortcuts, the entry under "Installed apps", and putting the old version back if something goes wrong.
/// </summary>
internal static class Installer
{
    private const long Reserve = 50_000_000; // what Velopack wants on top

    public static string LogFile { get; } = Path.Combine(Path.GetTempPath(), Package.Id + "-setup.log");

    private static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Package.Title + ".lnk");
    public static bool HasDesktopShortcut => File.Exists(DesktopShortcut);

    /// <summary>The existing installation wherever it is, else the usual folder.</summary>
    public static InstallTarget FindTarget()
    {
        using var entry = Registry.CurrentUser.OpenSubKey($@"{UninstallEntry.KeyPath}\{Package.Id}");
        if (entry?.GetValue("InstallLocation") is string { Length: > 0 } folder
            && InstallTarget.Inspect(folder, Package.Id) is { State: TargetState.Installed } existing) return existing;
        return InstallTarget.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Package.Id);
    }

    /// <param name="progress">From 0 to 1.</param>
    public static async Task RunAsync(InstallTarget target, bool desktopShortcut, IProgress<double> progress)
    {
        // Looked at again: the choice may be a while ago
        if (!target.CanInstall || (target.State == TargetState.Free && InstallTarget.Inspect(target.Folder, Package.Id).State == TargetState.Foreign))
            throw new InstallException(Texts.FolderNotEmpty(target.Folder), isAboutFolder: true);
        await Task.Run(() => { CheckWritable(target.Folder); CheckSpace(target.Folder); });

        var temp = Path.Combine(Path.GetTempPath(), $"{Package.Id}-setup-{Guid.NewGuid():N}");
        try
        {
            const double unpacked = 0.12, installed = 0.97;
            var setup = await ExtractAsync(temp, new Progress<double>(p => progress.Report(p * unpacked)));
            var started = DateTime.UtcNow;
            using var process = Start(setup, $"--silent --installto \"{target.Folder}\" --log \"{LogFile}\"");
            var exited = Task.Run(process.WaitForExit);
            while (await Task.WhenAny(exited, Task.Delay(120)) != exited)
            {
                var done = await Task.Run(() => InstalledShare(target.Folder, started));
                progress.Report(unpacked + (done * (installed - unpacked)));
            }
            var result = InstallTarget.Inspect(target.Folder, Package.Id);
            if (process.ExitCode != 0 || result.InstalledVersion != Package.Version) throw new InstallException(Texts.Failed(LastError()));
        }
        finally { Delete(temp); }

        // Velopack always makes one. It does not come back with an update: those leave shortcuts alone that are gone
        if (!desktopShortcut) TryDelete(DesktopShortcut);
        UninstallEntry.Register(target.Folder, Package.Id);
        progress.Report(1);
    }

    /// <summary>For scripts and package managers: the same arguments as Velopack's Setup.exe, no window.</summary>
    public static int RunSilently(string arguments)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"{Package.Id}-setup-{Guid.NewGuid():N}");
        try
        {
            using var process = Start(ExtractAsync(temp, null).GetAwaiter().GetResult(), arguments);
            process.WaitForExit();
            if (FindTarget() is { State: TargetState.Installed } target) UninstallEntry.Register(target.Folder, Package.Id);
            return process.ExitCode;
        }
        finally { Delete(temp); }
    }

    public static void StartApp(string folder)
    {
        var current = Path.Combine(folder, "current");
        Process.Start(new ProcessStartInfo(Path.Combine(current, "YtmWindows.exe")) { WorkingDirectory = current, UseShellExecute = false });
    }

    public static Process Start(string file, string arguments) =>
        Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true });

    private static async Task<string> ExtractAsync(string folder, IProgress<double>? progress)
    {
        using var payload = Package.OpenPayload() ?? throw new InstallException("This build carries no app (see tools/pack.ps1).");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Setup.exe");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
        var buffer = new byte[1 << 20];
        int read;
        while ((read = await payload.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
        {
            await file.WriteAsync(buffer, 0, read).ConfigureAwait(false);
            progress?.Report((double)payload.Position / payload.Length);
        }
        return path;
    }

    /// <summary>Velopack says nothing when it is silent, so this looks at how much of the app is there already.</summary>
    private static double InstalledShare(string folder, DateTime started)
    {
        var current = new DirectoryInfo(Path.Combine(folder, "current"));
        try
        {
            // An older one is the version that is about to be replaced
            if (!current.Exists || current.CreationTimeUtc < started || Package.UnpackedBytes <= 0) return 0;
            var bytes = current.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            return Math.Min(1, (double)bytes / Package.UnpackedBytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static void CheckWritable(string folder)
    {
        // The folders that this check creates go again: an empty one left behind would be strange if it fails
        var missing = new Stack<string>();
        for (var f = folder; f is not null && !Directory.Exists(f); f = Path.GetDirectoryName(f)) missing.Push(f);
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InstallException(Texts.FolderNotWritable(folder), isAboutFolder: true);
        }
        finally
        {
            foreach (var created in missing.Reverse())
            {
                try { Directory.Delete(created); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { break; }
            }
        }
    }

    private static void CheckSpace(string folder)
    {
        using var payload = Package.OpenPayload();
        var needed = Package.UnpackedBytes + (payload?.Length ?? 0) + Reserve;
        long free;
        try { free = new DriveInfo(Path.GetPathRoot(folder)).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return; } // a network share
        if (free < needed) throw new InstallException(Texts.NoSpace(Path.GetPathRoot(folder), needed, free), isAboutFolder: true);
    }

    public static void ShowLog()
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{LogFile}\"") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>What Velopack wrote about the failure.</summary>
    public static string? LastError()
    {
        try
        {
            using var log = new StreamReader(new FileStream(LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            var line = log.ReadToEnd().Split('\n').LastOrDefault(l => l.Contains("[ERROR]"));
            return line?.Substring(line.IndexOf("[ERROR]", StringComparison.Ordinal) + "[ERROR]".Length).Trim();
        }
        catch (IOException) { return null; }
    }

    public static void Delete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a virus scanner still has it open
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
