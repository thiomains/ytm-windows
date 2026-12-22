using System.Text.Json;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

public class LrcParserTests
{
    private static LyricsLine Line(double seconds, string text) => new(TimeSpan.FromSeconds(seconds), text);

    [Fact]
    public void Stamps_with_and_without_fractions()
    {
        Assert.Equal([Line(1.5, "a"), Line(62.25, "b"), Line(63.007, "c"), Line(64, "d")],
            LrcParser.Parse("[ar:Artist]\r\n[00:01.5] a\r\n[01:02.25]b\r\n[01:03.007] c\r\n[01:04] d"));
    }

    [Fact]
    public void Repeated_line_with_several_stamps_is_sorted_in()
    {
        Assert.Equal([Line(1, "chorus"), Line(5, "verse"), Line(9, "chorus")],
            LrcParser.Parse("[00:01.00][00:09.00]chorus\n[00:05.00]verse"));
    }

    [Fact]
    public void Only_long_pauses_between_lines_stay()
    {
        Assert.Equal([Line(1, "a"), Line(5, "b"), Line(8, ""), Line(20, "c")],
            LrcParser.Parse("[00:01.00]a\n[00:04.00]\n[00:05.00]b\n[00:08.00]\n[00:20.00]c\n[00:30.00]\n[00:40.00]"));
    }

    [Theory]
    [InlineData("[00:12.00]a", 2)]
    [InlineData("[00:00.00]\n[00:12.00]a", 2)] // already there
    [InlineData("[00:03.00]a", 1)]
    public void Long_intro_is_a_pause(string lrc, int count)
    {
        var lines = LrcParser.Parse(lrc);
        Assert.Equal(count, lines.Count);
        Assert.Equal("a", lines[^1].Text);
    }

    [Fact]
    public void Offset_and_word_stamps()
    {
        Assert.Equal([Line(0, "a"), Line(9.5, "two words")],
            LrcParser.Parse("[offset:+500]\n[00:00.20]a\n[00:10.00]<00:10.00> two <00:10.50> words"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("plain text\nwithout stamps")]
    [InlineData("[00:01.00]\n[00:09.00]")]
    public void Nothing_usable_gives_no_lines(string? lrc) => Assert.Empty(LrcParser.Parse(lrc));

    [Theory]
    [InlineData(0, -1)]
    [InlineData(0.99, -1)]
    [InlineData(1, 0)]
    [InlineData(4.9, 0)]
    [InlineData(5, 1)]
    [InlineData(500, 2)]
    public void Current_line(double seconds, int index)
    {
        var lyrics = new Lyrics("", null, [Line(1, "a"), Line(5, "b"), Line(9, "c")]);
        Assert.Equal(index, lyrics.LineAt(TimeSpan.FromSeconds(seconds)));
    }
}

public class LrcLibClientTests
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(200);

    private static string? Best(string title, params (string Title, string Artist, double Length, string? Text)[] results)
    {
        var json = JsonSerializer.SerializeToElement(results.Select(r => new
        {
            trackName = r.Title,
            artistName = r.Artist,
            duration = r.Length,
            syncedLyrics = r.Text is null ? null : "[00:01.00]" + r.Text,
        }));
        return LrcLibClient.Best(json, title, "Artist A", Length)?[0].Text;
    }

    [Fact]
    public void Closest_length_with_synced_lyrics_wins()
    {
        Assert.Equal("near", Best("Song", ("Song", "Artist A", 202, "far"), ("Song", "Artist A", 200, null),
            ("Song", "Artist A", 201, "near")));
    }

    [Fact]
    public void Other_versions_songs_and_artists_do_not_match()
    {
        Assert.Null(Best("Song", ("Song", "Artist A", 230, "x"), ("Song (Live)", "Artist A", 200, "x"),
            ("Another Song", "Artist A", 200, "x"), ("Song", "Somebody", 200, "x")));
    }

    [Fact]
    public void Spelling_and_guests_do_not_matter()
    {
        Assert.Equal("x", Best("Söng, No. 1", ("song no 1 (feat. Artist B)", "ARTIST A & Artist B", 199, "x")));
    }

    [Theory]
    [InlineData("Artist A - Song (Official Video)", "Song")]
    [InlineData("Song (Official Video) [4K Remaster]", "Song")]
    [InlineData("Song (feat. Artist B)", "Song")]
    [InlineData("Song (Live)", "Song (Live)")]
    [InlineData("Song (Artist B Remix)", "Song (Artist B Remix)")]
    [InlineData("(Official Video)", "(Official Video)")]
    public void Clean_title(string title, string clean) => Assert.Equal(clean, LrcLibClient.CleanTitle(title, "Artist A"));
}
