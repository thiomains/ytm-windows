using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace YtmWindows.App.Controls;

/// <summary>Lets what lies below run out into <see cref="Fill"/>, towards the right or (<see cref="ToLeft"/>) the left.</summary>
/// <remarks>
/// Thin strips of one brush instead of a gradient: designs with live colours recolour their shared solid brushes
/// (<see cref="Helpers.LivePalette"/>), and the strips simply go along.
/// </remarks>
public sealed partial class EdgeFade : StackPanel
{
    private const int Strips = 20;
    private const double StripWidth = 2;

    public EdgeFade()
    {
        Orientation = Orientation.Horizontal;
        IsHitTestVisible = false;
        for (var i = 0; i < Strips; i++) Children.Add(new Rectangle { Width = StripWidth });
        Update();
    }

    public bool ToLeft
    {
        get;
        set
        {
            field = value;
            Update();
        }
    }

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(EdgeFade), new PropertyMetadata(null, (d, _) => ((EdgeFade)d).Update()));

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    private void Update()
    {
        for (var i = 0; i < Strips; i++)
        {
            var strip = (Rectangle)Children[ToLeft ? Strips - 1 - i : i];
            strip.Fill = Fill;
            // Slow at both ends, so that neither shows as an edge
            strip.Opacity = (1 - Math.Cos(Math.PI * (i + 0.5) / Strips)) / 2;
        }
    }
}
