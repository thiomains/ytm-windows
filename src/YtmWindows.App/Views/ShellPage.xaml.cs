using System.Collections.Specialized;
using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.Controls;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Demo;
using YtmWindows.Core.Models;
using YtmWindows.Core.Playback;
using YtmWindows.Core.Remote;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;
using YtmWindows.Core.Updates;

namespace YtmWindows.App.Views;

/// <summary>What was open in a shell that has to be built again.</summary>
public sealed record ShellPlace(Type? Page, object? Parameter, bool Queue, bool Player);

public sealed partial class ShellPage : Page
{
    public ShellPlace Place => new(ContentFrame.Content?.GetType(), CurrentParameter, IsNowPlayingOpen ? _queueBeforeNowPlaying : IsQueueOpen, IsNowPlayingOpen);

    public void Restore(ShellPlace place)
    {
        if (place.Page is { } page) Navigate(page, place.Parameter);
        if (place.Queue) SetQueueOpen(true, glide: false);
        if (place.Player) DispatcherQueue.TryEnqueue(OpenNowPlaying); // needs the layout
    }

    private readonly PlaybackService _playback = App.Services.GetRequiredService<PlaybackService>();
    private readonly LikeService _likes = App.Services.GetRequiredService<LikeService>();
    private readonly YouTubeMusicApi _api = App.Services.GetRequiredService<YouTubeMusicApi>();
    private readonly UpdateService _updates = App.Services.GetRequiredService<UpdateService>();
    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly PhoneRemoteService _phone = App.Services.GetRequiredService<PhoneRemoteService>();
    private readonly RuntimeSetup _runtime = App.Services.GetRequiredService<RuntimeSetup>();
    private readonly ConnectionMonitor _connection = App.Services.GetRequiredService<ConnectionMonitor>();
    private readonly DispatcherQueueTimer _errorTimer;
    private readonly PageFocus _pageFocus;
    /// <summary>Below this window width the side bar is the narrow strip unless the menu button opened it.</summary>
    private readonly double _narrowWidth = Designs.Get<double>("YtmNarrowWidth");
    private bool _narrowOpened;
    private bool _wasNarrow;

    public ShellViewModel VM { get; } = App.Services.GetRequiredService<ShellViewModel>();
    public PlaybackService Playback => _playback;
    private bool _queueBeforeNowPlaying; // the side panel was open before "Now playing" opened
    public static ShellPage? Current { get; private set; }

