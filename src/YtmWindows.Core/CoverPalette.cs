namespace YtmWindows.Core;

/// <summary>
/// A whole set of colours for the app derived from a cover: surfaces and containers in its main colour, buttons in its
/// second colour. Calculated in OKLCH, where the same lightness looks equally light in every hue, so text stays
/// readable on every cover. Pure functions like <see cref="CoverTint"/>.
/// </summary>
/// <param name="Frame">Window behind the panes.</param>
/// <param name="Pane">Side bar, page, player bar: a very dark grey with a touch of the cover's colour.</param>
/// <param name="Surface">Rows, menus and dialogs, one step lighter than <paramref name="Pane"/>.</param>
/// <param name="Raised">Buttons and chips, two steps lighter.</param>
/// <param name="Container">Strong colour of the cover: selected and playing entries.</param>
/// <param name="Tint">Light tone of the cover's colour, for transparent fills.</param>
public sealed record CoverPalette(
    Rgb Frame, Rgb Pane, Rgb Surface, Rgb Raised, Rgb ToolTip, Rgb Container, Rgb OnContainer, Rgb Tint,
    Rgb TextSecondary, Rgb TextTertiary, Rgb TextDisabled,
    Rgb Primary, Rgb PrimaryHover, Rgb PrimaryPressed, Rgb OnPrimary)
{
    private const int Bins = 24;
    private const double MaxContainerChroma = 0.1, MaxPrimaryChroma = 0.11;

    /// <summary>Palette from a small BGRA picture (opaque).</summary>
    public static CoverPalette FromPixels(ReadOnlySpan<byte> bgra)
    {
        Span<double> weight = stackalloc double[Bins], a = stackalloc double[Bins], b = stackalloc double[Bins];
        Span<double> count = stackalloc double[Bins];
        var total = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            total++;
            var (l, pa, pb) = Oklab.From(new Rgb(bgra[i + 2], bgra[i + 1], bgra[i]));
            var chroma = Math.Sqrt(pa * pa + pb * pb);
            if (l < 0.15 || chroma < 0.03) continue; // black, grey and white say nothing about the hue
            var bin = (int)(Oklab.Hue(pa, pb) / 360 * Bins) % Bins;
            weight[bin] += chroma;
            a[bin] += pa;
            b[bin] += pb;
            count[bin]++;
        }

        var main = Peak(weight, _ => true);
        if (main < 0) return From(0, 0, 0, 0);
        var (hue, chromaMain, share) = Around(main, weight, a, b, count, total);
        // A grey cover with a little colour somewhere gets a hint of it, not the full colour
        var container = Math.Min(MaxContainerChroma, chromaMain * Math.Min(1, share * 3));

        var other = Peak(weight, bin => Distance(bin, main) >= Bins / 6);
        if (other >= 0 && Sum(weight, other) >= Sum(weight, main) * 0.12)
        {
            var (hue2, chroma2, _) = Around(other, weight, a, b, count, total);
            return From(hue, container, hue2, Math.Clamp(chroma2 * 0.75, 0.05, MaxPrimaryChroma));
        }
        return From(hue, container, hue, Math.Min(0.08, container));
    }

    /// <param name="hue">Main hue in degrees.</param>
    /// <param name="chroma">Strength of <see cref="Container"/>; the quieter colours are shares of it.</param>
    public static CoverPalette From(double hue, double chroma, double primaryHue, double primaryChroma)
    {
        Rgb Main(double lightness, double share) => Oklab.Fit(lightness, chroma * share, hue);
        Rgb Second(double lightness, double share) => Oklab.Fit(lightness, primaryChroma * share, primaryHue);
        return new CoverPalette(
            Frame: Main(0.355, 0.8), Pane: Main(0.272, 0.26), Surface: Main(0.335, 0.38), Raised: Main(0.415, 0.52),
            ToolTip: Main(0.48, 0.6), Container: Main(0.455, 1), OnContainer: Main(0.93, 0.38), Tint: Main(0.86, 0.75),
            TextSecondary: Main(0.838, 0.32), TextTertiary: Main(0.70, 0.42), TextDisabled: Main(0.60, 0.45),
            Primary: Second(0.86, 1), PrimaryHover: Second(0.90, 0.75), PrimaryPressed: Second(0.78, 1), OnPrimary: Second(0.31, 0.75));
    }

    private static int Distance(int x, int y) => Math.Min((x - y + Bins) % Bins, (y - x + Bins) % Bins);

    private static double Sum(ReadOnlySpan<double> values, int bin) =>
        values[(bin + Bins - 1) % Bins] + values[bin] + values[(bin + 1) % Bins];

    private static int Peak(ReadOnlySpan<double> weight, Func<int, bool> allowed)
    {
        var best = -1;
        for (var i = 0; i < Bins; i++)
            if (allowed(i) && Sum(weight, i) > (best < 0 ? 0 : Sum(weight, best))) best = i;
        return best;
    }

    private static (double Hue, double Chroma, double Share) Around(int bin, ReadOnlySpan<double> weight,
        ReadOnlySpan<double> a, ReadOnlySpan<double> b, ReadOnlySpan<double> count, int total)
    {
        var n = Sum(count, bin);
        return (Oklab.Hue(Sum(a, bin), Sum(b, bin)), Sum(weight, bin) / n, n / total);
    }
}

public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Contrast ratio of WCAG 2 between two colours, 1 to 21.</summary>
    public double Contrast(Rgb other)
    {
        double x = Luminance, y = other.Luminance;
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private double Luminance => 0.2126 * Oklab.Linear(R) + 0.7152 * Oklab.Linear(G) + 0.0722 * Oklab.Linear(B);
}

/// <summary>Björn Ottosson's OKLab colour space and its polar form (lightness, chroma, hue in degrees).</summary>
public static class Oklab
{
    public static (double L, double A, double B) From(Rgb c)
    {
        double r = Linear(c.R), g = Linear(c.G), b = Linear(c.B);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
            1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
            0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    public static double Hue(double a, double b) => (Math.Atan2(b, a) * 180 / Math.PI + 360) % 360;

    /// <summary>The colour, with as much of the chroma as a screen can show at this lightness and hue.</summary>
    public static Rgb Fit(double lightness, double chroma, double hue)
    {
        if (ToRgb(lightness, chroma, hue) is { } exact) return exact;
        double low = 0, high = chroma;
        for (var i = 0; i < 12; i++)
        {
            var middle = (low + high) / 2;
            if (ToRgb(lightness, middle, hue) is null) high = middle;
            else low = middle;
        }
        return ToRgb(lightness, low, hue) ?? ToRgb(lightness, 0, 0) ?? default;
    }

    private static Rgb? ToRgb(double lightness, double chroma, double hue)
    {
        var angle = hue * Math.PI / 180;
        double a = chroma * Math.Cos(angle), b = chroma * Math.Sin(angle);
        var l = Math.Pow(lightness + 0.3963377774 * a + 0.2158037573 * b, 3);
        var m = Math.Pow(lightness - 0.1055613458 * a - 0.0638541728 * b, 3);
        var s = Math.Pow(lightness - 0.0894841775 * a - 1.2914855480 * b, 3);
        return Encode(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s) is { } red
            && Encode(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s) is { } green
            && Encode(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s) is { } blue
            ? new Rgb(red, green, blue) : null;
    }

    internal static double Linear(byte value)
    {
        var v = value / 255.0;
        return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    private static byte? Encode(double linear)
    {
        if (linear is < -0.0005 or > 1.0005) return null;
        linear = Math.Clamp(linear, 0, 1);
        return (byte)Math.Round(255 * (linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055));
    }
}
