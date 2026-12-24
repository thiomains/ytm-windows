using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.Graphics;

namespace YtmWindows.App.Helpers;

/// <summary>The parts of a title bar that take clicks themselves instead of moving the window (buttons, sliders).</summary>
public static class Passthrough
{
    /// <param name="scale">Of the display: Windows wants real pixels.</param>
    public static void Set(AppWindow window, double scale, FrameworkElement[] elements)
    {
        var rects = elements
            .Where(e => e.Visibility == Visibility.Visible && e.ActualWidth > 0 && e.XamlRoot is not null)
            .Select(e =>
            {
                var b = e.TransformToVisual(null).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                return new RectInt32((int)Math.Round(b.X * scale), (int)Math.Round(b.Y * scale),
                    (int)Math.Round(b.Width * scale), (int)Math.Round(b.Height * scale));
            })
            .ToArray();
        InputNonClientPointerSource.GetForWindowId(window.Id).SetRegionRects(NonClientRegionKind.Passthrough, rects);
    }
}
