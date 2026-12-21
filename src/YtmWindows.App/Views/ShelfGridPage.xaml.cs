using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.Helpers;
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
        VM.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VM.Countries)) FillCountries();
        };
    }

    // Länderauswahl der Charts: das gewählte Land steht auf dem Knopf, die Wahl lädt die Charts neu
    private void FillCountries()
    {
        CountryButton.Visibility = VM.Countries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (VM.Countries.Count == 0) return;
        CountryButton.Content = (VM.Countries.FirstOrDefault(c => c.IsSelected) ?? VM.Countries[0]).Name;
        var flyout = new MenuFlyout();
        foreach (var country in VM.Countries)
        {
            var item = new RadioMenuFlyoutItem { Text = country.Name, GroupName = "country", IsChecked = country.IsSelected };
            item.Click += (_, _) =>
            {
                if (!country.IsSelected && VM.Args is { } args) _ = VM.LoadAsync(args, country.Code);
            };
            flyout.Items.Add(item);
        }
        CountryButton.Flyout = flyout;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(CountryButton, Loc.Get("ChooseCountry"));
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
