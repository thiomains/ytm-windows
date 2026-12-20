using YtmWindows.Core.Models;

namespace YtmWindows.Core.Playback;

/// <summary>Eine Wiedergabeliste aus dem next-Endpunkt (Mix, Radio), die seitenweise nachgeladen wird.</summary>
public sealed class MixSource(string? videoId, string? playlistId, string? @params = null)
{
    private ContinuationToken? _continuation;

    /// <summary>Titel, zu dem der Mix gehört; seine Bewertung kommt mit der ersten Seite.</summary>
    public string? VideoId { get; } = videoId;
    /// <summary>Playlist der Liste; null, solange nur videoId + params sie beschreiben.</summary>
    public string? PlaylistId { get; private set; } = playlistId;
    public string? Params { get; } = @params;
    public bool HasStarted { get; private set; }
    public bool IsExhausted => HasStarted && _continuation is null;

    /// <summary>Mix zu einem Titel, wie ihn music.youtube.com nach einem einzeln gestarteten Song spielt.</summary>
    public static MixSource ForSong(string videoId) => new(videoId, MixIds.ForSong(videoId));

    public static MixSource From(MixEndpoint mix) => new(mix.VideoId, mix.PlaylistId, mix.Params);

    /// <summary>Nächste Seite oder null, wenn die Liste zu Ende ist.</summary>
    public async Task<UpNext?> LoadNextPageAsync(YouTubeMusicApi api, CancellationToken ct = default)
    {
        if (IsExhausted) return null;
        var page = _continuation is not null ? await api.GetUpNextContinuationAsync(PlaylistId, _continuation, ct)
            : PlaylistId is null && VideoId is not null ? await api.GetQueueAsync(VideoId, Params, ct)
            : await api.GetUpNextAsync(VideoId, PlaylistId, Params, ct);
        HasStarted = true;
        if (!string.IsNullOrEmpty(page.PlaylistId)) PlaylistId = page.PlaylistId;
        _continuation = page.Continuation;
        return page;
    }
}

/// <summary>Playlist-IDs, unter denen music.youtube.com Mixe abspielt.</summary>
public static class MixIds
{
    /// <summary>params, die das Web bei „Mix starten“ mitschickt.</summary>
    public const string Params = "wAEB";

    /// <summary>params von „Zufallsmix abspielen“: dieselbe Liste in zufälliger Reihenfolge.</summary>
    public const string ShuffleParams = "wAEB8gECKAE%3D";

    /// <summary>Mix zu einem Titel („Mix starten“ am Song, Mix nach einem Einzelsong).</summary>
    public static string ForSong(string videoId) => "RDAMVM" + videoId;

    /// <summary>Mix zu einer Playlist oder einem Album (OLAK5uy_…); ein VL vorn (Browse-ID) fällt weg.</summary>
    public static string ForPlaylist(string playlistId) =>
        "RDAMPL" + (playlistId.StartsWith("VL") ? playlistId[2..] : playlistId);
}

/// <summary>
/// Hält die Warteschlange gefüllt, sobald nur noch wenige Titel folgen: lädt beim Mix die nächsten Seiten
/// nach, und am Ende einer eigenen Liste hängt Autoplay ähnliche Titel an (Mix zum letzten Titel, wie der
/// Autoplay-Bereich im Web). Arbeitet ohne MediaPlayer, Ergebnisse kommen im Kontext des Aufrufers (UI-Thread).
/// </summary>
public sealed class QueueFeeder(YouTubeMusicApi api, LikeService likes, PlayQueue queue)
{
    /// <summary>Nachladen, sobald höchstens so viele Titel nach dem aktuellen folgen.</summary>
    public const int Lookahead = 2;

    private MixSource? _source;
    private bool _sourceIsAutoplay;
    private Task<bool>? _loading;
    private bool _autoplay = true;

    /// <summary>Zählt jeden Neustart der Warteschlange; Antworten für eine alte Liste werden verworfen.</summary>
    public int Generation { get; private set; }

    private int _chipRequest;

    public MixSource? Source => _source;

    /// <summary>Chips der laufenden Liste (Mix oder Autoplay), leer ohne.</summary>
    public IReadOnlyList<QueueChip> Chips { get; private set; } = [];
    public bool IsAutoplaySource => _sourceIsAutoplay;

    /// <summary>
    /// Autoplay (Standard an): Am Ende der eigenen Liste geht es mit ähnlichen Titeln weiter. Ausschalten
    /// entfernt die noch nicht gespielten Autoplay-Titel.
    /// </summary>
    public bool Autoplay
    {
        get => _autoplay;
        set
        {
            if (_autoplay == value) return;
            _autoplay = value;
            if (value) return;
            if (_sourceIsAutoplay) { _source = null; _sourceIsAutoplay = false; _loading = null; Chips = []; }
            queue.ClearAutoplay();
        }
    }

    /// <summary>Eigene Liste gestartet: kein Mix und kein Autoplay der alten Liste mehr dahinter.</summary>
    public void Reset()
    {
        Generation++;
        _source = null;
        _sourceIsAutoplay = false;
        _loading = null;
        Chips = [];
    }

