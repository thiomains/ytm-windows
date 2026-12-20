using System.Text.Json.Nodes;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;
using YtmWindows.Core.Playback;

namespace YtmWindows.Core;

public enum LibrarySection { Playlists, Albums, Artists, Subscriptions }

/// <summary>Höhere API über dem InnerTube-Client.</summary>
public sealed class YouTubeMusicApi(InnerTubeClient client)
{
    public const string LikedMusicBrowseId = "VLLM";

    /// <summary>„Titel“ der Mediathek: alle gespeicherten Titel (nicht nur die mit Daumen hoch).</summary>
    public const string LibraryTitlesBrowseId = "FEmusic_liked_videos";

    public static string BrowseIdFor(LibrarySection section) => section switch
    {
        LibrarySection.Playlists => "FEmusic_liked_playlists",
        LibrarySection.Albums => "FEmusic_liked_albums",
        LibrarySection.Artists => "FEmusic_library_corpus_track_artists",
        LibrarySection.Subscriptions => "FEmusic_library_corpus_artists",
        _ => throw new ArgumentOutOfRangeException(nameof(section)),
    };

    public async Task<Account?> GetAccountAsync(CancellationToken ct = default)
    {
        using var doc = await client.PostAsync("account/account_menu", ct: ct).ConfigureAwait(false);
        return MusicParser.ParseAccount(doc.RootElement);
    }

    public async Task<Page<LibraryItem>> GetLibraryAsync(LibrarySection section, ContinuationToken? continuation = null,
        CancellationToken ct = default)
    {
        using var doc = continuation is null
            ? await client.BrowseAsync(BrowseIdFor(section), ct).ConfigureAwait(false)
            : await client.ContinueAsync("browse", continuation, ct).ConfigureAwait(false);
        return MusicParser.ParseLibraryPage(doc.RootElement);
    }

    /// <summary>
    /// Lädt alle Seiten eines Mediathek-Bereichs nacheinander. Mit <paramref name="sort"/> beginnt die erste Seite in
    /// dieser Reihenfolge; die Seiten tragen <see cref="Page{T}.Sorts"/> (die erste ist die maßgebliche).
    /// </summary>
    public async IAsyncEnumerable<Page<LibraryItem>> GetAllLibraryAsync(LibrarySection section, SortOption? sort = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ContinuationToken? next = null;
        var seen = new HashSet<string>();
        var first = true;
        do
        {
            Page<LibraryItem> page;
            if (first && sort is not null)
            {
                using var doc = await client.ContinueAsync("browse", sort.Reload, ct).ConfigureAwait(false);
                page = MusicParser.ParseLibraryPage(doc.RootElement);
            }
            else page = await GetLibraryAsync(section, next, ct).ConfigureAwait(false);
            first = false;
            yield return page;
            next = page.Continuation;
            if (next is not null && !seen.Add(next.Token)) break; // Schutz vor Endlosschleifen
        } while (next is not null);
    }

    public const string HomeBrowseId = "FEmusic_home";

    /// <summary>
    /// Startseite: Stimmungs-Chips, Regale und Fortsetzung. Mit <paramref name="chipParams"/> (aus
    /// <see cref="Chip.Params"/>) den Feed eines Chips, mit <paramref name="continuation"/> die nächsten Regale.
    /// Die Fortsetzung kennt den gewählten Chip selbst.
    /// </summary>
    public async Task<ShelfPage> GetHomeAsync(string? chipParams = null, ContinuationToken? continuation = null,
        CancellationToken ct = default)
    {
        using var doc = continuation is null
            ? await client.BrowseAsync(HomeBrowseId, chipParams, ct).ConfigureAwait(false)
            : await client.ContinueAsync("browse", continuation, ct).ConfigureAwait(false);
        return MusicParser.ParseShelfPage(doc.RootElement);
    }

    /// <summary>
    /// Suche: ohne <paramref name="params"/> „Alle“ (Top-Ergebnis, Regale), mit den Params eines Filter-Chips
    /// (<see cref="Chip.Params"/>) dessen Liste, mit denen einer Korrektur die ursprüngliche Anfrage.
    /// </summary>
    public async Task<SearchPage> SearchAsync(string query, string? @params = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["query"] = query };
        if (!string.IsNullOrEmpty(@params)) body["params"] = @params;
        using var doc = await client.PostAsync("search", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseSearchPage(doc.RootElement);
    }

