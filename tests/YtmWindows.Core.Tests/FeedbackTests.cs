using System.Text.Json;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Models;
using YtmWindows.Core.Parsing;

namespace YtmWindows.Core.Tests;

/// <summary>Pin to speed dial and "Not interested" (3B.6) from the menus of the start page.</summary>
public class FeedbackTests
{
    private static ShelfPage Home()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "home_feedback.json")));
        return MusicParser.ParseShelfPage(doc.RootElement);
    }

    [Fact]
    public void Quick_picks_can_be_pinned_and_hidden()
    {
        var quick = Home().Shelves.First(s => s.Layout == ShelfLayout.QuickPicks);
        Assert.NotEmpty(quick.Items);
        foreach (var item in quick.Items)
        {
            var f = item.Feedback!;
            Assert.True(f.CanPin);
            Assert.False(f.IsPinned);
            Assert.StartsWith("FEEDBACK_", f.PinToken);
            Assert.NotEqual(f.PinToken, f.UnpinToken);
            Assert.StartsWith("FEEDBACK_", f.NotInterestedToken);
            Assert.StartsWith("FEEDBACK_", f.UndoToken);
            Assert.NotEqual(f.NotInterestedToken, f.UndoToken);
            Assert.Equal("Von der Startseite entfernt", f.NotInterestedMessage);
        }
    }

    [Fact]
    public void Songs_in_song_mixes_can_also_be_pinned()
    {
        // As on the web: songs outside the speed dial can be pinned to it, too
        var songs = Home().Shelves.First(s => s.Title == "Song-Mixe").Items;
        Assert.NotEmpty(songs);
        Assert.All(songs, i => Assert.True(i.Feedback!.CanPin));
        Assert.All(songs, i => Assert.NotNull(i.Feedback!.NotInterestedToken));
    }

    [Fact]
    public void Pages_without_menus_have_no_feedback()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "artist.json")));
        var artist = MusicParser.ParseArtist(doc.RootElement);
        Assert.All(artist.Shelves.SelectMany(s => s.Items), i => Assert.Null(i.Feedback));
    }

    [Fact]
    public async Task Feedback_is_sent_as_token()
    {
        var handler = new InnerTubeClientTests.CapturingHandler("""{"feedbackResponses":[{"isProcessed":true}]}""");
        var api = new YouTubeMusicApi(new InnerTubeClient(new HttpClient(handler), new SessionService(new InnerTubeClientTests.NullStore())));

        Assert.True(await api.SendFeedbackAsync("FEEDBACK_1"));
        Assert.Contains("/feedback", handler.Requests[0].Url);
        Assert.Equal("FEEDBACK_1", handler.Requests[0].Body.GetProperty("feedbackTokens")[0].GetString());
    }
}
