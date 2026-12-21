using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using YtmWindows.App.Services;

namespace YtmWindows.App.Controls;

/// <summary>
/// "Now playing" mark as on music.youtube.com: three white bars that bounce while the track plays and stand
/// still while it is paused. Shown only when <see cref="IsActive"/> is set (the row's track is the current one),
/// so lists with thousands of rows run no animations.
/// </summary>
public sealed partial class PlayingBars : Grid
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(PlayingBars), new PropertyMetadata(false, (d, _) => ((PlayingBars)d).Update()));

    private static readonly double[] Periods = [0.45, 0.6, 0.38]; // seconds per bounce, different per bar
    private static readonly double[] Rest = [0.55, 1, 0.35]; // bar heights while paused

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly List<ScaleTransform> _scales = [];
    private Storyboard? _storyboard;
    private bool _loaded;
    private bool _paused;

    public PlayingBars()
    {
        Height = 14;
        ColumnSpacing = 2;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
        for (var i = 0; i < 3; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var scale = new ScaleTransform { ScaleY = Rest[i] };
            _scales.Add(scale);
            var bar = new Rectangle
            {
                Width = 3,
                Fill = (Brush)Application.Current.Resources["YtmTextBrush"],
                RenderTransform = scale,
                RenderTransformOrigin = new Windows.Foundation.Point(0.5, 1),
            };
            SetColumn(bar, i);
            Children.Add(bar);
        }
        Loaded += (_, _) =>
        {
            _loaded = true;
            _playback.PropertyChanged += OnPlaybackChanged;
            Update();
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            _playback.PropertyChanged -= OnPlaybackChanged;
            Update();
        };
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaybackService.IsPlaying)) DispatcherQueue.TryEnqueue(Update);
    }

    private void Update()
    {
        Visibility = IsActive ? Visibility.Visible : Visibility.Collapsed;
        var run = IsActive && _loaded && _playback.IsPlaying;
        if (run)
        {
            var animation = Animation();
            if (_paused) animation.Resume();
            else if (animation.GetCurrentState() != ClockState.Active) animation.Begin();
            _paused = false;
            return;
        }
        if (_storyboard is null || _storyboard.GetCurrentState() != ClockState.Active) return;
        // Paused: the bars stop where they are, like the web player
        if (IsActive && _loaded)
        {
            _storyboard.Pause();
            _paused = true;
        }
        else
        {
            _storyboard.Stop();
            _paused = false;
        }
    }

    private Storyboard Animation()
    {
        if (_storyboard is not null) return _storyboard;
        _storyboard = new Storyboard();
        for (var i = 0; i < _scales.Count; i++)
        {
            var animation = new DoubleAnimation
            {
                From = 0.25,
                To = 1,
                Duration = TimeSpan.FromSeconds(Periods[i]),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            Storyboard.SetTarget(animation, _scales[i]);
            Storyboard.SetTargetProperty(animation, "ScaleY");
            _storyboard.Children.Add(animation);
        }
        return _storyboard;
    }
}
