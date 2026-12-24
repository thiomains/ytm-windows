using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;

namespace YtmWindows.Setup;

/// <summary>What the windows for installing and uninstalling have in common besides Styles.xaml.</summary>
internal static class WindowLook
{
    /// <summary>On Windows 11; Windows 10 does not know the attribute and keeps its square corners.</summary>
    public static void RoundCorners(Window window)
    {
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        var round = 2;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static void FadeIn(UIElement element, int milliseconds = 250) =>
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? milliseconds : 0)));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
