using Windows.Graphics.Imaging;

namespace YtmWindows.App.Helpers;

/// <summary>A cover as 16×16 BGRA pixels, small enough to pick colours from it.</summary>
public static class CoverPixels
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Width and height.</summary>
    public const int Size = 16;

    /// <param name="url">Any size; a small one loads fastest. http(s) or file URL.</param>
    public static async Task<byte[]?> LoadAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var bytes = uri.IsFile ? await File.ReadAllBytesAsync(uri.LocalPath) : await Http.GetByteArrayAsync(uri);
        using var stream = new MemoryStream(bytes).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = Size, ScaledHeight = Size, InterpolationMode = BitmapInterpolationMode.Fant },
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return pixels.DetachPixelData();
    }
}
