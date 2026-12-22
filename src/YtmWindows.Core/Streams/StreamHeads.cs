using System.Text.Json;

namespace YtmWindows.Core.Streams;

/// <summary>The beginning of a song together with what the player must know to open it without a stream URL.</summary>
/// <param name="FileId">See <see cref="StreamInfo.FileId"/>: the rest must come from the same file.</param>
public sealed record StreamHead(string VideoId, string FileId, string? Extension, string? Codec, TimeSpan? Duration,
    long ContentLength, double? LoudnessDb, byte[] Bytes);

/// <summary>
/// Keeps the beginning of songs on disk (512 KB each, about 14 seconds in the best quality). Stream URLs expire after
/// six hours, the audio files behind them stay the same: a song starts from here at once while its new URL is still
/// being fetched. When the folder is full, the songs that were not used for the longest time go first.
/// </summary>
/// <param name="key">What decides about the file of a song, i.e. the audio quality.</param>
/// <param name="maxBytes">Size limit of the folder.</param>
public sealed class StreamHeads(HttpClient http, string folder, Func<string> key, Func<long> maxBytes)
{
    public const int HeadSize = 512 * 1024;
    private const string Extension = ".head";

    private sealed record Header(string VideoId, string FileId, string? Extension, string? Codec, double? DurationSeconds,
        long ContentLength, double? LoudnessDb, int Size);

    private sealed record Entry(long Size, DateTime LastUse);

    private readonly Lock _gate = new();
    private Dictionary<string, Entry>? _files;

    public long TotalBytes
    {
        get { lock (_gate) return Files().Values.Sum(f => f.Size); }
    }

    public bool Contains(string videoId)
    {
        lock (_gate) return Files().ContainsKey(NameOf(videoId));
    }

    /// <summary>Reads the beginning of a song; null if it is not here.</summary>
    public async Task<StreamHead?> GetAsync(string videoId, CancellationToken ct = default)
    {
        if (!Contains(videoId)) return null;
        var name = NameOf(videoId);
        var path = Path.Combine(folder, name);
        try
        {
            var content = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            var end = Array.IndexOf(content, (byte)'\n');
            var header = end < 0 ? null : JsonSerializer.Deserialize<Header>(content.AsSpan(0, end));
            if (header is null || header.VideoId != videoId || header.Size != content.Length - end - 1 || header.Size == 0)
                throw new InvalidDataException("incomplete file");
            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(path, now); // the order in which files are deleted, also after a restart
            lock (_gate) Files()[name] = new Entry(content.Length, now);
            return new StreamHead(videoId, header.FileId, header.Extension, header.Codec,
                header.DurationSeconds is { } d ? TimeSpan.FromSeconds(d) : null, header.ContentLength, header.LoudnessDb,
                content[(end + 1)..]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Log.Error($"Could not read the beginning of {videoId}", ex);
            Remove(videoId);
            return null;
        }
    }

    /// <summary>Downloads the beginning of a song unless it is already here.</summary>
    public async Task LoadAsync(StreamInfo info, CancellationToken ct = default)
    {
        if (!CanStore(info) || Contains(info.VideoId)) return;
        var name = NameOf(info.VideoId);
        var bytes = await RangedHttpStream.LoadHeadAsync(http, info.Url, info.ContentLength!.Value, info.PlayerHeaders, ct)
            .ConfigureAwait(false);
        await SaveAsync(name, info, bytes).ConfigureAwait(false);
    }

    /// <summary>Keeps what the player has loaded anyway.</summary>
    public async Task SaveAsync(StreamInfo info, RangedHttpStream stream)
    {
        if (!CanStore(info) || Contains(info.VideoId)) return;
        var name = NameOf(info.VideoId);
        await SaveAsync(name, info, await stream.ReadHeadAsync().ConfigureAwait(false)).ConfigureAwait(false);
    }

    /// <summary>Without a length or a mark of the file it could not be used later.</summary>
    public static bool CanStore(StreamInfo info) => info is { ContentLength: not null, FileId: not null };

    private async Task SaveAsync(string name, StreamInfo info, byte[] bytes)
    {
        var header = JsonSerializer.SerializeToUtf8Bytes(new Header(info.VideoId, info.FileId!, info.Extension, info.Codec,
            info.Duration?.TotalSeconds, info.ContentLength!.Value, info.LoudnessDb, bytes.Length));
        var path = Path.Combine(folder, name);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(temp, [.. header, (byte)'\n', .. bytes]).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Delete(temp);
            throw new IOException($"The beginning of the song could not be saved: {ex.Message}", ex);
        }
        lock (_gate) Files()[name] = new Entry(header.Length + 1 + bytes.Length, DateTime.UtcNow);
        Trim();
    }

    public void Remove(string videoId)
    {
        var name = NameOf(videoId);
        lock (_gate) Files().Remove(name);
        Delete(Path.Combine(folder, name));
    }

    /// <summary>Deletes the oldest files until the rest fits, e.g. after the limit was lowered.</summary>
    public void Trim()
    {
        List<string> old = [];
        lock (_gate)
        {
            var files = Files();
            var total = files.Values.Sum(f => f.Size);
            var max = maxBytes();
            if (total <= max) return;
            foreach (var (name, entry) in files.OrderBy(f => f.Value.LastUse))
            {
                if (total <= max) break;
                total -= entry.Size;
                old.Add(name);
            }
            foreach (var name in old) files.Remove(name);
        }
        foreach (var name in old) Delete(Path.Combine(folder, name));
    }

    /// <summary>Deletes everything and returns the size.</summary>
    public long Clear()
    {
        List<string> names;
        long size;
        lock (_gate)
        {
            size = Files().Values.Sum(f => f.Size);
            names = [.. Files().Keys];
            Files().Clear();
        }
        foreach (var name in names) Delete(Path.Combine(folder, name));
        return size;
    }

    // Video ids differ in upper and lower case, Windows file names do not
    private string NameOf(string videoId) =>
        $"{Convert.ToHexStringLower(System.Text.Encoding.UTF8.GetBytes(videoId))}-{key().ToLowerInvariant()}{Extension}";

    /// <summary>What is in the folder, read once. Call it inside the lock.</summary>
    private Dictionary<string, Entry> Files()
    {
        if (_files is not null) return _files;
        _files = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(folder)) return _files;
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles())
            {
                if (file.Extension == Extension) _files[file.Name] = new Entry(file.Length, file.LastWriteTimeUtc);
                else if (file.Extension == ".tmp") Delete(file.FullName); // the app ended while saving
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("Could not list the saved beginnings of songs", ex);
        }
        return _files;
    }

    private static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
