using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;

namespace YtmWindows.Core.Tests;

public class PlayQueueTests
{
    internal static Track T(string id, bool available = true) =>
        new(id, "Titel " + id, [new ArtistRef("Künstler", null)], null, null, [], IsAvailable: available);

    private static List<Track> Tracks(params string[] ids) => ids.Select(id => T(id)).ToList();

    private static string Ids(PlayQueue q) => string.Join(",", q.Entries.Select(e => e.Track.VideoId));

    private static List<string> PlayAll(PlayQueue q, int max = 50)
    {
        var seen = new List<string> { q.Current!.VideoId };
        while (seen.Count < max && q.MoveNext()) seen.Add(q.Current!.VideoId);
        return seen;
    }

    [Fact]
    public void Start_skips_unavailable_and_starts_at_index()
    {
        var q = new PlayQueue();
        Assert.True(q.Start([T("a"), T("b", available: false), T("c"), T("d")], startIndex: 2));

        Assert.Equal("a,c,d", Ids(q));
        Assert.Equal("c", q.Current!.VideoId);
        Assert.Equal(1, q.Remaining);
    }

    [Fact]
    public void Start_with_unavailable_start_falls_back_to_first()
    {
        var q = new PlayQueue();
        q.Start([T("a"), T("b", available: false)], startIndex: 1);
        Assert.Equal("a", q.Current!.VideoId);
    }

    [Fact]
    public void Start_without_playable_tracks_keeps_old_queue()
    {
        var q = new PlayQueue();
        q.Start(Tracks("a", "b"));
        Assert.False(q.Start([T("x", available: false)]));
        Assert.Equal("a,b", Ids(q));
    }

    [Fact]
    public void Shuffle_start_keeps_start_first_and_all_tracks()
    {
        var q = new PlayQueue(new Random(1));
        q.Start(Tracks("a", "b", "c", "d", "e"), startIndex: 3, shuffle: true);

        Assert.Equal("d", q.Current!.VideoId);
        Assert.Equal(0, q.Index);
        Assert.Equal(["a", "b", "c", "d", "e"], q.Entries.Select(e => e.Track.VideoId).Order());
    }

    [Fact]
    public void Shuffle_toggle_returns_to_original_order_at_current_track()
    {
        var q = new PlayQueue(new Random(2));
        q.Start(Tracks("a", "b", "c", "d", "e"), startIndex: 1);
        q.SetShuffle(true);
        Assert.Equal("b", q.Current!.VideoId);
        Assert.Equal(0, q.Index);

        q.MoveNext();
        var now = q.Current!.VideoId;
        q.SetShuffle(false);

        Assert.Equal("a,b,c,d,e", Ids(q));
        Assert.Equal(now, q.Current!.VideoId);
    }

    [Fact]
    public void End_without_repeat_stops_and_repeat_all_wraps()
    {
        var q = new PlayQueue();
        q.Start(Tracks("a", "b"), startIndex: 1);
        Assert.Null(q.PeekNext());
        Assert.False(q.MoveNext());
        Assert.Equal("b", q.Current!.VideoId);

        q.Repeat = RepeatMode.All;
        Assert.Equal("a", q.PeekNext()!.VideoId);
        Assert.True(q.MoveNext());
        Assert.Equal("a", q.Current!.VideoId);
    }

    [Fact]
    public void Previous_stops_at_start()
    {
        var q = new PlayQueue();
        q.Start(Tracks("a", "b"), startIndex: 1);
        Assert.True(q.MovePrevious());
        Assert.False(q.MovePrevious());
        Assert.Equal("a", q.Current!.VideoId);
    }

    [Fact]
    public void PlayNext_goes_right_after_current_also_with_shuffle()
    {
        var q = new PlayQueue(new Random(3));
        q.Start(Tracks("a", "b", "c", "d"), startIndex: 1, shuffle: true);
        q.PlayNext(Tracks("x", "y"));

        Assert.Equal("x", q.PeekNext()!.VideoId);
        q.MoveNext();
        Assert.Equal("y", q.PeekNext()!.VideoId);

        // ohne Zufall stehen sie hinter dem Titel, bei dem sie eingefügt wurden
        q.SetShuffle(false);
        Assert.Equal("a,b,x,y,c,d", Ids(q));
        Assert.Equal("x", q.Current!.VideoId);
    }

