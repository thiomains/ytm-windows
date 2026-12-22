using System.IO.Pipes;
using System.Text.Json.Nodes;

namespace YtmWindows.Core.Discord;

public enum DiscordStatus
{
    /// <summary>Nothing to show yet, so Discord was not contacted.</summary>
    Waiting,
    Connected,
    /// <summary>Discord is not running or refused the connection; tried again in the background.</summary>
    NotFound,
}

/// <summary>
/// Tells the Discord app on this computer what is playing, over its local named pipe. That needs only the public
/// application ID, no sign-in. Everything runs in the background and errors are only logged: without Discord the
/// player must not notice anything.
/// </summary>
public sealed class DiscordIpcClient : IAsyncDisposable
{
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan LastRetry = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan GoodbyeTimeout = TimeSpan.FromSeconds(0.3);

    /// <summary>Several Discord versions side by side each take the next free number.</summary>
    public static IReadOnlyList<string> DefaultPipes { get; } = [.. Enumerable.Range(0, 10).Select(i => $"discord-ipc-{i}")];

    private readonly string _applicationId;
    private readonly IReadOnlyList<string> _pipes;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _changed = new(0, 1);
    private readonly SemaphoreSlim _write = new(1, 1);
    private readonly Task _loop;
    private volatile PresenceActivity? _activity;
    private int _nonce;

    public DiscordIpcClient(string applicationId, IReadOnlyList<string>? pipes = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _applicationId = applicationId;
        _pipes = pipes ?? DefaultPipes;
        _delay = delay ?? Task.Delay;
        _loop = Task.Run(RunAsync);
    }

    public DiscordStatus Status { get; private set; }

    /// <summary>Raised on a background thread.</summary>
    public event Action<DiscordStatus>? StatusChanged;

    /// <summary>Shows an activity, or nothing (null). Returns at once; only the latest call counts.</summary>
    public void Set(PresenceActivity? activity)
    {
        _activity = activity;
        try { _changed.Release(); }
        catch (SemaphoreFullException) { } // the loop has not picked up the previous change yet and will see this one
    }

