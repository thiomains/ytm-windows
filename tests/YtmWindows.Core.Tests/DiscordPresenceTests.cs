using System.Globalization;
using YtmWindows.Core.Discord;
using YtmWindows.Core.Models;

namespace YtmWindows.Core.Tests;

/// <summary>What Discord is told about a song, and when.</summary>
public class DiscordPresenceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private static Track Song(string id = "abc", string title = "Song", string? artist = "Artist", string? album = "Album",
        string cover = "https://lh3.googleusercontent.com/x=w60-h60-l90-rj") =>
        new(id, title, artist is null ? [] : [new ArtistRef(artist, null)], album is null ? null : new AlbumRef(album, null),
            TimeSpan.FromMinutes(3), [new Thumbnail(cover, 60, 60)]);

    private static PresenceActivity Activity(Track track, double seconds = 180) =>
        PresenceActivity.For(track, Now, TimeSpan.FromSeconds(seconds), "Listen on YouTube Music");

    // ---------- Activity ----------

    [Fact]
    public void Song_becomes_a_listening_activity_with_time_bar_and_links()
    {
        var json = Activity(Song()).ToJson();
        Assert.Equal(2, (int)json["type"]!);
        Assert.Equal(1, (int)json["status_display_type"]!);
        Assert.Equal("Song", (string?)json["details"]);
        Assert.Equal("Artist", (string?)json["state"]);
        Assert.Equal("https://music.youtube.com/watch?v=abc", (string?)json["details_url"]);
        Assert.Equal(Now.ToUnixTimeMilliseconds(), (long)json["timestamps"]!["start"]!);
        Assert.Equal(Now.ToUnixTimeMilliseconds() + 180_000, (long)json["timestamps"]!["end"]!);
        Assert.Equal("https://lh3.googleusercontent.com/x=w512-h512-l90-rj", (string?)json["assets"]!["large_image"]);
        Assert.Equal("Album", (string?)json["assets"]!["large_text"]);
        Assert.Equal("Listen on YouTube Music", (string?)json["buttons"]![0]!["label"]);
        Assert.Equal("https://music.youtube.com/watch?v=abc", (string?)json["buttons"]![0]!["url"]);
    }

    [Fact]
    public void Missing_details_are_left_out()
    {
        var json = Activity(Song(artist: null, album: null, cover: "C:\\demo\\cover.png"), seconds: 0).ToJson();
        Assert.False(json.ContainsKey("state"));
        Assert.False(json.ContainsKey("assets"));
        Assert.False(json["timestamps"]!.AsObject().ContainsKey("end"));
        Assert.Equal(2, (int)json["status_display_type"]!); // the title instead of the missing artist
    }

    [Fact]
    public void Texts_keep_within_the_limits_of_discord()
    {
        var a = Activity(Song(title: "X", artist: new string('a', 200), album: "  "));
        Assert.Equal("X\u200B", a.Title);
        Assert.Equal(128, a.Artists!.Length);
        Assert.EndsWith("…", a.Artists);
        Assert.Null(a.Album);
        Assert.Equal(2, Activity(Song(title: " ")).Title.Length);
        Assert.Equal(new string('b', 128), Activity(Song(title: new string('b', 128))).Title);
    }

    [Fact]
    public void Long_titles_are_not_cut_inside_an_emoji()
    {
        const string family = "👨‍👩‍👧"; // 8 UTF-16 units, one character on screen
        var title = Activity(Song(title: string.Concat(Enumerable.Repeat(family, 40)))).Title;
        Assert.True(title.Length <= 128);
        Assert.Equal(15 * family.Length, title.Length - 1);
        Assert.Equal(16, new StringInfo(title).LengthInTextElements);
    }

    [Fact]
    public void Cover_addresses_that_are_too_long_are_left_out() =>
        Assert.Null(Activity(Song(cover: "https://i.ytimg.com/" + new string('x', 300))).CoverUrl);

    // ---------- When to send ----------

    private readonly PresencePolicy _policy = new();
    private DateTimeOffset _now = Now;

    private PresenceAction Tick(double afterSeconds, Track? track, double position, bool playing = true, bool loading = false)
    {
        _now += TimeSpan.FromSeconds(afterSeconds);
        return _policy.Update(new PlayerSnapshot(track, playing, loading, position, 180), _now, null);
    }

    [Fact]
    public void Steady_playback_is_sent_once()
    {
        Assert.Equal(PresenceAction.Show, Tick(0, Song(), 0));
        for (var i = 1; i <= 100; i++) Assert.Equal(PresenceAction.None, Tick(0.5, Song(), i * 0.5 - 0.2));
    }

    [Fact]
    public void Seeking_and_repeating_move_the_time_bar()
    {
        Tick(0, Song(), 0);
        Assert.Equal(PresenceAction.Show, Tick(10, Song(), 60));
        Assert.Equal(_now - TimeSpan.FromSeconds(60), _policy.Shown!.Start);
        Assert.Equal(PresenceAction.Show, Tick(10, Song(), 0));
    }

    [Fact]
    public void Details_that_arrive_later_are_sent()
    {
        Tick(0, Song(artist: null), 0);
        Assert.Equal(PresenceAction.Show, Tick(5, Song(), 5));
        Assert.Equal("Artist", _policy.Shown!.Artists);
    }

    [Fact]
    public void Previous_song_stays_while_the_next_one_loads()
    {
        Tick(0, Song("a"), 0);
        Assert.Equal(PresenceAction.None, Tick(10, Song("b"), 0, playing: false, loading: true));
        Assert.Equal(PresenceAction.None, Tick(6, Song("b"), 0, playing: false, loading: true));
        Assert.Equal(PresenceAction.Show, Tick(1, Song("b"), 0));
        Assert.EndsWith("v=b", _policy.Shown!.Link);
    }

    [Fact]
    public void Song_that_never_loads_disappears()
    {
        Tick(0, Song("a"), 0);
        Tick(10, Song("b"), 0, playing: false, loading: true);
        Assert.Equal(PresenceAction.Clear, Tick(15, Song("b"), 0, playing: false, loading: true));
    }

    [Fact]
    public void Pause_clears_once_and_playing_again_shows_it()
    {
        Tick(0, Song(), 0);
        Assert.Equal(PresenceAction.None, Tick(10, Song(), 10, playing: false));
        Assert.Equal(PresenceAction.Clear, Tick(1, Song(), 10, playing: false));
        Assert.Equal(PresenceAction.None, Tick(30, Song(), 10, playing: false));
        Assert.Equal(PresenceAction.Show, Tick(1, Song(), 10));
    }

    [Fact]
    public void Nothing_is_cleared_when_nothing_was_shown()
    {
        Assert.Equal(PresenceAction.None, Tick(0, null, 0, playing: false));
        Assert.Equal(PresenceAction.None, Tick(60, null, 0, playing: false));
    }

    [Fact]
    public void Quick_skipping_sends_little_and_ends_with_the_last_song()
    {
        var sent = 0;
        for (var i = 0; i < 10; i++) if (Tick(0.5, Song($"s{i}"), 0) == PresenceAction.Show) sent++;
        for (var i = 1; i <= 10; i++) if (Tick(0.5, Song("s9"), i * 0.5) == PresenceAction.Show) sent++;
        Assert.InRange(sent, 2, 3);
        Assert.EndsWith("v=s9", _policy.Shown!.Link);
    }

    [Fact]
    public void Clock_set_back_does_not_block_updates()
    {
        Tick(0, Song("a"), 0);
        Assert.Equal(PresenceAction.Show, Tick(-3600, Song("b"), 0));
    }
}
