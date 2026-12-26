using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

/// <summary>Own playlists (3B) against real, shortened responses of a test playlist.</summary>
public class PlaylistEditTests
{
    private static JsonDocument Fixture(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    private static string FixtureText(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static (YouTubeMusicApi Api, InnerTubeClientTests.CapturingHandler Handler) Api(string answer = "{}")
    {
        var handler = new InnerTubeClientTests.CapturingHandler(answer);
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler),
            new SessionService(new InnerTubeClientTests.NullStore())));
        return (api, handler);
    }

    [Fact]
    public void Own_playlist_has_edit_info_and_set_video_ids()
    {
        using var doc = Fixture("playlist_own.json");
        var page = MusicParser.ParseTrackListPage(doc.RootElement);

        var edit = page.Header!.Edit!;
        Assert.Equal("PLtestliste01", edit.PlaylistId);
        Assert.Equal("ytm-windows Test", edit.Title);
        Assert.Equal("Testliste", edit.Description);
        Assert.Equal(PlaylistPrivacy.Private, edit.Privacy);
        Assert.True(edit.CanReorder);
        Assert.Equal("ytm-windows Test", page.Header.Title);

        // The same song is in it twice, each time as an entry of its own
        var tracks = page.Tracks.Items;
        Assert.Equal(4, tracks.Count);
        Assert.All(tracks, t => Assert.NotNull(t.SetVideoId));
        Assert.Equal(4, tracks.Select(t => t.SetVideoId).Distinct().Count());
        Assert.Equal(2, tracks.Count(t => t.VideoId == "JXmyDJpZhAw"));
    }

    [Theory]
    [InlineData("playlist.json")]
    [InlineData("playlist_liked.json")]
    [InlineData("album.json")]
    public void Other_pages_are_not_editable(string fixture)
    {
        using var doc = Fixture(fixture);
        Assert.Null(MusicParser.ParseTrackListPage(doc.RootElement).Header?.Edit);
    }

    [Fact]
    public void Add_dialog_lists_liked_music_first_then_own_playlists()
    {
        using var doc = Fixture("playlist_add_dialog.json");
        var targets = MusicParser.ParseAddToPlaylist(doc.RootElement);

        Assert.True(targets[0].IsLikedMusic);
        Assert.Equal("Musik, die ich mag", targets[0].Title);
        Assert.True(targets.Count > 2);
        Assert.All(targets.Skip(1), t => Assert.False(t.IsLikedMusic));
        Assert.All(targets, t => Assert.NotNull(t.Subtitle));
        Assert.Contains(targets, t => t.PlaylistId == "PLtestliste01");
        Assert.All(targets, t => Assert.NotEmpty(t.Thumbnails));
    }

    [Fact]
    public void Successful_add_returns_new_place_and_header()
    {
        using var doc = Fixture("playlist_edit_add.json");
        var result = MusicParser.ParsePlaylistEdit(doc.RootElement);

        Assert.True(result.Succeeded);
        Assert.Single(result.AddedSetVideoIds!);
        Assert.Equal("ytm-windows Test", result.Header?.Title);
    }

    [Fact]
    public void Duplicate_is_reported_with_the_web_message()
    {
        using var doc = Fixture("playlist_edit_add_duplicate.json");
        var result = MusicParser.ParsePlaylistEdit(doc.RootElement);

        Assert.Equal(PlaylistEditStatus.Duplicate, result.Status);
        Assert.Equal("Dieser Titel ist schon in der Playlist enthalten", result.Message);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Failed_without_message_is_a_failure()
    {
        using var doc = JsonDocument.Parse("""{"status":"STATUS_FAILED"}""");
        var result = MusicParser.ParsePlaylistEdit(doc.RootElement);
        Assert.Equal(PlaylistEditStatus.Failed, result.Status);
    }

    [Fact]
    public void Details_edit_returns_new_title_description_and_privacy()
    {
        using var doc = Fixture("playlist_edit_meta.json");
        var edit = MusicParser.ParsePlaylistEdit(doc.RootElement).Header!.Edit!;

        Assert.Equal("ytm-windows Test 2", edit.Title);
        Assert.Equal("Neue Beschreibung", edit.Description);
        Assert.Equal(PlaylistPrivacy.Unlisted, edit.Privacy);
    }

    [Fact]
    public void Created_playlist_has_id_and_tile()
    {
        using var doc = Fixture("playlist_create.json");
        var created = MusicParser.ParseCreatedPlaylist(doc.RootElement)!;

        Assert.Equal("PLtestliste01", created.PlaylistId);
        Assert.Equal("VLPLtestliste01", created.Item!.BrowseId);
        Assert.Equal("ytm-windows Test", created.Item.Title);
        Assert.Equal(LibraryItemKind.Playlist, created.Item.Kind);
    }

    [Fact]
    public async Task Create_sends_title_privacy_and_videos()
    {
        var (api, handler) = Api(FixtureText("playlist_create.json"));

        var created = await api.CreatePlaylistAsync("Neu", null, PlaylistPrivacy.Unlisted, ["a", "b"]);

        Assert.Equal("PLtestliste01", created.PlaylistId);
        var (url, body) = handler.Requests.Single();
        Assert.Contains("/playlist/create", url);
        Assert.Equal("Neu", body.GetProperty("title").GetString());
        Assert.Equal("", body.GetProperty("description").GetString());
        Assert.Equal("UNLISTED", body.GetProperty("privacyStatus").GetString());
        Assert.Equal(["a", "b"], body.GetProperty("videoIds").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public async Task Create_without_videos_sends_none()
    {
        var (api, handler) = Api(FixtureText("playlist_create.json"));
        await api.CreatePlaylistAsync("Neu", "Text", PlaylistPrivacy.Private);
        Assert.False(handler.Requests[0].Body.TryGetProperty("videoIds", out _));
        Assert.Equal("PRIVATE", handler.Requests[0].Body.GetProperty("privacyStatus").GetString());
    }

    [Fact]
    public async Task Add_checks_for_duplicates_unless_allowed()
    {
        var (api, handler) = Api(FixtureText("playlist_edit_add.json"));

        await api.AddToPlaylistAsync("PL1", ["v1"]);
        await api.AddToPlaylistAsync("PL1", ["v1", "v2"], allowDuplicates: true);

        var first = handler.Requests[0];
        Assert.Contains("/browse/edit_playlist", first.Url);
        Assert.Equal("PL1", first.Body.GetProperty("playlistId").GetString());
        var action = first.Body.GetProperty("actions")[0];
        Assert.Equal("ACTION_ADD_VIDEO", action.GetProperty("action").GetString());
        Assert.Equal("v1", action.GetProperty("addedVideoId").GetString());
        Assert.Equal("DEDUPE_OPTION_CHECK", action.GetProperty("dedupeOption").GetString());

        var second = handler.Requests[1].Body.GetProperty("actions");
        Assert.Equal(2, second.GetArrayLength());
        Assert.All(second.EnumerateArray(), a => Assert.Equal("DEDUPE_OPTION_SKIP", a.GetProperty("dedupeOption").GetString()));
    }

    [Fact]
    public async Task Remove_move_and_details_send_the_web_actions()
    {
        var (api, handler) = Api("""{"status":"STATUS_SUCCEEDED"}""");

        await api.RemoveFromPlaylistAsync("PL1", "v1", "S1");
        await api.MoveInPlaylistAsync("PL1", "S2", "S1");
        await api.MoveInPlaylistAsync("PL1", "S1", null);
        await api.EditPlaylistDetailsAsync("PL1", "Titel", "", PlaylistPrivacy.Public);
        await api.EditPlaylistDetailsAsync("PL1", null, null, PlaylistPrivacy.Private);

        JsonElement Action(int i, int a = 0) => handler.Requests[i].Body.GetProperty("actions")[a];
        Assert.Equal("ACTION_REMOVE_VIDEO", Action(0).GetProperty("action").GetString());
        Assert.Equal("S1", Action(0).GetProperty("setVideoId").GetString());
        Assert.Equal("v1", Action(0).GetProperty("removedVideoId").GetString());

        Assert.Equal("ACTION_MOVE_VIDEO_BEFORE", Action(1).GetProperty("action").GetString());
        Assert.Equal("S2", Action(1).GetProperty("setVideoId").GetString());
        Assert.Equal("S1", Action(1).GetProperty("movedSetVideoIdSuccessor").GetString());
        Assert.False(Action(2).TryGetProperty("movedSetVideoIdSuccessor", out _)); // ans Ende

        Assert.Equal(3, handler.Requests[3].Body.GetProperty("actions").GetArrayLength());
        Assert.Equal("Titel", Action(3, 0).GetProperty("playlistName").GetString());
        Assert.Equal("", Action(3, 1).GetProperty("playlistDescription").GetString());
        Assert.Equal("PUBLIC", Action(3, 2).GetProperty("playlistPrivacy").GetString());
        Assert.Equal(1, handler.Requests[4].Body.GetProperty("actions").GetArrayLength());
        Assert.Equal("PRIVATE", Action(4).GetProperty("playlistPrivacy").GetString());
    }

    [Fact]
    public async Task Long_lists_go_in_batches()
    {
        // One response for both endpoints: creating (playlistId) and adding more (status)
        var answer = "{\"status\":\"STATUS_SUCCEEDED\"," + FixtureText("playlist_create.json").TrimStart()[1..];
        var (api, handler) = Api(answer);
        var ids = Enumerable.Range(0, 250).Select(i => $"v{i}").ToList();

        await api.CreatePlaylistAsync("Lang", null, PlaylistPrivacy.Private, ids);

        // create with 100, then add 100 + 50 (without the check for duplicates: the list stays as it is)
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(100, handler.Requests[0].Body.GetProperty("videoIds").GetArrayLength());
        var second = handler.Requests[1].Body.GetProperty("actions");
        Assert.Equal(100, second.GetArrayLength());
        Assert.Equal("v100", second[0].GetProperty("addedVideoId").GetString());
        Assert.Equal("DEDUPE_OPTION_SKIP", second[0].GetProperty("dedupeOption").GetString());
        Assert.Equal(50, handler.Requests[2].Body.GetProperty("actions").GetArrayLength());
    }

    [Fact]
    public async Task Rejected_batch_stops_adding()
    {
        var (api, handler) = Api(FixtureText("playlist_edit_add_duplicate.json"));
        var ids = Enumerable.Range(0, 150).Select(i => $"v{i}").ToList();

        var result = await api.AddToPlaylistAsync("PL1", ids);

        Assert.Equal(PlaylistEditStatus.Duplicate, result.Status);
        Assert.Single(handler.Requests);
        Assert.Equal(ids, result.NotAdded);
    }

    [Fact]
    public async Task Rejected_later_batch_reports_only_the_rest()
    {
        // Block 1 (0–99) goes through, block 2 (100–149) is rejected: only that one may be sent again for "Add anyway"
        var (api, handler) = Api(FixtureText("playlist_edit_add_duplicate.json"));
        handler.Then.Enqueue(FixtureText("playlist_edit_add.json"));
        var ids = Enumerable.Range(0, 150).Select(i => $"v{i}").ToList();

        var result = await api.AddToPlaylistAsync("PL1", ids);

        Assert.Equal(PlaylistEditStatus.Duplicate, result.Status);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(ids.Skip(100), result.NotAdded);
    }

    [Fact]
    public async Task Created_playlist_survives_a_failed_follow_up_batch()
    {
        var (api, handler) = Api("{\"status\":\"STATUS_FAILED\"}");
        handler.Then.Enqueue(FixtureText("playlist_create.json"));

        var created = await api.CreatePlaylistAsync("Lang", null, PlaylistPrivacy.Private,
            Enumerable.Range(0, 150).Select(i => $"v{i}").ToList());

        Assert.False(string.IsNullOrEmpty(created.PlaylistId));
        Assert.Equal("", created.IncompleteMessage); // no reason from YouTube: the app has its own text in every language
    }

    [Fact]
    public async Task Delete_sends_playlist_id()
    {
        var (api, handler) = Api();
        await api.DeletePlaylistAsync("PL1");
        Assert.Contains("/playlist/delete", handler.Requests[0].Url);
        Assert.Equal("PL1", handler.Requests[0].Body.GetProperty("playlistId").GetString());
    }

    [Fact]
    public async Task Add_dialog_asks_for_the_video()
    {
        var (api, handler) = Api(FixtureText("playlist_add_dialog.json"));
        var targets = await api.GetPlaylistTargetsAsync("v1");
        Assert.NotEmpty(targets);
        Assert.Contains("/playlist/get_add_to_playlist", handler.Requests[0].Url);
        Assert.Equal("v1", handler.Requests[0].Body.GetProperty("videoIds")[0].GetString());
    }
}
