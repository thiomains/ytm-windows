using System.Text.Json;
using System.Text.Json.Nodes;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;
using YtmWindows.Core.Playback;

namespace YtmWindows.Core;

public enum LibrarySection { Playlists, Albums, Artists, Subscriptions }

/// <summary>Higher-level API on top of the InnerTube client.</summary>
public sealed class YouTubeMusicApi(InnerTubeClient client)
{
    public const string LikedMusicBrowseId = "VLLM";

    /// <summary>"Songs" of the library: all saved songs (not only those with a thumbs up).</summary>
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
        using var doc = await client.PostAsync("account/account_menu", ct: ct, acceptSignedOut: true).ConfigureAwait(false);
        return MusicParser.ParseAccount(doc.RootElement);
    }

    public async Task<Page<LibraryItem>> GetLibraryAsync(LibrarySection section, ContinuationToken? continuation = null,
        CancellationToken ct = default)
    {
        using var doc = continuation is null
            ? await client.BrowseAsync(BrowseIdFor(section), ct).ConfigureAwait(false)
            : await client.ContinueAsync("browse", continuation, ct).ConfigureAwait(false);
        var page = MusicParser.ParseLibraryPage(doc.RootElement);
        if (continuation is null) TellIfEmpty($"{section} in the library", page, doc);
        return page;
    }

    /// <summary>
    /// "My playlists are empty" can mean that there is nothing or that YouTube sends it in a way the parsers do not know. The log
    /// tells which, with the names of the parts of the answer and nothing of what is in them.
    /// </summary>
    private static void TellIfEmpty<T>(string what, Page<T> page, JsonDocument doc)
    {
        if (page.Items.Count == 0 && page.Continuation is null) Log.Info($"No entries for {what}, the answer has: {MusicParser.Outline(doc.RootElement)}");
    }

    /// <summary>
    /// Loads all pages of a library section one after the other. With <paramref name="sort"/> the first page starts in
    /// that order; the pages carry <see cref="Page{T}.Sorts"/> (the first one is authoritative).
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
            if (next is not null && !seen.Add(next.Token)) break; // guard against endless loops
        } while (next is not null);
    }

    public const string HomeBrowseId = "FEmusic_home";

    /// <summary>
    /// Start page: mood chips, shelves and continuation. With <paramref name="chipParams"/> (from
    /// <see cref="Chip.Params"/>) the feed of a chip, with <paramref name="continuation"/> the next shelves.
    /// The continuation knows the chosen chip itself.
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
    /// Search: without <paramref name="params"/> "All" (top result, shelves), with the params of a filter chip
    /// (<see cref="Chip.Params"/>) its list, with those of a correction the original query.
    /// </summary>
    public async Task<SearchPage> SearchAsync(string query, string? @params = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["query"] = query };
        if (!string.IsNullOrEmpty(@params)) body["params"] = @params;
        using var doc = await client.PostAsync("search", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseSearchPage(doc.RootElement);
    }

    /// <summary>More hits of a filter list (<see cref="Shelf.Continuation"/>).</summary>
    public async Task<Page<ShelfItem>> SearchMoreAsync(ContinuationToken continuation, CancellationToken ct = default)
    {
        using var doc = await client.ContinueAsync("search", continuation, ct).ConfigureAwait(false);
        return MusicParser.ParseSearchContinuation(doc.RootElement);
    }

    /// <summary>Suggestions while typing; with empty input the user's search history.</summary>
    public async Task<SearchSuggestions> GetSearchSuggestionsAsync(string input, CancellationToken ct = default)
    {
        using var doc = await client.PostAsync("music/get_search_suggestions", new JsonObject { ["input"] = input }, ct: ct)
            .ConfigureAwait(false);
        return MusicParser.ParseSearchSuggestions(doc.RootElement);
    }

    /// <summary>
    /// Removes an entry from the search history (<see cref="SearchSuggestion.FeedbackToken"/>). true if YouTube
    /// reports it as processed.
    /// </summary>
    public Task<bool> RemoveSearchHistoryAsync(string feedbackToken, CancellationToken ct = default) =>
        SendFeedbackAsync(feedbackToken, ct);

    /// <summary>
    /// Sends a feedback token from a menu (pin to/remove from speed dial, not interested, undo). true if
    /// YouTube reports it as processed.
    /// </summary>
    public async Task<bool> SendFeedbackAsync(string feedbackToken, CancellationToken ct = default)
    {
        var body = new JsonObject { ["feedbackTokens"] = new JsonArray(feedbackToken) };
        using var doc = await client.PostAsync("feedback", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseFeedbackProcessed(doc.RootElement);
    }

    public const string HistoryBrowseId = "FEmusic_history";

    /// <summary>Artist or profile page (UC…).</summary>
    public async Task<ArtistDetails> GetArtistAsync(string browseId, CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(browseId, ct).ConfigureAwait(false);
        return MusicParser.ParseArtist(doc.RootElement);
    }

    /// <summary>"More" page (albums, singles, mixes for you …): grid or shelves.</summary>
    public async Task<ShelfPage> GetShelfPageAsync(string browseId, string? @params = null, CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(browseId, @params, ct).ConfigureAwait(false);
        return MusicParser.ParseShelfPage(doc.RootElement);
    }

    public const string ChartsBrowseId = "FEmusic_charts";

    /// <summary>
    /// Charts. Without <paramref name="country"/> the country of the account; otherwise the <see cref="ChartCountry.Code"/>
    /// ("ZZ" = Global). The selection goes along as formData, as on the web.
    /// </summary>
    public async Task<ChartsPage> GetChartsAsync(string? country = null, CancellationToken ct = default)
    {
        var body = new JsonObject { ["browseId"] = ChartsBrowseId };
        if (country is not null) body["formData"] = new JsonObject { ["selectedValues"] = new JsonArray(country) };
        using var doc = await client.PostAsync("browse", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseCharts(doc.RootElement);
    }

    /// <summary>Subscribes to a channel or ends the subscription.</summary>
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
        var page = browseId == HistoryBrowseId
            ? MusicParser.ParseHistory(doc.RootElement)
            : MusicParser.ParseTrackListPage(doc.RootElement);
        TellIfEmpty(browseId switch
        {
            HistoryBrowseId => "the history",
            LikedMusicBrowseId => "the liked songs",
            LibraryTitlesBrowseId => "the saved songs",
            _ when browseId.StartsWith("VL", StringComparison.Ordinal) => "a playlist",
            _ when browseId.StartsWith("MPRE", StringComparison.Ordinal) => "an album",
            _ => "a list of songs",
        }, page.Tracks, doc);
        return page;
    }

    /// <summary>Song list of the library ("Songs") in another order (<see cref="TrackListPage.Sorts"/>).</summary>
    public async Task<TrackListPage> GetTrackListSortedAsync(SortOption sort, CancellationToken ct = default)
    {
        using var doc = await client.ContinueAsync("browse", sort.Reload, ct).ConfigureAwait(false);
        return MusicParser.ParseTrackListPage(doc.RootElement);
    }

    /// <summary>History by group (today, yesterday, …).</summary>
    public async Task<IReadOnlyList<HistoryGroup>> GetHistoryAsync(CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(HistoryBrowseId, ct).ConfigureAwait(false);
        return MusicParser.ParseHistoryGroups(doc.RootElement);
    }

    /// <summary>Removes a song from the history (<see cref="Track.HistoryRemoveToken"/>).</summary>
    public Task<bool> RemoveFromHistoryAsync(string feedbackToken, CancellationToken ct = default) =>
        SendFeedbackAsync(feedbackToken, ct);

    /// <summary>
    /// All songs of an album or a playlist including continuations, for "Play next" and
    /// "Add to queue" in the tile menu.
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
    /// Playlist from a song on through the next endpoint. Without <paramref name="playlistId"/> the
    /// mix for the song (RDAMVM + videoId) is loaded. <paramref name="params"/> comes from play links in the responses.
    /// </summary>
    public async Task<UpNext> GetUpNextAsync(string? videoId, string? playlistId = null, string? @params = null,
        CancellationToken ct = default)
    {
        if (videoId is null && playlistId is null) throw new ArgumentException("videoId or playlistId is required.");
        var body = NextBody(playlistId ?? "RDAMVM" + videoId, @params);
        if (videoId is not null) body["videoId"] = videoId;
        using var doc = await client.PostAsync("next", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseUpNext(doc.RootElement);
    }

    /// <summary>Lyrics for <see cref="UpNext.LyricsBrowseId"/>; null if there are none.</summary>
    public async Task<Lyrics?> GetLyricsAsync(string browseId, CancellationToken ct = default)
    {
        using var doc = await client.BrowseAsync(browseId, ct).ConfigureAwait(false);
        return MusicParser.ParseLyrics(doc.RootElement);
    }

    /// <summary>
    /// Playlist without a playlist ID, as the web sends it for "Play all" on song grids:
    /// only the first song and <paramref name="params"/> (contains the songs of the shelf).
    /// </summary>
    public async Task<UpNext> GetQueueAsync(string videoId, string? @params, CancellationToken ct = default)
    {
        var body = NextBody(null, @params);
        body["videoId"] = videoId;
        using var doc = await client.PostAsync("next", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseUpNext(doc.RootElement);
    }

    /// <summary>Titles, artists and covers for IDs that come without them (from a phone).</summary>
    public async Task<IReadOnlyList<Track>> GetTracksAsync(IEnumerable<string> videoIds, CancellationToken ct = default)
    {
        var tracks = new List<Track>();
        foreach (var part in videoIds.Distinct().Chunk(100))
        {
            var body = new JsonObject { ["videoIds"] = new JsonArray([.. part.Select(id => (JsonNode)id)]) };
            using var doc = await client.PostAsync("music/get_queue", body, ct: ct).ConfigureAwait(false);
            tracks.AddRange(MusicParser.ParseQueueTracks(doc.RootElement));
        }
        return tracks;
    }

    /// <summary>More songs of a playlist (mixes are endless).</summary>
    public async Task<UpNext> GetUpNextContinuationAsync(string? playlistId, ContinuationToken token,
        CancellationToken ct = default)
    {
        var body = NextBody(playlistId, null);
        body["continuation"] = token.Token;
        using var doc = await client.PostAsync("next", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseUpNext(doc.RootElement);
    }

    /// <summary>
    /// Target for "Start mix" for a page: playlists (VL…) and albums with a known playlist without a request,
    /// otherwise from the header of the page (artist: mix button, album: "Start mix" or play button).
    /// <paramref name="playPlaylistId"/> is the playlist behind the play button of a tile (ignored for artists).
    /// </summary>
    public async Task<MixEndpoint?> GetMixAsync(string browseId, string? playPlaylistId = null, CancellationToken ct = default)
    {
        var isArtist = browseId.StartsWith("UC") || browseId.StartsWith("MPLA");
        if (!isArtist && !string.IsNullOrEmpty(playPlaylistId))
            return new MixEndpoint(MixIds.ForPlaylist(playPlaylistId), Params: MixIds.Params);
        if (browseId.StartsWith("VL")) return new MixEndpoint(MixIds.ForPlaylist(browseId), Params: MixIds.Params);

        // Artists from the library (MPLA + channel ID) have the mix button only on the artist page
        var id = browseId.StartsWith("MPLA") ? browseId[4..] : browseId;
        using var doc = await client.BrowseAsync(id, ct).ConfigureAwait(false);
        return MusicParser.ParseMixEndpoint(doc.RootElement);
    }

    /// <summary>Statistics URLs of a song from the player endpoint (streams still come from yt-dlp).</summary>
    public async Task<PlaybackTracking?> GetPlaybackTrackingAsync(string videoId, CancellationToken ct = default)
    {
        using var doc = await client.PostAsync("player", new JsonObject { ["videoId"] = videoId }, ct: ct).ConfigureAwait(false);
        return MusicParser.ParsePlaybackTracking(doc.RootElement);
    }

    /// <summary>Loudness of the song in dB (positive = louder than the reference level), null if unknown.</summary>
    public async Task<double?> GetLoudnessDbAsync(string videoId, CancellationToken ct = default)
    {
        using var doc = await client.PostAsync("player", new JsonObject { ["videoId"] = videoId }, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseLoudnessDb(doc.RootElement);
    }

    /// <summary>
    /// Reports a playback to YouTube so that it appears in the history and recommendations learn from it: fetches the
    /// statistics URLs through player and calls them like the browser (start + time listened so far).
    /// </summary>
    /// <returns>false if the player response contained no statistics URLs.</returns>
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

    /// <summary>Rates a song (thumbs up/down) or takes the rating back.</summary>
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
    /// Page for a browse ID from a link. The playlist of an album (VLOLAK5uy_…) only returns songs without a
    /// page header; for it the album page (MPRE…) that is in the song rows is returned. Otherwise the ID itself.
    /// </summary>
    public async Task<string> ResolvePageAsync(string browseId, CancellationToken ct = default)
    {
        if (!browseId.StartsWith("VLOLAK")) return browseId;
        var page = await GetTrackListAsync(browseId, ct: ct).ConfigureAwait(false);
        return page.Tracks.Items.Select(t => t.Album?.BrowseId).FirstOrDefault(id => id?.StartsWith("MPRE") == true)
               ?? browseId;
    }

    /// <summary>Saves an album or a playlist to the library or removes it again.</summary>
    public async Task SetSavedAsync(string playlistId, bool save, CancellationToken ct = default)
    {
        var body = new JsonObject { ["target"] = new JsonObject { ["playlistId"] = playlistId } };
        using var _ = await client.PostAsync(save ? "like/like" : "like/removelike", body, ct: ct).ConfigureAwait(false);
    }

    // ---------- Eigene Playlists (3B) ----------

    /// <summary>Songs per request when creating and adding; 160 at once worked in a test, the limit is unknown.</summary>
    public const int PlaylistBatchSize = 100;

    /// <summary>
    /// Creates a playlist, optionally with songs right away (e.g. the queue, duplicates stay). Long lists
    /// go in blocks of <see cref="PlaylistBatchSize"/>.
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
                      ?? throw new InnerTubeException("The playlist was not created.");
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
                // The playlist exists already; the caller should know that instead of reporting "not created"
                rest = new PlaylistEditResult(PlaylistEditStatus.Failed, ex.Message);
            }
            if (!rest.Succeeded)
                created = created with { IncompleteMessage = rest.Message ?? "" };
        }
        return created;
    }

    /// <summary>Own playlists for the "Add to playlist" dialog ("Liked music" first).</summary>
    public async Task<IReadOnlyList<PlaylistTarget>> GetPlaylistTargetsAsync(string videoId, CancellationToken ct = default)
    {
        var body = new JsonObject { ["videoIds"] = new JsonArray(videoId) };
        using var doc = await client.PostAsync("playlist/get_add_to_playlist", body, ct: ct).ConfigureAwait(false);
        return MusicParser.ParseAddToPlaylist(doc.RootElement);
    }

    /// <summary>
    /// Appends songs to a playlist. If one is already in it, YouTube refuses (<see cref="PlaylistEditStatus.Duplicate"/>);
    /// with <paramref name="allowDuplicates"/> it is added nevertheless (like "Add anyway" on the web). Long lists
    /// go in blocks; the first rejected block ends the operation (<see cref="PlaylistEditResult.NotAdded"/>).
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

    /// <summary>Removes an entry (<see cref="Track.SetVideoId"/>) from a playlist.</summary>
    public Task<PlaylistEditResult> RemoveFromPlaylistAsync(string playlistId, string videoId, string setVideoId,
        CancellationToken ct = default) =>
        EditPlaylistAsync(playlistId, [new JsonObject
        {
            ["action"] = "ACTION_REMOVE_VIDEO",
            ["setVideoId"] = setVideoId,
            ["removedVideoId"] = videoId,
        }], ct);

    /// <summary>
    /// Moves an entry before <paramref name="beforeSetVideoId"/>; without a successor to the end of the playlist.
    /// </summary>
    public Task<PlaylistEditResult> MoveInPlaylistAsync(string playlistId, string setVideoId, string? beforeSetVideoId,
        CancellationToken ct = default)
    {
        var action = new JsonObject { ["action"] = "ACTION_MOVE_VIDEO_BEFORE", ["setVideoId"] = setVideoId };
        if (beforeSetVideoId is not null) action["movedSetVideoIdSuccessor"] = beforeSetVideoId;
        return EditPlaylistAsync(playlistId, [action], ct);
    }

    /// <summary>Changes title, description and visibility; what is null stays.</summary>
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

    /// <summary>Deletes an own playlist.</summary>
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
