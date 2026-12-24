using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.Graphics;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.Views;
using YtmWindows.Core;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Demo;
using YtmWindows.Core.Models;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;
using YtmWindows.Core.Updates;

namespace YtmWindows.App;

public sealed partial class MainWindow : Window
{
    private readonly SessionService _session = App.Services.GetRequiredService<SessionService>();
    private readonly TaskbarButtons? _taskbarButtons;
    private readonly YouTubeMusicApi _api = App.Services.GetRequiredService<YouTubeMusicApi>();
    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();

    public MainWindow()
    {
        InitializeComponent();
        ConfigureWindow();
        FocusFrame.Attach(Root);
        _session.Refresher = () => Services.SilentSignIn.RunAsync(DispatcherQueue, () => Root);
        _session.SignedOut += (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            MiniPlayerWindow.CloseMini();
            ShowLogin();
        });
        Closed += (_, _) =>
        {
            // The dispatcher queue runs on after XAML is gone; a timer that then touches a control ends in a crash
            DevSnapshot.Stop();
            ShellPage.Current?.StopTimers();
            MiniPlayerWindow.CloseSilently();
            _taskbarButtons?.Dispose();
            App.Services.GetRequiredService<Services.DiscordPresenceService>().Stop();
            App.Services.GetRequiredService<PlaybackService>().Dispose();
            App.Services.GetRequiredService<UpdateService>().ApplyOnExit();
        };
        DevSnapshot.Start(this);
        // Zurück/Wiedergabe/Weiter in der Fenstervorschau der Taskleiste
        _taskbarButtons = new TaskbarButtons(Win32Interop.GetWindowFromWindowId(AppWindow.Id),
            App.Services.GetRequiredService<PlaybackService>());
    }

    /// <summary>Beim Öffnen des Miniplayers ruht das Hauptfenster in der Taskleiste.</summary>
    public void MinimizeForMiniPlayer()
    {
        if (AppWindow.Presenter is OverlappedPresenter p) p.Minimize();
    }

    public void RestoreFromMiniPlayer()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }

    public double Scale => Content?.XamlRoot?.RasterizationScale ?? GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;

    /// <summary>Rechter Rand, den die Fenster-Schaltflächen belegen (in DIPs).</summary>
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
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.PreferredMinimumWidth = (int)(960 * scale);
            p.PreferredMinimumHeight = (int)(600 * scale);
        }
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

    private async Task OpenAsync()
    {
        if (DemoMode.Page == "login")
        {
            ShowLogin();
            return;
        }
        var session = _session.Load();
        if (session is { HasAuthCookies: true })
        {
            try
            {
                var account = await _api.GetAccountAsync();
                if (account is not null)
                {
                    ShowShell(account);
                    return;
                }
                if (await _session.TryRefreshAsync() && await _api.GetAccountAsync() is { } renewed)
                {
                    ShowShell(renewed);
                    return;
                }
                ShowLogin(Loc.Get("Error.SessionExpired"));
                return;
            }
            catch (HttpRequestException ex)
            {
                Log.Error("No connection at startup", ex);
                ShowShell(null); // offline: Oberfläche trotzdem zeigen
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

    public void ShowShell(Account? account)
    {
        if (!DemoMode.IsOn) _ = Task.Run(WarmUpAsync);
        Splash.Visibility = Visibility.Collapsed;
        RootFrame.Navigate(typeof(ShellPage), account, new DrillInNavigationTransitionInfo());
        RootFrame.BackStack.Clear();
    }

    /// <summary>Switches to another design. The caller builds the shell again afterwards, see <see cref="Designs.Load"/>.</summary>
    public void ApplyDesign(AppDesign design)
    {
        MiniPlayerWindow.CloseMini(); // its window would keep the old look
        Designs.Load(design);
        Root.Background = Designs.Get<Brush>("YtmFrameBrush");
        RootFrame.FontFamily = Designs.Get<FontFamily>("YtmTextFont");
        Caption.ApplyDesign();
    }

    private static async Task WarmUpAsync()
    {
        try { await App.Services.GetRequiredService<YtDlpResolver>().WarmUpAsync(); }
        catch (Exception ex) { Log.Error("Could not start yt-dlp ahead of time", ex); }
    }

    /// <summary>Bereiche innerhalb der Titelleiste, die Klicks bekommen sollen (Knöpfe, Regler).</summary>
    public void SetPassthrough(FrameworkElement[] elements)
    {
        var scale = Scale;
        var rects = elements
            .Where(e => e.Visibility == Visibility.Visible && e.ActualWidth > 0 && e.XamlRoot is not null)
            .Select(e =>
            {
                var b = e.TransformToVisual(null).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                return new RectInt32((int)Math.Round(b.X * scale), (int)Math.Round(b.Y * scale),
                    (int)Math.Round(b.Width * scale), (int)Math.Round(b.Height * scale));
            })
            .ToArray();
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, rects);
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
