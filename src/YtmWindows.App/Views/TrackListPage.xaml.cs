using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.Foundation;
using Windows.System;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;

namespace YtmWindows.App.Views;

public sealed partial class TrackListPage : Page, IReflows
{
    private TrackListArgs? _args;
    public TrackListViewModel VM { get; } = App.Services.GetRequiredService<TrackListViewModel>();

    public TrackListPage()
    {
        InitializeComponent();
        RowKeys.PlayOnEnter(List, VM.PlayFrom);
        if (Designs.Get<bool>("YtmCoverWash")) FindName(nameof(Wash));
        DescriptionMore.Content = Loc.Get("More.Content");
        if (_band)
        {
            HeadButtons.Children.Remove(HeadPlayButton);
            HeadButtons.Children.Insert(0, HeadPlayButton);
            // Into the corner, where it takes no room
            HeadText.Children.Remove(MoreRing);
            HeadPanel.Children.Add(MoreRing);
            Grid.SetColumn(MoreRing, 1);
            MoreRing.HorizontalAlignment = HorizontalAlignment.Right;
            MoreRing.VerticalAlignment = VerticalAlignment.Top;
        }
        Place(wide: false);
        _titleSize = HeadTitle.FontSize;
        _titleLine = HeadTitle.LineHeight;
        Reflow.Follow(Root, this);
    }

    // ---------- Head as a band over the full width (YtmHeadBand) ----------

    private const double BandRowMargin = 14;
    private readonly bool _band = Designs.Get<bool>("YtmHeadBand");
    private readonly bool _bandToEdge = Designs.Get<bool>("YtmBandToEdge");
    private readonly double _bandCover = Designs.Get<double>("YtmBandCover");

    // Below this width (small window with the queue open) cover, title and buttons of the band get smaller
    private const double SmallBandBelow = 660;

    private double _small, _smallFrom; // 1 in a small band, in between while the page changes its width
    private readonly double _titleSize, _titleLine;

    /// <param name="widthTo">Its width once the page stands still again.</param>
    private void FitHead(double width, double widthTo)
    {
        double smallTo = widthTo < SmallBandBelow ? 1 : 0;
        _small = Reflow.IsOn ? Math.Clamp(Reflow.Mix(_smallFrom, smallTo), 0, 1) : smallTo;
        SizeCover(_small);
        if (Reflow.IsOn && _headTo > 0) HeadPanel.Height = Math.Max(0, Reflow.Mix(_headFrom, _headTo));
        if (!_textFades) FitText(TextWidth(width, _small), _small);
        else
        {
            // Half the way it keeps its old lines, then it has the new ones
            var room = TextWidth(widthTo, smallTo);
            if (Reflow.Way >= 0.5) FitText(room, smallTo);
            HeadText.Width = Reflow.Way >= 0.5 ? room : _textFrom;
            // With text that is higher than the band, that would be laid out higher too and lose its round corners
            HeadText.MaxHeight = Math.Max(0, HeadPanel.Height - HeadPanel.Padding.Top - HeadPanel.Padding.Bottom);
            HeadText.Opacity = Math.Min(1, Math.Abs(1 - 2 * Reflow.Way));
        }
    }

    private double CoverSize(double small) => Math.Round(_bandCover * (1 - 0.3 * small));

    private void SizeCover(double small)
    {
        CoverBox.Width = CoverBox.Height = CoverSize(small);
        HeadPanel.MinHeight = CoverBox.Height + HeadPanel.Padding.Top + HeadPanel.Padding.Bottom;
    }

    private double TextWidth(double width, double small) =>
        Math.Max(0, width - HeadPanel.Padding.Left - HeadPanel.Padding.Right - CoverSize(small) - HeadPanel.ColumnSpacing);

