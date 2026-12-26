using System.Collections.ObjectModel;
using System.Collections.Specialized;
using YtmWindows.Core.Playback;
using static YtmWindows.Core.Tests.PlayQueueTests;

namespace YtmWindows.Core.Tests;

/// <summary>What the queue panel does with the list (3A).</summary>
public class QueueEditTests
{
    private static string Ids(PlayQueue q) => string.Join(",", q.Entries.Select(e => e.Track.VideoId));

    private static PlayQueue Queue(int start, params string[] ids)
    {
        var queue = new PlayQueue(new Random(3));
        queue.Start([.. ids.Select(i => T(i))], start);
        return queue;
    }

    [Fact]
    public void Every_change_is_announced()
    {
        var queue = new PlayQueue(new Random(3));
        var changes = 0;
        queue.Changed += () => changes++;
        void Expect(Action action)
        {
            var before = changes;
            action();
            Assert.Equal(before + 1, changes);
        }

        Expect(() => queue.Start([T("a"), T("b")]));
        Expect(() => queue.PlayNext([T("c")]));
        Expect(() => queue.AddToQueue([T("d")]));
        Expect(() => queue.Append([T("e")]));
        Expect(() => queue.AppendAutoplay([T("f")]));
        Expect(() => queue.MoveNext());
        Expect(() => queue.MovePrevious());
        Expect(() => queue.JumpTo(queue.Entries[2]));
        Expect(() => queue.Remove(queue.Entries[0]));
        Expect(() => queue.SetShuffle(true));
        Expect(queue.ClearAutoplay);
        Expect(queue.Clear);
    }

    [Fact]
    public void Jump_goes_to_the_exact_entry_even_with_duplicates()
    {
        var queue = Queue(0, "a", "b", "a");

        Assert.True(queue.JumpTo(queue.Entries[2]));

        Assert.Equal(2, queue.Index);
        Assert.False(queue.JumpTo(new QueueEntry(T("a"))));
    }

    [Fact]
    public void Jump_into_autoplay_keeps_autoplay_behind_own_tracks()
    {
        var queue = Queue(0, "a");
        queue.AppendAutoplay([T("x"), T("y"), T("z")]);

        queue.JumpTo(queue.Entries[2]);
        queue.AddToQueue([T("own")]);

        Assert.Equal("a,x,y,own,z", Ids(queue));
        Assert.Equal(1, queue.AutoplayCount);
    }

    [Fact]
    public void Remove_keeps_the_current_track_and_the_original_order()
    {
        var queue = Queue(2, "a", "b", "c", "d");

        Assert.True(queue.Remove(queue.Entries[0]));
        Assert.True(queue.Remove(queue.Entries[2])); // d
        Assert.False(queue.Remove(queue.CurrentEntry!));

        Assert.Equal("b,c", Ids(queue));
        Assert.Equal("c", queue.Current!.VideoId);
        queue.SetShuffle(true);
        queue.SetShuffle(false);
        Assert.Equal("b,c", Ids(queue));
    }

    [Fact]
    public void Move_reorders_and_the_index_follows_the_current_track()
    {
        var queue = Queue(1, "a", "b", "c", "d");
        var current = queue.CurrentEntry;

        Assert.True(queue.Move(queue.Entries[3], 0)); // d to the very front
        Assert.Equal("d,a,b,c", Ids(queue));
        Assert.Equal(2, queue.Index);

        Assert.True(queue.Move(current!, 0)); // the current one itself
        Assert.Equal("b,d,a,c", Ids(queue));
        Assert.Same(current, queue.CurrentEntry);
        Assert.False(queue.Move(current!, 0));

        queue.SetShuffle(true);
        queue.SetShuffle(false);
        Assert.Equal("b,d,a,c", Ids(queue));
    }

    [Fact]
    public void Move_while_shuffled_leaves_the_original_order()
    {
        var queue = new PlayQueue(new Random(3));
        queue.Start([T("a"), T("b"), T("c"), T("d")], 0, shuffle: true);

        queue.Move(queue.Entries[3], 1);
        queue.SetShuffle(false);

        Assert.Equal("a,b,c,d", Ids(queue));
    }

