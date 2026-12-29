using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using YtmWindows.Core.Remote;

namespace YtmWindows.Core.Settings;

/// <summary>Audio quality of the streams (yt-dlp format choice). High is Opus with ~290 kbit/s on a premium account.</summary>
public enum AudioQuality { High, Normal, Low }

/// <summary>Page that appears first after signing in.</summary>
public enum StartView { Home, Explore, Playlists, Liked, History }

/// <summary>Look of the app. Each name is a file in Styles/Designs of the app project.</summary>
public enum AppDesign { YouTube, Islands, Apple }

/// <summary>How many of the songs on screen are prepared before anyone clicks them.</summary>
public enum PreloadLevel { Off, Low, Medium, High }

/// <param name="VisibleSongs">Only the first songs on screen, counted from the top.</param>
/// <param name="SongsPerHour">Requests to YouTube at most; songs that are still known do not count.</param>
public readonly record struct PreloadLimits(int VisibleSongs, int SongsPerHour);

public static class PreloadLevels
{
    // yt-dlp's wiki puts YouTube's limit at about 2000 songs an hour for an account; clicks need some of that too
    public static PreloadLimits Limits(this PreloadLevel level) => level switch
    {
        PreloadLevel.Low => new(5, 60),
        PreloadLevel.Medium => new(20, 200),
        PreloadLevel.High => new(int.MaxValue, 600),
        _ => new(0, 0),
    };
}

public static class AudioQualityFormats
{
    // WebM/Opus stays preferred over m4a everywhere (sounds better at the same size).
    public static string YtDlpFormat(this AudioQuality quality) => quality switch
    {
        AudioQuality.Normal => "bestaudio[ext=webm][abr<=160]/bestaudio[abr<=160]/bestaudio[ext=webm]/bestaudio",
        AudioQuality.Low => "worstaudio[ext=webm]/worstaudio",
        _ => "bestaudio[ext=webm]/bestaudio[acodec=opus]/bestaudio",
    };
}

/// <summary>Settings of the app. Null for language/region means: those of the system.</summary>
public sealed record AppSettings
{
    public AudioQuality Quality { get; init; } = AudioQuality.High;
    public string? Language { get; init; }
    public string? Region { get; init; }
    /// <summary>Language of the interface as a BCP 47 tag ("en-US", "de-DE"). Null means: that of Windows, otherwise English.</summary>
    public string? UiLanguage { get; init; }
    public StartView Start { get; init; } = StartView.Home;
    public AppDesign Design { get; init; } = AppDesign.YouTube;
    /// <summary>Normalize the volume of the songs: turn loud songs down (as on the web, never up).</summary>
    public bool NormalizeVolume { get; init; } = true;
    /// <summary>Report played songs to YouTube (history, recommendations).</summary>
    public bool ReportPlayback { get; init; } = true;
    public bool Autoplay { get; init; } = true;
    /// <summary>Look up time-stamped lyrics on LRCLIB (sends artist, title and length there). Off: only YouTube's plain text.</summary>
    public bool SyncedLyrics { get; init; } = true;
    /// <summary>
    /// "Add to queue" plays before the rest of the album, playlist or mix (on, default, as in the YouTube Music app on phones)
    /// or only after its end, before autoplay (off).
    /// </summary>
    public bool QueueBeforeList { get; init; } = true;
    /// <summary>Prepare the songs on screen, so that they start at once.</summary>
    public PreloadLevel Preload { get; init; } = PreloadLevel.Medium;
    /// <summary>Disk space for the beginnings of songs in MB, see <see cref="CacheSizes"/>.</summary>
    public int SongCacheMegabytes { get; init; } = 1024;
    /// <summary>What the settings page offers.</summary>
    public static readonly int[] CacheSizes = [256, 512, 1024, 2048, 5120];
    /// <summary>The switch this was until 0.2.3 (home page only); read so that "off" stays off, no longer written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PrefetchHome { get; init; }
    /// <summary>What the player gets, in percent of the full amplitude. The slider stands elsewhere, see <see cref="VolumeCurve"/>.</summary>
    public double Volume { get; init; } = 80;
    /// <summary>Volume of the app in the mixer of Windows (0 to 1), see <see cref="Playback.MixerVolume"/>.</summary>
    public double MixerVolume { get; init; } = 1;
    /// <summary>The miniplayer stays above other windows.</summary>
    public bool MiniPlayerOnTop { get; init; } = true;
    /// <summary>Closing the window hides it and leaves the app in the notification area. Off by default: closing closes.</summary>
    public bool KeepInTray { get; init; }
    /// <summary>The user has been told once where the app goes then.</summary>
    public bool TrayHintShown { get; init; }
    /// <summary>Look for new releases in the background and download them (installed app only).</summary>
    public bool AutoUpdate { get; init; } = true;
    /// <summary>Show the playing song on the Discord profile. Off by default: other people see it.</summary>
    public bool DiscordPresence { get; init; }
    /// <summary>Let phones in the same network control the player with the YouTube Music app. Off by default: anyone there can ask to.</summary>
    public bool PhoneRemote { get; init; }
    /// <summary>What phones list in their cast menu. Null means: <see cref="DefaultPhoneName"/>.</summary>
    public string? PhoneName { get; init; }
    public const int MaxPhoneName = 40;
    /// <summary>Phones that may control the player, and those that may not even ask.</summary>
    public IReadOnlyList<KnownPhone> KnownPhones { get; init; } = [];
    /// <summary>The oldest ones go first. IDs may change with a new installation of the app on the phone.</summary>
    public const int MaxKnownPhones = 50;