    /// <summary>Weitere Treffer einer Filterliste (<see cref="Shelf.Continuation"/>).</summary>
    public async Task<Page<ShelfItem>> SearchMoreAsync(ContinuationToken continuation, CancellationToken ct = default)
    {
        using var doc = await client.ContinueAsync("search", continuation, ct).ConfigureAwait(false);
        return MusicParser.ParseSearchContinuation(doc.RootElement);
    }

    /// <summary>Vorschläge beim Tippen; mit leerer Eingabe der eigene Suchverlauf.</summary>
    public async Task<SearchSuggestions> GetSearchSuggestionsAsync(string input, CancellationToken ct = default)
    {
        using var doc = await client.PostAsync("music/get_search_suggestions", new JsonObject { ["input"] = input }, ct: ct)
            .ConfigureAwait(false);
        return MusicParser.ParseSearchSuggestions(doc.RootElement);
    }

    /// <summary>
    /// Eintrag aus dem Suchverlauf entfernen (<see cref="SearchSuggestion.FeedbackToken"/>). true, wenn YouTube ihn
    /// als verarbeitet meldet.
    /// </summary>
    public Task<bool> RemoveSearchHistoryAsync(string feedbackToken, CancellationToken ct = default) =>
        SendFeedbackAsync(feedbackToken, ct);

