using System.Collections.Concurrent;

namespace YtmWindows.Core.Streams;

/// <summary>
/// Lesbarer, spulbarer Stream über eine googlevideo-URL. YouTube lehnt für manche Clients
/// den HTTP-Range-Header ab (403), akzeptiert den Bereich aber als Query-Parameter "range=a-b".
/// Der Stream lädt deshalb Blöcke über diesen Parameter, liest ein paar Blöcke voraus
/// und behält geladene Blöcke im Speicher (Audiodateien sind nur wenige MB groß).
/// Im ersten Block wird der Kopf fragmentierter MP4-Dateien korrigiert (<see cref="FragmentedMp4"/>).
/// </summary>
public sealed class RangedHttpStream : Stream
{
    public const int BlockSize = 512 * 1024;
    /// <summary>The first block is smaller, so the first sound does not wait for half a megabyte (2 s of audio).</summary>
    public const int FirstBlockSize = 64 * 1024;
    private const int ReadAhead = 3;

    private readonly HttpClient _http;
    private readonly Task<Source> _source;
    private readonly long _firstSize;
    private readonly ConcurrentDictionary<long, Task<byte[]>> _blocks = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private long _position;

    /// <summary>Where the bytes come from.</summary>
    public sealed record Source(Uri Url, IReadOnlyDictionary<string, string>? Headers);

    /// <param name="head">The beginning of the file if it was loaded before.</param>
    public RangedHttpStream(HttpClient http, Uri url, long length, IReadOnlyDictionary<string, string>? headers = null,
        byte[]? head = null) : this(http, Task.FromResult(new Source(url, headers)), length, head) { }

    /// <summary>
    /// Plays <paramref name="head"/> while the URL is still being fetched. If that fails, reading past the head waits
    /// until the stream is disposed: whoever fetches the URL knows the reason and decides how to go on.
    /// </summary>
    public RangedHttpStream(HttpClient http, Task<Source> source, long length, byte[]? head)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        _http = http;
        _source = source;
        Length = length;
        _firstSize = head?.Length ?? FirstBlockSize;
        if (head is not null) _blocks[0] = Task.FromResult(head);
    }

    /// <summary>Loads the beginning of a file before anyone plays the song.</summary>
    public static async Task<byte[]> LoadHeadAsync(HttpClient http, Uri url, long length,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        using var stream = new RangedHttpStream(http, url, length, headers);
        return await stream.ReadHeadAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The first <see cref="StreamHeads.HeadSize"/> bytes, without moving the position.</summary>
    public async Task<byte[]> ReadHeadAsync(CancellationToken ct = default)
    {
        var head = new byte[Math.Min(Length, StreamHeads.HeadSize)];
        for (long index = 0; StartOf(index) < head.Length; index++)
        {
            var block = await GetBlock(index).WaitAsync(ct).ConfigureAwait(false);
            var start = (int)StartOf(index);
            block.AsSpan(0, Math.Min(block.Length, head.Length - start)).CopyTo(head.AsSpan(start));
        }
        return head;
    }

    public override long Length { get; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;

    public override long Position
    {
        get => _position;
        set => _position = Math.Clamp(value, 0, Length);
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _position + offset,
        SeekOrigin.End => Length + offset,
        _ => throw new ArgumentOutOfRangeException(nameof(origin)),
    };

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var total = 0;
        var startPos = _position;
        try
        {
            while (buffer.Length > 0 && _position < Length)
            {
                var index = _position < _firstSize ? 0 : 1 + (_position - _firstSize) / BlockSize;
                var block = await GetBlock(index).WaitAsync(ct).ConfigureAwait(false);
                for (var i = 1; i <= ReadAhead; i++) _ = GetBlock(index + i);

                var inBlock = (int)(_position - StartOf(index));
                var n = Math.Min(buffer.Length, block.Length - inBlock);
                if (n <= 0) break;
                block.AsMemory(inBlock, n).CopyTo(buffer);
                buffer = buffer[n..];
                _position += n;
                total += n;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"RangedHttpStream.Read at {startPos}", ex);
            throw;
        }
        return total;
    }

    private long StartOf(long index) => index == 0 ? 0 : _firstSize + (index - 1) * BlockSize;

    private Task<byte[]> GetBlock(long index)
    {
        if (StartOf(index) >= Length) return Task.FromResult(Array.Empty<byte>());
        var task = _blocks.GetOrAdd(index, Fetch);
        if (task.IsFaulted) // fehlgeschlagene Blöcke beim nächsten Zugriff erneut laden
        {
            _blocks.TryRemove(new KeyValuePair<long, Task<byte[]>>(index, task));
            task = _blocks.GetOrAdd(index, Fetch);
        }
        return task;
    }

    private async Task<byte[]> Fetch(long index)
    {
        var start = StartOf(index);
        var end = Math.Min(Length, StartOf(index + 1)) - 1;
        Source source;
        try { source = await _source.WaitAsync(_disposeCts.Token).ConfigureAwait(false); }
        catch (Exception) when (!_disposeCts.IsCancellationRequested)
        {
            await Task.Delay(Timeout.Infinite, _disposeCts.Token).ConfigureAwait(false);
            throw;
        }
        var url = $"{source.Url}&range={start}-{end}";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                foreach (var (k, v) in source.Headers ?? new Dictionary<string, string>()) req.Headers.TryAddWithoutValidation(k, v);
                using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, _disposeCts.Token)
                    .ConfigureAwait(false);
                if (!res.IsSuccessStatusCode)
                    throw new IOException($"googlevideo returned {(int)res.StatusCode} for bytes {start}-{end}");
                var bytes = await res.Content.ReadAsByteArrayAsync(_disposeCts.Token).ConfigureAwait(false);
                // Dateikopf von DASH-m4a korrigieren, sonst meldet Media Foundation sofort "Ende"
                if (index == 0 && FragmentedMp4.FixEditLists(bytes)) Log.Info("Fixed edit list in fragmented MP4");
                return bytes;
            }
            catch (Exception ex) when (attempt < 6 && !_disposeCts.IsCancellationRequested && ex is HttpRequestException or IOException)
            {
                // Frisch aufgelöste URLs liefern manchmal kurz 403, bevor sie gelten
                await Task.Delay(250 * attempt, _disposeCts.Token).ConfigureAwait(false);
            }
        }
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposeCts.IsCancellationRequested)
        {
            _disposeCts.Cancel();
            _blocks.Clear();
        }
        base.Dispose(disposing);
    }
}
