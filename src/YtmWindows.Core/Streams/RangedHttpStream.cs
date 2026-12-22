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
    private readonly string _baseUrl;
    private readonly IReadOnlyDictionary<string, string> _headers;
    private readonly ConcurrentDictionary<long, Task<byte[]>> _blocks = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private long _position;

    public RangedHttpStream(HttpClient http, Uri url, long length, IReadOnlyDictionary<string, string>? headers = null)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        _http = http;
        _baseUrl = url.ToString();
        _headers = headers ?? new Dictionary<string, string>();
        Length = length;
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
                var index = _position < FirstBlockSize ? 0 : 1 + (_position - FirstBlockSize) / BlockSize;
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

    private static long StartOf(long index) => index == 0 ? 0 : FirstBlockSize + (index - 1) * BlockSize;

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
        var url = $"{_baseUrl}&range={start}-{end}";
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                foreach (var (k, v) in _headers) req.Headers.TryAddWithoutValidation(k, v);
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
