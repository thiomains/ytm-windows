using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using YtmWindows.App.Controls;
using YtmWindows.App.Helpers;
using YtmWindows.App.Views;
using YtmWindows.Core.Settings;

namespace YtmWindows.App;

/// <summary>
/// Small window with the playback controls (4.3). While it is open, the main window stays minimized;
/// closing it brings the main window back. There is at most one miniplayer window.
/// It has no title bar: all of it moves the window except for what can be clicked. The buttons show while the pointer is over it or
/// it has the focus.
/// </summary>
public sealed class MiniPlayerWindow : Window
{
    // Cover 96 and 14 around it; the rest for the line Windows keeps at the top, or it would cut the cover
    private const int WidthDips = 460, HeightDips = 125;
    private static MiniPlayerWindow? _instance;
    private static RectInt32? _lastPlace;

    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly MiniPlayer _view = new();
    private readonly InputNonClientPointerSource _input;
    private readonly DispatcherQueueTimer _leaving;
    private bool _hasFocus, _hasPointer, _isClosing;

    public static bool IsOpen => _instance is not null;

    /// <summary>Opens it if closed, otherwise closes it (keyboard shortcut, button in the player bar).</summary>
    public static void Toggle()
    {
        if (_instance is null) Open();
        else CloseMini();
    }

    public static void Open()
    {
        if (_instance is not null) { _instance.Activate(); return; }
        _instance = new MiniPlayerWindow();
        DevSnapshot.Show(_instance);
        App.MainWindow.MinimizeForMiniPlayer();
        ShellPage.Current?.FollowCover();
    }

    public static void CloseMini()
    {
        var window = _instance;
        _instance = null;
        if (window is null) return;
        window.Shutdown(saveRect: true);
        App.MainWindow.RestoreFromMiniPlayer();
        ShellPage.Current?.FollowCover();
    }

    /// <summary>The main window is closing: take the miniplayer along without bringing the main window back.</summary>
    public static void CloseSilently()
    {
        var window = _instance;
        _instance = null;
        if (window is null) return;
        window.Shutdown(saveRect: false);
    }

    private void Shutdown(bool saveRect)
    {
        Closed -= OnClosed;
        StopWatching();
        _settings.Changed -= OnSettingsChanged;
        if (saveRect) SaveRect();
        Close();
    }

    private MiniPlayerWindow()
    {
        Title = "Miniplayer";
        Content = _view;
        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Collapsed; // own close button
        SetTitleBar(_view.TitleBarArea);
        _view.Loaded += (_, _) =>
        {
            SetPassthrough();
            _view.XamlRoot.Changed += (_, _) => DispatcherQueue.TryEnqueue(SetPassthrough); // display scale
        };

        // Where the pointer moves the window XAML does not see it. Between the two kinds of area it leaves one and enters the
        // other, and a fast one leaves without a word: so only the way in comes from events, and a timer looks whether it is still there
        _input = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        _input.PointerEntered += (_, _) => OnPointer();
        _input.PointerMoved += (_, _) => OnPointer();
        _view.PointerEntered += (_, _) => OnPointer();
        _view.PointerMoved += (_, _) => OnPointer();
        _leaving = DispatcherQueue.CreateTimer();
        _leaving.Interval = TimeSpan.FromMilliseconds(100);
        _leaving.Tick += (_, _) =>
        {
            if (IsPointerHere()) return;
            _leaving.Stop();
            _hasPointer = false;
            ShowControls();
        };
        Activated += (_, e) =>
        {
            _hasFocus = e.WindowActivationState != WindowActivationState.Deactivated;
            ShowControls();
        };

        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.IsResizable = false;
            p.IsMaximizable = false;
            p.IsMinimizable = false;
            p.IsAlwaysOnTop = _settings.Current.MiniPlayerOnTop;
        }

        PlaceWindow();
        Closed += OnClosed;
        _settings.Changed += OnSettingsChanged;
    }

    private void OnPointer()
    {
        if (_isClosing || _hasPointer || !IsPointerHere()) return;
        _hasPointer = true;
        _leaving.Start();
        ShowControls();
    }

    private void ShowControls()
    {
        if (!_isClosing) _view.ShowControls(_hasFocus || _hasPointer);
    }

    /// <summary>A window that closes still loses the focus, and touching a control then ends the app.</summary>
    private void StopWatching()
    {
        _isClosing = true;
        _leaving.Stop();
    }

    /// <summary>Over this window and not over another one that covers it; its own tooltips count as part of it.</summary>
    private bool IsPointerHere() =>
        GetCursorPos(out var point) && GetAncestor(WindowFromPoint(point), RootOwner) == Win32Interop.GetWindowFromWindowId(AppWindow.Id);

    private void SetPassthrough()
    {
        if (!_isClosing && _view.XamlRoot is { } root) Passthrough.Set(AppWindow, root.RasterizationScale, _view.Clickable);
    }

    private void PlaceWindow()
    {
        var scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        if (_lastPlace is { } r && r.X < area.X + area.Width - 40 && r.Y < area.Y + area.Height - 40 && r.X + r.Width > area.X + 40)
        {
            AppWindow.MoveAndResize(r);
            return;
        }
        // The window is a little larger than what is seen of it: Windows counts an invisible border. ResizeClient would add the
        // title bar as well that is not there
        var size = new SizeInt32((int)Math.Round(WidthDips * scale), (int)Math.Round(HeightDips * scale));
        AppWindow.Resize(size);
        AppWindow.Resize(new SizeInt32(2 * size.Width - AppWindow.ClientSize.Width, 2 * size.Height - AppWindow.ClientSize.Height));
        AppWindow.Move(new PointInt32(area.X + area.Width - AppWindow.Size.Width - (int)(24 * scale),
            area.Y + area.Height - AppWindow.Size.Height - (int)(24 * scale)));
    }

    private void SaveRect() => _lastPlace = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

    private void OnSettingsChanged(AppSettings s) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AppWindow.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = s.MiniPlayerOnTop;
        });

    // Closed by Windows: Alt+F4 or the taskbar
    private void OnClosed(object sender, WindowEventArgs args)
    {
        _settings.Changed -= OnSettingsChanged;
        StopWatching();
        if (_instance != this) return;
        _instance = null;
        SaveRect();
        App.MainWindow.RestoreFromMiniPlayer();
        ShellPage.Current?.FollowCover();
    }

    private const uint RootOwner = 3; // GA_ROOTOWNER

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out PointInt32 point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(PointInt32 point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
}
