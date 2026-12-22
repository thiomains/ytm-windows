using Microsoft.UI.Dispatching;
using YtmWindows.App.Helpers;
using YtmWindows.Core;
using YtmWindows.Core.Demo;
using YtmWindows.Core.Discord;
using YtmWindows.Core.Settings;

namespace YtmWindows.App.Services;

/// <summary>
/// Shows the playing song on the user's Discord profile while the setting is on. Looks at the player twice a second and
/// leaves the decision to <see cref="PresencePolicy"/>. Lives on the UI thread; the pipe runs in the background.
/// </summary>
public sealed class DiscordPresenceService
{
    /// <summary>"YTM for Windows" in Discord's developer portal. Public, not a secret.</summary>
    private const string ApplicationId = "1584721981205520415";

    /// <summary><c>YTM_DISCORD_PIPE=&lt;name&gt;</c> talks to that pipe instead of Discord, for tests.</summary>
    private static readonly string? TestPipe = Environment.GetEnvironmentVariable("YTM_DISCORD_PIPE") is { Length: > 0 } name ? name : null;

    private readonly PlaybackService _player;
    private readonly SettingsStore _settings;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly DispatcherQueueTimer _timer;
    private PresencePolicy _policy = new();
    private DiscordIpcClient? _client;
    private bool _switching;
    private bool _stopped; // for good: saving the volume on exit changes the settings, which must not connect again

    public DiscordPresenceService(PlaybackService player, SettingsStore settings)
    {
        _player = player;
        _settings = settings;
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(500);
        _timer.Tick += (_, _) => Look();
    }

    public DiscordStatus Status => _client?.Status ?? DiscordStatus.Waiting;

    /// <summary>Raised on the UI thread.</summary>
    public event Action? StatusChanged;

    // The demo's invented songs do not belong on a real profile
    private bool IsWanted => _settings.Current.DiscordPresence && (!DemoMode.IsOn || TestPipe is not null);

    public void Start()
    {
        _settings.Changed += s => _dispatcher.TryEnqueue(() => _ = ApplyAsync());
        _ = ApplyAsync();
    }

    /// <summary>Follows the switch. One change at a time: the old client's goodbye must not wipe what a new one shows.</summary>
    private async Task ApplyAsync()
    {
        if (_switching || _stopped) return;
        _switching = true;
        try
        {
            while (!_stopped && IsWanted != (_client is not null))
            {
                if (IsWanted)
                {
                    _policy = new PresencePolicy();
                    _client = new DiscordIpcClient(ApplicationId, TestPipe is null ? null : (string[])[TestPipe]);
                    _client.StatusChanged += _ => _dispatcher.TryEnqueue(() => { if (!_stopped) StatusChanged?.Invoke(); });
                    _timer.Start();
                    Look();
                }
                else
                {
                    _timer.Stop();
                    var client = _client!;
                    _client = null;
                    await client.DisposeAsync();
                }
            }
        }
        catch (Exception ex) { Log.Error("Could not switch the Discord presence", ex); }
        finally { _switching = false; }
        if (!_stopped) StatusChanged?.Invoke();
    }

    private void Look()
    {
        var player = new PlayerSnapshot(_player.Current, _player.IsPlaying, _player.IsBusy, _player.PositionSeconds, _player.DurationSeconds);
        switch (_policy.Update(player, DateTimeOffset.UtcNow, Loc.Get("Discord_Listen")))
        {
            case PresenceAction.Show: _client?.Set(_policy.Shown); break;
            case PresenceAction.Clear: _client?.Set(null); break;
        }
    }

    /// <summary>Clears the profile when the app closes. Discord also does that itself once the process is gone.</summary>
    public void Stop()
    {
        _stopped = true;
        _timer.Stop();
        if (_client is not { } client) return;
        _client = null;
        Task.Run(() => client.DisposeAsync().AsTask()).Wait(TimeSpan.FromMilliseconds(500));
    }
}