    /// <summary>Title and buttons of the band.</summary>
    private void FitText(double room, double small)
    {
        if (!_bandToEdge)
        {
            // Round buttons, only the one of play names itself
            foreach (var button in HeadButtons.Children.OfType<Button>().Where(b => b != HeadPlayButton))
                if (button.Content is StackPanel { Children: [_, TextBlock name] }) name.Visibility = Visibility.Collapsed;
            return;
        }
        if (small > 0)
        {
            HeadTitle.FontSize = _titleSize + (32 - _titleSize) * small;
            HeadTitle.LineHeight = _titleLine + (36 - _titleLine) * small;
        }
        else
        {
            HeadTitle.ClearValue(TextBlock.FontSizeProperty);
            HeadTitle.ClearValue(TextBlock.LineHeightProperty);
        }
        FitHeadButtons(room);
    }

    // While the page changes its width the band gets higher or lower bit by bit, and if its text breaks into other lines or its
    // buttons lose their names, the text fades over
    private double _headFrom, _headTo, _textFrom;
    private bool _textFades;

    private void BeginHead()
    {
        (_headFrom, _textFrom, _smallFrom) = (HeadPanel.ActualHeight, HeadText.ActualWidth, _small);
        var before = TextForm();
        // How it is going to look
        var width = HeadWidth(Reflow.To, PageLayout.SideMargin(Reflow.To));
        double small = width < SmallBandBelow ? 1 : 0;
        SizeCover(small);
        HeadPanel.Height = HeadText.Width = double.NaN;
        HeadText.ClearValue(MaxHeightProperty);
        var margin = HeadPanel.Margin;
        FitText(TextWidth(width, small), small);
        HeadPanel.Measure(new Windows.Foundation.Size(width + margin.Left + margin.Right, double.PositiveInfinity));
        _headTo = HeadPanel.DesiredSize.Height - margin.Top - margin.Bottom;
        var faded = _textFades;
        _textFades = before != TextForm();
        if (_textFades)
        {
            Fade.Halt(HeadText);
            HeadText.HorizontalAlignment = HorizontalAlignment.Left;
            FitText(_textFrom, _smallFrom); // as before
        }
        else if (faded) RestText();
        HeadPanel.InvalidateMeasure();
    }

    private void RestText()
    {
        _textFades = false;
        HeadText.Width = double.NaN;
        HeadText.ClearValue(HorizontalAlignmentProperty);
        HeadText.ClearValue(MaxHeightProperty);
        Fade.To(HeadText, 1);
    }

    private double HeadWidth(double page, double margin) => _bandToEdge ? page : page - 2 * (margin + PageLayout.ItemInset);

    /// <summary>The lines of the title and which buttons show their names.</summary>
    private (double Lines, int Names) TextForm() => (
        Math.Round(HeadTitle.DesiredSize.Height / (HeadTitle.LineHeight > 0 ? HeadTitle.LineHeight : HeadTitle.FontSize * 1.33)),
        HeadButtons.Children.OfType<Button>().Count(b => b.Content is StackPanel { Children: [_, TextBlock { Visibility: Visibility.Visible }] }));

    /// <summary>
    /// Every button has to stay in sight. Without room first the names go, except the one of play, then that one too, and at
    /// last the buttons get narrower. All of them have tooltips.
    /// </summary>
    private void FitHeadButtons(double room)
    {
        var buttons = HeadButtons.Children.OfType<Button>().ToList();
        foreach (var button in buttons) button.ClearValue(Control.PaddingProperty);
        Name(buttons, true);
        if (Fits()) return;
        Name(buttons.Where(b => b != HeadPlayButton), false);
        if (Fits()) return;
        Name(buttons, false);
        if (Fits()) return;
        foreach (var button in buttons) button.Padding = new Thickness(button == HeadPlayButton ? 24 : 13, 0, button == HeadPlayButton ? 24 : 13, 0);

        bool Fits()
        {
            HeadButtons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return HeadButtons.DesiredSize.Width <= room;
        }

        static void Name(IEnumerable<Button> of, bool show)
        {
            foreach (var button in of)
                if (button.Content is StackPanel { Children: [_, TextBlock name] }) name.Visibility = Ui.Visible(show);
        }
    }