    [Fact]
    public void AddToQueue_goes_behind_own_tracks_but_before_autoplay()
    {
        var q = new PlayQueue();
        q.Start(Tracks("a", "b"));
        q.AppendAutoplay(Tracks("r1", "r2"));
        q.AddToQueue(Tracks("x"));

        Assert.Equal("a,b,x,r1,r2", Ids(q));
        Assert.Equal(2, q.AutoplayCount);
    }

    [Fact]
    public void AddToQueue_with_shuffle_goes_to_the_end_of_own_tracks()
    {
        var q = new PlayQueue(new Random(4));
        q.Start(Tracks("a", "b", "c"), shuffle: true);
        q.AppendAutoplay(Tracks("r1"));
        q.AddToQueue(Tracks("x"));

        Assert.Equal(["x", "r1"], q.Entries.TakeLast(2).Select(e => e.Track.VideoId));
    }

    [Fact]
    public void Adding_to_empty_queue_starts_it()
    {
        var q = new PlayQueue();
        Assert.True(q.AddToQueue(Tracks("a", "b")));
        Assert.Equal("a", q.Current!.VideoId);

        var q2 = new PlayQueue();
        Assert.True(q2.PlayNext(Tracks("x")));
        Assert.Equal("x", q2.Current!.VideoId);
    }

    [Fact]
    public void Same_track_can_be_queued_twice()
    {
        var q = new PlayQueue();
        var a = T("a");
        q.Start([a, T("b")]);
        q.AddToQueue([a]);
        Assert.Equal(["a", "b", "a"], PlayAll(q));
    }

    [Fact]
    public void Append_without_shuffle_extends_the_list_before_autoplay()
    {
        var q = new PlayQueue();
        q.Start(Tracks("a"));
        q.AppendAutoplay(Tracks("r1"));
        q.Append(Tracks("m1", "m2"));
        Assert.Equal("a,m1,m2,r1", Ids(q));
    }

    [Fact]
    public void Append_with_shuffle_mixes_into_upcoming_tracks_only()
    {
        var q = new PlayQueue(new Random(5));
        q.Start(Tracks("a", "b", "c", "d"), shuffle: true);
        q.MoveNext();
        var played = q.Entries.Take(2).Select(e => e.Track.VideoId).ToList();
        q.AppendAutoplay(Tracks("r1"));
        q.Append(Tracks("m1", "m2", "m3"));

        Assert.Equal(played, q.Entries.Take(2).Select(e => e.Track.VideoId));
        Assert.Equal("r1", q.Entries[^1].Track.VideoId);
        Assert.Equal(["a", "b", "c", "d", "m1", "m2", "m3", "r1"], q.Entries.Select(e => e.Track.VideoId).Order());
    }

    [Fact]
    public void Autoplay_tracks_join_the_list_when_played()
    {
        var q = new PlayQueue();
        q.Start(Tracks("a"));
        q.AppendAutoplay(Tracks("r1", "r2"));
        Assert.True(q.MoveNext());

        Assert.False(q.CurrentEntry!.IsAutoplay);
        Assert.Equal(1, q.AutoplayCount);
        q.AddToQueue(Tracks("x"));
        Assert.Equal("a,r1,x,r2", Ids(q));
    }

    [Fact]
    public void Autoplay_tracks_are_never_shuffled()
    {
        var q = new PlayQueue(new Random(6));
        q.Start(Tracks("a", "b", "c"));
        q.AppendAutoplay(Tracks("r1", "r2", "r3"));
        q.SetShuffle(true);

        Assert.Equal(["r1", "r2", "r3"], q.Entries.TakeLast(3).Select(e => e.Track.VideoId));
    }

    [Fact]
    public void ClearAutoplay_keeps_played_ones()
    {
        var q = new PlayQueue();
        q.Start(Tracks("a"));
        q.AppendAutoplay(Tracks("r1", "r2"));
        q.MoveNext();
        q.ClearAutoplay();
        Assert.Equal("a,r1", Ids(q));
        Assert.Equal("r1", q.Current!.VideoId);
    }