    private async Task RunAsync()
    {
        var ct = _stop.Token;
        var retry = FirstRetry;
        try
        {
            while (true)
            {
                // No connection while there is nothing to show
                while (_activity is null)
                {
                    SetStatus(DiscordStatus.Waiting);
                    await _changed.WaitAsync(ct).ConfigureAwait(false);
                }

                try
                {
                    var pipe = await ConnectAsync(ct).ConfigureAwait(false);
                    if (pipe is not null)
                    {
                        await using (pipe.ConfigureAwait(false))
                        {
                            await HandshakeAsync(pipe, ct).ConfigureAwait(false);
                            Log.Info("Connected to Discord");
                            retry = FirstRetry;
                            SetStatus(DiscordStatus.Connected);
                            await ServeAsync(pipe, ct).ConfigureAwait(false);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException)
                {
                    // Discord was closed, or is still starting
                    if (Status != DiscordStatus.NotFound) Log.Info($"No connection to Discord: {ex.Message}");
                }
                SetStatus(DiscordStatus.NotFound);
                await _delay(retry, ct).ConfigureAwait(false);
                retry = retry * 2 < LastRetry ? retry * 2 : LastRetry;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Error("Discord connection stopped", ex); }
    }

    private async Task<NamedPipeClientStream?> ConnectAsync(CancellationToken ct)
    {
        foreach (var name in _pipes)
        {
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(TimeSpan.Zero, ct).ConfigureAwait(false);
                return pipe;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false); // no Discord behind this number
            }
            catch
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        if (Status != DiscordStatus.NotFound) Log.Info("Discord is not running");
        return null;
    }

    private async Task HandshakeAsync(Stream pipe, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(HandshakeTimeout);
        try
        {
            await new IpcFrame(IpcOpcode.Handshake, new JsonObject { ["v"] = 1, ["client_id"] = _applicationId })
                .WriteAsync(pipe, timeout.Token).ConfigureAwait(false);
            while (true)
            {
                var frame = await IpcFrame.ReadAsync(pipe, timeout.Token).ConfigureAwait(false);
                if (frame.Opcode == IpcOpcode.Close) throw new IOException($"Discord refused: {Text(frame.Json, "message")}");
                if (Text(frame.Json, "evt") == "READY") return;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Discord did not answer");
        }
    }

    /// <summary>Sends changes and reads answers until Discord closes the pipe (throws) or the client is disposed.</summary>
    private async Task ServeAsync(Stream pipe, CancellationToken ct)
    {
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var reading = ReadLoopAsync(pipe, ended.Token);
        var sending = SendLoopAsync(pipe, ended.Token);
        var first = await Task.WhenAny(reading, sending).ConfigureAwait(false);
        await ended.CancelAsync().ConfigureAwait(false);
        await Task.WhenAll(reading, sending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (ct.IsCancellationRequested) await SayGoodbyeAsync(pipe).ConfigureAwait(false);
        await first.ConfigureAwait(false);
    }

    private async Task SendLoopAsync(Stream pipe, CancellationToken ct)
    {
        while (true)
        {
            _changed.Wait(0, CancellationToken.None); // a change from before connecting goes out now, not twice
            await SendAsync(pipe, _activity, ct).ConfigureAwait(false);
            await _changed.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task ReadLoopAsync(Stream pipe, CancellationToken ct)
    {
        while (true)
        {
            var frame = await IpcFrame.ReadAsync(pipe, ct).ConfigureAwait(false);
            switch (frame.Opcode)
            {
                case IpcOpcode.Ping:
                    await WriteAsync(pipe, new IpcFrame(IpcOpcode.Pong, frame.Json?.DeepClone()), ct).ConfigureAwait(false);
                    break;
                case IpcOpcode.Close:
                    throw new IOException($"Discord closed the connection: {Text(frame.Json, "message")}");
                case IpcOpcode.Frame when Text(frame.Json, "evt") == "ERROR":
                    Log.Error($"Discord rejected the activity: {Text(frame.Json?["data"], "message")}");
                    break;
            }
        }
    }

    private Task SendAsync(Stream pipe, PresenceActivity? activity, CancellationToken ct)
    {
        // Without "activity" Discord clears what this process showed
        var args = new JsonObject { ["pid"] = Environment.ProcessId };
        if (activity is not null) args["activity"] = activity.ToJson();
        return WriteAsync(pipe, new IpcFrame(IpcOpcode.Frame, new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = args,
            ["nonce"] = Interlocked.Increment(ref _nonce).ToString(System.Globalization.CultureInfo.InvariantCulture),
        }), ct);
    }

    private async Task WriteAsync(Stream pipe, IpcFrame frame, CancellationToken ct)
    {
        await _write.WaitAsync(ct).ConfigureAwait(false);
        try { await frame.WriteAsync(pipe, ct).ConfigureAwait(false); }
        finally { _write.Release(); }
    }

    /// <summary>Clears the profile before the pipe closes.</summary>
    private async Task SayGoodbyeAsync(Stream pipe)
    {
        using var timeout = new CancellationTokenSource(GoodbyeTimeout);
        try
        {
            await SendAsync(pipe, null, timeout.Token).ConfigureAwait(false);
            // Wait for the answer: closing at once could drop the message
            await IpcFrame.ReadAsync(pipe, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException) { }
    }

    private void SetStatus(DiscordStatus status)
    {
        if (Status == status) return;
        Status = status;
        StatusChanged?.Invoke(status);
    }

    private static string? Text(JsonNode? node, string name) =>
        node is JsonObject o && o[name] is JsonValue v && v.TryGetValue<string>(out var text) ? text : null;

    /// <summary>Clears the profile and disconnects; takes well under a second.</summary>
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
    }
}
