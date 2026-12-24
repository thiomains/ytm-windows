namespace YtmWindows.Core;

/// <summary>
/// Turns a cover of a few pixels into the soft picture behind the player page: strongly blurred, larger, and dark enough
/// for white text. Done once per cover on the CPU, so nothing has to be blurred while the window draws.
/// </summary>
public static class CoverBlur
{
    /// <summary>Lightest a colour may be (HSL lightness), and how much grey covers gain in colour.</summary>
    public const double MaxLightness = 0.38, Boost = 1.25;

    /// <summary>Radius of the blur in pixels of the small cover.</summary>
    private const double Sigma = 1.7;

    /// <param name="bgra">Square cover, <paramref name="from"/> pixels wide, BGRA.</param>
    /// <param name="from">Width of the small cover.</param>
    /// <param name="to">Width of the soft picture.</param>
    /// <returns>Opaque BGRA pixels, <paramref name="to"/> × <paramref name="to"/>.</returns>
    public static byte[] Soften(ReadOnlySpan<byte> bgra, int from, int to)
    {
        if (bgra.Length != from * from * 4) throw new ArgumentException($"Expected {from} × {from} pixels.", nameof(bgra));
        var tones = new double[from * from * 3];
        for (var i = 0; i < from * from; i++)
        {
            var (h, s, l) = CoverTint.ToHsl(bgra[i * 4 + 2], bgra[i * 4 + 1], bgra[i * 4]);
            var (r, g, b) = CoverTint.FromHsl(h, Math.Min(1, s * Boost), Math.Min(l, MaxLightness));
            (tones[i * 3], tones[i * 3 + 1], tones[i * 3 + 2]) = (b, g, r);
        }

        // One weight per old and new pixel; the same for both directions
        var weights = new double[to, from];
        for (var x = 0; x < to; x++)
        {
            var center = (x + 0.5) * from / to - 0.5;
            double sum = 0;
            for (var i = 0; i < from; i++) sum += weights[x, i] = Math.Exp(-(i - center) * (i - center) / (2 * Sigma * Sigma));
            for (var i = 0; i < from; i++) weights[x, i] /= sum;
        }

        var wide = new double[from * to * 3];
        for (var y = 0; y < from; y++)
            for (var x = 0; x < to; x++)
                for (var c = 0; c < 3; c++)
                {
                    double value = 0;
                    for (var i = 0; i < from; i++) value += weights[x, i] * tones[(y * from + i) * 3 + c];
                    wide[(y * to + x) * 3 + c] = value;
                }

        var soft = new byte[to * to * 4];
        for (var y = 0; y < to; y++)
            for (var x = 0; x < to; x++)
            {
                var at = (y * to + x) * 4;
                for (var c = 0; c < 3; c++)
                {
                    double value = 0;
                    for (var i = 0; i < from; i++) value += weights[y, i] * wide[(i * to + x) * 3 + c];
                    soft[at + c] = (byte)Math.Round(value);
                }
                soft[at + 3] = 255;
            }
        return soft;
    }
}
