using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// Thumbs up or down. The shape comes from the design: <c>YtmThumbData</c>, a 24 × 24 path of a thumbs up, or the Windows
/// symbols when it is "-".
/// </summary>
public sealed partial class ThumbIcon : UserControl
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(ThumbIcon), new PropertyMetadata(false, (d, _) => ((ThumbIcon)d).Update()));

    /// <summary>Liked or disliked.</summary>
    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>Thumbs down instead of up.</summary>
    public bool Down { get; set; }

    /// <summary>The colour of a button of its own instead of the one for icons in rows.</summary>
    public bool OnFill { get; set; }

    public ThumbIcon()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        FontSize = 16;
        Loaded += (_, _) => Update();
    }

    private void Update()
    {
        var icon = Create(Down, IsOn);
        icon.Foreground = OnFill ? Ui.ToggleIcon(IsOn) : Ui.ActiveBrush(IsOn);
        if (icon is FontIcon font) font.FontSize = FontSize;
        Content = icon is PathIcon ? new Viewbox { Width = FontSize * 1.2, Height = FontSize * 1.2, Child = icon } : icon;
    }

    /// <summary>The icon alone, for menus.</summary>
    public static IconElement Create(bool down, bool on)
    {
        if (Designs.Get<string>("YtmThumbData") is var data && data == "-") return new FontIcon { Glyph = down ? Ui.DislikeGlyph(on) : Ui.LikeGlyph(on) };
        var shape = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);
        if (down) shape.Transform = new RotateTransform { Angle = 180, CenterX = 12, CenterY = 12 };
        return new PathIcon { Data = shape, Width = 24, Height = 24 };
    }
}