    public ShellPage()
    {
        InitializeComponent();
        Current = this;
        _sideMove = new LayoutMove(1, PlaceSidebar, OnFrameRests);
        _queueMove = new LayoutMove(0, PlaceQueue, OnFrameRests);
        _barMove = new LayoutMove(1, PlaceBar);
        Player.RenderTransform = _barSlide;
        SearchField.RenderTransform = _searchSlide;
        _searchMove = new SlideMove(_searchSlide, nameof(TranslateTransform.X), swings: false);
        _drawerSlide = new SlideMove(SideSlide, nameof(TranslateTransform.X), swings: false);
        _nowSlide = new SlideMove(NowSlide, nameof(TranslateTransform.Y), swings: false);
        foreach (var button in NavButtons)
        {
            var entry = EntryOf(button);
            entry.WideHeight = button.MinHeight;
            entry.StripWidth = Designs.Get<double>("YtmSideBarMiniWidth") - Sidebar.Margin.Left - Sidebar.Margin.Right
                - Sidebar.BorderThickness.Left - Sidebar.BorderThickness.Right - 2 * StripPadding;
            button.Padding = default; // the entry brings its own
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Stretch;
            entry.Text.FontSize = Designs.Get<double>("YtmNavFontSize");
            if (entry.Icon is FontIcon icon) icon.FontSize = Designs.Get<double>("YtmNavIconSize");
        }
        if (_tall) UseTallSideBar();
        _pageFocus = new PageFocus(ContentFrame);
        FitText();
        Player.SizeChanged += (_, _) => UpdatePlayerSpace();
        Player.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            UpdatePlayerSpace();
            // From below the edge of the window, when the first song starts
            var comes = Player.Visibility == Visibility.Visible && IsLoaded;
            _barMove.Set(comes ? 0 : 1);
            if (comes) _barMove.Go(1);
        });
        UpdatePlayerSpace();
        _phoneGlow = DispatcherQueue.CreateTimer();
        _phoneGlow.Interval = TimeSpan.FromSeconds(3);
        _phoneGlow.IsRepeating = false;
        _phoneGlow.Tick += (_, _) => OnGlowEnds();
        _errorTimer = DispatcherQueue.CreateTimer();
        _errorTimer.Tick += (_, _) =>
        {
            if (HasFocus(ErrorBar)) return; // somebody is reading it; looks again after the same time
            _errorTimer.Stop();
            Fade.To(ErrorBar, 0, done: () => { ErrorBar.IsOpen = false; ErrorBar.Opacity = 1; });
        };

        foreach (var bar in new[] { ErrorBar, UpdateBar, PhoneBar, RuntimeProgressBar, RuntimeBar })
            bar.Closing += (_, _) => { if (HasFocus(bar)) LeaveNotice(); };

        AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var props = e.GetCurrentPoint(this).Properties;
            if (props.IsXButton1Pressed && ContentFrame.CanGoBack) { ContentFrame.GoBack(); e.Handled = true; }
        }), true);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        VM.Playlists.CollectionChanged += OnPlaylistsChanged;
        foreach (var button in NavButtons) AutomationProperties.SetName(button, EntryOf(button).Text.Text);
        AutomationProperties.SetName(PlaylistList, Loc.Get("SidePlaylists.Text"));

        AddShortcuts();

        // Strg+F = ins Suchfeld, vorhandener Text markiert (Tippen ersetzt ihn)
        var find = new KeyboardAccelerator { Key = Windows.System.VirtualKey.F, Modifiers = Windows.System.VirtualKeyModifiers.Control };
        find.Invoked += (_, e) =>
        {
            e.Handled = true;
            CloseNowPlaying(); // the search field is below it
            SearchBox.Focus(FocusState.Keyboard);
            Ui.FindDescendant<TextBox>(SearchBox)?.SelectAll();
        };
        KeyboardAccelerators.Add(find);

        // Esc closes "Now playing" (the search field handles Esc itself first), before that the side bar above it, and the queue
        // for whoever is in there
        var escape = new KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        escape.Invoked += (_, e) =>
        {
            if (!IsNowPlayingOpen && !HasFocus(Queue)) return;
            e.Handled = true;
            if (_drawerOpen) CloseDrawer();
            else if (IsNowPlayingOpen) CloseNowPlaying();
            else ToggleQueue();
        };
        KeyboardAccelerators.Add(escape);
        KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    /// <summary>The frame has fixed measures. With larger text the search box and the queue get as much more room as there is.</summary>
    private void FitText()
    {
        var scale = Ui.TextScale;
        if (scale <= 1) return;
        const double lineHeight = 1.36;
        var style = new Style(typeof(TextBox)) { BasedOn = SearchBox.TextBoxStyle };
        var font = (double)Value(SearchBox.TextBoxStyle, TextBox.FontSizeProperty)!;
        var padding = (Thickness)Value(SearchBox.TextBoxStyle, Control.PaddingProperty)!;
        var line = font * scale * lineHeight;
        SearchBox.Height = Math.Clamp(line + 8, SearchBox.Height, Designs.Get<GridLength>("YtmTopBarHeight").Value - 8);
        var above = Math.Max(0, (SearchBox.Height - line) / 2 - 1);
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(padding.Left, above, padding.Right, above)));
        SearchBox.TextBoxStyle = style;
        Queue.Width *= QueuePanel.Growth(scale);

        static object? Value(Style style, DependencyProperty property) => style.Setters.OfType<Setter>().First(s => s.Property == property).Value;
    }

    // ---------- Side bar over the whole height (YtmTallSideBar) ----------

    private readonly bool _tall = Designs.Get<bool>("YtmTallSideBar");
    private TextBlock? _accountText;

    /// <summary>
    /// Side bar and queue reach up to the edge of the window, under the header, which keeps its place on top of them. The
    /// button that folds the side bar goes to its right end, the account to its foot, the search to the right.
    /// </summary>
    private void UseTallSideBar()
    {
        var top = Designs.Get<GridLength>("YtmTopBarHeight").Value;
        Canvas.SetZIndex(TopBar, 1);
        HeadShade.Height = top;
        foreach (var pane in new FrameworkElement[] { Sidebar, Queue, PagePane })
        {
            Grid.SetRow(pane, 0);
            Grid.SetRowSpan(pane, 3);
        }
        Sidebar.Padding = new Thickness(0, top, 0, 0);
        Queue.HeadRoom = top;

        BrandArea.Children.Remove(MenuButton);
        MenuIcon.Glyph = "\uE90C";
        MenuIcon.FontSize = 16;
        MenuButton.VerticalAlignment = VerticalAlignment.Center;
        MenuButton.HorizontalAlignment = HorizontalAlignment.Right;
        TopBar.Children.Add(MenuButton);

        SearchArea.ColumnDefinitions[1].MaxWidth = double.PositiveInfinity;
        SearchField.HorizontalAlignment = HorizontalAlignment.Right;
        SearchField.Width = 280;

        ColorNavIcons(false);
        if (WindowWash.Current is { } wash) wash.Tinted += ColorNavIcons;

        HeadActions.Children.Remove(AccountButton);
        AccountButton.Content = null;
        AccountPicture.Width = AccountPicture.Height = 28;
        _accountText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _accountText.SetBinding(TextBlock.TextProperty,
            new Microsoft.UI.Xaml.Data.Binding { Source = VM, Path = new PropertyPath(nameof(VM.AccountName)) });
        AccountButton.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { AccountPicture, _accountText } };
        AccountButton.Style = (Style)Application.Current.Resources["SideNavButtonStyle"];
        AccountButton.Margin = new Thickness(8);
        AccountButton.MinHeight = 44;
        if (AccountButton.Flyout is { } menu) menu.Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedLeft;
        var foot = new Border { BorderBrush = Ui.AppBrush("YtmLineBrush"), BorderThickness = new Thickness(0, 1, 0, 0), Child = AccountButton };
        Grid.SetRow(foot, 3);
        Sidebar.Children.Add(foot);
    }

    private bool _headShaded;

    /// <summary>What scrolls under back button and search must not show between them.</summary>
    public void ShadeHead(ArtistPage? page)
    {
        var shade = _tall && page is { IsScrolled: true } && ReferenceEquals(ContentFrame.Content, page);
        if (shade == _headShaded) return;
        _headShaded = shade;
        Fade.To(HeadShade, shade ? 1 : 0);
    }

    /// <summary>The symbols have the colour of the app, on the colours of a cover they are white.</summary>
    private void ColorNavIcons(bool tinted)
    {
        if (Contrast.IsOn) return; // there they need the colour of the text, which stands on a fill when the entry is selected
        foreach (var button in NavButtons) EntryOf(button).Icon.Foreground = Ui.AppBrush(tinted ? "YtmTextBrush" : "BrandBrush");
    }

    /// <summary>The picture of an artist begins at the upper edge of the window, other pages below the header.</summary>
    private void PlacePage()
    {
        ShadeHead(ContentFrame.Content as ArtistPage);
        if (_tall) ContentFrame.Margin = new Thickness(0, ContentFrame.Content is ArtistPage ? 0 : LayoutRoot.RowDefinitions[0].Height.Value - 8, 0, 0);
    }

    /// <summary>Room for the player bar at the end of everything that scrolls under it (<see cref="PlayerSpace"/>).</summary>
    private void UpdatePlayerSpace()
    {
        var under = Grid.GetRowSpan(PagePane) > 1 && Player.Visibility == Visibility.Visible;
        PlayerSpace.Size = under ? BarRoom : 0;
    }

    private double BarRoom => Player.Margin.Top + Designs.Get<double>("YtmPlayerBarHeight") + Player.Margin.Bottom;

    /// <summary>1 while the player bar stands in its place, 0 while it is still below the window.</summary>
    private readonly LayoutMove _barMove;
    private readonly TranslateTransform _barSlide = new();

    /// <summary>What stands above the bar gives up its room as the bar comes in, not before.</summary>
    private void PlaceBar(double there)
    {
        var hidden = BarRoom * (1 - there);
        _barSlide.Y = hidden;
        foreach (var (pane, margin) in new[] { (Sidebar, "YtmSideBarMargin"), (PagePane, "YtmPageMargin"), ((FrameworkElement)Queue, "YtmQueueMargin") })
        {
            if (Grid.GetRowSpan(pane) > 1) continue; // the bar floats over it
            var rests = Designs.Get<Thickness>(margin);
            pane.Margin = new Thickness(rests.Left, rests.Top, rests.Right, rests.Bottom - hidden);
        }
    }

    // ---------- Keyboard shortcuts (3A.9) ----------

    /// <summary>All shortcuts with a description, for the overview behind F1.</summary>
    public static readonly (string Keys, string Action)[] Shortcuts =
    [
        (Loc.Get("Shortcut1.Keys"), Loc.Get("Shortcut1.Action")),
        (Loc.Get("Shortcut2.Keys"), Loc.Get("Shortcut2.Action")),
        (Loc.Get("Shortcut3.Keys"), Loc.Get("Shortcut3.Action")),
        (Loc.Get("Shortcut4.Keys"), Loc.Get("Shortcut4.Action")),
        (Loc.Get("Shortcut5.Keys"), Loc.Get("Shortcut5.Action")),
        (Loc.Get("Shortcut6.Keys"), Loc.Get("Shortcut6.Action")),
        (Loc.Get("Shortcut7.Keys"), Loc.Get("Shortcut7.Action")),
        (Loc.Get("Shortcut8.Keys"), Loc.Get("Shortcut8.Action")),
        (Loc.Get("Shortcut9.Keys"), Loc.Get("Shortcut9.Action")),
        (Loc.Get("Shortcut10.Keys"), Loc.Get("Shortcut10.Action")),
        (Loc.Get("Shortcut11.Keys"), Loc.Get("Shortcut11.Action")),
        (Loc.Get("Shortcut13.Keys"), Loc.Get("Shortcut13.Action")),
        (Loc.Get("Shortcut14.Keys"), Loc.Get("Shortcut14.Action")),
        (Loc.Get("Shortcut12.Keys"), Loc.Get("Shortcut12.Action")),
    ];

    private void AddShortcuts()
    {
        const Windows.System.VirtualKeyModifiers ctrl = Windows.System.VirtualKeyModifiers.Control;
        const Windows.System.VirtualKeyModifiers shift = Windows.System.VirtualKeyModifiers.Shift;
        Key(Windows.System.VirtualKey.Space, default, () => _playback.TogglePlayPause());
        Key(Windows.System.VirtualKey.Space, ctrl, () => _playback.TogglePlayPause(), whileTyping: true); // everywhere, also in the search field and with a focused button
        Key(Windows.System.VirtualKey.Right, ctrl, () => _playback.Next(), withTrack: true);
        Key(Windows.System.VirtualKey.Left, ctrl, () => _playback.Previous(), withTrack: true);
        Key(Windows.System.VirtualKey.Right, shift, () => SeekBy(10), withTrack: true);
        Key(Windows.System.VirtualKey.Left, shift, () => SeekBy(-10), withTrack: true);
        Key(Windows.System.VirtualKey.Up, ctrl, () => StepVolume(1));
        Key(Windows.System.VirtualKey.Down, ctrl, () => StepVolume(-1));
        Key(Windows.System.VirtualKey.M, default, ToggleMute);
        Key(Windows.System.VirtualKey.S, default, ToggleShuffle, withTrack: true);
        Key(Windows.System.VirtualKey.R, default, CycleRepeat, withTrack: true);
        Key((Windows.System.VirtualKey)188, ctrl, OpenSettings, whileTyping: true); // Ctrl+, as usual in Windows apps
        Key(Windows.System.VirtualKey.M, ctrl | shift, MiniPlayerWindow.Toggle, whileTyping: true);
        Key(Windows.System.VirtualKey.F1, default, () => _ = ShowShortcutsAsync(), whileTyping: true);
        Key(Windows.System.VirtualKey.F6, default, () => NextArea(1), whileTyping: true);
        Key(Windows.System.VirtualKey.F6, shift, () => NextArea(-1), whileTyping: true);
        Key(Windows.System.VirtualKey.Left, Windows.System.VirtualKeyModifiers.Menu, GoBack); // Alt+Left as in browsers
    }

    /// <summary>
    /// A shortcut for the whole page. While typing (search field), letters, space and arrows (jump by word,
    /// select) belong to the text field. Arrows and space with Ctrl or Shift also go through
    /// <see cref="OnPreviewKeyDown"/>: focused lists and sliders would otherwise handle them before the shortcut.
    /// </summary>
    private void Key(Windows.System.VirtualKey key, Windows.System.VirtualKeyModifiers modifiers, Action action,
        bool withTrack = false, bool whileTyping = false)
    {
        bool TryRun()
        {
            var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) : null;
            if (!whileTyping && focused is TextBox or PasswordBox or RichEditBox) return false;
            if (withTrack && _playback.Current is null) return false;
            action();
            return true;
        }

        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += (_, e) => e.Handled = TryRun();
        KeyboardAccelerators.Add(accelerator);
        if (key is (>= Windows.System.VirtualKey.Left and <= Windows.System.VirtualKey.Down) or Windows.System.VirtualKey.Space
            && modifiers is Windows.System.VirtualKeyModifiers.Control or Windows.System.VirtualKeyModifiers.Shift)
            _previewKeys[(key, modifiers)] = TryRun;
    }

    /// <summary>The focus is somewhere else, so nothing else would say what a shortcut has done.</summary>
    private void Say(string text) => Speech.Say(Player.Voice, text, "shortcut");

    private void StepVolume(int steps)
    {
        _playback.StepVolume(steps);
        Say(Loc.Get("Say_Volume", Math.Round(_playback.Volume)));
    }

    private void ToggleMute()
    {
        _playback.ToggleMute();
        Say(Ui.IsMuted(_playback.Volume) ? Loc.Get("Say_Muted") : Loc.Get("Say_Volume", Math.Round(_playback.Volume)));
    }

    private void ToggleShuffle()
    {
        _playback.IsShuffle = !_playback.IsShuffle;
        Say(Loc.Get(_playback.IsShuffle ? "Say_ShuffleOn" : "Say_ShuffleOff"));
    }

    private void CycleRepeat()
    {
        _playback.CycleRepeat();
        Say(_playback.Repeat == RepeatMode.Off ? Loc.Get("Say_RepeatOff") : Ui.RepeatName(_playback.Repeat));
    }

    /// <summary>Where the keyboard was before F6 took it to a notice.</summary>
    private WeakReference<DependencyObject?>? _beforeNotice;

    private void LeaveNotice()
    {
        if (_beforeNotice?.TryGetTarget(out var before) == true && PageFocus.Give(before)) return;
        PageFocus.Give(FocusManager.FindFirstFocusableElement(PagePane.Visibility == Visibility.Visible ? PagePane : Player));
    }

    /// <summary>
    /// F6 goes from one area of the window to the next, as in other programs of Windows: with Tab alone the way from the page to the
    /// player leads through every row in between.
    /// </summary>
    private void NextArea(int direction)
    {
        FrameworkElement[] areas = [.. new FrameworkElement[] { ErrorBar, Notices, SearchField, Sidebar, IsNowPlayingOpen ? NowPlaying : PagePane, Queue, Player }
            .Where(a => a.Visibility == Visibility.Visible && a.ActualWidth > 0)];
        var at = Array.FindIndex(areas, HasFocus);
        if (at >= 0 && areas[at] != ErrorBar && areas[at] != Notices) _beforeNotice = new(FocusManager.GetFocusedElement(XamlRoot) as DependencyObject);
        for (var i = 1; i <= areas.Length; i++)
        {
            var next = areas[((at < 0 && direction > 0 ? -1 : Math.Max(at, 0)) + direction * i + areas.Length * 2) % areas.Length];
            if (PageFocus.Give(FocusManager.FindFirstFocusableElement(next), FocusState.Keyboard)) return;
        }
    }

    private readonly Dictionary<(Windows.System.VirtualKey, Windows.System.VirtualKeyModifiers), Func<bool>> _previewKeys = [];

    /// <summary>Comes before the focused element: a list would move its selection with Ctrl+arrow.</summary>
    protected override void OnPreviewKeyDown(KeyRoutedEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        var modifiers = PressedModifiers();
        if (_previewKeys.TryGetValue((e.Key, modifiers), out var run)) e.Handled = run();
        else if (e.Key == Windows.System.VirtualKey.Space && modifiers == default && IsSpaceForPlayer())
        {
            if (!e.KeyStatus.WasKeyDown) _playback.TogglePlayPause(); // not again and again while it is held
            e.Handled = true;
        }
    }

    /// <summary>
    /// What was clicked keeps the focus and would take Space as another click: the playlist starts again, the queue closes. After a
    /// click Space therefore belongs to the player. Whoever has moved the focus with a key presses what has it, as everywhere. Text fields,
    /// switches and lists to choose from keep Space even after a click, and with a screen reader everything does.
    /// </summary>
    /// <remarks>Sliders and tabs are not among them: Space does nothing on a slider or on a tab that a click has already chosen.</remarks>
    private bool IsSpaceForPlayer() =>
        FocusFrame.IsLeftByPointer && _playback.Current is not null && XamlRoot is { } root
        && FocusManager.GetFocusedElement(root) is not (TextBox or PasswordBox or RichEditBox or ToggleSwitch or CheckBox or ComboBox or ComboBoxItem)
        && !ScreenReader.IsRunning;

    private static Windows.System.VirtualKeyModifiers PressedModifiers()
    {
        static bool Down(Windows.System.VirtualKey key) =>
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var pressed = Windows.System.VirtualKeyModifiers.None;
        if (Down(Windows.System.VirtualKey.Control)) pressed |= Windows.System.VirtualKeyModifiers.Control;
        if (Down(Windows.System.VirtualKey.Shift)) pressed |= Windows.System.VirtualKeyModifiers.Shift;
        if (Down(Windows.System.VirtualKey.Menu)) pressed |= Windows.System.VirtualKeyModifiers.Menu;
        return pressed;
    }

    private void SeekBy(double seconds)
    {
        var max = _playback.DurationSeconds > 0 ? _playback.DurationSeconds - 1 : double.MaxValue;
        _playback.Seek(Math.Clamp(_playback.PositionSeconds + seconds, 0, Math.Max(0, max)));
    }

    private bool _shortcutsOpen;

    /// <summary>F1: overview of all keyboard shortcuts.</summary>
    private async Task ShowShortcutsAsync()
    {
        if (_shortcutsOpen || PlaylistDialogs.IsOpen || XamlRoot is null) return;
        var grid = new Grid { ColumnSpacing = 24, RowSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < Shortcuts.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // The width is only reached with larger text; the description would have no room left otherwise
            var keys = new TextBlock { Text = Shortcuts[i].Keys, TextWrapping = TextWrapping.Wrap, MaxWidth = 250, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var action = new TextBlock { Text = Shortcuts[i].Action, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(keys, i);
            Grid.SetRow(action, i);
            Grid.SetColumn(action, 1);
            grid.Children.Add(keys);
            grid.Children.Add(action);
        }
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get("Shortcuts.Title"),
            Content = grid,
            CloseButtonText = Loc.Get("Dialog.Close"),
            DefaultButton = ContentDialogButton.Close,
        };
        _shortcutsOpen = true;
        try { await PlaylistDialogs.ShowAsync(dialog); }
        finally { _shortcutsOpen = false; }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        VM.Account = e.Parameter as Account;
        _ = VM.LoadPlaylistsAsync();
        Show(_settings.Current.Start switch
        {
            StartView.Explore => "explore",
            StartView.Playlists => "library",
            StartView.Liked => "liked",
            StartView.History => "history",
            _ => "home",
        });
        if (DemoMode.IsOn && DemoMode.Page is { } page) OpenDemoPage(page);
    }

    private void OpenDemoPage(string page)
    {
        switch (page)
        {
            case "settings": OpenSettings(); break;
            case "search": OpenSearch(new SearchArgs("midnight")); break;
            case "artist": OpenArtist("UCdemo"); break;
            case "album": OpenTrackList(new TrackListArgs("MPREdemo")); break;
            default: Show(page); break;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        App.MainWindow.SetTitleBar(TopBar);
        TopBar.SizeChanged += (_, _) => UpdateTitleBar();
        SizeChanged += (_, _) =>
        {
            Reflow.End(); // it was on the way to a width that is no longer right
            // Afterwards: this is in the middle of a layout
            DispatcherQueue.TryEnqueue(() => { if (IsLoaded) UpdateSidebar(); });
        };
        ContentFrame.SizeChanged += (_, _) => AlignSearch();
        UpdateSidebar(glide: false);
        AlignSearch(); // the frame has its first size before Loaded, so no SizeChanged follows
        _playback.Error += OnPlaybackError;
        _playback.PropertyChanged += OnPlaybackChanged;
        FollowCover();
        _likes.Failed += OnLikeFailed;
        _updates.UpdateReady += OnUpdateReady;
        _phone.StatusChanged += OnPhones;
        ShowPhone(news: false);
        AskAboutPhone();
        if (_updates.ReadyVersion is { } ready) ShowUpdate(ready);
        UpdateTitleBar();
        App.MainWindow.Activated += OnWindowActivated;
        _runtime.Changed += OnRuntimeChanged;
        _connection.Returned += OnConnectionReturned;
        ShowRuntime();
        Rest(App.MainWindow.IsHidden); // built again while nobody looks, or started without a window
    }

    // ---------- Deno / Node.js ----------

    private RuntimeState _shownRuntime = new(RuntimeStep.None);

    private enum Missing { Nothing, Runtime, Connection }
    /// <summary>The error bar stays until this is there: without it no song plays.</summary>
    private Missing _errorWaitsFor;

    private void OnRuntimeChanged() => DispatcherQueue.TryEnqueue(() => { if (Current == this) ShowRuntime(); });

    /// <summary>What <see cref="RuntimeSetup"/> is doing, also for a page that comes in the middle of it.</summary>
    private void ShowRuntime()
    {
        var (state, before) = (_runtime.State, _shownRuntime);
        if (state == before) return;
        _shownRuntime = state;
        RuntimeProgressBar.IsOpen &= state.Step == RuntimeStep.Downloading;
        RuntimeBar.IsOpen &= state.Step == RuntimeStep.Failed;
        switch (state.Step)
        {
            case RuntimeStep.Downloading:
                ShowRuntimeProgress(state.Progress);
                // Only once: the user may have closed it
                if (before.Step != RuntimeStep.Downloading) ShowNotice(RuntimeProgressBar, fromBelow: false);
                break;
            case RuntimeStep.Failed:
                ShowRuntimeFailure(state.Error!);
                break;
            default:
                if (before.Step == RuntimeStep.Downloading) Speech.Say(Player.Voice, Loc.Get("Runtime_Ready"), "runtime");
                if (_errorWaitsFor == Missing.Runtime) ErrorBar.IsOpen = false;
                break;
        }
    }

    private void ShowRuntimeProgress(DownloadProgress? progress)
    {
        if (progress is { Total: > 0 and var total, Received: var received })
        {
            RuntimeProgress.IsIndeterminate = false;
            RuntimeProgress.Value = (double)received / total;
            RuntimeProgressBar.Message = Loc.Get("Runtime_DownloadingOf", received / 1_000_000, total / 1_000_000);
            return;
        }
        RuntimeProgress.IsIndeterminate = true;
        RuntimeProgressBar.Message = Loc.Get("Runtime_Downloading");
    }

    private void ShowRuntimeFailure(Exception error)
    {
        const string command = "winget install DenoLand.Deno";
        var full = error is StreamResolveException { Problem: StreamProblem.NoSpace };
        RuntimeBar.Message = Loc.Get(full ? "Runtime_NoSpace" : "Runtime_Failed");
        RuntimeDetails.Show(Loc.Get("Runtime_Details", command, JsRuntime.MinimumVersion("deno").ToString(2),
            JsRuntime.MinimumVersion("node").Major, error.Message), Loc.Get("Notice_CopyCommand"), command);
        ShowNotice(RuntimeBar, fromBelow: false);
    }

    private void OnWindowActivated(object sender, WindowActivatedEventArgs e)
    {
        _isActive = e.WindowActivationState != WindowActivationState.Deactivated;
        if (!_isActive) return;
        _ = _runtime.ReturnAsync();
        if (_connection.IsLost) _connection.Hurry();
    }

    /// <summary>A song that changes while the user works in another program is not read out there.</summary>
    private bool _isActive = true;

    private void OnConnectionReturned() => DispatcherQueue.TryEnqueue(async () =>
    {
        if (Current != this) return;
        if (_errorWaitsFor == Missing.Connection) ErrorBar.IsOpen = false;
        if (ContentFrame.Content is IReloads { NeedsReload: true } page) page.Reload();
        if (!VM.HasPlaylists) _ = VM.LoadPlaylistsAsync();
        if (VM.Account is not null) return;
        try
        {
            var account = await App.MainWindow.AskAccountAsync(Timeout.InfiniteTimeSpan);
            if (Current != this) return;
            if (account is not null) VM.Account = account;
            else App.MainWindow.ShowExpired();
        }
        catch (Exception ex) { Ui.ErrorText(ex); } // lost again, or the sign-in page is already on its way
    });

    private void RuntimeRetry_Click(object sender, RoutedEventArgs e) => _ = _runtime.RetryAsync();

    private void OnUpdateReady(object? sender, string version) => DispatcherQueue.TryEnqueue(() => ShowUpdate(version));

    private void ShowUpdate(string version)
    {
        UpdateBar.Message = Loc.Get("Update_Ready", version);
        ShowNotice(UpdateBar, fromBelow: false);
    }

    /// <summary>
    /// A notice comes from the edge it stands at, so that it is noticed there and does not look like a part of the page. One that is
    /// already open only changes its text.
    /// </summary>
    private static void ShowNotice(InfoBar bar, bool fromBelow)
    {
        if (bar.IsOpen)
        {
            Fade.To(bar, 1); // it may be on its way out
            Speech.Say(bar, bar.Title.Length > 0 ? $"{bar.Title}. {bar.Message}" : bar.Message, "notice"); // only opening it speaks by itself
            return;
        }
        bar.IsOpen = true;
        Fade.In(bar);
        Motion.Arrive(bar, y: fromBelow ? 24 : -24);
    }

    private void UpdateRestart_Click(object sender, RoutedEventArgs e) => App.MainWindow.RestartForUpdate();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _sideMove.Stop();
        _queueMove.Stop();
        _barMove.Stop();
        _pageFocus.Stop();
        App.MainWindow.Activated -= OnWindowActivated;
        _runtime.Changed -= OnRuntimeChanged;
        _connection.Returned -= OnConnectionReturned;
        _playback.Error -= OnPlaybackError;
        _playback.PropertyChanged -= OnPlaybackChanged;
        _likes.Failed -= OnLikeFailed;
        _updates.UpdateReady -= OnUpdateReady;
        _phone.StatusChanged -= OnPhones;
        _phoneGlow.Stop();
        VM.Playlists.CollectionChanged -= OnPlaylistsChanged;
        if (Current == this) Current = null;
    }

    private bool _rests;

    /// <summary>
    /// The window is hidden while the music plays on: nothing that is only there to be looked at runs. What changes meanwhile still
    /// arrives, so everything is right when the window comes back.
    /// </summary>
    public void Rest(bool rests)
    {
        if (_rests == rests) return;
        _rests = rests;
        Player.Rest(rests);
        Queue.Rest(rests);
        NowQueue.Rest(rests);
        // A message that nobody could see keeps its time until the window is back
        if (rests) _errorTimer.Stop();
        else if (ErrorBar.IsOpen && _errorWaitsFor == Missing.Nothing) _errorTimer.Start();
        LayoutRoot.Visibility = Ui.Collapsed(rests);
        if (!rests) UpdateLayout();
    }

    /// <summary>The main window closes: no timer may touch the page once XAML is gone.</summary>
    public void StopTimers()
    {
        _runtime.Changed -= OnRuntimeChanged;
        _connection.Returned -= OnConnectionReturned;
        _errorTimer.Stop();
        _phoneGlow.Stop();
        _sideMove.Stop();
        _queueMove.Stop();
        _barMove.Stop();
        _pageFocus.Stop();
        Player.StopTimers();
        Queue.StopTimers();
        NowQueue.StopTimers();
    }

    private void History_Click(object sender, RoutedEventArgs e) => Show("history");

    private readonly DispatcherQueueTimer _phoneGlow;
    private int _phones;

    private void OnPhones()
    {
        ShowPhone(news: true);
        AskAboutPhone();
    }

    private ConnectedPhone? _askedAbout;

    /// <summary>Once for every phone: the user may have closed the question.</summary>
    private void AskAboutPhone()
    {
        var phone = _phone.Asking;
        if (phone?.Id == _askedAbout?.Id) return;
        _askedAbout = phone;
        if (phone is not { } asking)
        {
            PhoneBar.IsOpen = false;
            return;
        }
        PhoneBar.Title = Loc.Get("Phone_Asks", PhoneRemoteService.NameOf(asking.Name));
        ShowNotice(PhoneBar, fromBelow: false);
        PhoneBar.UpdateLayout(); // makes the picture of the sign
        if (Ui.FindDescendant<Image>(PhoneBar) is { } sign) Ui.Unread(sign);
    }

    private void PhoneAllow_Click(object sender, RoutedEventArgs e) => DecideAboutPhone(allow: true);
    private void PhoneBlock_Click(object sender, RoutedEventArgs e) => DecideAboutPhone(allow: false);

    private void DecideAboutPhone(bool allow)
    {
        if (HasFocus(PhoneBar)) LeaveNotice(); // closing it from here does not raise Closing in time
        PhoneBar.IsOpen = false;
        if (_askedAbout is { } phone) _phone.Decide(phone, allow);
    }

    /// <summary>The mark in the header that a phone controls the player; its menu names the phone and ends that.</summary>
    /// <param name="news">It lights up for a while, also when the phone goes, so that it catches the eye.</param>
    private void ShowPhone(bool news)
    {
        var before = _phones;
        _phones = _phone.Phones.Count;
        if (_phones == 0 && before == 0) return;
        if (_phones == 0)
        {
            PhoneButton.Flyout.Hide();
            PhoneButton.IsHitTestVisible = false;
            PhoneGone.Visibility = Visibility.Visible;
            Glow();
            return;
        }
        var text = Loc.Get("Phone_Connected", _phone.PhoneNames);
        PhoneNames.Text = text;
        ToolTipService.SetToolTip(PhoneButton, text);
        AutomationProperties.SetName(PhoneButton, text);
        PhoneButton.IsHitTestVisible = true;
        PhoneGone.Visibility = Visibility.Collapsed;
        if (PhoneButton.Visibility == Visibility.Collapsed) PlacePhone(Visibility.Visible);
        if (before == 0) Fade.To(PhoneButton, 1);
        if (news && _phones > before) Glow();
    }

    private void Glow()
    {
        Fade.To(PhoneGlow, 1);
        _phoneGlow.Stop();
        _phoneGlow.Start();
    }

    private void OnGlowEnds()
    {
        if (_phones > 0) Fade.To(PhoneGlow, 0, TimeSpan.FromMilliseconds(400));
        else Fade.To(PhoneButton, 0, done: () => { if (_phones == 0) PlacePhone(Visibility.Collapsed); });
    }

    private void PlacePhone(Visibility visibility)
    {
        // The search may stand in the way
        GlideSearch(() =>
        {
            PhoneButton.Visibility = visibility;
            PhoneButton.Opacity = 0; // fades in from there
            Fade.Halt(PhoneGlow);
            PhoneGlow.Opacity = 0;
            HeadActions.UpdateLayout();
        });
        AlignSearch();
        UpdateTitleBar();
    }

    private void PhoneOff_Click(object sender, RoutedEventArgs e) => _settings.Update(s => s with { PhoneRemote = false });

    private void UpdateTitleBar()
    {
        CaptionColumn.Width = new GridLength(Math.Max(144, App.MainWindow.CaptionButtonsWidth));
        // The positions are only valid after the layout
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,
            () => App.MainWindow.SetPassthrough(_tall ? [MenuButton, BackButton, SearchBox, PhoneButton, HistoryButton]
                : [MenuButton, BackButton, SearchBox, PhoneButton, HistoryButton, AccountButton]));
    }

    // ---------- Side bar (6B.5–6B.8) ----------

    private StateButton[] NavButtons => [NavHome, NavExplore, NavLibrary];

    private static NavEntry EntryOf(Button button) => (NavEntry)button.Content;

    /// <summary>1 while the side bar is wide, 0 while it is the narrow strip.</summary>
    private readonly LayoutMove _sideMove;

    /// <summary>
    /// The menu button folds the side bar into the narrow strip and back. In wide windows the choice is kept in the
    /// settings; narrow windows always start with the strip and the button opens the full bar only for now.
    /// If the player page covers the side bar, the button shows it on top instead and changes nothing else.
    /// </summary>
    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        if (IsNowPlayingOpen && Grid.GetColumn(NowPlaying) == 0)
        {
            if (_drawerOpen) CloseDrawer();
            else OpenDrawer();
            return;
        }
        if (ActualWidth < _narrowWidth) _narrowOpened = !_narrowOpened;
        else _settings.Update(s => s with { SidebarCollapsed = !s.SidebarCollapsed });
        UpdateSidebar();
    }

    /// <param name="glide">The user asked for it, or the window got too narrow while it is on screen; otherwise it is just there.</param>
    private void UpdateSidebar(bool glide = true)
    {
        var narrow = ActualWidth > 0 && ActualWidth < _narrowWidth;
        if (narrow != _wasNarrow) _narrowOpened = false;
        _wasNarrow = narrow;
        var open = (narrow ? _narrowOpened : !_settings.Current.SidebarCollapsed) ? 1 : 0;
        if (glide) MoveFrame(_sideMove, open);
        else _sideMove.Set(open);
        MenuButton.IsOn = open == 1;
    }

    private const double StripPadding = 4;

    /// <summary>
    /// Between the narrow strip of the web (0: icon over a small label, no playlists) and the wide side bar (1). The playlists
    /// keep their width on the way and are only covered up, so that their names do not get cut anew in every frame.
    /// </summary>
    private void PlaceSidebar(double open)
    {
        double wide = Designs.Get<double>("YtmSideBarWidth"), strip = Designs.Get<double>("YtmSideBarMiniWidth");
        SideColumn.Width = new GridLength(SideWidth(open));
        if (_drawerShown) open = 1; // over the player page it always shows in full
        var seen = open < 0.5 ? 0 : NavEntry.Seen(open);
        PlaylistHead.Visibility = PlaylistList.Visibility = Ui.Visible(open > 0);
        PlaylistHead.Opacity = PlaylistList.Opacity = PlaylistPane.Opacity = seen;
        foreach (var part in new FrameworkElement[] { PlaylistHead, PlaylistList })
        {
            var moves = open is not (0 or 1);
            part.HorizontalAlignment = moves ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            part.Width = moves ? wide - Sidebar.Margin.Left - Sidebar.Margin.Right - Sidebar.BorderThickness.Left - Sidebar.BorderThickness.Right : double.NaN;
        }
        MainNav.Padding = new Thickness(Between(StripPadding, 8));
        double corner = Designs.Get<CornerRadius>("YtmNavRadius").TopLeft, stripCorner = Designs.Get<CornerRadius>("YtmNavMiniRadius").TopLeft;
        foreach (var button in NavButtons)
        {
            EntryOf(button).Open = open;
            button.CornerRadius = new CornerRadius(Between(stripCorner, corner));
        }
        if (_tall)
        {
            TopBar.ColumnDefinitions[0].Width = SideColumn.Width;
            BrandArea.Visibility = Ui.Visible(open > 0);
            BrandArea.Opacity = seen;
            MenuButton.Margin = new Thickness(0, 0, Between((strip - MenuButton.Width) / 2, 8), 0);
            var picture = (strip - AccountButton.Margin.Left - AccountButton.Margin.Right - AccountPicture.Width) / 2;
            AccountButton.Padding = new Thickness(Between(picture, Designs.Get<Thickness>("YtmNavPadding").Left), 0, 0, 0);
            if (_accountText is not null)
            {
                _accountText.Visibility = Ui.Visible(open > 0);
                _accountText.Opacity = seen;
            }
        }
        StepPage();
        AlignSearch();

        double Between(double atStrip, double atWide) => atStrip + (atWide - atStrip) * open;
    }

    // ---------- The page while side bar or queue move ----------

    private bool FrameMoves => _sideMove.IsMoving || _queueMove.IsMoving;

    /// <summary>
    /// Side bar or queue take room from the page or give it back. The page gets narrower or wider with them; what would jump on the
    /// way goes to its new place (<see cref="Reflow"/>).
    /// </summary>
    private void MoveFrame(LayoutMove move, double to)
    {
        if (to == move.Target) return;
        if (Motion.IsOn && ContentFrame.ActualWidth > 0)
        {
            var width = PageWidth(move == _sideMove ? to : _sideMove.Target, move == _queueMove ? to : _queueMove.Target);
            if (width > 0) Reflow.Begin(ContentFrame, PageWidth(_sideMove.Value, _queueMove.Value), width);
        }
        // The player page beside the side bar gets another width, too
        if (Motion.IsOn && move == _sideMove && IsNowPlayingOpen && Grid.GetColumn(NowPlaying) > 0)
        {
            NowQueue.BeginTurn(() =>
            {
                SideColumn.Width = new GridLength(SideWidth(to));
                LayoutRoot.UpdateLayout();
            });
            SideColumn.Width = new GridLength(SideWidth(_sideMove.Value));
        }
        move.Go(to);
    }

    private double PageWidth(double side, double queue) =>
        LayoutRoot.ActualWidth - PagePane.Margin.Left - PagePane.Margin.Right - SideWidth(side) - QueueWidth(queue);

    private void StepPage()
    {
        if (!Reflow.IsOn) return;
        // One of the two was put to another place meanwhile, without a movement
        if (Math.Abs(PageWidth(_sideMove.Target, _queueMove.Target) - Reflow.To) > 1) Reflow.End();
        else Reflow.Step(PageWidth(_sideMove.Value, _queueMove.Value));
    }

    /// <summary>Side bar and queue stand still again: now the clickable areas of the header are where they stay.</summary>
    private void OnFrameRests()
    {
        if (FrameMoves) return;
        Reflow.End();
        NowQueue.EndTurn();
        AlignSearch();
    }

    private static double SideWidth(double open)
    {
        double wide = Designs.Get<double>("YtmSideBarWidth"), strip = Designs.Get<double>("YtmSideBarMiniWidth");
        return strip + (wide - strip) * open;
    }

    private double QueueWidth(double open) => Math.Max(0, open * (Queue.Width + Queue.Margin.Left + Queue.Margin.Right));

    // ---------- Side bar over the player page ----------

    private bool _drawerOpen;
    private bool _drawerShown; // still true while it slides out
    private readonly SlideMove _drawerSlide;

    private double DrawerHidden => -Designs.Get<double>("YtmSideBarWidth") - Sidebar.Margin.Left;

    private void OpenDrawer()
    {
        _drawerOpen = true;
        if (!_drawerShown)
        {
            _drawerShown = true;
            // Out of its column, so neither the page nor the search box moves
            Grid.SetColumnSpan(Sidebar, 3);
            Sidebar.HorizontalAlignment = HorizontalAlignment.Left;
            Sidebar.Width = Designs.Get<double>("YtmSideBarWidth");
            Sidebar.Background = Ui.AppBrush("YtmDrawerBrush");
            Canvas.SetZIndex(Sidebar, 2);
            PlaceSidebar(_sideMove.Value);
            DrawerShade.Visibility = Visibility.Visible;
            SideSlide.X = DrawerHidden;
        }
        _drawerSlide.Go(SideSlide.X, 0);
        Fade.To(DrawerShade, 1);
        MenuButton.IsOn = true;
        CoverPage();
        if (!FocusFrame.IsByPointer) NavHome.Focus(FocusState.Programmatic);
    }

    private void CloseDrawer()
    {
        if (!_drawerOpen) return;
        _drawerOpen = false;
        MenuButton.IsOn = false;
        if (HasFocus(Sidebar)) MenuButton.Focus(FocusState.Programmatic);
        _drawerSlide.Go(SideSlide.X, DrawerHidden, () => { if (!_drawerOpen) ResetDrawer(); });
        Fade.To(DrawerShade, 0);
    }

    /// <summary>Puts the side bar back into its column, folded or not as before.</summary>
    private void ResetDrawer()
    {
        _drawerOpen = false;
        if (!_drawerShown) return;
        _drawerShown = false;
        _drawerSlide.Set(0);
        Grid.SetColumnSpan(Sidebar, 1);
        Sidebar.HorizontalAlignment = HorizontalAlignment.Stretch;
        Sidebar.Width = double.NaN;
        Sidebar.Background = Ui.AppBrush("YtmSideBarBrush");
        Canvas.SetZIndex(Sidebar, 0);
        DrawerShade.Visibility = Visibility.Collapsed;
        PlaceSidebar(_sideMove.Value);
        CoverPage();
    }

    private void DrawerShade_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        e.Handled = true;
        CloseDrawer();
    }

    private void NavButton_Click(object sender, RoutedEventArgs e)
    {
        CloseNowPlaying(); // also when the page below is already the chosen one
        if (sender is Button { Tag: string tag }) Show(tag);
    }

    private void Playlist_ItemClick(object sender, ItemClickEventArgs e)
    {
        CloseNowPlaying();
        _toPlace = true;
        if (e.ClickedItem is LibraryItem p) Navigate(typeof(TrackListPage), new TrackListArgs(p.BrowseId, p.Title, p.Thumbnails));
        _toPlace = false;
    }

    // Screen readers read the title, not the record
    private void Playlist_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.Item is LibraryItem p) AutomationProperties.SetName(args.ItemContainer, p.Title);
    }

    private void Playlist_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private void NewPlaylist_Click(object sender, RoutedEventArgs e) => _ = NewPlaylistAsync();

    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    private void GoBack()
    {
        if (ContentFrame.CanGoBack) ContentFrame.GoBack();
    }

    private void UpdateBackButton()
    {
        var visible = ContentFrame.CanGoBack ? Visibility.Visible : Visibility.Collapsed;
        if (BackButton.Visibility == visible) return;
        BackButton.Visibility = visible;
        if (visible == Visibility.Visible) Fade.In(BackButton);
        AlignSearch(); // the search box keeps its place, the back button sits in the margin left of it
    }

    /// <summary>
    /// Lines the search box up with the page content, as on the web: its left edge sits on the content edge
    /// (<see cref="PageLayout"/>), the back button in the margin left of it. When the content starts further left
    /// than the header allows (folded side bar, narrow window), the box keeps its smallest margin.
    /// </summary>
    private void AlignSearch()
    {
        var width = PagePane.Visibility == Visibility.Visible ? ContentFrame.ActualWidth : PageWidth(_sideMove.Value, _queueMove.Value);
        if (width <= 0) return;
        if (_tall)
        {
            // The back button over the edge of the content, the search at the right end, clear of the queue
            var queue = (_nowOpen ? 0 : QueueColumn.Width.Value) - CaptionColumn.Width.Value - HeadActions.ActualWidth; // the player page covers it
            SearchArea.Margin = new Thickness(PageLayout.MarginNow(width) + PageLayout.ItemInset, 0, Math.Max(0, queue) + 12, 0);
            if (FrameMoves) return;
            SearchArea.UpdateLayout();
            UpdateTitleBar();
            return;
        }
        var contentLeft = SideColumn.Width.Value + PagePane.Margin.Left + PageLayout.MarginNow(width) + PageLayout.ItemInset;
        var areaLeft = TopBar.ColumnDefinitions[0].ActualWidth;
        var before = SearchArea.ColumnSpacing + (BackButton.Visibility == Visibility.Visible ? BackButton.Width : 0);
        var margin = new Thickness(Math.Max(4, contentLeft - areaLeft - before), 0, 16, 0);
        if (margin != SearchArea.Margin) SearchArea.Margin = margin;
        if (FrameMoves) return;
        SearchArea.UpdateLayout();
        UpdateTitleBar(); // the clickable areas moved
    }

    private readonly TranslateTransform _searchSlide = new();
    private readonly SlideMove _searchMove;

    /// <summary>
    /// Between the page with the queue beside it and the player page the search box has another place. There is no movement that it
    /// could go along with, so it goes on its own.
    /// </summary>
    private void GlideSearch(Action change)
    {
        if (!_tall)
        {
            change();
            return;
        }
        var before = Left();
        change();
        AlignSearch();
        _searchMove.Set(0);
        var way = before - Left();
        if (Math.Abs(way) > 1) _searchMove.Go(way, 0, UpdateTitleBar);

        double Left() => SearchField.TransformToVisual(LayoutRoot).TransformPoint(default).X;
    }

    /// <summary>
    /// Expands or collapses the queue panel (button on the right of the player bar). While "Now playing" is open,
    /// the button closes that view and shows the panel next to the page.
    /// </summary>
    public void ToggleQueue()
    {
        if (IsNowPlayingOpen)
        {
            CloseNowPlaying();
            if (IsQueueOpen) return;
        }
        SetQueueOpen(!IsQueueOpen);
    }

    private bool IsQueueOpen => _queueMove.Target > 0;

    /// <summary>1 while the queue is open beside the page, 0 while it is closed.</summary>
    private readonly LayoutMove _queueMove;

    private void SetQueueOpen(bool open, bool glide = true)
    {
        Player.ShowQueueOpen(open);
        if (open && !Queue.IsOpen) Queue.IsOpen = true;
        if (!open && HasFocus(Queue)) Player.FocusButton(queue: true);
        if (glide) MoveFrame(_queueMove, open ? 1 : 0);
        else _queueMove.Set(open ? 1 : 0);
    }

    private void PlaceQueue(double open)
    {
        QueueColumn.Width = new GridLength(QueueWidth(open));
        if (open == 0 && !IsQueueOpen) Queue.IsOpen = false;
        StepPage();
        if (_tall) AlignSearch();
    }

    // ---------- Now playing ----------

    private bool _nowOpen;
    private readonly SlideMove _nowSlide;
    private readonly double _nowRise = Designs.Get<double>("YtmPlayerPageRise");

    public bool IsNowPlayingOpen => _nowOpen;

    /// <summary>
    /// Slides the view up from the player bar or back down. Where the colours of the window show through the page
    /// (<c>YtmPlayerPageRise</c>) that would be two pages on top of each other, so one makes way for the other there: the old one
    /// goes first, the new one fades in and rises a little.
    /// </summary>
    private void SlideNowPlaying(bool open)
    {
        var height = _nowRise > 0 ? _nowRise : NowPlaying.ActualHeight > 0 ? NowPlaying.ActualHeight : ContentFrame.ActualHeight;
        _nowSlide.Go(open ? height : NowSlide.Y, open ? 0 : height, NowPlayingRests);
        if (_nowRise == 0) return;
        foreach (var pane in new UIElement[] { PagePane, Queue, NowPlaying })
        {
            if (pane == NowPlaying == open) Fade.To(pane, 1, TimeSpan.FromMilliseconds(180), TimeSpan.FromMilliseconds(60));
            else Fade.To(pane, 0, TimeSpan.FromMilliseconds(90));
        }
    }

    private void NowPlayingRests()
    {
        if (_nowOpen)
        {
            // It was covered on the way
            if (IsQueueOpen) _queueMove.Set(0);
            _covered = true;
            CoverPage();
            return;
        }
        NowPlaying.Visibility = Visibility.Collapsed;
        NowQueue.IsOpen = false;
        ResetDrawer();
    }

    /// <summary>Click on the cover in the LCD: opens "Now playing" or closes it again.</summary>
    public void ToggleNowPlaying()
    {
        if (IsNowPlayingOpen) CloseNowPlaying();
        else OpenNowPlaying();
    }

    private void OpenNowPlaying()
    {
        if (_playback.Current is null) return;
        // Only one panel at a time: the one next to the page rests while the view is open
        _queueBeforeNowPlaying = IsQueueOpen;
        if (IsQueueOpen) Player.ShowQueueOpen(false); // it goes unseen afterwards, so nothing jumps while the page comes
        ResetDrawer();
        UpdateNowCover();
        GlideSearch(() => _nowOpen = true);
        if (_nowRise > 0 && NowPlaying.Visibility == Visibility.Collapsed) NowPlaying.Opacity = 0;
        NowPlaying.Visibility = Visibility.Visible;
        ShowNowWash();
        FollowCover();
        SlideNowPlaying(open: true);
        NowQueue.IsOpen = true;
        Player.ShowNowPlayingOpen(true);
    }

    public void CloseNowPlaying()
    {
        if (!IsNowPlayingOpen) return;
        var focused = HasFocus(NowPlaying) || _drawerOpen && HasFocus(Sidebar);
        GlideSearch(() =>
        {
            _nowOpen = false;
            if (_queueBeforeNowPlaying) SetQueueOpen(true, glide: false);
        });
        // The side bar stays until the page has slid away, then goes back into its column
        _drawerOpen = false;
        if (_drawerShown) Fade.To(DrawerShade, 0);
        ShowNowWash();
        FollowCover();
        _covered = false;
        CoverPage();
        SlideNowPlaying(open: false);
        Player.ShowNowPlayingOpen(false);
        if (focused) Player.FocusButton(queue: false);
    }

    /// <summary>The player page is open and stands still.</summary>
    private bool _covered;

    private bool HasFocus(UIElement part) =>
        XamlRoot is { } root && PageFocus.Contains(part, FocusManager.GetFocusedElement(root) as DependencyObject);

    /// <summary>
    /// What lies below the player page must not get the keyboard, nor be read by a screen reader. It is away while that page stands
    /// still, and back before it moves.
    /// </summary>
    private void CoverPage()
    {
        PagePane.Visibility = Ui.Collapsed(_covered);
        Sidebar.Visibility = Ui.Collapsed(_covered && Grid.GetColumn(NowPlaying) == 0 && !_drawerShown);
    }

    private void OnPlaybackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PlaybackService.Current)) return;
        if (_playback.Current is { } song && _isActive)
            Speech.Say(Player.Voice, song.ArtistsText.Length > 0 ? $"{song.Title}, {song.ArtistsText}" : song.Title, "song");
        if (ShowsSong) FollowCover();
        if (_playback.Current is null) CloseNowPlaying();
        else if (IsNowPlayingOpen)
        {
            UpdateNowCover();
            ShowNowWash();
        }
    }

    /// <summary>With a wash behind the window the player page has no fill of its own and shows the colours of the song.</summary>
    private void ShowNowWash()
    {
        if (WindowWash.Current is not { } wash) return;
        wash.ShowPlayer(_nowOpen, Thumbnails.Best(_playback.Current?.Thumbnails, 60));
    }

    /// <summary>The song has the screen to itself: on the player page, or in the miniplayer while this window rests.</summary>
    private bool ShowsSong => _nowOpen || MiniPlayerWindow.IsOpen;

    private INotifyPropertyChanged? _coverPage; // the view model of the open page, if it has a cover
    private bool _coverQueued;

    /// <summary>
    /// Colours the app after the cover of the open page, or of the song where that is all there is to see. Pages without a
    /// cover have the colours of the design.
    /// </summary>
    public void FollowCover()
    {
        // Afterwards: a page that starts to load takes its old cover away first and only then says that it is loading
        if (_coverQueued) return;
        _coverQueued = DispatcherQueue.TryEnqueue(() =>
        {
            _coverQueued = false;
            var (url, loading) = ShowsSong ? (Thumbnails.Best(_playback.Current?.Thumbnails, 60), false) : _coverPage switch
            {
                TrackListViewModel list => (list.CoverUrl, list.IsLoading),
                ArtistViewModel artist => (artist.CoverUrl, artist.IsLoading),
                _ => (null, false),
            };
            if (url is null && loading) Designs.KeepColors();
            else _ = Designs.FollowCoverAsync(url);
        });
    }

    private void OnPageCoverChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TrackListViewModel.CoverUrl) or nameof(TrackListViewModel.IsLoading)) FollowCover();
    }

    // Only while the view is open, so that its large covers are not loaded for nothing
    private void UpdateNowCover() => NowCoverView.Content = _playback.Current;

    public void ShowError(string message) => ShowBar(message, InfoBarSeverity.Error);

    /// <summary>Short confirmation (e.g. "Link copied") in the same bar.</summary>
    public void ShowInfo(string message) => ShowBar(message, InfoBarSeverity.Success);

    private void ShowBar(string message, InfoBarSeverity severity, string? actionText = null, Action? action = null,
        string title = "", string? details = null, Missing waitsFor = Missing.Nothing)
    {
        ErrorBar.Severity = severity;
        ErrorBar.Title = title;
        ErrorDetails.Visibility = Ui.VisibleIfSet(details);
        if (details is not null) ErrorDetails.Show(details, Loc.Get("Notice_CopyDetails"));
        ErrorBar.Message = message;
        ErrorBar.ActionButton = null;
        if (actionText is not null && action is not null)
        {
            var button = new Button { Content = actionText, Style = (Style)Application.Current.Resources["PillButtonStyle"] };
            button.Click += (_, _) =>
            {
                ErrorBar.IsOpen = false;
                action();
            };
            ErrorBar.ActionButton = button;
        }
        _errorWaitsFor = waitsFor;
        ShowNotice(ErrorBar, fromBelow: true);
        _errorTimer.Stop();
        if (waitsFor != Missing.Nothing) return;
        _errorTimer.Interval = TimeSpan.FromSeconds(details is null ? 6 : 12); // time to find and open the details
        if (!_rests) _errorTimer.Start();
    }

    private void ErrorDetails_Opened(object? sender, EventArgs e)
    {
        _errorTimer.Stop();
        RuntimeDetails.FoldIn(); // both open would cover each other
    }

    private void RuntimeDetails_Opened(object? sender, EventArgs e) => ErrorDetails.FoldIn();

    /// <summary>Success message with a button (e.g. "Undo").</summary>
    public void ShowInfo(string message, string actionText, Action action) =>
        ShowBar(message, InfoBarSeverity.Success, actionText, action);

    private void OnPlaybackError(object? sender, PlaybackError error)
    {
        RuntimeDetails.FoldIn();
        ShowBar(error.Message, InfoBarSeverity.Error,
            error.NeedsJsRuntime ? Loc.Get("RuntimeRetry.Content") : null, error.NeedsJsRuntime ? () => _ = _runtime.RetryAsync() : null,
            error.Title, error.Details is { } details ? $"{details}\nApp: {App.Version}" : null, error.NeedsJsRuntime ? Missing.Runtime
                : error.Problem == StreamProblem.NoConnection && _connection.IsLost ? Missing.Connection : Missing.Nothing);
    }

    private void OnLikeFailed(object? sender, LikeFailedEventArgs e) =>
        ShowError(Loc.Get("Error.RatingFailed", Ui.ErrorText(e.Error)));

    // ---------- Search ----------

    /// <summary>Typed text looks for suggestions after a pause of 250 ms (the previous request is cancelled).</summary>
    private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        if (MusicLinks.Parse(sender.Text) is null) _ = VM.UpdateSuggestionsAsync(sender.Text);
        else VM.CancelSuggestions(); // a pasted address needs no suggestions
    }

    /// <summary>Leeres Feld fokussiert: zuletzt gesuchte Begriffe zeigen.</summary>
    private async void SearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Text.Length > 0 || SearchBox.IsSuggestionListOpen) return;
        await VM.UpdateSuggestionsAsync("");
        if (SearchBox.Text.Length == 0 && VM.Suggestions.Count > 0 && SearchBox.FocusState != FocusState.Unfocused)
            SearchBox.IsSuggestionListOpen = true;
    }

    private void Suggestion_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private async void RemoveSuggestion_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SearchSuggestionViewModel entry) return;
        if (await VM.RemoveHistoryAsync(entry) is { } error) ShowError(error);
        if (VM.Suggestions.Count == 0) SearchBox.IsSuggestionListOpen = false;
    }

    /// <summary>
    /// Enter or click: a direct hit opens or plays like any shelf item (<see cref="Open"/>),
    /// a text suggestion searches for its query, otherwise the typed text is searched for.
    /// </summary>
    private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        VM.CancelSuggestions();
        var chosen = args.ChosenSuggestion as SearchSuggestionViewModel;
        // Pasted address: open it directly without searching (so it does not end up in the search history either)
        if (chosen is null && MusicLinks.Parse(args.QueryText) is { } link)
        {
            sender.Text = "";
            OpenLink(link);
            return;
        }
        if (chosen?.Hit is { } hit)
        {
            Open(hit.Item);
            return;
        }
        var query = (chosen?.Suggestion?.Query ?? args.QueryText).Trim();
        if (query.Length == 0) return;
        OpenSearch(new SearchArgs(query));
    }

    /// <summary>
    /// Esc clears the field; if it is empty already, the focus goes back to the page. As PreviewKeyDown because the
    /// AutoSuggestBox would otherwise handle Esc itself; it still closes an open suggestion list on its own.
    /// </summary>
    private void SearchBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape || SearchBox.IsSuggestionListOpen) return;
        e.Handled = true;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        else ContentFrame.Focus(FocusState.Programmatic);
    }

    // ---------- Navigation ----------

    public void OpenTrackList(TrackListArgs args) =>
        ContentFrame.Navigate(typeof(TrackListPage), args, new SuppressNavigationTransitionInfo());

    /// <summary>
    /// Central navigation for shelf items: play songs (followed by their mix), play personal mixes without a page
    /// of their own (Supermix and the like) through next, all other tiles open their page (<see cref="OpenPage"/>).
    /// </summary>
    public void Open(ShelfItem item)
    {
        switch (item)
        {
            case SongItem { Track: { IsAvailable: true } track }:
                _playback.PlayWithMix(track);
                break;
            case TileItem { MixPlaylistId: { } mixId }:
                _ = _playback.PlayMixAsync(new MixEndpoint(mixId, Params: MixIds.Params));
                break;
            case TileItem tile:
                OpenPage(tile);
                break;
            case GenreItem genre when CanOpenPage(genre.BrowseId, genre.Params):
                ContentFrame.Navigate(typeof(ShelfGridPage), new ShelfGridArgs(genre.BrowseId, genre.Params, genre.Title),
                    new SuppressNavigationTransitionInfo());
                break;
        }
    }

    /// <summary>
    /// Page of a tile: artists and profiles (UC…) show the artist page; album, playlist, mix (VL…, also
    /// "Open as list" for Supermix and the like) and library artists (MPLA…, the saved songs) the song list.
    /// </summary>
    public void OpenPage(TileItem tile)
    {
        if (tile.Item.BrowseId.StartsWith("UC")) OpenArtist(tile.Item.BrowseId, tile.Item.Title);
        else OpenTrackList(new TrackListArgs(tile.Item.BrowseId, tile.Item.Title, tile.Item.Thumbnails));
    }

    public void OpenArtist(string browseId, string? name = null) =>
        Navigate(typeof(ArtistPage), new ArtistArgs(browseId, name));

    /// <summary>Target of an address pasted into the search field: play songs and mixes, open pages.</summary>
    private void OpenLink(MusicLink link)
    {
        switch (link)
        {
            case SongLink song:
                _ = _playback.PlayMixAsync(new MixEndpoint(MixIds.ForSong(song.VideoId), song.VideoId));
                break;
            case MixLink mix:
                _ = _playback.PlayMixAsync(new MixEndpoint(mix.PlaylistId, Params: MixIds.Params));
                break;
            case PageLink { BrowseId: var id }:
                if (id.StartsWith("UC")) OpenArtist(id);
                else _ = OpenLinkedPageAsync(id);
                break;
        }
    }

    private async Task OpenLinkedPageAsync(string browseId)
    {
        try { browseId = await _api.ResolvePageAsync(browseId); }
        catch (Exception ex) { Log.Error($"Could not resolve link to {browseId}", ex); } // the page reports its error itself
        OpenTrackList(new TrackListArgs(browseId));
    }

    /// <summary>Click on an artist or album name (<see cref="NameLinks"/>).</summary>
    public void OpenName(string browseId, string name)
    {
        if (browseId.StartsWith("UC")) OpenArtist(browseId, name);
        else OpenTrackList(new TrackListArgs(browseId, name));
    }

    /// <summary>Feeds with a "More" target that the app can show as a tile grid (plus all MPAD… discographies).</summary>
    private static readonly string[] GridFeeds =
    [
        "FEmusic_mixed_for_you", "FEmusic_new_releases_albums", "FEmusic_moods_and_genres_category",
        // Entdecken (3D): Einstieg, Neuerscheinungen, Videos, Stimmungen & Genres, Charts
        ExploreBrowseId, "FEmusic_new_releases", "FEmusic_new_releases_videos", "FEmusic_moods_and_genres",
        YouTubeMusicApi.ChartsBrowseId,
    ];

    public const string ExploreBrowseId = "FEmusic_explore";

    private static bool IsGridPage(string browseId) => browseId.StartsWith("MPAD") || GridFeeds.Contains(browseId);

    /// <summary>
    /// Whether the app can show a browse page. Tile grids (<see cref="IsGridPage"/>), song lists (VL…, also with
    /// params) and the history (a song list until 3C.4): yes; artist subpages with params (live performances,
    /// playlists) return an empty response, and the app does not show the other website feeds (FEmusic_…) yet.
    /// </summary>
    public static bool CanOpenPage(string browseId, string? @params = null) =>
        IsGridPage(browseId) || browseId.StartsWith("VL") || browseId == YouTubeMusicApi.HistoryBrowseId
        || !browseId.StartsWith("FE") && @params is null;

    /// <summary>Whether a "More" button can do something; otherwise it is hidden.</summary>
    public static bool CanOpen(MoreLink more) => more.IsPlay || more.BrowseId is { } id && CanOpenPage(id, more.Params);

    /// <summary>
    /// "Play all" starts the list through next; "More", "Show all" and "History" open a tile grid,
    /// the song list or the artist page.
    /// </summary>
    /// <param name="title">Heading of the shelf, for the new page.</param>
    public void OpenMore(MoreLink more, string? title = null)
    {
        if (!CanOpen(more)) return;
        if (more.PlayEndpoint is { } play)
            _ = _playback.PlayMixAsync(play);
        else if (more.BrowseId is { } id)
        {
            if (id.StartsWith("UC"))
                OpenArtist(id, title);
            else if (IsGridPage(id))
                ContentFrame.Navigate(typeof(ShelfGridPage), new ShelfGridArgs(id, more.Params, title),
                    new SuppressNavigationTransitionInfo());
            else if (id == YouTubeMusicApi.HistoryBrowseId)
                Navigate(typeof(HistoryPage), null);
            else
                OpenTrackList(new TrackListArgs(id, title, null, more.Params));
        }
    }

    /// <summary>
    /// Shows a search result (without params "All", otherwise a filter list or the original query of a correction).
    /// <paramref name="replace"/>: replaces a search that is being shown in the history (change of filter).
    /// </summary>
    public void OpenSearch(SearchArgs args, bool replace = false)
    {
        var fromSearch = ContentFrame.Content is SearchPage;
        if (!Navigate(typeof(SearchPage), args)) return;
        var back = ContentFrame.BackStack;
        if (replace && fromSearch && back.Count > 0 && back[^1].SourcePageType == typeof(SearchPage))
        {
            back.RemoveAt(back.Count - 1);
            UpdateBackButton();
        }
    }

    /// <summary>
    /// Saves an album or a playlist to the library or removes it; for playlists the side bar then loads
    /// again. false if it did not work (the error is shown).
    /// </summary>
    public async Task<bool> SetSavedAsync(string playlistId, bool save)
    {
        try
        {
            await _api.SetSavedAsync(playlistId, save);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not save {playlistId}", ex);
            ShowError(Loc.Get("Error.LibraryFailed", Ui.ErrorText(ex)));
            return false;
        }
        ShowInfo(Loc.Get(save ? "Info.SavedToLibrary" : "Info.RemovedFromLibrary"));
        if (!playlistId.StartsWith("OLAK")) _ = VM.LoadPlaylistsAsync(); // albums are not in the side bar
        return true;
    }

    // ---------- Eigene Playlists (3B) ----------

    /// <summary>
    /// "New playlist": asks for title, description and visibility, creates it (optionally with songs) and
    /// puts it at the top of the side bar. null if cancelled or on an error (the error is shown).
    /// </summary>
    public async Task<CreatedPlaylist?> CreatePlaylistAsync(IReadOnlyList<string>? videoIds = null, string? title = null)
    {
        var details = await PlaylistDialogs.AskDetailsAsync(XamlRoot, Loc.Get("NewPlaylist.Text"), Loc.Get("Dialog.Create"),
            title is null ? null : new PlaylistDetails(title, "", PlaylistPrivacy.Private));
        if (details is null) return null;
        try
        {
            var created = await _api.CreatePlaylistAsync(details.Title, details.Description, details.Privacy, videoIds);
            // The library often only knows it after a few seconds; the tile from the response will do
            var item = created.Item ?? new LibraryItem(LibraryItemKind.Playlist, details.Title, null,
                "VL" + created.PlaylistId, []);
            VM.Playlists.Insert(0, item);
            if (created.IncompleteMessage is { } incomplete)
                ShowError(Loc.Get("Error.PlaylistIncomplete", details.Title, incomplete).TrimEnd());
            else
                ShowInfo(videoIds is { Count: > 1 } ? Loc.Get("Info.PlaylistCreatedWithSongs", details.Title, videoIds.Count)
                    : Loc.Get("Info.PlaylistCreated", details.Title));
            return created;
        }
        catch (Exception ex)
        {
            Log.Error("Could not create playlist", ex);
            ShowError(Loc.Get("Error.PlaylistCreateFailed", Ui.ErrorText(ex)));
            return null;
        }
    }

    /// <summary>
    /// "Add to playlist" (3B.2): dialog with the user's own playlists. "Liked music" is a like; if a
    /// song is already in the playlist, the app asks back like the web ("Add anyway").
    /// </summary>
    public async Task AddToPlaylistAsync(IReadOnlyList<Track> tracks)
    {
        var ids = tracks.Where(t => t.IsAvailable).Select(t => t.VideoId).ToList();
        if (ids.Count == 0 || XamlRoot is null || PlaylistDialogs.IsOpen) return;
        IReadOnlyList<PlaylistTarget> targets;
        try { targets = await _api.GetPlaylistTargetsAsync(ids[0]); }
        catch (Exception ex)
        {
            Log.Error("Could not load playlists for the dialog", ex);
            ShowError(Loc.Get("Error.PlaylistsFailed", Ui.ErrorText(ex)));
            return;
        }
        // The web has no way to like several songs at once
        if (ids.Count > 1) targets = targets.Where(t => !t.IsLikedMusic).ToList();

        switch (await PlaylistDialogs.PickPlaylistAsync(XamlRoot, targets))
        {
            case { CreateNew: true }:
                await CreatePlaylistAsync(ids);
                break;
            case { Target: { IsLikedMusic: true } liked }:
                if (await _likes.SetAsync(ids[0], LikeStatus.Like)) ShowInfo(Loc.Get("Info.AddedTo", liked.Title));
                break;
            case { Target: { } target }:
                await AddToPlaylistAsync(target, ids);
                break;
        }
    }

    private async Task AddToPlaylistAsync(PlaylistTarget target, IReadOnlyList<string> ids)
    {
        try
        {
            var result = await _api.AddToPlaylistAsync(target.PlaylistId, ids);
            if (result.Status == PlaylistEditStatus.Duplicate)
            {
                if (!await PlaylistDialogs.ConfirmDuplicateAsync(XamlRoot, result.Message, target.Title)) return;
                // Blocks before the rejected one are in already; send only the rest, otherwise they would be in twice
                var rest = result.NotAdded ?? ids;
                if (rest.Count < ids.Count) PlaylistChanged?.Invoke(this, target.PlaylistId);
                result = await _api.AddToPlaylistAsync(target.PlaylistId, rest, allowDuplicates: true);
            }
            if (!result.Succeeded)
            {
                ShowError(result.Message ?? Loc.Get("Error.AddFailedShort"));
                return;
            }
            ShowInfo(ids.Count == 1 ? Loc.Get("Info.AddedTo", target.Title) : Loc.Get("Info.AddedSongsTo", ids.Count, target.Title));
            PlaylistChanged?.Invoke(this, target.PlaylistId);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not add to {target.PlaylistId}", ex);
            ShowError(Loc.Get("Error.AddFailed", Ui.ErrorText(ex)));
        }
    }

    /// <summary>
    /// "Edit" (3B.4): dialog with the current details, sends only what has changed and renames the
    /// entry in the side bar. null if cancelled, without a change or on an error (the error is shown).
    /// </summary>
    public async Task<EditedPlaylist?> EditPlaylistAsync(PlaylistEditInfo edit)
    {
        var before = new PlaylistDetails(edit.Title, edit.Description ?? "", edit.Privacy);
        if (await PlaylistDialogs.AskDetailsAsync(XamlRoot, Loc.Get("EditPlaylistTip.AutomationProperties.Name"), Loc.Get("Save"), before) is not { } after
            || after == before) return null;
        try
        {
            var result = await _api.EditPlaylistDetailsAsync(edit.PlaylistId,
                after.Title != before.Title ? after.Title : null,
                after.Description != before.Description ? after.Description : null,
                after.Privacy != before.Privacy ? after.Privacy : null);
            if (!result.Succeeded)
            {
                ShowError(result.Message ?? Loc.Get("Error.PlaylistEditFailedShort"));
                return null;
            }
            // The new header comes with the response; loading again would still show the old details for a moment
            var changed = edit with { Title = after.Title, Description = after.Description, Privacy = after.Privacy };
            RenameInSidebar("VL" + edit.PlaylistId, after.Title);
            ShowInfo(Loc.Get("Info.PlaylistSaved"));
            return new EditedPlaylist(changed, result.Header);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not edit {edit.PlaylistId}", ex);
            ShowError(Loc.Get("Error.PlaylistEditFailed", Ui.ErrorText(ex)));
            return null;
        }
    }

    /// <summary>"Delete" (3B.4), asks first; takes the playlist out of the side bar and leaves its page.</summary>
    public async Task<bool> DeletePlaylistAsync(PlaylistEditInfo edit)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.Get("Dialog.DeletePlaylistTitle"),
            Content = new TextBlock
            {
                Text = Loc.Get("Dialog.DeletePlaylistBody", edit.Title),
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = Loc.Get("Dialog.Delete"),
            CloseButtonText = Loc.Get("Dialog.Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await PlaylistDialogs.ShowAsync(dialog) != ContentDialogResult.Primary) return false;
        try
        {
            await _api.DeletePlaylistAsync(edit.PlaylistId);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not delete {edit.PlaylistId}", ex);
            ShowError(Loc.Get("Error.PlaylistDeleteFailed", Ui.ErrorText(ex)));
            return false;
        }
        var browseId = "VL" + edit.PlaylistId;
        if (VM.Playlists.FirstOrDefault(p => p.BrowseId == browseId) is { } entry) VM.Playlists.Remove(entry);
        if (CurrentParameter is TrackListArgs { } open && open.BrowseId == browseId)
        {
            if (ContentFrame.CanGoBack) ContentFrame.GoBack();
            else Navigate(typeof(HomePage), null);
        }
        ShowInfo(Loc.Get("Info.PlaylistDeleted", edit.Title));
        return true;
    }

    private void RenameInSidebar(string browseId, string title)
    {
        for (var i = 0; i < VM.Playlists.Count; i++)
            if (VM.Playlists[i].BrowseId == browseId) VM.Playlists[i] = VM.Playlists[i] with { Title = title };
    }

    /// <summary>One of the user's own playlists has changed (playlist ID); an open page for it loads again.</summary>
    public event EventHandler<string>? PlaylistChanged;

    /// <summary>"New playlist" from the side bar or library: create it and open it right away.</summary>
    public async Task NewPlaylistAsync()
    {
        if (await CreatePlaylistAsync() is not { } created) return;
        if (VM.Playlists.FirstOrDefault(p => p.BrowseId == "VL" + created.PlaylistId) is { } item)
            Navigate(typeof(TrackListPage), new TrackListArgs(item.BrowseId, item.Title, item.Thumbnails));
    }

    /// <summary>"Start mix" for a shelf item: song, album, playlist or artist (menus follow in 2G).</summary>
    public void StartMix(ShelfItem item)
    {
        switch (item)
        {
            case SongItem { Track: { IsAvailable: true } track }:
                _playback.PlayWithMix(track);
                break;
            case TileItem { Item: var tile } t:
                _ = StartMixAsync(tile.BrowseId, t.PlayPlaylistId);
                break;
        }
    }

    /// <summary>"Start mix" for a page (album MPRE…, playlist VL…, artist UC…/MPLA…).</summary>
    public async Task StartMixAsync(string browseId, string? playPlaylistId = null)
    {
        try
        {
            if (await _api.GetMixAsync(browseId, playPlaylistId) is { } mix) await _playback.PlayMixAsync(mix);
            else ShowError(Loc.Get("Error.NoMix"));
        }
        catch (Exception ex)
        {
            Log.Error($"Could not find mix for {browseId}", ex);
            ShowError(Loc.Get("Error.MixStartFailed", Ui.ErrorText(ex)));
        }
    }

    public void OpenSettings()
    {
        CloseNowPlaying();
        Navigate(typeof(SettingsPage), null);
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    /// <summary>
    /// Opens a place of the side bar by its tag. Besides home, explore and library there are the former library
    /// entries (liked, songs, history and the library sections), reached from chips, links and the start setting.
    /// </summary>
    public void Show(string tag)
    {
        _toPlace = true;
        try { Open(tag); }
        finally { _toPlace = false; }
    }

    private void Open(string tag)
    {
        switch (tag)
        {
            case "home": Navigate(typeof(HomePage), null); break;
            case "explore": Navigate(typeof(ShelfGridPage), new ShelfGridArgs(ExploreBrowseId, null, Loc.Get("Explore.Content"))); break;
            case "library" or "playlists": Navigate(typeof(LibraryPage), LibrarySection.Playlists); break;
            case "albums": Navigate(typeof(LibraryPage), LibrarySection.Albums); break;
            case "artists": Navigate(typeof(LibraryPage), LibrarySection.Artists); break;
            case "subscriptions": Navigate(typeof(LibraryPage), LibrarySection.Subscriptions); break;
            case "history": Navigate(typeof(HistoryPage), null); break;
            case "songs": Navigate(typeof(TrackListPage), new TrackListArgs(YouTubeMusicApi.LibraryTitlesBrowseId, Loc.Get("SongsNav.Content"))); break;
            case "liked": Navigate(typeof(TrackListPage), new TrackListArgs(YouTubeMusicApi.LikedMusicBrowseId, Loc.Get("LikedSongs.Content"))); break;
        }
    }

    private bool Navigate(Type page, object? parameter)
    {
        if (ContentFrame.Content?.GetType() == page && Equals(CurrentParameter, parameter)) return false;
        return ContentFrame.Navigate(page, parameter, new SuppressNavigationTransitionInfo());
    }

    private object? CurrentParameter { get; set; }

    private void ContentFrame_Navigated(object sender, NavigationEventArgs e)
    {
        CurrentParameter = e.Parameter;
        PlacePage();
        if (e.Content is not TrackListPage) WindowWash.Current?.Clear();
        if (e.Content is UIElement page) ShowPage(page, e.NavigationMode);
        CloseNowPlaying(); // names and tiles in the view open their page below it
        // The search field shows the query of the shown search (also after "Back"), on other pages it is empty
        SearchBox.Text = e.Parameter is SearchArgs search ? search.Query : "";
        UpdateBackButton();
        MarkSidebar();
        if (_coverPage is not null) _coverPage.PropertyChanged -= OnPageCoverChanged;
        _coverPage = e.Content switch { TrackListPage list => list.VM, ArtistPage artist => artist.VM, _ => null };
        if (_coverPage is not null) _coverPage.PropertyChanged += OnPageCoverChanged;
        FollowCover();
    }

    private bool _toPlace; // on the way to a place of the side bar

    /// <summary>
    /// A soft fade instead of the Fluent slide (6E.1). Designs with <c>YtmPageShift</c> also show the way: what leads on comes from
    /// the right, what was there before from the left. The places of the side bar stand beside each other and only fade.
    /// </summary>
    private void ShowPage(UIElement page, NavigationMode mode)
    {
        var shift = Designs.Get<double>("YtmPageShift");
        Fade.In(page);
        Motion.Arrive(page, x: mode == NavigationMode.Back ? -shift : _toPlace ? 0 : shift);
    }

    /// <summary>
    /// Marks the side bar entry of the shown page, also after "Back": the library covers its sections, the songs,
    /// liked music and history; a playlist page marks its playlist.
    /// </summary>
    private void MarkSidebar()
    {
        var page = ContentFrame.Content?.GetType();
        var playlist = CurrentParameter is TrackListArgs open ? VM.Playlists.FirstOrDefault(p => p.BrowseId == open.BrowseId) : null;
        var tag = playlist is not null ? null
            : page == typeof(HomePage) ? "home"
            : page == typeof(LibraryPage) || page == typeof(HistoryPage) ? "library"
            : CurrentParameter switch
            {
                ShelfGridArgs { BrowseId: ExploreBrowseId } => "explore",
                TrackListArgs { BrowseId: YouTubeMusicApi.LikedMusicBrowseId or YouTubeMusicApi.LibraryTitlesBrowseId } => "library",
                _ => null,
            };
        foreach (var button in NavButtons)
        {
            var selected = tag is not null && tag.Equals(button.Tag);
            button.Background = Ui.AppBrush(selected ? "YtmContainerBrush" : "TransparentBrush");
            button.Foreground = Ui.AppBrush(selected ? "YtmOnContainerBrush" : "YtmTextBrush");
            button.IsOn = selected;
        }
        // The clock to the history belongs to the library pages, as on the web
        var history = page == typeof(LibraryPage) || CurrentParameter is TrackListArgs { BrowseId: YouTubeMusicApi.LibraryTitlesBrowseId }
            ? Visibility.Visible : Visibility.Collapsed;
        if (HistoryButton.Visibility != history)
        {
            HistoryButton.Visibility = history;
            UpdateTitleBar(); // the clickable areas moved
        }
        PlaylistList.SelectedItem = playlist;
    }

    private void PlaylistsRetry_Click(object sender, RoutedEventArgs e) => _ = VM.LoadPlaylistsAsync();

    // A reloaded or changed list loses the mark
    private void OnPlaylistsChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        DispatcherQueue.TryEnqueue(MarkSidebar);
}
