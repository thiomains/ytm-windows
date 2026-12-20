using System.Collections.ObjectModel;
using System.Collections.Specialized;
using YtmWindows.Core.Playback;
using static YtmWindows.Core.Tests.PlayQueueTests;

namespace YtmWindows.Core.Tests;

/// <summary>Was das Warteschlangen-Panel mit der Liste macht (3A).</summary>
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

        Sync(rows, [k[1], k[2], k[3], k[0], k[4]]); // erste Zeile nach unten gezogen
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
}
