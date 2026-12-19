using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.ViewModels;

namespace YtmWindows.App.Views;

/// <summary>Kachelraster hinter einem „Mehr“-Knopf (2F.4). Zurück zur selben Seite lädt nicht neu.</summary>
public sealed partial class ShelfGridPage : Page
{
    public ShelfGridViewModel VM { get; } = App.Services.GetRequiredService<ShelfGridViewModel>();

    public ShelfGridPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Enabled;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is not ShelfGridArgs args) return;
        if (args == VM.Args && (VM.HasContent || VM.IsLoading)) return;
        Scroller.ChangeView(null, 0, null, true);
        _ = VM.LoadAsync(args);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e) => VM.Detach();

    private void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (VM.Args is { } args) _ = VM.LoadAsync(args);
    }
}
