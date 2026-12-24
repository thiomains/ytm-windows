using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.App.Views;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Controls;

/// <summary>
/// Ein Regal wie auf music.youtube.com: Titelzeile mit „Alle anzeigen“ und darunter die Einträge
/// im vorgegebenen Layout (Karussell mit Pfeilen, Kurzwahl, Song-Raster, Liste, Kachelraster).
/// </summary>
public sealed partial class ShelfView : UserControl
{
    public static readonly DependencyProperty ShelfProperty = DependencyProperty.Register(
        nameof(Shelf), typeof(Shelf), typeof(ShelfView), new PropertyMetadata(null, (d, _) => ((ShelfView)d).Apply()));

    private ScrollViewer? _rowScroller;
    private INotifyCollectionChanged? _observedItems;

    public ShelfView()
    {
        InitializeComponent();
        Reflow.Follow(this, new Rests(this));
    }

    public Shelf? Shelf
    {
        get => (Shelf?)GetValue(ShelfProperty);
        set => SetValue(ShelfProperty, value);
    }

    public ObservableCollection<ShelfItemViewModel> Items { get; private set; } = [];

    /// <summary>Klick auf einen Eintrag (oder auf einen verlinkten Regaltitel). Ohne Abonnenten
    /// übernimmt <see cref="ShellPage.Open"/>.</summary>
    public event EventHandler<ShelfItem>? ItemInvoked;

    /// <summary>Klick auf „Alle anzeigen“ bzw. „Alle abspielen“. Ohne Abonnenten übernimmt
    /// <see cref="ShellPage.OpenMore"/>.</summary>
    public event EventHandler<MoreLink>? MoreInvoked;

    /// <summary>The pointer came onto an entry (its cover or row, where the play button shows).</summary>
    public event EventHandler<ShelfItemViewModel>? ItemHovered;

