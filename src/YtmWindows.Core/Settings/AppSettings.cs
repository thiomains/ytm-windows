using System.Text.Json;
using System.Text.Json.Serialization;

namespace YtmWindows.Core.Settings;

/// <summary>Audioqualität der Streams (yt-dlp-Formatwahl). Hoch ist beim Premium-Konto Opus mit ~290 kbit/s.</summary>
public enum AudioQuality { High, Normal, Low }

/// <summary>Seite, die nach der Anmeldung zuerst erscheint.</summary>
public enum StartView { Home, Explore, Playlists, Liked, History }

public static class AudioQualityFormats
{
    // WebM/Opus bleibt überall vor m4a bevorzugt (klingt bei gleicher Größe besser).
    public static string YtDlpFormat(this AudioQuality quality) => quality switch
    {
        AudioQuality.Normal => "bestaudio[ext=webm][abr<=160]/bestaudio[abr<=160]/bestaudio[ext=webm]/bestaudio",
        AudioQuality.Low => "worstaudio[ext=webm]/worstaudio",
        _ => "bestaudio[ext=webm]/bestaudio[acodec=opus]/bestaudio",
    };
}

/// <summary>Einstellungen der App. Null bei Sprache/Region heißt: die des Systems.</summary>
public sealed record AppSettings
{
    public AudioQuality Quality { get; init; } = AudioQuality.High;
    public string? Language { get; init; }
    public string? Region { get; init; }
    /// <summary>Sprache der Oberfläche als BCP-47-Tag ("en-US", "de-DE"). Null heißt: die von Windows, sonst Englisch.</summary>
    public string? UiLanguage { get; init; }
    public StartView Start { get; init; } = StartView.Home;
    /// <summary>Lautstärke der Titel angleichen: laute Titel leiser stellen (wie im Web, nie lauter).</summary>
    public bool NormalizeVolume { get; init; } = true;
    /// <summary>Gehörte Titel an YouTube melden (Verlauf, Empfehlungen).</summary>
    public bool ReportPlayback { get; init; } = true;
    public bool Autoplay { get; init; } = true;
    /// <summary>Look up time-stamped lyrics on LRCLIB (sends artist, title and length there). Off: only YouTube's plain text.</summary>
    public bool SyncedLyrics { get; init; } = true;
    /// <summary>
    /// „In die Wiedergabeliste“ spielt vor dem Rest von Album, Playlist oder Mix (an) oder erst nach deren Ende,
    /// vor Autoplay (aus, Standard).
    /// </summary>
    public bool QueueBeforeList { get; init; }
    /// <summary>Die ersten Titel der Startseite schon beim Laden auflösen, damit sie sofort starten.</summary>
    public bool PrefetchHome { get; init; } = true;
    public double Volume { get; init; } = 80;
    /// <summary>Miniplayer liegt über anderen Fenstern.</summary>
    public bool MiniPlayerOnTop { get; init; } = true;
    /// <summary>Look for new releases in the background and download them (installed app only).</summary>
    public bool AutoUpdate { get; init; } = true;
    /// <summary>Side bar shown as the narrow strip (icons over text) in wide windows; narrow windows always use it.</summary>
    public bool SidebarCollapsed { get; init; }

    /// <summary>Ungültige Werte (z. B. aus einer von Hand bearbeiteten Datei) auf Standard zurücksetzen.</summary>
    public AppSettings Sanitized() => this with
    {
        Quality = Enum.IsDefined(Quality) ? Quality : AudioQuality.High,
        Start = Enum.IsDefined(Start) ? Start : StartView.Home,
        Language = Clean(Language),
        Region = Clean(Region),
        UiLanguage = UiLanguage is { Length: >= 2 and <= 12 } u && u.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') ? u : null,
        Volume = double.IsFinite(Volume) ? Math.Clamp(Volume, 0, 100) : 80,
    };

    private static string? Clean(string? code) =>
        code is { Length: 2 or 3 } c && c.All(char.IsAsciiLetter) ? c : null;
}

/// <summary>Liest und schreibt <see cref="AppSettings"/> als JSON im Datenordner.</summary>
public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock _gate = new();

    public AppSettings Current { get; private set; } = new();

    /// <summary>Nach jeder Änderung (im Kontext des Aufrufers von <see cref="Update"/>).</summary>
    public event Action<AppSettings>? Changed;

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(path))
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

/// <summary>Lautstärke angleichen: laute Titel leiser, nie lauter (der Player kann über 100 % nicht hinaus).</summary>
public static class Loudness
{
    /// <summary>Faktor 0…1 für die Lautstärke; <paramref name="loudnessDb"/> positiv = lauter als der Referenzpegel.</summary>
    public static double Gain(double? loudnessDb) =>
        loudnessDb is { } db && double.IsFinite(db) ? Math.Clamp(Math.Pow(10, -db / 20), 0.05, 1) : 1;
}
