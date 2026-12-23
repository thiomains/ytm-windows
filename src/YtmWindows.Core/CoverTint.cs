namespace YtmWindows.Core;

/// <summary>
/// Colour math for the page gradient that YouTube Music derives from a cover (6D.1). Pure functions, so the app only
/// decodes the picture and the rules stay testable here.
/// </summary>
public static class CoverTint
{
    /// <summary>Darkest and lightest share of the gradient colour (HSL lightness).</summary>
    public const double MinLightness = 0.22, MaxLightness = 0.32;

    /// <summary>Saturation cap so that bright covers do not paint the page in neon.</summary>
    public const double MaxSaturation = 0.6;

    /// <summary>
    /// Average colour of a small BGRA picture (premultiplied or not; covers are opaque). Pixels that are almost black or
    /// almost white are skipped because borders and letterboxing would otherwise wash the colour out. If every pixel is
    /// skipped, all of them count.
    /// </summary>
    public static (byte R, byte G, byte B) Dominant(ReadOnlySpan<byte> bgra)
    {
        long r = 0, g = 0, b = 0, n = 0, ar = 0, ag = 0, ab = 0, an = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            int pb = bgra[i], pg = bgra[i + 1], pr = bgra[i + 2];
            ar += pr; ag += pg; ab += pb; an++;
            var max = Math.Max(pr, Math.Max(pg, pb));
            var min = Math.Min(pr, Math.Min(pg, pb));
            if (max < 28 || min > 228) continue;
            r += pr; g += pg; b += pb; n++;
        }
        if (n == 0) { r = ar; g = ag; b = ab; n = an; }
        if (n == 0) return (0, 0, 0);
        return ((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }

    /// <summary>
    /// The gradient colour for a cover colour: same hue, saturation capped, lightness kept between
    /// <see cref="MinLightness"/> and <see cref="MaxLightness"/> so white text stays readable on it.
    /// </summary>
    public static (byte R, byte G, byte B) Tone(byte r, byte g, byte b)
    {
        var (h, s, l) = ToHsl(r, g, b);
        return FromHsl(h, Math.Min(s, MaxSaturation), Math.Clamp(l, MinLightness, MaxLightness));
    }

    /// <summary>Gradient colour straight from a BGRA picture.</summary>
    public static (byte R, byte G, byte B) FromPixels(ReadOnlySpan<byte> bgra)
    {
        var (r, g, b) = Dominant(bgra);
        return Tone(r, g, b);
    }

    /// <summary>Gradient colours of the left and the right half of a BGRA picture that is <paramref name="width"/> pixels wide.</summary>
    public static ((byte R, byte G, byte B) Left, (byte R, byte G, byte B) Right) Halves(ReadOnlySpan<byte> bgra, int width)
    {
        int row = width * 4, half = width / 2 * 4, rows = bgra.Length / row;
        byte[] left = new byte[rows * half], right = new byte[rows * (row - half)];
        for (var y = 0; y < rows; y++)
        {
            var line = bgra.Slice(y * row, row);
            line[..half].CopyTo(left.AsSpan(y * half));
            line[half..].CopyTo(right.AsSpan(y * (row - half)));
        }
        return (FromPixels(left), FromPixels(right));
    }

    internal static (double H, double S, double L) ToHsl(byte r, byte g, byte b)
    {
        double rf = r / 255.0, gf = g / 255.0, bf = b / 255.0;
        var max = Math.Max(rf, Math.Max(gf, bf));
        var min = Math.Min(rf, Math.Min(gf, bf));
        var l = (max + min) / 2;
        if (max - min < 1e-9) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == rf) h = (gf - bf) / d + (gf < bf ? 6 : 0);
        else if (max == gf) h = (bf - rf) / d + 2;
        else h = (rf - gf) / d + 4;
        return (h / 6, s, l);
    }

    internal static (byte R, byte G, byte B) FromHsl(double h, double s, double l)
    {
        if (s < 1e-9) { var v = ToByte(l); return (v, v, v); }
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        return (ToByte(Hue(p, q, h + 1.0 / 3)), ToByte(Hue(p, q, h)), ToByte(Hue(p, q, h - 1.0 / 3)));
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    private static byte ToByte(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
}