    private void Apply()
    {
        var shelf = Shelf;
        Items = new ObservableCollection<ShelfItemViewModel>(shelf?.Items.Select(Wrap) ?? []);
        // Nachgeladene Einträge (z. B. Suchfilter-Liste) anhängen, ohne die Liste neu aufzubauen
        if (_observedItems is not null) _observedItems.CollectionChanged -= OnShelfItemsChanged;
        _observedItems = shelf?.Items as INotifyCollectionChanged;
        if (_observedItems is not null) _observedItems.CollectionChanged += OnShelfItemsChanged;

        var title = shelf?.Title ?? "";
        // Titel, die auf Seiten zeigen, die es in der App (noch) nicht gibt, bleiben reiner Text
        var linked = shelf?.TitleBrowseId is { } titleId
            && (MoreFor(shelf) is { } titleMore ? ShellPage.CanOpen(titleMore) : ShellPage.CanOpenPage(titleId));
        TitleText.Text = title;
        TitleLinkText.Text = title;
        if (Designs.Get<bool>("YtmPageHeadings"))
            TitleLinkText.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = " \u203A", Foreground = Ui.AppBrush("YtmTextTertiaryBrush") });
        TitleText.Visibility = Ui.Visible(!linked && title.Length > 0);
        TitleLink.Visibility = Ui.Visible(linked && title.Length > 0);
        StraplineText.Text = shelf?.Strapline ?? "";
        StraplineText.Visibility = Ui.VisibleIf(shelf?.Strapline);
        MoreText.Text = shelf?.More?.Text ?? "";
        AutomationProperties.SetName(MoreButton, MoreText.Text);
        foreach (var named in new FrameworkElement[] { TitleLink, RowView, ListView, WrapView }) AutomationProperties.SetName(named, title);
        // With an arrow the title already says that there is more
        var titleIsMore = Designs.Get<bool>("YtmPageHeadings") && linked && shelf is not null && MoreFor(shelf) is not null;
        MoreButton.Visibility = Ui.Visible(!titleIsMore && shelf?.More is { } more && ShellPage.CanOpen(more));

        var layout = shelf?.Layout ?? ShelfLayout.Carousel;
        var horizontal = layout is ShelfLayout.Carousel or ShelfLayout.QuickPicks or ShelfLayout.SongGrid or ShelfLayout.ButtonRows;
        RowView.ItemsSource = null;
        ListView.ItemsSource = null;
        WrapView.ItemsSource = null;
        RowView.Visibility = Ui.Visible(horizontal);
        ListView.Visibility = Ui.Visible(layout == ShelfLayout.List);
        WrapView.Visibility = Ui.Visible(layout == ShelfLayout.Grid);
        Arrows.Visibility = Ui.Visible(horizontal);

        switch (layout)
        {
            case ShelfLayout.Carousel:
                SetRowLayout("OneRowPanel", (DataTemplateSelector)Application.Current.Resources["TileTemplateSelector"], null);
                break;
            case ShelfLayout.ButtonRows:
                SetRowLayout("FourRowPanel", (DataTemplateSelector)Application.Current.Resources["TileTemplateSelector"], null);
                break;
            case ShelfLayout.QuickPicks when Designs.Get<bool>("YtmHeroPicks"):
                SetRowLayout("HeroRowPanel", null, (DataTemplate)Application.Current.Resources["TileHeroTemplate"]);
                RowView.ItemContainerStyle = (Style)Resources["HeroItemStyle"];
                RowView.Margin = new Thickness(6, 6, 6, 0); // as the tiles of the other shelves
                // The panel fills the width instead of scrolling
                ScrollViewer.SetHorizontalScrollBarVisibility(RowView, ScrollBarVisibility.Disabled);
                break;
            case ShelfLayout.QuickPicks:
                SetRowLayout("TwoRowPanel", null, (DataTemplate)Application.Current.Resources["TileCompactTemplate"]);
                break;
            case ShelfLayout.SongGrid:
                SetRowLayout("FourRowPanel", null, (DataTemplate)Application.Current.Resources["ShelfRowTemplate"]);
                RowView.ItemContainerStyle = (Style)Resources["SongGridItemStyle"];
                break;
            case ShelfLayout.List:
                ListView.ItemsSource = Items;
                break;
            case ShelfLayout.Grid:
                WrapView.ItemsSource = Items;
                break;
        }
        if (horizontal)
        {
            RowView.ItemsSource = Items;
            _rowScroller?.ChangeView(0, null, null, true);
            UpdateArrowsLater();
        }
    }

    // „Kein Interesse“ blendet den Eintrag aus; „Rückgängig machen“ setzt ihn an dieselbe Stelle zurück
    private ShelfItemViewModel Wrap(ShelfItem item)
    {
        var vm = new ShelfItemViewModel(item);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TileViewModel.IsHovered) && vm.IsHovered) ItemHovered?.Invoke(this, vm);
        };
        vm.Hide = () =>
        {
            var items = Items; // erst jetzt lesen: beim Erzeugen ist die neue Liste noch nicht zugewiesen
            var at = items.IndexOf(vm);
            items.Remove(vm);
            return () =>
            {
                if (at >= 0 && !items.Contains(vm)) items.Insert(Math.Min(at, items.Count), vm);
            };
        };
        return vm;
    }

    private void OnShelfItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems is not null)
            foreach (ShelfItem item in e.NewItems) Items.Add(Wrap(item));
        else
            Apply();
    }

    private void SetRowLayout(string panel, DataTemplateSelector? selector, DataTemplate? template)
    {
        RowView.ItemsPanel = (ItemsPanelTemplate)Resources[panel];
        RowView.ItemTemplateSelector = selector;
        RowView.ItemTemplate = template;
        RowView.ClearValue(ItemsControl.ItemContainerStyleProperty);
        RowView.ClearValue(MarginProperty);
        ScrollViewer.SetHorizontalScrollBarVisibility(RowView, ScrollBarVisibility.Hidden);
        _hero = null;
    }

    /// <summary>
    /// Many shelves are out of sight. Those keep their width until the page stands still, or every frame would take longer the more
    /// there are. Not one above whose height depends on the width: what can be seen has to move along with it.
    /// </summary>
    private sealed class Rests(ShelfView shelf) : IReflows
    {
        public void Begin(double grows)
        {
            var side = Reflow.Side(shelf);
            if (side == 0 || side < 0 && (shelf.Hero is not null || shelf.WrapView.Visibility == Visibility.Visible)) End();
            else
            {
                shelf.HorizontalAlignment = HorizontalAlignment.Left;
                shelf.Width = shelf.ActualWidth;
            }
        }

        public void Step() { }

        public void End()
        {
            shelf.ClearValue(WidthProperty);
            shelf.ClearValue(HorizontalAlignmentProperty);
            shelf.UpdateArrowsLater();
        }
    }

    private HeroPanel? _hero;

    /// <summary>The row of quick picks, once the list has made its panel.</summary>
    private HeroPanel? Hero
    {
        get
        {
            if (_hero is null && RowView.ItemsPanelRoot is HeroPanel panel)
            {
                _hero = panel;
                panel.Changed += UpdateArrowsLater;
            }
            return _hero;
        }
    }

    private void RowView_Loaded(object sender, RoutedEventArgs e)
    {
        // Also when the page is back on screen: meanwhile the window may have another width
        _returns = true;
        UpdateArrowsLater();
        if (_rowScroller is not null) return;
        _rowScroller = Ui.FindDescendant<ScrollViewer>(RowView);
        if (_rowScroller is null) return;
        _rowScroller.ViewChanged += (_, _) => UpdateArrows();
        _rowScroller.SizeChanged += (_, _) => UpdateArrowsLater();
    }

    private bool _arrowsQueued, _returns;

    /// <summary>After the layout; only then it is known how far the row can go.</summary>
    private void UpdateArrowsLater()
    {
        if (_arrowsQueued) return;
        _arrowsQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _arrowsQueued = false;
            UpdateArrows();
            if (!_returns) return;
            // Off the screen a button changes, but not its look. It takes the state again only if it had another one.
            _returns = false;
            foreach (var arrow in new[] { PrevButton, NextButton })
            {
                VisualStateManager.GoToState(arrow, arrow.IsEnabled ? "Disabled" : "Normal", false);
                VisualStateManager.GoToState(arrow, arrow.IsEnabled ? "Normal" : "Disabled", false);
            }
        });
    }

    private void UpdateArrows()
    {
        if (Hero is { } hero)
        {
            PrevButton.IsEnabled = hero.CanGoBack;
            NextButton.IsEnabled = hero.CanGoOn;
            return;
        }
        var s = _rowScroller;
        PrevButton.IsEnabled = s is not null && s.HorizontalOffset > 1;
        NextButton.IsEnabled = s is not null && s.HorizontalOffset < s.ScrollableWidth - 1;
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => Page(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Page(+1);

    /// <summary>Blättert um knapp eine Fensterbreite, damit die letzte Kachel als Anschluss sichtbar bleibt.</summary>
    private void Page(int direction)
    {
        if (Hero is { } hero)
        {
            hero.Move(direction);
            return;
        }
        if (_rowScroller is not { } s) return;
        var target = Math.Clamp(s.HorizontalOffset + direction * s.ViewportWidth * 0.9, 0, s.ScrollableWidth);
        s.ChangeView(target, null, null);
    }

    private void Items_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ShelfItemViewModel vm) Invoke(vm.Item);
    }

    private void Invoke(ShelfItem item)
    {
        if (ItemInvoked is { } handler) handler(this, item);
        else ShellPage.Current?.Open(item);
    }

    /// <summary>Song- bzw. Kachel-Menü (2G) zum Eintrag unter dem Zeiger.</summary>
    private void Items_ContextRequested(UIElement sender, ContextRequestedEventArgs e) => ContextMenus.Handle(e);

    /// <summary>Zeigt der Titel auf dasselbe Ziel wie „Mehr“? Dann gilt dessen Link mit Params.</summary>
    private static MoreLink? MoreFor(Shelf shelf) =>
        shelf.More is { } more && more.BrowseId == shelf.TitleBrowseId ? more : null;

    private void TitleLink_Click(object sender, RoutedEventArgs e)
    {
        if (Shelf is not { TitleBrowseId: { } id } shelf) return;
        if (MoreFor(shelf) is { } more)
        {
            OpenMore(more);
            return;
        }
        var kind = id.StartsWith("UC") ? LibraryItemKind.Artist : LibraryItemKind.Playlist;
        Invoke(new TileItem(new LibraryItem(kind, shelf.Title ?? "", null, id, [])));
    }

    private void MoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (Shelf?.More is { } more) OpenMore(more);
    }

    private void OpenMore(MoreLink more)
    {
        if (MoreInvoked is { } handler) handler(this, more);
        else ShellPage.Current?.OpenMore(more, Shelf?.Title);
    }
}
