using Velopack;
using Velopack.Sources;

namespace YtmWindows.Core.Updates;

/// <summary>The parts of the installer's update manager the app needs, so <see cref="UpdateService"/> can be tested.</summary>
public interface IUpdateClient
{
    /// <summary>False for a developer build or the portable zip: there is nothing to update.</summary>
    bool IsInstalled { get; }

    /// <summary>Looks for a newer release and downloads it. Returns its version, or null if there is none.</summary>
    Task<string?> DownloadNewerAsync(CancellationToken ct);

    /// <summary>Closes the app, installs the downloaded release and starts it again.</summary>
    void ApplyAndRestart();

    /// <summary>Installs the downloaded release once the app has exited, without starting it again.</summary>
    void ApplyOnExit();
}

/// <summary>
/// <see cref="IUpdateClient"/> backed by Velopack, reading releases from GitHub. For testing, the environment variable
/// <c>YTM_UPDATE_SOURCE</c> can name a local folder with packages made by <c>vpk pack</c> instead.
/// </summary>
public sealed class VelopackUpdateClient : IUpdateClient
{
    public const string RepositoryUrl = "https://github.com/thiomains/ytm-windows";

    private readonly UpdateManager _manager = CreateManager();
    private UpdateInfo? _downloaded;

    private static UpdateManager CreateManager() => new(Environment.GetEnvironmentVariable("YTM_UPDATE_SOURCE") is { Length: > 0 } local
        ? new SimpleFileSource(new DirectoryInfo(local))
        : new GithubSource(RepositoryUrl, accessToken: null, prerelease: false));

    public bool IsInstalled => _manager.IsInstalled && !_manager.IsPortable;

    public async Task<string?> DownloadNewerAsync(CancellationToken ct)
    {
        var update = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
        if (update is null) return null;
        await _manager.DownloadUpdatesAsync(update, cancelToken: ct).ConfigureAwait(false);
        _downloaded = update;
        return update.TargetFullRelease.Version.ToString();
    }

    /// <summary>
    /// Installs a release that was downloaded earlier but not installed, for example because Windows was shut down. If it
    /// returns true, the app has to exit at once; it is started again afterwards.
    /// </summary>
    public static bool ApplyWaiting()
    {
        try
        {
            var manager = CreateManager();
            if (!manager.IsInstalled || manager.IsPortable || manager.UpdatePendingRestart is not { } waiting) return false;
            manager.WaitExitThenApplyUpdates(waiting, silent: true, restart: true);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not install the waiting update", ex);
            return false; // the app itself still works
        }
    }

    // Like ApplyUpdatesAndRestart, but without the progress window of Velopack: it takes about two seconds
    public void ApplyAndRestart()
    {
        if (_downloaded is null) return;
        _manager.WaitExitThenApplyUpdates(_downloaded.TargetFullRelease, silent: true, restart: true);
        Environment.Exit(0);
    }

    public void ApplyOnExit()
    {
        if (_downloaded is not null)
            _manager.WaitExitThenApplyUpdates(_downloaded.TargetFullRelease, silent: true, restart: false);
    }
}

/// <summary>Result of a single check.</summary>
public enum UpdateCheckResult { NotInstalled, UpToDate, Ready, Failed }

/// <summary>
/// Checks for a new release shortly after start and then every few hours, downloads it in the background and reports
/// when it is ready. Errors are only logged: an update check must never bother the user.
/// </summary>
public sealed class UpdateService(IUpdateClient client, Func<bool> enabled, Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool IsInstalled => client.IsInstalled;

    /// <summary>Version of the downloaded release, or null while there is none.</summary>
    public string? ReadyVersion { get; private set; }

    /// <summary>Raised (on a background thread) when a release has been downloaded.</summary>
    public event EventHandler<string>? UpdateReady;

    /// <summary>Runs the periodic checks until <paramref name="ct"/> is cancelled. Skips each check while updates are turned off.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        if (!client.IsInstalled) return;
        try
        {
            await _delay(FirstCheckDelay, ct).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                if (enabled()) await CheckNowAsync(ct).ConfigureAwait(false);
                await _delay(CheckInterval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Checks once, whatever the setting says (the "Check now" button).</summary>
    public async Task<UpdateCheckResult> CheckNowAsync(CancellationToken ct = default)
    {
        if (!client.IsInstalled) return UpdateCheckResult.NotInstalled;
        if (ReadyVersion is not null) return UpdateCheckResult.Ready;

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ReadyVersion is not null) return UpdateCheckResult.Ready;
            Log.Info("Checking for updates");
            var version = await client.DownloadNewerAsync(ct).ConfigureAwait(false);
            if (version is null)
            {
                Log.Info("No update available");
                return UpdateCheckResult.UpToDate;
            }
            Log.Info($"Update {version} downloaded");
            ReadyVersion = version;
            UpdateReady?.Invoke(this, version);
            return UpdateCheckResult.Ready;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            Log.Error("Update check failed", ex);
            return UpdateCheckResult.Failed;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Restarts into the downloaded release.</summary>
    public void ApplyAndRestart()
    {
        if (ReadyVersion is null) return;
        Log.Info($"Restarting to install {ReadyVersion}");
        client.ApplyAndRestart();
    }

    /// <summary>Call when the app closes: a downloaded release is installed after it has exited.</summary>
    public void ApplyOnExit()
    {
        if (ReadyVersion is null) return;
        try
        {
            Log.Info($"Installing {ReadyVersion} after exit");
            client.ApplyOnExit();
        }
        catch (Exception ex) { Log.Error("Could not schedule the update", ex); }
    }
}
