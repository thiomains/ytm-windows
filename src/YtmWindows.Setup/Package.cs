using System.IO;
using System.Reflection;

namespace YtmWindows.Setup;

/// <summary>What this installer installs. The values are put in by the build (see the project file and tools/pack.ps1).</summary>
internal static class Package
{
    private static readonly Assembly Assembly = typeof(Package).Assembly;
    private static readonly Dictionary<string, string> Metadata =
        Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToDictionary(a => a.Key, a => a.Value);

    /// <summary>Velopack's name for the app; also the name of its folder.</summary>
    public static string Id => Metadata["PackId"];
    public static string Title => Metadata["PackTitle"];
    public static string Version { get; } =
        Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion.Split('+')[0];

    /// <summary>Size of the installed files, to show how far the installation is.</summary>
    public static long UnpackedBytes => long.Parse(Metadata["UnpackedBytes"]);

    /// <summary>Velopack's Setup.exe, or null in a build that is only for looking at the window.</summary>
    public static Stream? OpenPayload() => Assembly.GetManifestResourceStream("payload");
}