    [Fact]
    public void Autoplay_stays_behind_own_tracks_after_moving()
    {
        var queue = Queue(0, "a", "b");
        queue.AppendAutoplay([T("x"), T("y"), T("z")]);

        queue.Move(queue.Entries[3], 1); // suggestion y dragged into the user's own list
        Assert.Equal("a,y,b,x,z", Ids(queue));
        Assert.Equal(2, queue.AutoplayCount);

        queue.Move(queue.Entries[1], 4); // own song y to the very end
        Assert.Equal("a,b,x,z,y", Ids(queue));
        Assert.Equal(0, queue.AutoplayCount);
    }

    [Fact]
    public void Dragging_across_the_autoplay_border_changes_the_kind()
    {
        var queue = Queue(0, "a", "b");
        queue.AppendAutoplay([T("x"), T("y")]);

        Assert.True(queue.Move(queue.Entries[1], 1, autoplay: true)); // b below the divider, same place
        Assert.Equal(3, queue.AutoplayCount);
        Assert.True(queue.Move(queue.Entries[3], 1, autoplay: false)); // y above it
        Assert.Equal("a,y,b,x", Ids(queue));
        Assert.Equal(2, queue.AutoplayCount);

        queue.ClearAutoplay();
        Assert.Equal("a,y", Ids(queue));
    }

    [Fact]
    public void Current_track_never_becomes_autoplay()
    {
        var queue = Queue(0, "a", "b");
        queue.AppendAutoplay([T("x")]);

        queue.Move(queue.CurrentEntry!, 2, autoplay: true);

        Assert.Equal("b,x,a", Ids(queue));
        Assert.Equal(0, queue.AutoplayCount);
    }

    private sealed class Row(object key) { public object Key { get; } = key; }

    private static (ObservableCollection<Row> Rows, List<NotifyCollectionChangedAction> Log) Synced(IReadOnlyList<object> keys)
    {
        var rows = new ObservableCollection<Row>(keys.Select(k => new Row(k)));
        var log = new List<NotifyCollectionChangedAction>();
        rows.CollectionChanged += (_, e) => log.Add(e.Action);
        return (rows, log);
    }

    private static void Sync(ObservableCollection<Row> rows, IReadOnlyList<object> target) =>
        ListSync.Apply(rows, target, r => r.Key, k => new Row(k));

    [Fact]
    public void Sync_reuses_rows_and_moves_only_what_moved()
    {
        object[] k = [new(), new(), new(), new(), new()];
        var (rows, log) = Synced(k);
        var first = rows[0];

        Sync(rows, [k[1], k[2], k[3], k[0], k[4]]); // first row dragged down
        Assert.Equal(NotifyCollectionChangedAction.Move, Assert.Single(log));
        Assert.Same(first, rows[3]);

        log.Clear();
        Sync(rows, [k[1], k[2], k[3], k[0], k[4]]);
        Assert.Empty(log);
    }

    [Fact]
    public void Sync_matches_any_target()
    {
        var random = new Random(5);
        var pool = Enumerable.Range(0, 12).Select(_ => new object()).ToArray();
        var rows = new ObservableCollection<Row>();
        for (var run = 0; run < 500; run++)
        {
            var target = pool.ToArray();
            random.Shuffle(target);
            target = target[..random.Next(target.Length + 1)];

            Sync(rows, target);

            Assert.Equal(target, rows.Select(r => r.Key));
        }
    }

    [Theory]
    [InlineData("0123", "")]
    [InlineData("0312", "3")] // one row up
    [InlineData("1230", "0")] // one row down
    [InlineData("013", "")] // one is gone
    [InlineData("3012", "3")]
    [InlineData("", "")]
    public void Few_rows_pass_the_others(string places, string moved) =>
        Assert.Equal(moved.Select(c => c - '0'), ListSync.Moved([.. places.Select(c => c - '0')]).Order());

    [Fact]
    public void Turned_round_all_but_one_row_pass() => Assert.Equal(4, ListSync.Moved([4, 3, 2, 1, 0]).Count);
}