    [Fact]
    public void Repeat_all_plays_autoplay_tracks_then_wraps()
    {
        var q = new PlayQueue { Repeat = RepeatMode.All };
        q.Start(Tracks("a", "b"));
        q.AppendAutoplay(Tracks("r1"));
        Assert.Equal(["a", "b", "r1", "a", "b"], PlayAll(q, 5));
    }

    private static PlayQueue QueueFirst(Random? random = null) => new(random) { QueueBeforeList = true };

    [Fact]
    public void QueueBeforeList_puts_added_tracks_before_the_rest_of_the_list_in_order()
    {
        var q = QueueFirst();
        q.Start(Tracks("a", "b", "c"));
        q.AppendAutoplay(Tracks("r1"));
        q.AddToQueue(Tracks("x"));
        q.AddToQueue(Tracks("y"));

        Assert.Equal("a,x,y,b,c,r1", Ids(q));
    }

    [Fact]
    public void QueueBeforeList_keeps_play_next_in_front_of_earlier_queued_tracks()
    {
        var q = QueueFirst();
        q.Start(Tracks("a", "b"));
        q.AddToQueue(Tracks("x"));
        q.PlayNext(Tracks("n"));
        q.AddToQueue(Tracks("y"));

        Assert.Equal("a,n,x,y,b", Ids(q));
    }

    [Fact]
    public void QueueBeforeList_played_tracks_leave_the_queue()
    {
        var q = QueueFirst();
        q.Start(Tracks("a", "b", "c"));
        q.AddToQueue(Tracks("x"));
        q.MoveNext();
        q.AddToQueue(Tracks("y"));

        Assert.False(q.CurrentEntry!.IsQueued);
        Assert.Equal("a,x,y,b,c", Ids(q));
    }

    [Fact]
    public void QueueBeforeList_jump_past_queued_tracks_ends_their_turn()
    {
        var q = QueueFirst();
        q.Start(Tracks("a", "b", "c"));
        q.AddToQueue(Tracks("x"));
        q.JumpTo(q.Entries[2]); // b
        q.AddToQueue(Tracks("y"));

        Assert.Equal("a,x,b,y,c", Ids(q));
    }

    [Fact]
    public void QueueBeforeList_goes_before_the_rest_of_a_mix_and_later_pages()
    {
        var q = QueueFirst();
        q.Start(Tracks("m0", "m1", "m2"), suggested: true);
        q.AddToQueue(Tracks("x"));
        q.Append(Tracks("m3"), suggested: true);

        Assert.Equal("m0,x,m1,m2,m3", Ids(q));
    }

    [Fact]
    public void QueueBeforeList_with_shuffle_keeps_queued_tracks_next_and_unshuffled()
    {
        var q = QueueFirst(new Random(7));
        q.Start(Tracks("a", "b", "c", "d", "e"), shuffle: true);
        q.AddToQueue(Tracks("x"));
        q.AddToQueue(Tracks("y"));
        Assert.Equal(["x", "y"], q.Entries.Skip(1).Take(2).Select(e => e.Track.VideoId));

        q.Append(Tracks("m1", "m2", "m3"));
        Assert.Equal(["x", "y"], q.Entries.Skip(1).Take(2).Select(e => e.Track.VideoId));

        q.SetShuffle(false);
        q.SetShuffle(true);
        Assert.Equal(["x", "y"], q.Entries.Skip(1).Take(2).Select(e => e.Track.VideoId));
    }

    [Fact]
    public void QueueBeforeList_shuffle_off_shows_queued_tracks_after_current()
    {
        var q = QueueFirst(new Random(8));
        q.Start(Tracks("a", "b", "c", "d"), startIndex: 2, shuffle: true);
        q.AddToQueue(Tracks("x"));
        q.SetShuffle(false);

        Assert.Equal("a,b,c,x,d", Ids(q));
        Assert.Equal("c", q.Current!.VideoId);
    }

    [Fact]
    public void QueueBeforeList_adding_to_empty_queue_starts_a_normal_list()
    {
        var q = QueueFirst(new Random(9));
        q.SetShuffle(true);
        Assert.True(q.AddToQueue(Tracks("a", "b", "c")));
        Assert.All(q.Entries, e => Assert.False(e.IsQueued));

        q.AddToQueue(Tracks("x"));
        Assert.Equal("x", q.PeekNext()!.VideoId);
    }
}