    /// <summary>
    /// Schickt ein Feedback-Token aus einem Menü (Kurzwahl anpinnen/lösen, Kein Interesse, Rückgängig). true, wenn
    /// YouTube es als verarbeitet meldet.
    /// </summary>
    public async Task<bool> SendFeedbackAsync(string feedbackToken, CancellationToken ct = default)
    {
        var body = new JsonObject { ["feedbackTokens"] = new JsonArray(feedbackToken) };
        using var doc = await client.PostAsync("feedback", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseFeedbackProcessed(doc.RootElement);
    }

    public const string HistoryBrowseId = "FEmusic_history";

    /// <summary>Künstler- oder Profilseite (UC…).</summary>
    public async Task<ArtistDetails> GetArtistAsync(string browseId, CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(browseId, ct).ConfigureAwait(false);
        return MusicParser.ParseArtist(doc.RootElement);
    }

    /// <summary>„Mehr“-Seite (Alben, Singles, Mixe für dich …): Raster oder Regale.</summary>
    public async Task<ShelfPage> GetShelfPageAsync(string browseId, string? @params = null, CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(browseId, @params, ct).ConfigureAwait(false);
        return MusicParser.ParseShelfPage(doc.RootElement);
    }

    public const string ChartsBrowseId = "FEmusic_charts";

    /// <summary>
    /// Charts. Ohne <paramref name="country"/> das Land des Kontos; sonst der <see cref="ChartCountry.Code"/>
    /// („ZZ“ = Global). Die Auswahl geht wie im Web als formData mit.
    /// </summary>
    public async Task<ChartsPage> GetChartsAsync(string? country = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["browseId"] = ChartsBrowseId };
        if (country is not null) body["formData"] = new JsonObject { ["selectedValues"] = new JsonArray(country) };
        using var doc = await client.PostAsync("browse", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseCharts(doc.RootElement);
    }

    /// <summary>Abonniert einen Kanal oder beendet das Abo.</summary>
    public async Task SetSubscriptionAsync(ArtistSubscription subscription, bool subscribe, CancellationToken ct = default)
    {
        var body = new JsonObject { ["channelIds"] = new JsonArray(subscription.ChannelId) };
        if (subscribe && subscription.Params is { } @params) body["params"] = @params;
        var endpoint = subscribe ? "subscription/subscribe" : "subscription/unsubscribe";
        using var _ = await client.PostAsync(endpoint, body, ct: ct).ConfigureAwait(false);
    }

    public async Task<TrackListPage> GetTrackListAsync(string browseId, string? @params = null, CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(browseId, @params, ct).ConfigureAwait(false);
        return browseId == HistoryBrowseId
            ? MusicParser.ParseHistory(doc.RootElement)
            : MusicParser.ParseTrackListPage(doc.RootElement);
    }

    /// <summary>Titelliste der Mediathek („Titel“) in einer anderen Reihenfolge (<see cref="TrackListPage.Sorts"/>).</summary>
    public async Task<TrackListPage> GetTrackListSortedAsync(SortOption sort, CancellationToken ct = default)
    {
        using var doc = await client.ContinueAsync("browse", sort.Reload, ct).ConfigureAwait(false);
        return MusicParser.ParseTrackListPage(doc.RootElement);
    }

    /// <summary>Verlauf, nach Gruppen (Heute, Gestern, …).</summary>
    public async Task<IReadOnlyList<HistoryGroup>> GetHistoryAsync(CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(HistoryBrowseId, ct).ConfigureAwait(false);
        return MusicParser.ParseHistoryGroups(doc.RootElement);
    }

    /// <summary>Entfernt einen Titel aus dem Verlauf (<see cref="Track.HistoryRemoveToken"/>).</summary>
    public Task<bool> RemoveFromHistoryAsync(string feedbackToken, CancellationToken ct = default) =>
        SendFeedbackAsync(feedbackToken, ct);

    /// <summary>
    /// Alle Titel eines Albums oder einer Playlist samt Fortsetzungen, für „Als Nächstes abspielen“ und
    /// „In die Wiedergabeliste“ im Kachel-Menü.
    /// </summary>
    public async Task<IReadOnlyList<Track>> GetAllTracksAsync(string browseId, CancellationToken ct = default)
    {
        var page = await GetTrackListAsync(browseId, ct: ct).ConfigureAwait(false);
        var tracks = page.Tracks.Items.ToList();
        var next = page.Tracks.Continuation;
        var seen = new HashSet<string>();
        while (next is not null && seen.Add(next.Token))
        {
            var more = await GetTrackListContinuationAsync(next, page.Header, ct).ConfigureAwait(false);
            tracks.AddRange(more.Items);
            next = more.Continuation;
        }
        return tracks;
    }

    /// <summary>
    /// Wiedergabeliste ab einem Titel über den next-Endpunkt. Ohne <paramref name="playlistId"/> wird der
    /// Mix zum Titel (RDAMVM + videoId) geladen. <paramref name="params"/> stammt aus Abspiel-Links der Antworten.
    /// </summary>
    public async Task<UpNext> GetUpNextAsync(string? videoId, string? playlistId = null, string? @params = null,
        CancellationToken ct = default)
    {
        if (videoId is null && playlistId is null) throw new ArgumentException("videoId oder playlistId ist nötig.");
        var body = NextBody(playlistId ?? "RDAMVM" + videoId, @params);
        if (videoId is not null) body["videoId"] = videoId;
        using var doc = await client.PostAsync("next", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseUpNext(doc.RootElement);
    }

    /// <summary>Songtext zu <see cref="UpNext.LyricsBrowseId"/>; null, wenn es keinen gibt.</summary>
    public async Task<Lyrics?> GetLyricsAsync(string browseId, CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(browseId, ct).ConfigureAwait(false);
        return MusicParser.ParseLyrics(doc.RootElement);
    }

    /// <summary>
    /// Wiedergabeliste ohne Playlist, wie das Web sie für „Alle abspielen“ an Song-Rastern schickt:
    /// nur der erste Titel und <paramref name="params"/> (enthält die Titel des Regals).
    /// </summary>
    public async Task<UpNext> GetQueueAsync(string videoId, string? @params, CancellationToken ct = default)
    {
        var body = NextBody(null, @params);
        body["videoId"] = videoId;
        using var doc = await client.PostAsync("next", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseUpNext(doc.RootElement);
    }

    /// <summary>Weitere Titel einer Wiedergabeliste (Mixe sind endlos).</summary>
    public async Task<UpNext> GetUpNextContinuationAsync(string? playlistId, ContinuationToken token,
        CancellationToken ct = default)
    {
        var body = NextBody(playlistId, null);
        body["continuation"] = token.Token;
        using var doc = await client.PostAsync("next", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseUpNext(doc.RootElement);
    }

    /// <summary>
    /// Ziel für „Mix starten“ zu einer Seite: Playlists (VL…) und Alben mit bekannter Playlist ohne Abruf,
    /// sonst aus dem Kopf der Seite (Künstler: Mix-Knopf, Album: „Mix starten“ bzw. Abspiel-Knopf).
    /// <paramref name="playPlaylistId"/> ist die Playlist hinter dem Abspiel-Knopf einer Kachel (bei Künstlern ignoriert).
    /// </summary>
    public async Task<MixEndpoint?> GetMixAsync(string browseId, string? playPlaylistId = null, CancellationToken ct = default)
    {
        var isArtist = browseId.StartsWith("UC") || browseId.StartsWith("MPLA");
        if (!isArtist && !string.IsNullOrEmpty(playPlaylistId))
            return new MixEndpoint(MixIds.ForPlaylist(playPlaylistId), Params: MixIds.Params);
        if (browseId.StartsWith("VL")) return new MixEndpoint(MixIds.ForPlaylist(browseId), Params: MixIds.Params);

        // Künstler aus der Mediathek (MPLA + Kanal-ID) haben den Mix-Knopf nur auf der Künstlerseite
        var id = browseId.StartsWith("MPLA") ? browseId[4..] : browseId;
        using var doc = await client.BrowseAsync(id, ct).ConfigureAwait(false);
        return MusicParser.ParseMixEndpoint(doc.RootElement);
    }

    /// <summary>Statistik-URLs eines Titels aus dem player-Endpunkt (Streams kommen weiter von yt-dlp).</summary>
    public async Task<PlaybackTracking?> GetPlaybackTrackingAsync(string videoId, CancellationToken ct = default)
    {
        using var doc = await client.PostAsync("player", new JsonObject { ["videoId"] = videoId }, ct: ct).ConfigureAwait(false);
        return MusicParser.ParsePlaybackTracking(doc.RootElement);
    }

    /// <summary>Lautheit des Titels in dB (positiv = lauter als der Referenzpegel), null wenn unbekannt.</summary>
    public async Task<double?> GetLoudnessDbAsync(string videoId, CancellationToken ct = default)
    {
        using var doc = await client.PostAsync("player", new JsonObject { ["videoId"] = videoId }, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseLoudnessDb(doc.RootElement);
    }

    /// <summary>
    /// Meldet eine Wiedergabe an YouTube, damit sie im Verlauf erscheint und Empfehlungen mitlernen: holt die
    /// Statistik-URLs über player und ruft sie auf wie der Browser (Start + bisher gehörte Zeit).
    /// </summary>
    /// <returns>false, wenn die player-Antwort keine Statistik-URLs enthielt.</returns>
    public async Task<bool> ReportPlaybackAsync(string videoId, double playedSeconds, CancellationToken ct = default)
    {
        if (await GetPlaybackTrackingAsync(videoId, ct).ConfigureAwait(false) is not { } tracking) return false;
        var cpn = PlaybackStats.NewCpn();
        await client.PingAsync(PlaybackStats.PlaybackUrl(tracking, cpn), ct).ConfigureAwait(false);
        if (PlaybackStats.WatchtimeUrl(tracking, cpn, playedSeconds) is { } watchtime)
            await client.PingAsync(watchtime, ct).ConfigureAwait(false);
        return true;
    }

    private static JsonObject NextBody(string? playlistId, string? @params)
    {
        var body = new JsonObject
        {
            ["isAudioOnly"] = true,
            ["enablePersistentPlaylistPanel"] = true,
            ["tunerSettingValue"] = "AUTOMIX_SETTING_NORMAL",
        };
        if (playlistId is not null) body["playlistId"] = playlistId;
        if (!string.IsNullOrEmpty(@params)) body["params"] = @params;
        return body;
    }

    /// <summary>Bewertet einen Titel (Daumen hoch/runter) oder nimmt die Bewertung zurück.</summary>
    public async Task RateAsync(string videoId, LikeStatus status, CancellationToken ct = default)
    {
        var endpoint = status switch
        {
            LikeStatus.Like => "like/like",
            LikeStatus.Dislike => "like/dislike",
            _ => "like/removelike",
        };
        var body = new JsonObject { ["target"] = new JsonObject { ["videoId"] = videoId } };
        using var _ = await client.PostAsync(endpoint, body, ct: ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Seite zu einer Browse-ID aus einem Link. Die Playlist eines Albums (VLOLAK5uy_…) liefert nur Titel ohne
    /// Seitenkopf; dafür kommt die Albumseite (MPRE…) zurück, die in den Titelzeilen steht. Sonst die ID selbst.
    /// </summary>
    public async Task<string> ResolvePageAsync(string browseId, CancellationToken ct = default)
    {
        if (!browseId.StartsWith("VLOLAK")) return browseId;
        var page = await GetTrackListAsync(browseId, ct: ct).ConfigureAwait(false);
        return page.Tracks.Items.Select(t => t.Album?.BrowseId).FirstOrDefault(id => id?.StartsWith("MPRE") == true)
               ?? browseId;
    }

    /// <summary>Speichert ein Album oder eine Playlist in der Mediathek bzw. entfernt sie wieder.</summary>
    public async Task SetSavedAsync(string playlistId, bool save, CancellationToken ct = default)
    {
        var body = new JsonObject { ["target"] = new JsonObject { ["playlistId"] = playlistId } };
        using var _ = await client.PostAsync(save ? "like/like" : "like/removelike", body, ct: ct).ConfigureAwait(false);
    }

    // ---------- Eigene Playlists (3B) ----------

    /// <summary>Titel pro Anfrage beim Anlegen und Hinzufügen; 160 auf einmal gingen im Test, die Grenze ist unbekannt.</summary>
    public const int PlaylistBatchSize = 100;

    /// <summary>
    /// Legt eine Playlist an, optional gleich mit Titeln (z. B. die Warteschlange, Duplikate bleiben). Lange Listen
    /// gehen in Blöcken zu <see cref="PlaylistBatchSize"/>.
    /// </summary>
    public async Task<CreatedPlaylist> CreatePlaylistAsync(string title, string? description, PlaylistPrivacy privacy,
        IReadOnlyList<string>? videoIds = null, CancellationToken ct = default)
    {
        var body = new JsonObject
        {
            ["title"] = title,
            ["description"] = description ?? "",
            ["privacyStatus"] = MusicParser.PrivacyValue(privacy),
        };
        var first = videoIds?.Take(PlaylistBatchSize).ToList() ?? [];
        if (first.Count > 0) body["videoIds"] = new JsonArray(first.Select(v => (JsonNode)v).ToArray());
        using var doc = await client.PostAsync("playlist/create", body, ct: ct).ConfigureAwait(false);
        var created = MusicParser.ParseCreatedPlaylist(doc.RootElement)
                      ?? throw new InnerTubeException("Die Playlist wurde nicht angelegt.");
        if (videoIds is { Count: > PlaylistBatchSize })
        {
            PlaylistEditResult rest;
            try
            {
                rest = await AddToPlaylistAsync(created.PlaylistId, videoIds.Skip(PlaylistBatchSize).ToList(),
                    allowDuplicates: true, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Die Playlist gibt es schon; das soll der Aufrufer wissen, statt „nicht angelegt“ zu melden
                rest = new PlaylistEditResult(PlaylistEditStatus.Failed, ex.Message);
            }
            if (!rest.Succeeded)
                created = created with { IncompleteMessage = rest.Message ?? "Nicht alle Titel kamen in die neue Playlist." };
        }
        return created;
    }

    /// <summary>Eigene Playlists für den Dialog „Zu Playlist hinzufügen“ (zuerst „Musik, die ich mag“).</summary>
    public async Task<IReadOnlyList<PlaylistTarget>> GetPlaylistTargetsAsync(string videoId, CancellationToken ct = default)
    {
        var body = new JsonObject { ["videoIds"] = new JsonArray(videoId) };
        using var doc = await client.PostAsync("playlist/get_add_to_playlist", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseAddToPlaylist(doc.RootElement);
    }

    /// <summary>
    /// Hängt Titel an eine Playlist an. Steht einer schon drin, lehnt YouTube ab (<see cref="PlaylistEditStatus.Duplicate"/>);
    /// mit <paramref name="allowDuplicates"/> kommt er trotzdem dazu (wie „Trotzdem hinzufügen“ im Web). Lange Listen
    /// gehen in Blöcken; der erste abgelehnte Block beendet den Vorgang (<see cref="PlaylistEditResult.NotAdded"/>).
    /// </summary>
    public async Task<PlaylistEditResult> AddToPlaylistAsync(string playlistId, IReadOnlyList<string> videoIds,
        bool allowDuplicates = false, CancellationToken ct = default)
    {
        var added = new List<string>();
        PlaylistEditResult? last = null;
        var sent = 0;
        foreach (var chunk in videoIds.Chunk(PlaylistBatchSize))
        {
            last = await EditPlaylistAsync(playlistId, chunk.Select(v => new JsonObject
            {
                ["action"] = "ACTION_ADD_VIDEO",
                ["addedVideoId"] = v,
                ["dedupeOption"] = allowDuplicates ? "DEDUPE_OPTION_SKIP" : "DEDUPE_OPTION_CHECK",
            }), ct).ConfigureAwait(false);
            if (!last.Succeeded) return last with { NotAdded = videoIds.Skip(sent).ToList() };
            added.AddRange(last.AddedSetVideoIds ?? []);
            sent += chunk.Length;
        }
        return (last ?? new PlaylistEditResult(PlaylistEditStatus.Succeeded)) with { AddedSetVideoIds = added };
    }

    /// <summary>Entfernt einen Platz (<see cref="Track.SetVideoId"/>) aus einer Playlist.</summary>
    public Task<PlaylistEditResult> RemoveFromPlaylistAsync(string playlistId, string videoId, string setVideoId,
        CancellationToken ct = default) =>
        EditPlaylistAsync(playlistId, [new JsonObject
        {
            ["action"] = "ACTION_REMOVE_VIDEO",
            ["setVideoId"] = setVideoId,
            ["removedVideoId"] = videoId,
        }], ct);

    /// <summary>
    /// Verschiebt einen Platz vor <paramref name="beforeSetVideoId"/>; ohne Nachfolger ans Ende der Playlist.
    /// </summary>
    public Task<PlaylistEditResult> MoveInPlaylistAsync(string playlistId, string setVideoId, string? beforeSetVideoId,
        CancellationToken ct = default)
    {
        var action = new JsonObject { ["action"] = "ACTION_MOVE_VIDEO_BEFORE", ["setVideoId"] = setVideoId };
        if (beforeSetVideoId is not null) action["movedSetVideoIdSuccessor"] = beforeSetVideoId;
        return EditPlaylistAsync(playlistId, [action], ct);
    }

    /// <summary>Ändert Titel, Beschreibung und Sichtbarkeit; was null ist, bleibt.</summary>
    public Task<PlaylistEditResult> EditPlaylistDetailsAsync(string playlistId, string? title, string? description,
        PlaylistPrivacy? privacy, CancellationToken ct = default)
    {
        var actions = new List<JsonObject>();
        if (title is not null) actions.Add(new() { ["action"] = "ACTION_SET_PLAYLIST_NAME", ["playlistName"] = title });
        if (description is not null)
            actions.Add(new() { ["action"] = "ACTION_SET_PLAYLIST_DESCRIPTION", ["playlistDescription"] = description });
        if (privacy is { } p)
            actions.Add(new() { ["action"] = "ACTION_SET_PLAYLIST_PRIVACY", ["playlistPrivacy"] = MusicParser.PrivacyValue(p) });
        return EditPlaylistAsync(playlistId, actions, ct);
    }

    /// <summary>Löscht eine eigene Playlist.</summary>
    public async Task DeletePlaylistAsync(string playlistId, CancellationToken ct = default)
    {
        using var _ = await client.PostAsync("playlist/delete", new JsonObject { ["playlistId"] = playlistId }, ct: ct)
            .ConfigureAwait(false);
    }

    private async Task<PlaylistEditResult> EditPlaylistAsync(string playlistId, IEnumerable<JsonObject> actions,
        CancellationToken ct)
    {
        var body = new JsonObject { ["playlistId"] = playlistId, ["actions"] = new JsonArray(actions.ToArray<JsonNode>()) };
        using var doc = await client.PostAsync("browse/edit_playlist", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParsePlaylistEdit(doc.RootElement);
    }

    public async Task<Page<Track>> GetTrackListContinuationAsync(ContinuationToken token, TrackListHeader? header,
        CancellationToken ct = default)
    {
        using var doc = await client.ContinueAsync("browse", token, ct).ConfigureAwait(false);
        return MusicParser.ParseTrackContinuation(doc.RootElement, header);
    }
}
