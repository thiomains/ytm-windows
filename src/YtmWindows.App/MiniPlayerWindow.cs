using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using YtmWindows.App.Controls;
using YtmWindows.App.Helpers;
using YtmWindows.App.Views;
using YtmWindows.Core.Settings;

namespace YtmWindows.App;

/// <summary>
/// Kleines Fenster mit der Wiedergabesteuerung (4.3). Solange es offen ist, ruht das Hauptfenster minimiert;
/// Schließen holt es zurück. Es gibt höchstens ein Miniplayer-Fenster.
/// </summary>
public sealed class MiniPlayerWindow : Window
{
    private const int WidthDips = 440, HeightDips = 160;
    private static MiniPlayerWindow? _instance;
    private static RectInt32? _lastPlace;

    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly MiniPlayer _view = new();

    public static bool IsOpen => _instance is not null;

    /// <summary>Öffnen, falls zu; sonst schließen (Tastenkürzel, Knopf in der Player-Leiste).</summary>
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

    /// <summary>Hauptfenster wird beendet: Miniplayer mitnehmen, ohne das Hauptfenster zurückzuholen.</summary>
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
        _settings.Changed -= OnSettingsChanged;
        if (saveRect) SaveRect();
        Close();
    }

    private MiniPlayerWindow()
    {
        Title = "Miniplayer";
        Content = _view;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(_view.TitleBarArea);

        Designs.ColorCaptionButtons(AppWindow.TitleBar);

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

    private void PlaceWindow()
    {
        var scale = GetDpiForWindow(Win32Interop.GetWindowFromWindowId(AppWindow.Id)) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        if (_lastPlace is { } r && r.X < area.X + area.Width - 40 && r.Y < area.Y + area.Height - 40 && r.X + r.Width > area.X + 40)
        {
            AppWindow.MoveAndResize(r);
            return;
        }
        var w = (int)(WidthDips * scale);
        var h = (int)(HeightDips * scale);
        AppWindow.MoveAndResize(new RectInt32(area.X + area.Width - w - (int)(24 * scale),
            area.Y + area.Height - h - (int)(24 * scale), w, h));
    }

    private void SaveRect() => _lastPlace = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

    private void OnSettingsChanged(AppSettings s) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (AppWindow.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = s.MiniPlayerOnTop;
        });

    // Schließen mit dem X des Fensters
    private void OnClosed(object sender, WindowEventArgs args)
    {
        _settings.Changed -= OnSettingsChanged;
        if (_instance != this) return;
        _instance = null;
        SaveRect();
        App.MainWindow.RestoreFromMiniPlayer();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