    public static string DefaultPhoneName(string computer) => CleanName($"YTM {computer}")!;
    /// <summary>Side bar shown as the narrow strip (icons over text) in wide windows; narrow windows always use it.</summary>
    public bool SidebarCollapsed { get; init; }
    /// <summary>The questions of the first start are still open. Set by the app itself, so an existing user never sees them.</summary>
    public bool Onboarding { get; init; }
    /// <summary>The user has signed out, but the sign-in browser still knows the account; see <see cref="Auth.BrowserSignOut"/>.</summary>
    public bool ForgetBrowser { get; init; }

    /// <summary>Resets invalid values (e.g. from a file edited by hand) to the default.</summary>
    public AppSettings Sanitized() => this with
    {
        Quality = Enum.IsDefined(Quality) ? Quality : AudioQuality.High,
        Start = Enum.IsDefined(Start) ? Start : StartView.Home,
        Design = Enum.IsDefined(Design) ? Design : AppDesign.YouTube,
        Preload = PrefetchHome == false ? PreloadLevel.Off : Enum.IsDefined(Preload) ? Preload : PreloadLevel.Medium,
        PrefetchHome = null,
        SongCacheMegabytes = Math.Clamp(SongCacheMegabytes, CacheSizes[0], CacheSizes[^1]),
        Language = Clean(Language),
        Region = Clean(Region),
        PhoneName = CleanName(PhoneName),
        KnownPhones = CleanPhones(KnownPhones),
        UiLanguage = UiLanguage is { Length: >= 2 and <= 12 } u && u.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? u : null,
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, 100) : 80,
        MixerVolume = double.IsFinite(MixerVolume) ? Math.Clamp(MixerVolume, 0, 1) : 1,
    };

    /// <summary>The same list when nothing is wrong with it: a new one would count as a change.</summary>
    private static IReadOnlyList<KnownPhone> CleanPhones(IReadOnlyList<KnownPhone>? phones)
    {
        if (phones is null) return [];
        if (phones.Count <= MaxKnownPhones && phones.All(p => p is { Id.Length: > 0, Name: not null } && p.Name == (CleanName(p.Name) ?? ""))) return phones;
        return [.. phones.Where(p => p is { Id.Length: > 0 }).Select(p => p with { Name = CleanName(p.Name) ?? "" }).TakeLast(MaxKnownPhones)];
    }

    /// <summary>One line without odd characters, as it also goes into the answer to the search of the phone.</summary>
    public static string? CleanName(string? name)
    {
        if (name is null) return null;
        var text = string.Concat(name.EnumerateRunes().Where(r => !Rune.IsControl(r) && r != Rune.ReplacementChar).Take(MaxPhoneName)).Trim();
        return text.Length > 0 ? text : null;
    }

    private static string? Clean(string? code) =>
        code is { Length: 2 or 3 } c && c.All(char.IsAsciiLetter) ? c : null;
}

/// <summary>Reads and writes <see cref="AppSettings"/> as JSON in the data folder.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock _gate = new();

    public AppSettings Current { get; private set; } = new();

    /// <summary>There was no file when <see cref="Load"/> ran: a new installation, or nothing was ever changed.</summary>
    public bool IsNew { get; private set; }

    /// <summary>After every change (in the context of the caller of <see cref="Update"/>).</summary>
    public event Action<AppSettings>? Changed;

    public AppSettings Load()
    {
        IsNew = !File.Exists(path);
        try
        {
            if (!IsNew)
                Current = (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new()).Sanitized();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Log.Error("Could not read settings, using defaults", ex);
            Current = new();
        }
        return Current;
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings next;
        lock (_gate)
        {
            next = change(Current).Sanitized();
            if (next == Current) return;
            Current = next;
            Save(next);
        }
        Changed?.Invoke(next);
    }

    private void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not save settings", ex);
        }
    }
}

/// <summary>
/// Place of the volume slider (0…100) and what the player gets for it. The ear hears ratios, so with the amplitude itself on the
/// slider everything quiet would lie in the lowest few percent. The cube comes close to the ear and still ends in silence.
/// The settings keep the amplitude: files from before the curve, and older versions, stay as loud as they were.
/// </summary>
public static class VolumeCurve
{
    /// <summary>Factor 0…1 for the player.</summary>
    public static double Amplitude(double slider) => Math.Pow(Math.Clamp(slider, 0, 100) / 100, 3);

    /// <summary>Place of the slider for a factor, without the crumbs of the cube root.</summary>
    public static double Slider(double amplitude) => Math.Round(Math.Cbrt(Math.Clamp(amplitude, 0, 1)) * 100, 2);
}

/// <summary>Normalize volume: loud songs quieter, never louder (the player cannot go beyond 100 %).</summary>
public static class Loudness
{
    /// <summary>What YouTube Music compares songs with (loudnessTargetLkfs in its player answer).</summary>
    public const double TargetLkfs = -7;

    /// <summary>Factor 0…1 for the volume; <paramref name="loudnessDb"/> positive = louder than the reference level.</summary>
    public static double Gain(double? loudnessDb) =>
        loudnessDb is { } db && double.IsFinite(db) ? Math.Clamp(Math.Pow(10, -db / 20), 0.05, 1) : 1;
}
