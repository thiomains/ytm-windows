using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

public enum SkeletonKind { Shelves, Tiles, Rows }

/// <summary>
/// Grey, pulsing stand-ins for the content of a page while it loads (6E.1), as on music.youtube.com, instead of a
/// spinning ring: shelves of tiles, a grid of tiles or a list of rows. Shows only while <see cref="IsActive"/>.
/// It belongs into the content that scrolls, where the real one will appear, with <c>h:PageLayout.Centered="False"</c>.
/// Laid over a page, it takes the side margins itself and must be moved below everything that stays while it loads.
/// </summary>
public sealed partial class LoadingSkeleton : Grid
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(LoadingSkeleton), new PropertyMetadata(false, (d, _) => ((LoadingSkeleton)d).Update()));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(SkeletonKind), typeof(LoadingSkeleton), new PropertyMetadata(SkeletonKind.Shelves, (d, _) => ((LoadingSkeleton)d).Build()));

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public SkeletonKind Kind { get => (SkeletonKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private readonly Storyboard _pulse = new();

    public LoadingSkeleton()
    {
        IsHitTestVisible = false;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, Loc.Get("PageLoading"));
        Padding = new Thickness(0, 24, 0, 0);
        PageLayout.SetCentered(this, true);
        var animation = new DoubleAnimation
        {
            From = 1,
            To = 0.45,
            Duration = TimeSpan.FromMilliseconds(900),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(animation, this);
        Storyboard.SetTargetProperty(animation, "Opacity");
        _pulse.Children.Add(animation);
        Build();
        Update();
    }

    private void Update()
    {
        Visibility = IsActive ? Visibility.Visible : Visibility.Collapsed;
        if (IsActive && Motion.IsOn) _pulse.Begin(); else _pulse.Stop();
    }

    private void Build()
    {
        Children.Clear();
        var content = new StackPanel { Spacing = 30 };
        switch (Kind)
        {
            case SkeletonKind.Shelves:
                for (var i = 0; i < 2; i++) content.Children.Add(Shelf());
                break;
            case SkeletonKind.Tiles:
                for (var i = 0; i < 2; i++) content.Children.Add(TileRow());
                break;
            case SkeletonKind.Rows:
                content.Children.Add(Rows(10));
                break;
        }
        Children.Add(content);
    }

    private static UIElement Shelf()
    {
        var shelf = new StackPanel { Spacing = 16 };
        shelf.Children.Add(new Border { Child = Box(240, 28), Margin = new Thickness(PageLayout.ItemInset, 0, 0, 0) });
        shelf.Children.Add(TileRow());
        return shelf;
    }

    private static UIElement TileRow()
    {
        var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(PageLayout.ItemInset, 0, 0, 0) };
        for (var i = 0; i < 8; i++)
        {
            var tile = new StackPanel { Spacing = 10 };
            tile.Children.Add(Box(200, 200, Designs.Get<CornerRadius>("YtmCoverRadius")));
            tile.Children.Add(Box(150, 14));
            tile.Children.Add(Box(110, 12));
            tiles.Children.Add(tile);
        }
        return tiles;
    }

    private static UIElement Rows(int count)
    {
        var rows = new StackPanel { Spacing = 16, Margin = new Thickness(PageLayout.ItemInset, 0, 0, 0) };
        for (var i = 0; i < count; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            row.Children.Add(Box(48, 48, Designs.Get<CornerRadius>("YtmCoverSmallRadius")));
            var text = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Box(220 - i % 3 * 30, 14));
            text.Children.Add(Box(140 - i % 2 * 20, 12));
            row.Children.Add(text);
            rows.Children.Add(row);
        }
        return rows;
    }

    private static Border Box(double width, double height, CornerRadius? radius = null) => new()
    {
        Width = width,
        Height = height,
        CornerRadius = radius ?? new CornerRadius(4),
        Background = (Brush)Application.Current.Resources["YtmFill10Brush"],
        HorizontalAlignment = HorizontalAlignment.Left,
    };
}
