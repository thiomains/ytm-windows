using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using YtmWindows.Core.Demo;

namespace YtmWindows.App.Helpers;

/// <summary>
/// UI work without a screen: in demo mode, <c>YTM_SNAPSHOT=&lt;file.png&gt;</c> makes the app save its window
/// content every two seconds. It works while the display is off or the window is covered, where a screen capture
/// only shows black. Pop-ups (menus, flyouts, tool tips) are not part of the picture.
/// </summary>
public static class DevSnapshot
{
    // Held here: a timer only its own Tick handler refers to gets collected and stops ticking
    private static DispatcherQueueTimer? _timer;

    public static void Start(Window window)
    {
        if (!DemoMode.IsOn) return;
        if (Environment.GetEnvironmentVariable("YTM_SNAPSHOT") is not { Length: > 0 } path) return;
        path = Path.GetFullPath(path);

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

    private static async Task SaveAsync(UIElement root, string path)
    {
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(root);
        var pixels = await rtb.GetPixelsAsync();
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        var dpi = 96 * root.XamlRoot.RasterizationScale;
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, dpi, dpi, pixels.ToArray());
        await encoder.FlushAsync();

        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }
}
