using System.Diagnostics;

namespace YtmWindows.Core.Streams;

/// <summary>
/// One yt-dlp process that resolves one address after the other in the background (see "ytmwindows:many" in
/// ytm_windows.py). Saves the second a new process needs to unpack itself and load Python. It runs with low priority
/// and ends when standard input is closed, so also when the app ends.
/// </summary>
internal sealed class YtDlpWorker : IYtDlpProcess
{
    private const string Ready = "ytm-windows: ready";
    private const string Error = "ERROR:";
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);

    private readonly Process _process;
    private readonly Task<string> _stderr;
    private bool _isReady;

    private YtDlpWorker(Process process)
    {
        _process = process;
        _stderr = process.StandardError.ReadToEndAsync(); // from the start, so a full pipe never blocks yt-dlp
    }

    public static YtDlpWorker Start(string exe, IEnumerable<string> args)
    {
        var process = YtDlpProcess.StartWaiting(exe, args);
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } // the playing song comes first
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return new YtDlpWorker(process);
    }

    public bool HasExited => _process.HasExited;

    /// <summary>Not for several songs at the same time.</summary>
    public async Task<ProcessRunner.Result> RunAsync(string url, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            while (!_isReady)
                _isReady = await ReadLineAsync(timeoutCts.Token).ConfigureAwait(false) == Ready;

            _isReady = false;
            await _process.StandardInput.WriteLineAsync(url.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(timeoutCts.Token).ConfigureAwait(false);

            var error = "";
            while (true)
            {
                var line = await ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
                if (line.StartsWith('{')) return new(0, line, "");
                if (line.StartsWith(Error, StringComparison.Ordinal)) error = line;
                if (line != Ready) continue;
                _isReady = true; // on to the next song without a result for this one
                return new(1, "", error);
            }
        }
        catch (OperationCanceledException)
        {
            Kill(); // its answer would otherwise be taken for the one to the next address
            if (ct.IsCancellationRequested) throw;
            throw new StreamResolveException("yt-dlp timed out.");
        }
        catch (IOException ex)
        {
            throw new StreamResolveException($"yt-dlp ended unexpectedly: {ex.Message}");
        }
    }

    private async Task<string> ReadLineAsync(CancellationToken ct) =>
        await _process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false)
        ?? throw new StreamResolveException("yt-dlp ended unexpectedly.");

    public async Task FinishAsync()
    {
        try
        {
            _process.StandardInput.Close();
            using var cts = new CancellationTokenSource(ExitTimeout);
            // Read to the end: yt-dlp could not end while it still has something to write
            await _process.StandardOutput.ReadToEndAsync(cts.Token).ConfigureAwait(false);
            await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            YtDlpProcess.LogPluginMessages(await _stderr.WaitAsync(cts.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) { Kill(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException) { } // already gone
        finally { _process.Dispose(); }
    }

    private void Kill()
    {
        try { _process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
