using System.Diagnostics;
using YtmWindows.Core.Demo;

namespace YtmWindows.Core.Streams;

public enum JsRuntimeState { Missing, Outdated, Ready }

/// <summary>A JavaScript runtime on this PC; <paramref name="Name"/> is what yt-dlp calls it ("deno", "node").</summary>
/// <param name="Version">Null if the file does not say.</param>
public sealed record JsRuntime(string Name, string Path, Version? Version)
{
    /// <summary>Older ones are ignored by yt-dlp (yt_dlp/utils/_jsruntime.py).</summary>
    public static Version MinimumVersion(string name) => name == "deno" ? new(2, 3, 0) : new(22, 0, 0);

    /// <summary>An unknown version gets the benefit of the doubt.</summary>
    public bool IsSupported => Version is null || Version >= MinimumVersion(Name);

    public string DisplayName => Name == "deno" ? "Deno" : "Node.js";

    /// <summary>"Node.js 22.18.0"</summary>
    public override string ToString() => Version is null ? DisplayName : $"{DisplayName} {Version}";
}

/// <summary>
/// Whether yt-dlp can solve YouTube's JavaScript challenges. Without that nearly nothing plays with the sign-in: no
/// Premium quality and no private songs.
/// </summary>
/// <param name="Runtime">The one to use, or the outdated one.</param>
public sealed record JsRuntimeStatus(JsRuntimeState State, JsRuntime? Runtime = null)
{
    public static readonly JsRuntimeStatus Missing = new(JsRuntimeState.Missing);
    public bool IsReady => State == JsRuntimeState.Ready;

    /// <summary>For the log and error details, without the path (it can contain the user's name).</summary>
    public override string ToString() => State switch
    {
        JsRuntimeState.Missing => "not found",
        JsRuntimeState.Outdated => $"{Runtime} (too old, {JsRuntime.MinimumVersion(Runtime!.Name)} or later is needed)",
        _ => $"{Runtime}",
    };
}

public static class JsRuntimes
{
    private static readonly string[] Names = ["deno", "node"];

    public static JsRuntimeStatus Detect() =>
        DemoMode.IsOn ? DemoMode.JsRuntime : Detect(SearchFolders(), ReadVersion);

    /// <summary>Prefers Deno like yt-dlp, but a current Node.js comes before an outdated Deno.</summary>
    internal static JsRuntimeStatus Detect(IReadOnlyList<string> folders, Func<string, string, Version?> readVersion)
    {
        JsRuntime? outdated = null;
        foreach (var name in Names)
        {
            foreach (var folder in folders)
            {
                var path = Path.Combine(folder, name + ".exe");
                if (!File.Exists(path)) continue;
                var runtime = new JsRuntime(name, path, readVersion(name, path));
                if (runtime.IsSupported) return new(JsRuntimeState.Ready, runtime);
                outdated ??= runtime;
            }
        }
        return outdated is null ? JsRuntimeStatus.Missing : new(JsRuntimeState.Outdated, outdated);
    }

    /// <summary>
    /// The PATH of this process is as old as the process that started it, often Explorer. The current one from the
    /// registry and the usual folders find a runtime that was installed a minute ago.
    /// </summary>
    private static List<string> SearchFolders()
    {
        static string Special(Environment.SpecialFolder folder, params string[] rest) =>
            Path.Combine([Environment.GetFolderPath(folder), .. rest]);

        var paths = new[]
        {
            Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine),
        };
        return
        [
            .. paths.SelectMany(p => (p ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(p => p.Trim('"'))
                .Append(Special(Environment.SpecialFolder.UserProfile, ".deno", "bin"))
                .Append(Special(Environment.SpecialFolder.LocalApplicationData, "Microsoft", "WinGet", "Links"))
                .Append(Special(Environment.SpecialFolder.ProgramFiles, "nodejs"))
                .Where(Path.IsPathFullyQualified)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
    }

    /// <summary>From the file itself. Shims of version managers carry their own version, so the product must match.</summary>
    private static Version? ReadVersion(string name, string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductName?.StartsWith(name, StringComparison.OrdinalIgnoreCase) == true
                && Version.TryParse(info.ProductVersion?.Split('-', '+')[0], out var version) ? version : null;
        }
        catch (IOException) { return null; }
    }
}
