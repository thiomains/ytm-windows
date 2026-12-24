using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// Minimize, maximize and close, centred in the header; the buttons Windows draws are at most 48 px high and
/// stick to the top. Windows still knows the three areas (non-client regions): that keeps the snap layouts on the
/// maximize button and lets the buttons work while a dialog covers the page. It also means that XAML gets no
/// pointer events here, so hover, press and close come from <see cref="InputNonClientPointerSource"/>.
/// </summary>
public sealed partial class CaptionButtons : UserControl
{
    private const uint WmClose = 0x0010;
    private const double ResizeBorder = 6;

    private Window? _window;
    private InputNonClientPointerSource? _input;
    private Button? _pressed;

    public CaptionButtons()
    {
        InitializeComponent();
        ApplyDesign();
    }

    private Button[] Buttons => [MinimizeButton, MaximizeButton, CloseButton];

    /// <summary>Takes colours and corners from the design. The brushes are those of the app, so they also follow the cover.</summary>
    public void ApplyDesign()
    {
        Height = Designs.Get<GridLength>("YtmTopBarHeight").Value;
        foreach (var button in Buttons)
        {
            button.Foreground = Ui.AppBrush("YtmTextBrush");
            button.CornerRadius = Designs.Get<CornerRadius>("YtmIconButtonRadius");
            if (button != CloseButton) button.BorderBrush = Ui.AppBrush("YtmFill10Brush");
        }
    }

    public void Attach(Window window)
    {
        _window = window;
        _input = InputNonClientPointerSource.GetForWindowId(window.AppWindow.Id);
        _input.PointerEntered += (_, e) => ShowState(ButtonOf(e.RegionKind));
        _input.PointerExited += (_, e) =>
        {
            if (ButtonOf(e.RegionKind) is { } button) VisualStateManager.GoToState(button, "Normal", false);
        };
        _input.PointerPressed += (_, e) =>
        {
            _pressed = ButtonOf(e.RegionKind);
            ShowState(_pressed);
        };
        _input.PointerReleased += (_, e) =>
        {
            // The kind is still that of the button when the mouse was pulled away before letting go: that takes the click back
            var button = e.IsPointInRegion ? ButtonOf(e.RegionKind) : null;
            var clicked = button is not null && button == _pressed;
            _pressed = null;
            ShowState(button);
            // Windows minimizes and maximizes by itself on these regions; doing it here too would undo it. Close is up to us
            if (clicked && button == CloseButton) CloseWindow();
        };
        // With its own buttons hidden, the title bar of Windows empties these regions whenever the window moves
        _input.RegionsChanged += (_, e) =>
        {
            if (e.ChangedRegions.Any(kind => ButtonOf(kind) is not null)) UpdateRegions();
        };
        window.Activated += (_, e) =>
            Icons.Opacity = e.WindowActivationState == WindowActivationState.Deactivated ? 0.6 : 1;
        window.AppWindow.Changed += (_, e) =>
        {
            if (e.DidPresenterChange || e.DidSizeChange) UpdateState();
        };
        Loaded += (_, _) =>
        {
            UpdateState();
            XamlRoot.Changed += (_, _) => UpdateRegions(); // window size or display scale
        };
    }

    private OverlappedPresenter? Presenter => _window?.AppWindow.Presenter as OverlappedPresenter;

    private Button? ButtonOf(NonClientRegionKind kind) => kind switch
    {
        NonClientRegionKind.Minimize => MinimizeButton,
        NonClientRegionKind.Maximize => MaximizeButton,
        NonClientRegionKind.Close => CloseButton,
        _ => null,
    };

    /// <summary>At most one button is lit: a fast pointer can skip the exit event.</summary>
    private void ShowState(Button? hovered)
    {
        foreach (var button in Buttons)
            VisualStateManager.GoToState(button, button != hovered ? "Normal" : button == _pressed ? "Pressed" : "PointerOver", false);
    }

    private void UpdateState()
    {
        var state = Presenter?.State;
        if (state == OverlappedPresenterState.Minimized) ShowState(null);
        var maximized = state == OverlappedPresenterState.Maximized;
        MaximizeIcon.Glyph = maximized ? "\uE923" : "\uE922";
        AutomationProperties.SetName(MaximizeButton, Loc.Get(maximized ? "Caption.Restore" : "Caption.Maximize"));
        UpdateRegions();
    }

    private void UpdateRegions()
    {
        if (_input is null || XamlRoot is null || ActualWidth <= 0) return;
        // The top edge stays free to resize the window; a maximized one has no such edge
        var top = Presenter?.State == OverlappedPresenterState.Maximized ? 0 : ResizeBorder;
        var scale = XamlRoot.RasterizationScale;
        var right = XamlRoot.Size.Width;
        SetRegion(NonClientRegionKind.Close, CloseButton);
        SetRegion(NonClientRegionKind.Maximize, MaximizeButton);
        SetRegion(NonClientRegionKind.Minimize, MinimizeButton);

        // Measured from the right window edge: the layout may still be the one from before the resize
        void SetRegion(NonClientRegionKind kind, Button button)
        {
            var left = (int)Math.Round((right - button.ActualWidth) * scale);
            var end = (int)Math.Round(right * scale);
            var rect = new RectInt32(left, (int)Math.Round(top * scale), end - left, (int)Math.Round((Height - top) * scale));
            right -= button.ActualWidth;
            // Setting raises RegionsChanged again, so only when something differs
            if (_input.GetRegionRects(kind) is not [var current] || !current.Equals(rect)) _input.SetRegionRects(kind, [rect]);
        }
    }

    // Click comes from screen readers and other UI Automation clients only
    private void Minimize_Click(object sender, RoutedEventArgs e) => Presenter?.Minimize();
    private void Close_Click(object sender, RoutedEventArgs e) => CloseWindow();

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        if (Presenter is not { } p) return;
        if (p.State == OverlappedPresenterState.Maximized) p.Restore();
        else p.Maximize();
    }

    /// <summary>Posted, like the button of Windows does, so the window does not go away inside its own event.</summary>
    private void CloseWindow()
    {
        if (_window is not null) PostMessageW(Win32Interop.GetWindowFromWindowId(_window.AppWindow.Id), WmClose, 0, 0);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hwnd, uint message, nint wParam, nint lParam);
}
