using System.Net;
using System.Text.RegularExpressions;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public class RangedHttpStreamTests
{
    /// <summary>Verhält sich wie googlevideo: Range-Header verboten, "range"-Query erlaubt.</summary>
    private sealed class FakeGoogleVideo(byte[] data) : HttpMessageHandler
    {
        public readonly List<string> Ranges = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Headers.Range is not null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            var m = Regex.Match(request.RequestUri!.Query, @"range=(\d+)-(\d+)");
            if (!m.Success) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
            lock (Ranges) Ranges.Add($"{a}-{b}");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(data[a..(b + 1)]),
            });
        }
    }

    private static byte[] Data(int size)
    {
        var d = new byte[size];
        new Random(42).NextBytes(d);
        return d;
    }

    [Fact]
    public async Task Reads_whole_file_across_blocks()
    {
        var data = Data(RangedHttpStream.BlockSize * 2 + 1234);
        var fake = new FakeGoogleVideo(data);
        using var stream = new RangedHttpStream(new HttpClient(fake), new Uri("https://x.googlevideo.com/videoplayback?id=1"), data.Length);

        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        Assert.Equal(data, ms.ToArray());
        const int first = RangedHttpStream.FirstBlockSize;
        Assert.Equal($"0-{first - 1}", fake.Ranges[0]);
        Assert.Contains($"{first}-{first + RangedHttpStream.BlockSize - 1}", fake.Ranges);
        Assert.Contains($"{first + RangedHttpStream.BlockSize}-{data.Length - 1}", fake.Ranges);
    }

    [Fact]
    public async Task Seek_reads_from_new_position()
    {
        var data = Data(RangedHttpStream.BlockSize * 3);
        using var stream = new RangedHttpStream(new HttpClient(new FakeGoogleVideo(data)),
            new Uri("https://x.googlevideo.com/videoplayback?id=1"), data.Length);

        var pos = RangedHttpStream.FirstBlockSize + RangedHttpStream.BlockSize - 10; // über eine Blockgrenze lesen
        stream.Seek(pos, SeekOrigin.Begin);
        var buf = new byte[20];
        var read = await stream.ReadAsync(buf);
        Assert.Equal(20, read);
        Assert.Equal(data[pos..(pos + 20)], buf);

        stream.Seek(-5, SeekOrigin.End);
        Assert.Equal(5, stream.Read(buf, 0, 20));
        Assert.Equal(0, stream.Read(buf, 0, 20));
    }

    [Fact]
    public async Task Fixes_head_of_fragmented_mp4_in_first_block()
    {
        var head = FragmentedMp4Tests.DashHead();
        var data = head.Concat(Data(RangedHttpStream.BlockSize)).ToArray();
        using var stream = new RangedHttpStream(new HttpClient(new FakeGoogleVideo(data)),
            new Uri("https://x.googlevideo.com/videoplayback?id=1"), data.Length);

        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        var read = ms.ToArray();

        var expected = (byte[])data.Clone();
        Assert.True(FragmentedMp4.FixEditLists(expected));
        Assert.Equal(expected, read);
        Assert.NotEqual(data[..head.Length], read[..head.Length]);
    }
}
