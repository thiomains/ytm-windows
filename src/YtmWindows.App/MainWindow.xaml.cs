using System.Net;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.Views;
using YtmWindows.Core;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Demo;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Instances;
using YtmWindows.Core.Models;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;
using YtmWindows.Core.Updates;

namespace YtmWindows.App;

public sealed partial class MainWindow : Window
{
    private readonly SessionService _session = App.Services.GetRequiredService<SessionService>();
    private readonly BrowserSignOut _browserSignOut = App.Services.GetRequiredService<BrowserSignOut>();
    private readonly TaskbarButtons _taskbarButtons;
    private readonly Tray _tray;
    private readonly WindowMessages _messages;
    private readonly YouTubeMusicApi _api = App.Services.GetRequiredService<YouTubeMusicApi>();
    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();

    public MainWindow()
    {
        InitializeComponent();
        ConfigureWindow();
        FocusFrame.Attach(Root);
        _session.Refresher = () => Services.SilentSignIn.RunAsync(DispatcherQueue, () => IsClosed ? null : Root);
        _browserSignOut.Clear = () => Services.SilentSignIn.ForgetAsync(DispatcherQueue, () => IsClosed ? null : Root);
        _session.SignedOut += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            MiniPlayerWindow.CloseMini();
            ShowLogin();
        });
        Closed += (_, _) => CleanUp(installUpdate: !_isReplaced);
        DevSnapshot.Start(this);
        var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        var playback = App.Services.GetRequiredService<PlaybackService>();
        // Previous/play/next in the window preview of the taskbar
        _taskbarButtons = new TaskbarButtons(hwnd, playback);
        _tray = new Tray(this, playback, _settings);
        _messages = new WindowMessages(hwnd, OnMessage);
        AppWindow.Closing += (_, e) =>
        {
            // Before the sign-in nothing plays, so there is no reason to stay
            if (_quits || ShellPage.Current is null || !_tray.KeepsRunning) return;
            e.Cancel = true;
            HideWindow();
            _tray.ShowHintOnce();
        };
    }

    /// <summary>
    /// The app ends: nothing may go on that touches a control or belongs to Windows. Everything the user has set is saved already or
    /// is now.
    /// </summary>
    private void CleanUp(bool installUpdate)
    {
        if (IsClosed) return;
        IsClosed = true;
        Program.Instance.StopAnswering(); // a start from now on waits until this one is gone
        // The dispatcher queue runs on after XAML is gone; a timer that then touches a control ends in a crash
        DevSnapshot.Stop();
        ShellPage.Current?.StopTimers();
        MiniPlayerWindow.CloseSilently();
        _wanted?.Stop();
        _tray.Dispose();
        _taskbarButtons.Dispose();
        _messages.Dispose();
        App.Services.GetRequiredService<Services.DiscordPresenceService>().Stop();
        App.Services.GetRequiredService<Services.PhoneRemoteService>().Stop();
        App.Services.GetRequiredService<PlaybackService>().Dispose();
        App.Services.GetRequiredService<ConnectionMonitor>().Dispose();
        if (installUpdate) App.Services.GetRequiredService<UpdateService>().ApplyOnExit();
    }

    private DispatcherQueueTimer? _wanted;

    /// <summary>
    /// The contrast theme or the text size of Windows is another one now. As for a change of the design everything is built again, and
    /// the page that was open comes back. Windows sends several messages and takes a moment until its colours are the new ones.
    /// </summary>
    private void FollowWindows()
    {
        if (_wanted is null)
        {
            _wanted = DispatcherQueue.CreateTimer();
            _wanted.Interval = TimeSpan.FromMilliseconds(400);
            _wanted.IsRepeating = false;
            _wanted.Tick += (_, _) =>
            {
                if (IsClosed || Designs.Wanted == Designs.LoadedFor) return;
                Log.Info($"Contrast theme {(Contrast.IsOn ? "on" : "off")}, text size {Ui.TextScale:P0}");
                var mini = MiniPlayerWindow.IsOpen;
                ApplyDesign(_settings.Current.Design);
                switch (RootFrame.Content)
                {
                    case ShellPage shell: ShowShell(shell.VM.Account, shell.Place); break;
                    case OnboardingPage page: page.Reload(); break;
                    case LoginPage { CanReload: true }: ShowLogin(); break;
                }
                if (mini) MiniPlayerWindow.Open();
            };
        }
        _wanted.Stop();
        _wanted.Start();
    }

    private bool OnMessage(uint message, nint wParam, nint lParam)
    {
        if (Contrast.IsNews(message) && !IsClosed) FollowWindows();
        const uint WM_ENDSESSION = 0x0016;
        if (message != WM_ENDSESSION || wParam == 0) return false;
        // Windows signs out or shuts down, or an installer wants the files. The process may be gone right after this message, so the
        // update that is waiting must not start now; the next start installs it
        Log.Info("Windows ends the app");
        _quits = true;
        CleanUp(installUpdate: false);
        DispatcherQueue.TryEnqueue(Close); // an installer waits for the process to end
        return false;
    }

    public bool IsClosed { get; private set; }
    /// <summary>The installer is about to replace or remove the app; an update that installs itself now would get in its way.</summary>
    private bool _isReplaced;

    /// <summary>What a second start or the installer asks for, see <see cref="Program.Instance"/>. False once the app is closing.</summary>
    public Task<bool> AnswerAsync(string request)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = DispatcherQueue.TryEnqueue(() =>
        {
            if (IsClosed)
            {
                done.SetResult(false);
                return;
            }
            Log.Info($"Another process asks: {request}");
            done.SetResult(true);
            if (request == RunningApp.Quit)
            {
                _isReplaced = true;
                Quit();
            }
            else BringToFront();
        });
        return queued ? done.Task : Task.FromResult(false);
    }

    /// <summary>The window is closed and the app only sits in the notification area.</summary>
    public bool IsHidden { get; private set; }
    /// <summary>For what moves all the time while music plays.</summary>
    public event Action? HiddenChanged;

    /// <summary>For a start without a window, see <see cref="Program.InTray"/>.</summary>
    public void HideWindow()
    {
        if (IsHidden) return;
        IsHidden = true;
        AppWindow.Hide();
        _taskbarButtons.Rest();
        ShellPage.Current?.Rest(true);
        HiddenChanged?.Invoke();
    }

    /// <summary>The page is up to date again before anyone sees it.</summary>
    private void Unhide()
    {
        if (!IsHidden) return;
        IsHidden = false;
        ShellPage.Current?.Rest(false);
        HiddenChanged?.Invoke();
        App.Services.GetRequiredService<VisibleSongPreloader>().Wake();
    }

    /// <summary>
    /// Back to the user from wherever it is: minimized, hidden, behind other windows or while only the miniplayer is there.
    /// </summary>
    public void BringToFront()
    {
        _tray.Dismiss();
        MiniPlayerWindow.CloseMini();
        Unhide();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore(!DevSnapshot.IsOn);
        DevSnapshot.Show(this);
        if (!DevSnapshot.IsOn) Foreground.Take(this);
    }

    /// <summary>Ends the app, also if closing only hides the window.</summary>
    public void Quit()
    {
        _quits = true;
        Close();
    }

    private bool _quits;

    /// <summary>Installs the update that is ready. The window only comes back if there was one.</summary>
    public void RestartForUpdate() =>
        App.Services.GetRequiredService<UpdateService>().ApplyAndRestart(IsHidden ? [Program.TrayArgument] : []);

    /// <summary>While the miniplayer opens, the main window goes to the taskbar.</summary>
    public void MinimizeForMiniPlayer()
    {
        if (!IsHidden && AppWindow.Presenter is OverlappedPresenter p) p.Minimize(); // a hidden one would come back to the taskbar
    }

    public void RestoreFromMiniPlayer()
    {
        Unhide();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore(!DevSnapshot.IsOn);
        DevSnapshot.Show(this);
    }

    public double Scale => Content?.XamlRoot?.RasterizationScale ?? GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;

    /// <summary>Right margin taken up by the window buttons (in DIPs).</summary>
    public double CaptionButtonsWidth => Caption.ActualWidth;

    private void ConfigureWindow()
    {
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed; // own buttons instead (CaptionButtons)
        SetTitleBar(SplashDragArea);
        Caption.Attach(this);

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        var scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var w = Math.Min((int)(1360 * scale), area.Width);
        var h = Math.Min((int)(880 * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        LimitSize(scale);
        Root.Loaded += (_, _) => Root.XamlRoot.Changed += (_, _) =>
        {
            if (Scale == _scale) return;
            // On a monitor with another scale. The page keeps its size in its own units, so nothing else says that the pixels are others
            LimitSize(Scale);
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => { if (!IsClosed) SetPassthrough(_passthrough); });
        };
    }

    private double _scale;

    /// <summary>What the page needs, but never more than fits on the monitor: 960 × 600 is more than a small laptop has at 175 %.</summary>
    private void LimitSize(double scale)
    {
        _scale = scale;
        if (AppWindow.Presenter is not OverlappedPresenter p) return;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        p.PreferredMinimumWidth = Math.Min((int)(960 * scale), area.Width);
        p.PreferredMinimumHeight = Math.Min((int)(600 * scale), area.Height);
    }

    public Task StartAsync()
    {
        if (!_settings.Current.Onboarding && DemoMode.Page != "onboarding") return OpenAsync();
        ShowOnboarding(new OnboardingArgs());
        return Task.CompletedTask;
    }

    /// <summary>The questions of the first start are answered: on to the sign-in.</summary>
    public void FinishOnboarding()
    {
        _settings.Update(s => s with { Onboarding = false });
        _ = OpenAsync();
    }

    /// <summary>The start picture does not stay longer than this; the name of the user can come later.</summary>
    private static readonly TimeSpan MaxAccountWait = TimeSpan.FromSeconds(8);

    /// <summary>Who is signed in; null if the sign-in has expired and cannot be renewed.</summary>
    /// <exception cref="TimeoutException">No answer within the limit.</exception>
    public async Task<Account?> AskAccountAsync(TimeSpan limit) =>
        await _api.GetAccountAsync().WaitAsync(limit)
        ?? (await _session.TryRefreshAsync() ? await _api.GetAccountAsync() : null);

    private async Task OpenAsync()
    {
        _ = _browserSignOut.RunAsync(); // left over if the app was closed right after signing out
        if (DemoMode.Page == "login")
        {
            ShowLogin();
            return;
        }
        _ = App.Services.GetRequiredService<RuntimeSetup>().StartAsync(); // may be done by the time the user has signed in
        var session = _session.Load();
        if (session is { HasAuthCookies: true })
        {
            try
            {
                if (await AskAccountAsync(MaxAccountWait) is { } account) ShowShell(account);
                else ShowLogin(Loc.Get("Error.SessionExpired"));
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or InnerTubeException { Status: >= HttpStatusCode.InternalServerError })
            {
                // Nothing says that the sign-in is no good: show the interface anyway, it asks again once YouTube answers
                Log.Info($"No answer at startup: {ex.Message}");
                App.Services.GetRequiredService<ConnectionMonitor>().Lost();
                ShowShell(null);
                return;
            }
            catch (Exception ex)
            {
                Log.Error("Account request failed", ex);
            }
        }
        ShowLogin();
    }

    public void ShowOnboarding(OnboardingArgs args)
    {
        Splash.Visibility = Visibility.Collapsed;
        SetPassthrough([]);
        RootFrame.Navigate(typeof(OnboardingPage), args,
            args.IsReload ? new SuppressNavigationTransitionInfo() : new DrillInNavigationTransitionInfo());
        RootFrame.BackStack.Clear();
    }

    public void ShowLogin(string? message = null)
    {
        Splash.Visibility = Visibility.Collapsed;
        SetPassthrough([]);
        RootFrame.Navigate(typeof(LoginPage), message, new DrillInNavigationTransitionInfo());
        RootFrame.BackStack.Clear();
    }

    /// <summary>
    /// The sign-in has expired. All requests of a page find out, and the music that plays on asks for more songs: the second message must
    /// not take away the browser in which the user is just signing in.
    /// </summary>
    public void ShowExpired()
    {
        if (!IsClosed && RootFrame.Content is not LoginPage) ShowLogin(Loc.Get("Error.SessionExpired"));
    }

    /// <param name="place">Where the user was before the shell had to be built again.</param>
    public void ShowShell(Account? account, ShellPlace? place = null)
    {
        WarmUp();
        Splash.Visibility = Visibility.Collapsed;
        RootFrame.Navigate(typeof(ShellPage), account, place is null ? new DrillInNavigationTransitionInfo() : new SuppressNavigationTransitionInfo());
        RootFrame.BackStack.Clear();
        if (place is not null) ShellPage.Current?.Restore(place);
    }

    /// <summary>Switches to another design. The caller builds the shell again afterwards, see <see cref="Designs.Load"/>.</summary>
    public void ApplyDesign(AppDesign design)
    {
        MiniPlayerWindow.CloseMini(); // its window would keep the old look
        _tray.Dismiss();
        Designs.Load(design);
        Root.Background = Designs.Get<Brush>("YtmFrameBrush");
        RootFrame.FontFamily = Designs.Get<FontFamily>("YtmTextFont");
        Caption.ApplyDesign();
    }

    /// <summary>Lets yt-dlp get ready for the first song, also again with a runtime that has just arrived.</summary>
    public static void WarmUp()
    {
        if (!DemoMode.IsOn) _ = Task.Run(async () =>
        {
            try { await App.Services.GetRequiredService<YtDlpResolver>().WarmUpAsync(); }
            catch (Exception ex) { Log.Error("Could not start yt-dlp ahead of time", ex); }
        });
    }

    /// <summary>Areas within the title bar that should receive clicks (buttons, sliders).</summary>
    public void SetPassthrough(FrameworkElement[] elements) => Passthrough.Set(AppWindow, Scale, _passthrough = elements);
    private FrameworkElement[] _passthrough = [];

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