    /// <summary>Hinter der Warteschlange läuft ab jetzt diese Liste weiter.</summary>
    public void Begin(MixSource source)
    {
        Reset();
        _source = source;
    }

    /// <summary>
    /// „Mix starten“: lädt die erste Seite des Mixes und ersetzt damit die Warteschlange (ohne Zufall).
    /// Bis die Antwort da ist, läuft die alte Liste weiter. Fehler beim Abruf gehen an den Aufrufer.
    /// </summary>
    /// <returns>false, wenn der Mix leer ist oder inzwischen eine andere Liste gestartet wurde.</returns>
    public async Task<bool> StartAsync(MixSource source, CancellationToken ct = default)
    {
        Begin(source);
        var generation = Generation;
        var page = await source.LoadNextPageAsync(api, ct);
        if (generation != Generation || page is null) return false;
        Chips = page.Chips ?? [];
        if (!queue.Start(page.Tracks, Math.Max(0, page.SelectedIndex), suggested: IsMix(source))) return false;
        if (source.VideoId is { } seed) likes.Remember(seed, page.CurrentLike);
        return true;
    }

    public bool NeedsMore =>
        queue.Current is not null && queue.Repeat == RepeatMode.Off && queue.Remaining <= Lookahead
        && (_source is { IsExhausted: false } || (_autoplay && !_sourceIsAutoplay));

    /// <summary>Lädt nach, falls nötig. Läuft schon ein Abruf, wird auf ihn gewartet.</summary>
    /// <returns>true, wenn neue Titel in der Warteschlange stehen.</returns>
    public Task<bool> FillAsync(CancellationToken ct = default)
    {
        // Nur ein laufender Abruf zählt: Endet er auf einem anderen Thread, bevor er unten gemerkt wird,
        // bliebe sonst ein fertiger Task stehen und jeder spätere Aufruf bekäme dessen alte Antwort.
        if (_loading is { IsCompleted: false } running) return running;
        if (!NeedsMore) return Task.FromResult(false);
        var task = FillCoreAsync(Generation, ct);
        if (!task.IsCompleted) _loading = task;
        return task;
    }

    private async Task<bool> FillCoreAsync(int generation, CancellationToken ct)
    {
        try
        {
            var source = CurrentOrAutoplaySource();
            // Seiten ohne neue Titel (alles schon in der Liste) überspringen, aber nicht endlos
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var first = !source.HasStarted;
                var page = await source.LoadNextPageAsync(api, ct);
                if (generation != Generation || _source != source || page is null) return false;
                // Bewertung des Starttitels gleich übernehmen, statt sie extra über next zu holen
                if (first && source.VideoId is { } seed) likes.Remember(seed, page.CurrentLike);
                if (first) Chips = page.Chips ?? [];

                var fresh = page.Tracks.Where(t => t.IsAvailable && !queue.Contains(t.VideoId))
                    .DistinctBy(t => t.VideoId).ToList();
                if (fresh.Count == 0) continue;
                if (_sourceIsAutoplay) queue.AppendAutoplay(fresh);
                else queue.Append(fresh, suggested: IsMix(source));
                return true;
            }
            return false;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Log.Error("Weitere Titel konnten nicht geladen werden", ex);
            return false;
        }
        finally
        {
            if (generation == Generation) _loading = null;
        }
    }

    /// <summary>
    /// Chip gewählt: Die kommenden vorgeschlagenen Titel kommen ab jetzt aus seiner Liste (die auch nachlädt).
    /// Fehler beim Abruf gehen an den Aufrufer.
    /// </summary>
    /// <returns>false, wenn nichts Neues kam oder inzwischen etwas anderes gewählt wurde.</returns>
    public async Task<bool> SelectChipAsync(QueueChip chip, CancellationToken ct = default)
    {
        var generation = Generation;
        var request = ++_chipRequest;
        var source = new MixSource(null, chip.PlaylistId, chip.Params);
        var page = await source.LoadNextPageAsync(api, ct);
        if (generation != Generation || request != _chipRequest || page is null || !Chips.Contains(chip)) return false;

        var before = Chips;
        Chips = [.. Chips.Select(c => c with { IsSelected = c == chip })];
        if (!queue.ReplaceUpcoming(page.Tracks, _sourceIsAutoplay))
        {
            Chips = before;
            return false;
        }
        _source = source; // eine noch laufende Antwort der alten Liste wird damit verworfen
        _loading = null;
        return true;
    }

    // Ein Mix oder Radio (RD…) schlägt vor; offizielle Playlists (RDCLAK…) und Alben sind ausgesuchte Listen
    private static bool IsMix(MixSource source) =>
        source.PlaylistId is { } id && id.StartsWith("RD") && !id.StartsWith("RDCLAK");

    /// <summary>Laufender Mix oder, wenn die Liste zu Ende geht, Autoplay zum letzten eigenen Titel.</summary>
    private MixSource CurrentOrAutoplaySource()
    {
        if (_source is { IsExhausted: false }) return _source;
        var seed = queue.Entries.Last(e => !e.IsAutoplay).Track.VideoId;
        _sourceIsAutoplay = true;
        return _source = MixSource.ForSong(seed);
    }
}
