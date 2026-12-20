using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using YtmWindows.App.Helpers;
using YtmWindows.Core;
using YtmWindows.Core.Models;

namespace YtmWindows.App.ViewModels;

/// <summary>„Mehr“-Seite (Alben, Singles, Mixe für dich …). Title ist die Regal-Überschrift, auf die geklickt wurde.</summary>
public sealed record ShelfGridArgs(string BrowseId, string? Params = null, string? Title = null);

/// <summary>Lädt eine „Mehr“-Seite als Regale (meist ein einziges Kachelraster).</summary>
public sealed partial class ShelfGridViewModel(YouTubeMusicApi api) : ObservableObject
{
    private CancellationTokenSource? _cts;

    public ShelfGridArgs? Args { get; private set; }
    public ObservableCollection<Shelf> Shelves { get; } = [];

    [ObservableProperty] public partial string Title { get; set; } = "";
    /// <summary>Überschrift der Antwort (z. B. der Künstler), falls sie etwas anderes sagt als der Regaltitel.</summary>
    [ObservableProperty] public partial string Subtitle { get; set; } = "";
    [ObservableProperty] public partial bool HasSubtitle { get; set; }
    [ObservableProperty] public partial bool IsLoading { get; set; }
    [ObservableProperty] public partial string? Error { get; set; }
    [ObservableProperty] public partial bool IsEmpty { get; set; }

    /// <summary>Länder der Charts (3D.3); bei allen anderen Seiten leer.</summary>
    [ObservableProperty] public partial IReadOnlyList<ChartCountry> Countries { get; set; } = [];

    public bool HasContent => Shelves.Count > 0;

    /// <param name="country">Nur Charts: <see cref="ChartCountry.Code"/> des gewählten Landes (sonst das des Kontos).</param>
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
        // Weg, bevor die Antwort da war: abbrechen und beim nächsten Besuch neu laden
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
