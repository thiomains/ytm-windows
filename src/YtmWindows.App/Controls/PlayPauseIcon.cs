using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;
using YtmWindows.App.Helpers;
using YtmWindows.Core;

namespace YtmWindows.App.Controls;

/// <summary>
/// The icon of a play button: a triangle that turns into two bars while something plays, in the colour of the button.
/// The shapes come from the design: <c>YtmPlayShape</c> and <c>YtmPauseShape</c> (<see cref="PlayPauseShape"/>), or the
/// Windows symbols without a movement when they are "-". <see cref="Control.FontSize"/> is its size, as for a symbol.
/// </summary>
public sealed partial class PlayPauseIcon : UserControl
{
    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.Register(
        nameof(IsPlaying), typeof(bool), typeof(PlayPauseIcon), new PropertyMetadata(false, (d, _) => ((PlayPauseIcon)d).Turn(wasBusy: false)));

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
        nameof(IsBusy), typeof(bool), typeof(PlayPauseIcon), new PropertyMetadata(false, (d, e) => ((PlayPauseIcon)d).Turn((bool)e.OldValue)));

    /// <summary>The player loads: the bars stay until it is clear whether it goes on. The Windows symbols do not wait.</summary>
    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    /// <summary>Seconds since the last turn. A storyboard moves it on, so nothing runs while the icon stands still.</summary>
    public static readonly DependencyProperty TimeProperty = DependencyProperty.Register(
        nameof(Time), typeof(double), typeof(PlayPauseIcon), new PropertyMetadata(0.0, (d, _) => ((PlayPauseIcon)d).Tick()));

    public double Time
    {
        get => (double)GetValue(TimeProperty);
        set => SetValue(TimeProperty, value);
    }

    /// <summary>A symbol of Windows is this much larger than a path in a square of its size.</summary>
    private const double SymbolSize = 1.34;

    private static readonly UISettings System = new();

    private readonly PlayPauseShape? _shape;
    private readonly DoubleAnimation _clock = new()
    {
        From = 0,
        To = Glide.Duration,
        Duration = TimeSpan.FromSeconds(Glide.Duration),
        EnableDependentAnimation = true, // the shape is built on the UI thread
    };
    private readonly Storyboard _board = new();
    private Glide _way; // from 0, play, to 1, pause
    private bool _moved; // whether Time already belongs to this way: it only changes with the next frame
    private XamlRoot? _root;
    private double _scale = 1;

    public PlayPauseIcon()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        if (Designs.Get<string>("YtmPlayShape") is var play && play != "-")
        {
            _shape = PlayPauseShape.Parse(play, Designs.Get<string>("YtmPauseShape"));
            Storyboard.SetTarget(_clock, this);
            Storyboard.SetTargetProperty(_clock, nameof(Time));
            _board.Children.Add(_clock);
            _board.Completed += (_, _) => { if (_board.GetCurrentState() != ClockState.Active) Rest(); };
            Content = new PathIcon();
        }
        else Content = new FontIcon();
        Loaded += (_, _) =>
        {
            _root = XamlRoot;
            _root.Changed += OnRootChanged;
            Rest();
        };
        Unloaded += (_, _) =>
        {
            if (_root is not null) _root.Changed -= OnRootChanged;
            _root = null;
            Rest();
        };
        RegisterPropertyChangedCallback(FontSizeProperty, (_, _) => Rest());
        Rest();
    }

    private double Elapsed => _moved ? Time : 0;

    /// <summary>Goes to the other shape, from wherever the icon is at the moment.</summary>
    private void Turn(bool wasBusy)
    {
        var (end, wait) = PlayPauseShape.Aim(IsPlaying, IsBusy, wasBusy, _way.At(Elapsed));
        if (_shape is not null && end == _way.To) return;
        _way = _way.Turn(Elapsed, end);
        if (_shape is null || !IsLoaded || !System.AnimationsEnabled)
        {
            Rest();
            return;
        }
        _moved = false;
        _board.BeginTime = TimeSpan.FromSeconds(wait);
        _board.Begin();
    }

    /// <summary>Stands still at the end of the way at once.</summary>
    private void Rest()
    {
        _way = new(_way.To, _way.To);
        _board.Stop();
        Draw();
    }

    private void Tick()
    {
        _moved = true;
        Draw();
    }

    /// <summary>On another screen the edges have to find the pixels again. The size of the window changes nothing here.</summary>
    private void OnRootChanged(XamlRoot root, XamlRootChangedEventArgs e)
    {
        if (root.RasterizationScale != _scale) Rest();
    }

    private void Draw()
    {
        if (Content is FontIcon symbol)
        {
            symbol.FontSize = FontSize;
            symbol.Glyph = Ui.PlayGlyph(IsPlaying);
        }
        else if (Content is PathIcon icon)
        {
            _scale = _root?.RasterizationScale ?? 1;
            // An even number of pixels, so that the middle lies between two of them as in the button
            icon.Width = icon.Height = 2 * Math.Round(FontSize * SymbolSize * _scale / 2) / _scale;
            icon.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), _shape!.Path(_way.At(Elapsed), icon.Width, 1 / _scale));
        }
    }
}
