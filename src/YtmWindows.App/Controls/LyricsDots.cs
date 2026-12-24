using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Shapes;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>Three dots for an instrumental part in <see cref="LyricsView"/>, which light up one after the other until the next line begins.</summary>
public sealed partial class LyricsDots : StackPanel
{
    private const double Size = 14;
    private const float Dark = 0.35f;

    private readonly List<Visual> _dots = [];
    private bool _breathes;

    public LyricsDots()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 10;
        HorizontalAlignment = HorizontalAlignment.Left;
        for (var i = 0; i < 3; i++)
        {
            var dot = new Ellipse { Width = Size, Height = Size, Fill = Ui.AppBrush("YtmTextBrush") };
            Children.Add(dot);
            var visual = ElementCompositionPreview.GetElementVisual(dot);
            visual.CenterPoint = new Vector3((float)Size / 2);
            visual.Opacity = Dark;
            _dots.Add(visual);
        }
    }

    /// <summary>Called again and again while the part plays; the dots glide on to where it is.</summary>
    /// <param name="share">How much of it is over, from 0 to 1.</param>
    public void Show(double share, bool plays)
    {
        for (var i = 0; i < _dots.Count; i++)
        {
            // The last one is full a moment before the line begins
            var light = Dark + (1 - Dark) * (float)Math.Clamp(share * 3.2 - i, 0, 1);
            var glow = _dots[i].Compositor.CreateScalarKeyFrameAnimation();
            glow.InsertKeyFrame(1, light, _dots[i].Compositor.CreateLinearEasingFunction());
            glow.Duration = TimeSpan.FromMilliseconds(Motion.IsOn ? 300 : 1);
            _dots[i].StartAnimation("Opacity", glow);
        }
        Breathe(plays && Motion.IsOn);
    }

    public void Rest() => Breathe(false);

    private void Breathe(bool on)
    {
        if (on == _breathes) return;
        _breathes = on;
        foreach (var dot in _dots)
        {
            var breath = dot.Compositor.CreateVector3KeyFrameAnimation();
            var ease = dot.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0), new Vector2(0.6f, 1));
            if (on) breath.InsertKeyFrame(0.5f, new Vector3(1.12f, 1.12f, 1), ease);
            breath.InsertKeyFrame(1, Vector3.One, ease);
            breath.Duration = TimeSpan.FromSeconds(on ? 2.6 : 0.3);
            if (on) breath.IterationBehavior = AnimationIterationBehavior.Forever;
            dot.StartAnimation("Scale", breath);
        }
    }
}
