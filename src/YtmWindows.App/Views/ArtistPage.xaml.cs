using System.ComponentModel;
using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Views;

/// <summary>
/// Artist page (2F) or profile: header image, shuffled mix and mix, below them top songs and shelves. Stays
/// cached in the frame, going back to the same artist does not load again.
/// </summary>
public sealed partial class ArtistPage : Page
{
    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    public ArtistViewModel VM { get; } = App.Services.GetRequiredService<ArtistViewModel>();
    private SpriteVisual? _banner;

    public ArtistPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        VM.PropertyChanged += OnViewModelChanged;
        VM.Attach();
        if (e.Parameter is not ArtistArgs args) return;
        if (args == VM.Args && (VM.HasContent || VM.IsLoading)) return;
        Scroller.ChangeView(null, 0, null, true);
        CollapseDescription();
        _ = VM.LoadAsync(args);
    }

    /// <summary>So far down that the text over the picture gets near the header of the window.</summary>
    public bool IsScrolled => Scroller.VerticalOffset > 100;

    private void Scroller_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e) => ShellPage.Current?.ShadeHead(this);

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        VM.PropertyChanged -= OnViewModelChanged;
        VM.Detach();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ArtistViewModel.BannerUrl)) return;
        SetBanner(VM.BannerUrl);
        SizeHead();
    }

    private void Page_SizeChanged(object sender, SizeChangedEventArgs e) => SizeHead();

    /// <summary>With a picture the head takes about 45 % of the window height, at most 520 (6D.8).</summary>
    private void SizeHead() =>
        Head.MinHeight = VM.BannerUrl is null ? 300 : Math.Clamp(ActualHeight * 0.45, 340, 520);

    /// <summary>
    /// Header image through composition, because only that has an opacity mask: the image becomes transparent
    /// towards the bottom and so fades into the Mica.
    /// </summary>
    private void SetBanner(string? url)
    {
        var compositor = ElementCompositionPreview.GetElementVisual(BannerHost).Compositor;
        // The visual stays attached and only gets another image: SetElementChildVisual(…, null) does not remove it,
        // the image of the previous artist would stay.
        if (_banner is null)
        {
            _banner = compositor.CreateSpriteVisual();
            _banner.RelativeSizeAdjustment = Vector2.One;
            ElementCompositionPreview.SetElementChildVisual(BannerHost, _banner);
        }
        _banner.Brush = null;
        if (url is null || !Uri.TryCreate(url.StartsWith("//") ? "https:" + url : url, UriKind.Absolute, out var uri))
            return;
        var surface = LoadedImageSurface.StartLoadFromUri(uri);
        if (Motion.IsOn)
        {
            // Like every other picture it fades in once it is there
            _banner.StopAnimation(nameof(_banner.Opacity));
            _banner.Opacity = 0;
            surface.LoadCompleted += (_, _) =>
            {
                var appear = compositor.CreateScalarKeyFrameAnimation();
                appear.InsertKeyFrame(1, 1);
                appear.Duration = TimeSpan.FromMilliseconds(300);
                _banner.StartAnimation(nameof(_banner.Opacity), appear);
            };
        }
        var image = compositor.CreateSurfaceBrush(surface);
        image.Stretch = CompositionStretch.UniformToFill;
        image.VerticalAlignmentRatio = 0.25f;

        var mask = compositor.CreateLinearGradientBrush();
        mask.StartPoint = new Vector2(0, 0);
        mask.EndPoint = new Vector2(0, 1);
        mask.ColorStops.Add(compositor.CreateColorGradientStop(0f, ColorHelper.FromArgb(230, 255, 255, 255)));
        mask.ColorStops.Add(compositor.CreateColorGradientStop(0.5f, ColorHelper.FromArgb(150, 255, 255, 255)));
        mask.ColorStops.Add(compositor.CreateColorGradientStop(1f, ColorHelper.FromArgb(0, 255, 255, 255)));

        var brush = compositor.CreateMaskBrush();
        brush.Source = image;
        brush.Mask = mask;
        _banner.Brush = brush;
    }

    private void Description_Click(object sender, RoutedEventArgs e)
    {
        var expand = DescriptionText.MaxLines != 0;
        DescriptionText.MaxLines = expand ? 0 : 2;
        DescriptionToggle.Content = expand ? Loc.Get("Artist.Less") : Loc.Get("More.Content");
    }

    private void CollapseDescription()
    {
        DescriptionText.MaxLines = 2;
        DescriptionToggle.Content = Loc.Get("More.Content");
    }

    private void Shuffle_Click(object sender, RoutedEventArgs e) => Play(VM.Details?.Header?.Shuffle);
    private void Mix_Click(object sender, RoutedEventArgs e) => Play(VM.Details?.Header?.Mix);

    private void Play(MixEndpoint? endpoint)
    {
        if (endpoint is not null) _ = _playback.PlayMixAsync(endpoint);
    }

    /// <summary>Subscribes at once, unsubscribes after asking (as on the web).</summary>
    private void Subscribe_Click(object sender, RoutedEventArgs e)
    {
        if (!VM.IsSubscribed)
        {
            _ = SetSubscribedAsync(true);
            return;
        }
        var end = new MenuFlyoutItem { Text = Loc.Get("Artist_Unsubscribe"), Icon = new FontIcon { Glyph = "\uE74D" } };
        end.Click += (_, _) => _ = SetSubscribedAsync(false);
        new MenuFlyout { Items = { end } }.ShowAt((FrameworkElement)sender);
    }

    private async Task SetSubscribedAsync(bool subscribe)
    {
        if (await VM.SetSubscribedAsync(subscribe) is { } error) ShellPage.Current?.ShowError(error);
    }

    private void Songs_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TrackItemViewModel item) ShellPage.Current?.Open(new SongItem(item.Track));
    }

    private void AllSongs_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Details?.TopSongs?.More is { BrowseId: { } id } more)
            ShellPage.Current?.OpenTrackList(new TrackListArgs(id, VM.Name, null, more.Params));
    }

    private void Row_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) item.IsPointerOver = true;
    }

    private void Row_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) item.IsPointerOver = false;
    }

    private void Like_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) VM.ToggleLike(item);
    }

    private void Dislike_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item) ContextMenus.Dislike(item.Track.VideoId);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel item)
            ContextMenus.ShowAtButton(ContextMenus.ForRow(item), sender);
    }

    /// <summary>⋮ next to the pills: share the artist page.</summary>
    private void HeadMore_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Args is not { } args) return;
        ContextMenus.ShowAtButton(new MenuFlyout { Items = { ContextMenus.Share(MusicLinks.ForPage(args.BrowseId)) } }, sender);
    }

    private void Items_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Args is { } args) _ = VM.LoadAsync(args);
    }
}