    // ---------- Layout (6D.3): two columns from this content width, one column below ----------

    private const double TwoColumnsFrom = 1000;
    private const double BlockMaxWidth = 1310, ColumnGap = 24;
    private bool? _wide;
    private bool _library; // the library's saved songs: chips on top, no cover head

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) => Arrange(e.NewSize.Width);

    private bool IsWide(double width) => !_library && !_band && width >= TwoColumnsFrom;

    // ---------- While the page changes its width ----------

    private bool _leaves;

    private IEnumerable<UIElement> Layers => Root.Children.Where(part => part != Wash);

    /// <summary>
    /// Between one column and two there is nothing halfway: the old layout fades away, and the new one takes its place.
    /// </summary>
    void IReflows.Begin(double grows)
    {
        if (_library || VM.IsLoading) return;
        if (_band)
        {
            BeginHead();
            return;
        }
        var changes = _wide != IsWide(Reflow.To);
        if (changes == _leaves) return;
        _leaves = changes;
        if (!changes) FadeContent(1, 150); // turned round before the new layout was there
        else FadeContent(0, 70, () => { if (_leaves) TakePlace(); });
    }

    void IReflows.Step() => Arrange(Reflow.Width);

    void IReflows.End()
    {
        if (_leaves)
        {
            TakePlace();
            return;
        }
        _headTo = 0;
        HeadPanel.Height = double.NaN;
        if (_textFades) RestText();
        Arrange(Reflow.To);
    }

    private void TakePlace()
    {
        _leaves = false;
        Arrange(Reflow.IsOn ? Reflow.Width : Reflow.To);
        FadeContent(1, 150);
    }

    private void FadeContent(double opacity, double milliseconds, Action? done = null)
    {
        foreach (var part in Layers)
        {
            Fade.To(part, opacity, TimeSpan.FromMilliseconds(milliseconds), done: done);
            done = null; // once is enough
        }
    }

    private static double BlockWidth(double width) => Math.Min(BlockMaxWidth, width * 0.8);

    /// <summary>
    /// Wide: a centred block like the web (80 % of the page, at most 1310), the head on the left (312–365 wide) and
    /// the list on its right. Narrow: the head above the list, both with the usual page margins.
    /// </summary>
    private void Arrange(double width)
    {
        if (_leaves) return;
        var widthTo = Reflow.IsOn ? Reflow.To : width;
        if (_library)
        {
            var side = PageLayout.MarginNow(width);
            List.Padding = new Thickness(side, 0, side, 24);
            return;
        }
        if (_band)
        {
            Place(wide: false);
            if (!_bandToEdge)
            {
                var margin = PageLayout.MarginNow(width) + PageLayout.ItemInset;
                HeadPanel.Margin = default;
                List.Padding = new Thickness(margin, 0, margin, 24);
                FitHead(width - 2 * margin, HeadWidth(widthTo, PageLayout.SideMargin(widthTo)));
                return;
            }
            HeadPanel.Margin = new Thickness(-BandRowMargin, 0, -BandRowMargin, BandRowMargin);
            List.Padding = new Thickness(BandRowMargin, 0, BandRowMargin, BandRowMargin);
            FitHead(width, widthTo);
            return;
        }
        var wide = IsWide(widthTo);
        Place(wide);
        if (wide)
        {
            var block = BlockWidth(width);
            var left = (width - block) / 2;
            var side = Math.Clamp(312 + (block - 882) * 0.124, 290, 365);
            SideHost.Margin = new Thickness(left, 0, 0, 0);
            SideHost.Width = side;
            CoverBox.Width = CoverBox.Height = Math.Min(264, side - 48);
            List.Padding = new Thickness(left + side + ColumnGap, 24, width - left - block, 24);
        }
        else
        {
            var margin = PageLayout.MarginNow(width);
            CoverBox.Width = CoverBox.Height = Math.Min(264, Math.Max(160, width - 2 * margin - 48));
            List.Padding = new Thickness(margin, 0, margin, 24);
        }
    }

    // The same head panel moves between the left column and the top of the list
    private void Place(bool wide)
    {
        if (_wide == wide) return;
        _wide = wide;
        // Detach from both hosts first
        SideHeadHost.Child = null;
        ListHeaderHost.Child = null;
        if (wide) SideHeadHost.Child = HeadPanel;
        else ListHeaderHost.Child = HeadPanel;
        SideHost.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        HeadPanel.MaxWidth = wide || _band ? double.PositiveInfinity : 560;
        HeadPanel.Margin = new Thickness(0, 0, 0, wide ? 0 : 16);
    }

    // ---------- Head ----------

    private void Description_TrimmedChanged(TextBlock sender, IsTextTrimmedChangedEventArgs args) =>
        DescriptionMore.Visibility = sender.IsTextTrimmed ? Visibility.Visible : Visibility.Collapsed;

    private async void DescriptionMore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = VM.Title,
            CloseButtonText = Loc.Get("Dialog.Close"),
            Content = new ScrollViewer
            {
                MaxHeight = 420,
                Padding = Designs.Get<Thickness>("YtmDialogScrollPadding"),
                Margin = Designs.Get<Thickness>("YtmDialogScrollMargin"),
                Content = new TextBlock { Text = VM.Description, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
            },
        };
        await PlaylistDialogs.ShowAsync(dialog);
    }

    /// <summary>
    /// ⋮ next to play: share, the artist, edit and delete for own playlists, sorting. These were separate buttons
    /// before 6D.4; none of them may get lost.
    /// </summary>
    private void HeadMore_Click(object sender, RoutedEventArgs e)
    {
        if (_args is not { } args) return;
        var menu = new MenuFlyout();
        void Add(string text, string glyph, Action action)
        {
            var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        if (args.BrowseId is not (YouTubeMusicApi.HistoryBrowseId or YouTubeMusicApi.LibraryTitlesBrowseId))
            menu.Items.Add(ContextMenus.Share(MusicLinks.ForPage(args.BrowseId)));
        // Library artist (MPLA…): from the saved songs to the artist page; albums: to their artist
        if (args.BrowseId.StartsWith("MPLA"))
            Add(Loc.Get("ArtistPage.AutomationProperties.Name"), "\uE77B", () => ShellPage.Current?.OpenArtist(args.BrowseId[4..], VM.Title));
        else if (args.BrowseId.StartsWith("MPRE") && VM.AuthorArtists.FirstOrDefault(a => a.BrowseId is not null) is { } artist)
            Add(Loc.Get("Menu.ShowArtist"), "\uE77B", () => ShellPage.Current?.OpenName(artist.BrowseId!, artist.Name));
        if (VM.IsOwn)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            Add(Loc.Get("EditPlaylistTip.AutomationProperties.Name"), "\uE70F", () => Edit_Click(sender, e));
            Add(Loc.Get("DeletePlaylist.AutomationProperties.Name"), "\uE74D", () => Delete_Click(sender, e));
        }
        if (SortMenu.SubItem(VM.Sorts, sort => _ = VM.LoadAsync(args, sort)) is { } sorts)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(sorts);
        }
        if (menu.Items.Count > 0) ContextMenus.ShowAtButton(menu, sender);
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        VM.Attach();
        if (ShellPage.Current is { } shell) shell.PlaylistChanged += OnPlaylistChanged;
        VM.EditFailed += OnEditFailed;
        VM.PropertyChanged += OnSortsChanged;
        if (e.Parameter is TrackListArgs args)
        {
            _args = args;
            SetLibraryMode(args.BrowseId == YouTubeMusicApi.LibraryTitlesBrowseId);
            // Zum Verlauf und zu allen gespeicherten Titeln gibt es keinen Mix
            MixButton.Visibility = args.BrowseId is YouTubeMusicApi.HistoryBrowseId or YouTubeMusicApi.LibraryTitlesBrowseId
                ? Visibility.Collapsed : Visibility.Visible;
            _ = VM.LoadAsync(args);
        }
    }

    private void SetLibraryMode(bool library)
    {
        _library = library;
        if (library) Controls.WindowWash.Current?.Clear();
        LibraryHead.Visibility = library ? Visibility.Visible : Visibility.Collapsed;
        HeadPanel.Visibility = library ? Visibility.Collapsed : Visibility.Visible;
        if (library) Place(wide: false);
        else _wide = null; // place again for the width
        if (Root.ActualWidth > 0) Arrange(Root.ActualWidth);
    }

    private void OnSortsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // One button more or less; the binding shows it only after this event
        if (_band && e.PropertyName == nameof(VM.CanSave)) DispatcherQueue.TryEnqueue(() => Arrange(Root.ActualWidth));
        if (e.PropertyName == nameof(VM.Sorts) && _args is { } args)
            SortMenu.Fill(LibrarySort, VM.Sorts, sort => _ = VM.LoadAsync(args, sort));
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        VM.Detach();
        if (ShellPage.Current is { } shell) shell.PlaylistChanged -= OnPlaylistChanged;
        VM.EditFailed -= OnEditFailed;
        VM.PropertyChanged -= OnSortsChanged;
    }

    private void OnEditFailed(object? sender, string message) => ShellPage.Current?.ShowError(message);

    // Titel wurden über den Dialog hinzugefügt: die gezeigte Playlist neu laden
    private void OnPlaylistChanged(object? sender, string playlistId)
    {
        if (_args is not null && _args.BrowseId == "VL" + playlistId) _ = VM.LoadAsync(_args);
    }

    private void List_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is TrackItemViewModel item) VM.PlayFrom(item);
    }

    private int _dragFrom = -1;

    private void List_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        if (!VM.CanReorder || e.Items is not [TrackItemViewModel row]) { e.Cancel = true; return; }
        _dragFrom = VM.Tracks.IndexOf(row);
    }

    // Die ListView hat die Zeile schon verschoben; YouTube zieht nach
    private void List_DragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        if (args.Items is [TrackItemViewModel row] && _dragFrom >= 0) _ = VM.MoveAsync(row, _dragFrom);
        _dragFrom = -1;
    }

    // One click on ▶ (cover or number) plays; the rest of the row needs a double click. The playing row is left alone,
    // so a second click does not start the song again.
    private void Cover_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TrackItemViewModel { IsPlaying: false } item) VM.PlayFrom(item);
    }

    private void List_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    private void List_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Entf entfernt in eigenen Playlists den markierten Titel (wie im Warteschlangen-Panel)
        if (e.Key != VirtualKey.Delete || List.SelectedItem is not TrackItemViewModel { RemoveFromPlaylist: { } remove }) return;
        remove();
        e.Handled = true;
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

    // Doppelklick auf einen Knopf der Zeile soll den Titel nicht abspielen
    private void Like_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e) => e.Handled = true;

    private void Mix_Click(object sender, RoutedEventArgs e)
    {
        if (_args is not null) _ = ShellPage.Current?.StartMixAsync(_args.BrowseId);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Save is not { } save || ShellPage.Current is not { } shell) return;
        var saved = !VM.IsSaved;
        VM.IsSaved = saved;
        if (!await shell.SetSavedAsync(save.PlaylistId, saved) && VM.Save == save) VM.IsSaved = !saved;
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Edit is not { } edit || ShellPage.Current is not { } shell) return;
        if (await shell.EditPlaylistAsync(edit) is not { } changed || VM.Edit != edit) return;
        VM.ApplyEdit(changed);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Edit is { } edit && ShellPage.Current is { } shell) await shell.DeletePlaylistAsync(edit);
    }

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_args is not null) _ = VM.LoadAsync(_args);
    }
}
