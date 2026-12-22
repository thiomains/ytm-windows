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

    /// <summary>
    /// The two strongest colours of a BGRA picture as dark lights for the lyrics view. Unlike <see cref="Dominant"/>
    /// it does not average over all colours, which turns a purple and green cover brown. With only one clear colour both
    /// are the same; a grey cover gives its grey <see cref="Tone"/> twice.
    /// </summary>
    public static ((byte R, byte G, byte B) Main, (byte R, byte G, byte B) Second) Lights(ReadOnlySpan<byte> bgra)
    {
        const int buckets = 12;
        Span<double> weight = stackalloc double[buckets], sin = stackalloc double[buckets], cos = stackalloc double[buckets], sat = stackalloc double[buckets];
        var pixels = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            pixels++;
            var (h, s, l) = ToHsl(bgra[i + 2], bgra[i + 1], bgra[i]);
            var colour = s * (1 - Math.Abs(2 * l - 1)); // how colourful it looks: little near black and white
            if (colour < 0.08) continue;
            var at = (int)Math.Round(h * buckets) % buckets;
            weight[at] += colour;
            sat[at] += s * colour;
            sin[at] += Math.Sin(h * Math.Tau) * colour; // hues are an angle, red lies at both ends
            cos[at] += Math.Cos(h * Math.Tau) * colour;
        }
        int first = 0, second = -1;
        for (var i = 1; i < buckets; i++) if (weight[i] > weight[first]) first = i;
        if (weight[first] < pixels * 0.01)
        {
            var grey = FromPixels(bgra);
            return (grey, grey);
        }
        for (var i = 0; i < buckets; i++)
        {
            var apart = Math.Abs(i - first);
            if (Math.Min(apart, buckets - apart) < 2 || weight[i] < weight[first] * 0.15) continue; // a neighbour or a speck
            if (second < 0 || weight[i] > weight[second]) second = i;
        }
        var main = Light(first, weight, sat, sin, cos);
        return (main, second < 0 ? main : Light(second, weight, sat, sin, cos));

        static (byte, byte, byte) Light(int i, Span<double> weight, Span<double> sat, Span<double> sin, Span<double> cos)
        {
            var hue = Math.Atan2(sin[i], cos[i]) / Math.Tau;
            return FromHsl(hue < 0 ? hue + 1 : hue, Math.Clamp(sat[i] / weight[i], 0.3, 0.68), 0.31);
        }
    }

    /// <summary>A light, clear version of a cover tone for small marks on top of it (synced lyrics). Grey stays grey.</summary>
    public static (byte R, byte G, byte B) Accent(byte r, byte g, byte b)
    {
        var (h, s, _) = ToHsl(r, g, b);
        return FromHsl(h, Math.Min(s * 1.4, 0.8), 0.76);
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
