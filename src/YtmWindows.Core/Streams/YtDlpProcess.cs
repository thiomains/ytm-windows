using System.Diagnostics;
using System.Text;

namespace YtmWindows.Core.Streams;

/// <summary>One yt-dlp run that gets its address only after it was started.</summary>
internal interface IYtDlpProcess
{
    bool HasExited { get; }

    /// <summary>Hands over the address and returns the JSON as soon as it is there, before the process has ended.</summary>
    Task<ProcessRunner.Result> RunAsync(string url, TimeSpan timeout, CancellationToken ct);

    /// <summary>Lets the process end (without an address if it never got one) and frees it.</summary>
    Task FinishAsync();
}

/// <summary>
/// yt-dlp that unpacks itself and loads Python (about 1 s), then waits for the address on standard input: with
/// <c>-a -</c> or in our plugin (ytm_windows.py). If the app ends or crashes, the pipe closes and the waiting
/// process ends by itself.
/// </summary>
internal sealed class YtDlpProcess : IYtDlpProcess
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);
    private readonly Process _process;
    private readonly Task<string> _stderr;
    private bool _handedOver;

    /// <summary>The plugin starts its messages with this.</summary>
    private const string PluginPrefix = "ytm-windows: ";

    private YtDlpProcess(Process process)
    {
        _process = process;
        _stderr = process.StandardError.ReadToEndAsync(); // from the start, so a full pipe never blocks yt-dlp
    }

    public static YtDlpProcess Start(string exe, IEnumerable<string> args) => new(StartWaiting(exe, args));

    /// <summary>Starts yt-dlp with a standard input for addresses.</summary>
    internal static Process StartWaiting(string exe, IEnumerable<string> args)
    {
        var psi = ProcessRunner.StartInfo(exe, args);
        psi.RedirectStandardInput = true;
        psi.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        // A waiting process must not lock the app folder, an update replaces it
        psi.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
        return Process.Start(psi) ?? throw new StreamResolveException("Could not start yt-dlp.");
    }

    internal static void LogPluginMessages(string stderr)
    {
        foreach (var line in stderr.Split('\n').Where(l => l.StartsWith(PluginPrefix, StringComparison.Ordinal)))
            Log.Info($"yt-dlp plugin: {line[PluginPrefix.Length..].Trim()}");
    }

    public bool HasExited => _process.HasExited;

    public async Task<ProcessRunner.Result> RunAsync(string url, TimeSpan timeout, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        try
        {
            _handedOver = true;
            await _process.StandardInput.WriteLineAsync(url.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
            _process.StandardInput.Close();

            // -J prints a single line; unpacked files are removed afterwards, which takes another 0.4 s
            var json = await _process.StandardOutput.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(json) && json.Trim() != "null") return new(0, json, "");

            await _process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            return new(_process.ExitCode, "", await _stderr.WaitAsync(timeoutCts.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            Kill();
            if (ct.IsCancellationRequested) throw;
            throw new StreamResolveException("yt-dlp timed out.");
        }
        catch (IOException ex) // the waiting process has ended in the meantime
        {
            throw new StreamResolveException($"yt-dlp ended unexpectedly: {ex.Message}");
        }
    }

    public async Task FinishAsync()
    {
        try
        {
            if (!_handedOver) _process.StandardInput.Close();
            using var cts = new CancellationTokenSource(ExitTimeout);
            await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            LogPluginMessages(await _stderr.WaitAsync(cts.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) { Kill(); }
        catch (IOException) { } // already gone
        finally { _process.Dispose(); }
    }

    private void Kill()
    {
        try { _process.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
}
