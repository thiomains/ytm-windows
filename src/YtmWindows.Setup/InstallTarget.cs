using System.IO;
using System.Text.RegularExpressions;

namespace YtmWindows.Setup;

public enum TargetState
{
    /// <summary>Not there yet, or empty.</summary>
    Free,
    /// <summary>The app is in it, and installing replaces it.</summary>
    Installed,
    /// <summary>Holds files that are not ours.</summary>
    Foreign,
}

/// <summary>
/// The folder the app goes to. Velopack's Setup.exe, run silently, answers "The folder is not empty, overwrite it?" with
/// yes and deletes everything in it, so this class decides which folders it may be pointed at.
/// </summary>
public sealed class InstallTarget
{
    private InstallTarget(string folder, TargetState state, string? installedVersion = null, bool isDefault = false)
    {
        Folder = folder;
        State = state;
        InstalledVersion = installedVersion;
        // The default folder carries the name of our package: whatever is in it was left behind by an installation
        CanInstall = isDefault || state != TargetState.Foreign;
    }

    public string Folder { get; }
    public TargetState State { get; }
    public bool CanInstall { get; }

    /// <summary>Null unless the app is <see cref="TargetState.Installed"/>.</summary>
    public string? InstalledVersion { get; }

    /// <summary>The folder Velopack uses by itself.</summary>
    public static InstallTarget Default(string localAppData, string packId)
    {
        var target = Inspect(Path.Combine(localAppData, packId), packId);
        return new(target.Folder, target.State, target.InstalledVersion, isDefault: true);
    }

    /// <summary>
    /// Where the app goes when the user picks <paramref name="chosen"/>: into a folder of its own in there, or over the
    /// installation that was picked.
    /// </summary>
    public static InstallTarget InsideOf(string chosen, string packId)
    {
        var picked = Inspect(chosen, packId);
        return picked.State == TargetState.Installed || Path.GetFileName(picked.Folder).Equals(packId, StringComparison.OrdinalIgnoreCase)
            ? picked : Inspect(Path.Combine(picked.Folder, packId), packId);
    }

    /// <summary>Looks at exactly this folder.</summary>
    public static InstallTarget Inspect(string folder, string packId)
    {
        // Without the backslash at the end, which would escape the quote behind it on the command line
        folder = Path.GetFullPath(folder);
        if (folder != Path.GetPathRoot(folder)) folder = folder.TrimEnd(Path.DirectorySeparatorChar);

        if (File.Exists(folder)) return new(folder, TargetState.Foreign);
        if (!Directory.Exists(folder)) return new(folder, TargetState.Free);
        try
        {
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) return new(folder, TargetState.Free);
            var version = ReadVersion(folder, packId);
            return new(folder, version is null ? TargetState.Foreign : TargetState.Installed, version);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new(folder, TargetState.Foreign);
        }
    }

    /// <summary>From the manifest that Velopack leaves next to the program.</summary>
    private static string? ReadVersion(string folder, string packId)
    {
        var manifest = Path.Combine(folder, "current", "sq.version");
        if (!File.Exists(Path.Combine(folder, "Update.exe")) || !File.Exists(manifest)) return null;
        var text = File.ReadAllText(manifest);
        return Value("id") == packId ? Value("version") : null;

        string? Value(string name)
        {
            var match = Regex.Match(text, $@"<{name}>\s*([^<]*?)\s*</{name}>");
            return match.Success ? match.Groups[1].Value : null;
        }
    }
}
