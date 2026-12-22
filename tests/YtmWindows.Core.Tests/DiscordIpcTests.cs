using System.IO.Pipes;
using System.Text.Json.Nodes;
using YtmWindows.Core.Discord;

namespace YtmWindows.Core.Tests;

/// <summary>The pipe to Discord, against a server of our own.</summary>
public class DiscordIpcTests : IAsyncDisposable
{
    private readonly string _pipe = "ytm-test-" + Guid.NewGuid().ToString("N");
    private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(20));
    private readonly List<TimeSpan> _waits = [];
    private DiscordIpcClient? _client;

    public async ValueTask DisposeAsync()
    {
        if (_client is not null) await _client.DisposeAsync();
        _timeout.Dispose();
        GC.SuppressFinalize(this);
    }

    private static PresenceActivity Song(string title) =>
        new() { Title = title, Link = "https://music.youtube.com/watch?v=x", Start = DateTimeOffset.UnixEpoch };

    private DiscordIpcClient Client()
    {
        // The first name never exists, as with Discord on a higher number
        return _client = new DiscordIpcClient("42", [_pipe + "-none", _pipe], async (wait, ct) =>
        {
            lock (_waits) _waits.Add(wait);
            await Task.Delay(20, ct);
        });
    }

    private NamedPipeServerStream Server() =>
        new(_pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private async Task<IpcFrame> Read(Stream s) => await IpcFrame.ReadAsync(s, _timeout.Token);
    private async Task Write(Stream s, IpcOpcode op, JsonNode json) => await new IpcFrame(op, json).WriteAsync(s, _timeout.Token);

    private async Task Accept(NamedPipeServerStream server)
    {
        await server.WaitForConnectionAsync(_timeout.Token);
        var hello = await Read(server);
        Assert.Equal(IpcOpcode.Handshake, hello.Opcode);
        Assert.Equal("42", (string?)hello.Json!["client_id"]);
        Assert.Equal(1, (int)hello.Json["v"]!);
        await Write(server, IpcOpcode.Frame, new JsonObject { ["cmd"] = "DISPATCH", ["evt"] = "READY" });
    }

    private async Task<string?> ReadTitle(Stream s)
    {
        var frame = await Read(s);
        Assert.Equal("SET_ACTIVITY", (string?)frame.Json!["cmd"]);
        Assert.Equal(Environment.ProcessId, (int)frame.Json["args"]!["pid"]!);
        return (string?)frame.Json["args"]!["activity"]?["details"];
    }

    [Fact]
    public async Task Frame_survives_a_stream_that_delivers_single_bytes()
    {
        var memory = new MemoryStream();
        await new IpcFrame(IpcOpcode.Frame, new JsonObject { ["a"] = "ü" }).WriteAsync(memory, default);
        Assert.Equal(new byte[] { 1, 0, 0, 0 }, memory.ToArray()[..4]);
        Assert.Equal(memory.Length - 8, memory.ToArray()[4]);
        var frame = await IpcFrame.ReadAsync(new SlowStream(memory.ToArray()), default);
        Assert.Equal("ü", (string?)frame.Json!["a"]);
    }

    [Fact]
    public async Task Broken_frames_are_refused()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFrame.ReadAsync(new MemoryStream([1, 0, 0, 0, 255, 255, 255, 255]), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFrame.ReadAsync(new MemoryStream([9, 0, 0, 0, 0, 0, 0, 0]), default));
        await Assert.ThrowsAsync<InvalidDataException>(() => IpcFrame.ReadAsync(new MemoryStream([1, 0, 0, 0, 1, 0, 0, 0, (byte)'{']), default));
        await Assert.ThrowsAsync<EndOfStreamException>(() => IpcFrame.ReadAsync(new MemoryStream([1, 0]), default));
    }

    [Fact]
    public async Task Shows_changes_answers_pings_and_clears_at_the_end()
    {
        await using var server = Server();
        var client = Client();
        client.Set(Song("One"));
        await Accept(server);
        Assert.Equal("One", await ReadTitle(server));
        Assert.Equal(DiscordStatus.Connected, client.Status);

        client.Set(Song("Two"));
        Assert.Equal("Two", await ReadTitle(server));

        await Write(server, IpcOpcode.Ping, new JsonObject { ["n"] = 7 });
        var pong = await Read(server);
        Assert.Equal(IpcOpcode.Pong, pong.Opcode);
        Assert.Equal(7, (int)pong.Json!["n"]!);

        client.Set(null);
        Assert.Null(await ReadTitle(server));

        client.Set(Song("Three"));
        Assert.Equal("Three", await ReadTitle(server));
        var closing = client.DisposeAsync().AsTask();
        Assert.Null(await ReadTitle(server));
        await closing;
    }

    [Fact]
    public async Task An_error_answer_does_not_end_the_connection()
    {
        await using var server = Server();
        var client = Client();
        client.Set(Song("One"));
        await Accept(server);
        await ReadTitle(server);
        await Write(server, IpcOpcode.Frame, new JsonObject { ["evt"] = "ERROR", ["data"] = new JsonObject { ["message"] = "no" } });
        client.Set(Song("Two"));
        Assert.Equal("Two", await ReadTitle(server));
    }

    [Fact]
    public async Task Discord_started_later_gets_the_current_song()
    {
        var client = Client();
        var missing = new TaskCompletionSource();
        client.StatusChanged += s => { if (s == DiscordStatus.NotFound) missing.TrySetResult(); };
        client.Set(Song("Old"));
        await missing.Task.WaitAsync(_timeout.Token);
        client.Set(Song("Current"));

        await using var server = Server();
        await Accept(server);
        Assert.Equal("Current", await ReadTitle(server));
    }

    [Fact]
    public async Task Paused_without_discord_stops_looking()
    {
        var client = Client();
        client.Set(Song("One"));
        while (client.Status != DiscordStatus.NotFound) await Task.Delay(5, _timeout.Token);
        client.Set(null);
        while (client.Status != DiscordStatus.Waiting) await Task.Delay(5, _timeout.Token);
    }

    [Fact]
    public async Task Restarted_discord_gets_the_song_again()
    {
        var client = Client();
        await using (var first = Server())
        {
            client.Set(Song("One"));
            await Accept(first);
            Assert.Equal("One", await ReadTitle(first));
        }
        await using var second = Server();
        await Accept(second);
        Assert.Equal("One", await ReadTitle(second));
    }

    [Fact]
    public async Task Waits_longer_after_each_failed_attempt()
    {
        Client().Set(Song("One"));
        while (true)
        {
            lock (_waits) if (_waits.Count >= 9) break;
            await Task.Delay(20, _timeout.Token);
        }
        lock (_waits) Assert.Equal([0.5, 1, 2, 4, 8, 16, 32, 60, 60], _waits.Take(9).Select(w => w.TotalSeconds));
    }

    [Fact]
    public async Task Without_a_song_discord_is_not_contacted()
    {
        await using var server = Server();
        var client = Client();
        client.Set(null);
        await Task.Delay(200, _timeout.Token);
        Assert.False(server.IsConnected);
        Assert.Equal(DiscordStatus.Waiting, client.Status);
    }

    /// <summary>Returns one byte per read, as a pipe may.</summary>
    private sealed class SlowStream(byte[] data) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            base.ReadAsync(buffer.Length > 1 ? buffer[..1] : buffer, ct);
    }
}
