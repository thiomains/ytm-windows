using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using YtmWindows.Core.Demo;

namespace YtmWindows.App.Helpers;

/// <summary>
/// UI work without a screen: in demo mode, <c>YTM_SNAPSHOT=&lt;file.png&gt;</c> makes the app save its window
/// content every two seconds, with open menus, flyouts and dialogs. It works while the display is off or the window is
/// covered, where a screen capture only shows black. The window opens behind all others and never takes the focus.
/// <c>YTM_SNAPSHOT=-</c> does only that: saving holds up the UI thread, which would show in films of animations.
/// </summary>
public static class DevSnapshot
{
    // Held here: a timer only its own Tick handler refers to gets collected and stops ticking
    private static DispatcherQueueTimer? _timer;

    private static string? FilePath { get; } =
        DemoMode.IsOn && Environment.GetEnvironmentVariable("YTM_SNAPSHOT") is { Length: > 0 } path ? path == "-" ? path : Path.GetFullPath(path) : null;

    /// <summary>Shows a window; for pictures behind all others, so that nobody working at the computer notices it.</summary>
    public static void Show(Window window)
    {
        if (FilePath is null)
        {
            window.Activate();
            return;
        }
        window.AppWindow.MoveInZOrderAtBottom();
        window.AppWindow.Show(activateWindow: false);
    }

    public static void Start(Window window)
    {
        if (FilePath is not { } path || path == "-") return;

        var timer = _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2);
        var busy = false;
        timer.Tick += async (_, _) =>
        {
            if (busy || window.Content is not UIElement root) return;
            busy = true;
            try { await SaveAsync(root, path); }
            catch (Exception e) { Core.Log.Error("Snapshot failed", e); }
            finally { busy = false; }
        };
        timer.Start();
    }

    public static void Stop() => _timer?.Stop();

    private static async Task<(byte[] Pixels, int Width, int Height)> RenderAsync(UIElement element)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        return ((await bitmap.GetPixelsAsync()).ToArray(), bitmap.PixelWidth, bitmap.PixelHeight);
    }

    /// <summary>Draws a premultiplied BGRA picture over another one.</summary>
    private static void Blend(byte[] below, int width, int height, byte[] above, int aboveWidth, int aboveHeight, int left, int top)
    {
        for (var y = Math.Max(0, -top); y < aboveHeight && y + top < height; y++)
        {
            for (var x = Math.Max(0, -left); x < aboveWidth && x + left < width; x++)
            {
                int from = (y * aboveWidth + x) * 4, to = ((y + top) * width + x + left) * 4;
                var rest = 255 - above[from + 3];
                for (var i = 0; i < 4; i++) below[to + i] = (byte)Math.Min(255, above[from + i] + below[to + i] * rest / 255);
            }
        }
    }

    private static async Task SaveAsync(UIElement root, string path)
    {
        var (pixels, width, height) = await RenderAsync(root);
        var scale = root.XamlRoot.RasterizationScale;
        // Menus, flyouts and dialogs are trees of their own; the one opened last is the first of the list
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Reverse())
        {
            if (popup.Child is not FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 } child) continue;
            var place = child.TransformToVisual(root).TransformPoint(default);
            var (top, topWidth, topHeight) = await RenderAsync(child);
            Blend(pixels, width, height, top, topWidth, topHeight, (int)Math.Round(place.X * scale), (int)Math.Round(place.Y * scale));
        }
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        var dpi = 96 * scale;
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)width, (uint)height, dpi, dpi, pixels);
        await encoder.FlushAsync();

        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }
}
