using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using YtmWindows.App.Helpers;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.ViewModels;

/// <summary>"More" page (albums, singles, mixes for you …). Title is the shelf heading that was clicked.</summary>
public sealed record ShelfGridArgs(string BrowseId, string? Params = null, string? Title = null);

/// <summary>Loads a "More" page as shelves (usually a single tile grid).</summary>
public sealed partial class ShelfGridViewModel(YouTubeMusicApi api) : ObservableObject
{
    private CancellationTokenSource? _cts;

    public ShelfGridArgs? Args { get; private set; }
    public ObservableCollection<Shelf> Shelves { get; } = [];

    [ObservableProperty] public partial string Title { get; set; } = "";
    /// <summary>Heading of the response (e.g. the artist) if it says something other than the shelf title.</summary>
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial bool HasSubtitle { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    /// <summary>Countries of the charts (3D.3); empty on all other pages.</summary>
    [ObservableProperty] public partial IReadOnlyList<ChartCountry> Countries { get; set; } = [];

    public bool HasContent => Shelves.Count > 0;

    /// <param name="country">Charts only: <see cref="ChartCountry.Code"/> of the chosen country (otherwise that of the account).</param>
    public async Task LoadAsync(ShelfGridArgs args, string? country = null)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Args = args;
        Shelves.Clear();
        Countries = [];
        ShowTitle(args.Title, null);
        Error = null;
        IsEmpty = false;
        IsLoading = true;
        try
        {
            ShelfPage page;
            if (args.BrowseId == YouTubeMusicApi.ChartsBrowseId)
            {
                var charts = await api.GetChartsAsync(country, cts.Token);
                page = charts.Page;
                if (!cts.IsCancellationRequested) Countries = charts.Countries;
            }
            else page = await api.GetShelfPageAsync(args.BrowseId, args.Params, cts.Token);
            if (cts.IsCancellationRequested) return;
            ShowTitle(args.Title, page.Title);
            foreach (var shelf in page.Shelves) Shelves.Add(shelf);
            IsEmpty = Shelves.Count == 0;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = Ui.ErrorText(ex); }
        finally { if (!cts.IsCancellationRequested) IsLoading = false; }
    }

    public void Detach()
    {
        // Left before the response was there: cancel and load again on the next visit
        if (!IsLoading) return;
        _cts?.Cancel();
        IsLoading = false;
    }

    private void ShowTitle(string? shelfTitle, string? pageTitle)
    {
        Title = shelfTitle ?? pageTitle ?? "";
        Subtitle = pageTitle is not null && pageTitle != Title ? pageTitle : "";
        HasSubtitle = Subtitle.Length > 0;
    }
}
