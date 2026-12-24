using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI;
using YtmWindows.Core;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Recolours a design while the app runs, for designs that take their colours from a cover
/// (<c>YtmColorsFromCover</c>). Every element that got a brush from the design shares that one brush, so changing its
/// colour changes them all, without building anything again.
/// </summary>
/// <remarks>
/// A brush belongs to a colour of the design when it has the same value. In a design with changing colours the same
/// value must therefore always mean the same role.
/// </remarks>
public sealed class LivePalette
{
    private static readonly TimeSpan Blend = TimeSpan.FromMilliseconds(600);

    /// <summary>The colours in use. To be merged after the design, whose own dictionary cannot be changed (it has a source).</summary>
    public ResourceDictionary Values { get; } = [];

    private readonly List<(SolidColorBrush Brush, string Key)> _brushes = [];
    private readonly Dictionary<string, Color> _own = []; // the colours of the design file
    private Storyboard? _running;

    /// <param name="values">The design file, which holds the colours.</param>
    /// <param name="dictionaries">Where to look for brushes made from them.</param>
    public LivePalette(ResourceDictionary values, IEnumerable<ResourceDictionary> dictionaries)
    {
        var keys = new Dictionary<Color, string>();
        foreach (var key in Colors(CoverPalette.From(0, 0, 0, 0)).Keys)
        {
            _own[key] = (Color)values[key];
            keys.TryAdd(_own[key], key);
        }
        var seen = new HashSet<SolidColorBrush>(); // one brush can have several names, but only one animation
        foreach (var dictionary in dictionaries)
        {
            Collect(dictionary);
            foreach (var theme in dictionary.ThemeDictionaries.Values.OfType<ResourceDictionary>()) Collect(theme);
        }

        void Collect(ResourceDictionary dictionary)
        {
            foreach (var brush in dictionary.Values.OfType<SolidColorBrush>())
                if (keys.TryGetValue(brush.Color, out var key) && seen.Add(brush)) _brushes.Add((brush, key));
        }
    }

    /// <summary>Raised when new colours start to blend in; the design's colour resources already have the new values.</summary>
    public static event Action<TimeSpan>? Changed;

    /// <param name="palette">null goes back to the colours of the design file.</param>
    public void Show(CoverPalette? palette)
    {
        var colors = palette is null ? _own : Colors(palette);
        // For everything that is built from now on
        foreach (var (key, color) in colors) Values[key] = color;

        var board = new Storyboard();
        var from = _brushes.ConvertAll(b => b.Brush.Color); // on screen, also in the middle of a blend
        _running?.Stop();
        for (var i = 0; i < _brushes.Count; i++)
        {
            var (brush, key) = _brushes[i];
            if (from[i] == colors[key]) continue;
            brush.Color = colors[key]; // stays when the animation is over
            if (Motion.IsOn) board.Children.Add(Animation(brush, from[i], colors[key], Blend));
        }
        _running = board;
        board.Begin();
        Changed?.Invoke(Motion.IsOn ? Blend : TimeSpan.Zero);
    }

    /// <summary>For a brush or gradient stop whose colour is already set to <paramref name="to"/>.</summary>
    public static ColorAnimation Animation(DependencyObject target, Color from, Color to, TimeSpan duration)
    {
        var animation = new ColorAnimation
        {
            From = from,
            To = to,
            Duration = duration,
            FillBehavior = FillBehavior.Stop,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, "Color");
        return animation;
    }

    private static Dictionary<string, Color> Colors(CoverPalette p) => new()
    {
        ["YtmFrameColor"] = Solid(p.Frame),
        ["YtmBackgroundColor"] = Solid(p.Pane),
        ["YtmSurfaceColor"] = Solid(p.Surface),
        ["YtmRaisedColor"] = Solid(p.Raised),
        ["YtmToolTipColor"] = Solid(p.ToolTip),
        ["YtmContainerColor"] = Solid(p.Container),
        ["YtmOnContainerColor"] = Solid(p.OnContainer),
        ["YtmFill5Color"] = Solid(p.Tint, 0x0D),
        ["YtmFill8Color"] = Solid(p.Tint, 0x14),
        ["YtmFill10Color"] = Solid(p.Tint, 0x1F),
        ["YtmFill15Color"] = Solid(p.Tint, 0x2B),
        ["YtmFill20Color"] = Solid(p.Tint, 0x38),
        ["YtmTextSecondaryColor"] = Solid(p.TextSecondary),
        ["YtmTextTertiaryColor"] = Solid(p.TextTertiary),
        ["YtmTextDisabledColor"] = Solid(p.TextDisabled),
        ["YtmPrimaryColor"] = Solid(p.Primary),
        ["YtmOnPrimaryColor"] = Solid(p.OnPrimary),
        ["YtmSwitchColor"] = Solid(p.Primary),
        ["YtmSwitchHoverColor"] = Solid(p.PrimaryHover),
        ["YtmSwitchPressedColor"] = Solid(p.PrimaryPressed),
        ["YtmSwitchKnobColor"] = Solid(p.OnPrimary),
        ["YtmProgressColor"] = Solid(p.Primary),
        ["YtmBrandColor"] = Solid(p.Primary),
        ["YtmOnBrandColor"] = Solid(p.OnPrimary),
        ["YtmHomeWashColor"] = Solid(p.Container),
    };

    private static Color Solid(Rgb c, byte alpha = 0xFF) => Color.FromArgb(alpha, c.R, c.G, c.B);
}
