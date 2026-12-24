using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using YtmWindows.App.Helpers;
using YtmWindows.Core.Settings;

namespace YtmWindows.App.Views;

/// <param name="Pictures">Those of the page before, which are already decoded: with new ones the cards would flash.</param>
/// <param name="IsReload">The same page again, in another design or language.</param>
public sealed record OnboardingArgs(bool AtSettings = false, IReadOnlyList<BitmapImage>? Pictures = null, bool IsReload = false);

/// <summary>
/// The first start: choose a design, which the whole app takes on at once, then the few settings worth a question. The
/// sign-in follows (<see cref="MainWindow.FinishOnboarding"/>). Every choice is saved right away.
/// </summary>
public sealed partial class OnboardingPage : Page
{
    private const double CardPadding = 10; // DesignCardStyle

    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly (AppDesign Value, string Name, string Hint)[] _designs = Choices.Designs();
    private readonly (AudioQuality Value, string Name, string Hint)[] _qualities = Choices.Qualities();
    private readonly (string? Tag, string Name)[] _languages = Choices.UiLanguages();
    private IReadOnlyList<BitmapImage> _pictures = [];
    private bool _loading = true;

    public OnboardingPage()
    {
        InitializeComponent();
        LookTitle.Text = Loc.Get("Onboarding_Title");
        SettingsTitle.Text = Loc.Get("Onboarding_SettingsTitle");
        // The settings page has these texts as headers above the switches
        SyncedLyricsLabel.Text = Loc.Get("SyncedLyricsSetting.Header");
        DiscordLabel.Text = Loc.Get("DiscordSetting.Header");
        foreach (var q in _qualities) QualityBox.Items.Add(q.Name);
        foreach (var l in _languages) UiLanguageBox.Items.Add(l.Name);

        var s = _settings.Current;
        QualityBox.SelectedIndex = Array.FindIndex(_qualities, q => q.Value == s.Quality);
        UiLanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(_languages, l => l.Tag == s.UiLanguage));
        SyncedLyricsSwitch.IsOn = s.SyncedLyrics;
        DiscordSwitch.IsOn = s.DiscordPresence;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        var args = (OnboardingArgs)e.Parameter;
        _pictures = args.Pictures ?? _designs.Select(d => Picture(d.Value)).ToArray();
        for (var i = 0; i < _designs.Length; i++) AddCard(i);
        if (args.AtSettings) Show(settings: true);
        _loading = false;

        Loaded += (_, _) =>
        {
            App.MainWindow.SetTitleBar(DragArea);
            // The page was built again under the user's hands: go on where they were
            if (!args.IsReload) return;
            Control focus = args.AtSettings ? UiLanguageBox : Cards.Children.OfType<RadioButton>().First(c => c.IsChecked == true);
            focus.Focus(FocusState.Programmatic);
        };
    }

    // Decoded at the size it is shown: scaled down on screen the small texts would flicker
    private static BitmapImage Picture(AppDesign design) => new()
    {
        DecodePixelType = DecodePixelType.Logical,
        DecodePixelWidth = 366,
        UriSource = new($"ms-appx:///Assets/Designs/{design}.jpg"),
    };

    private void AddCard(int index)
    {
        var (design, name, hint) = _designs[index];
        var radius = Math.Max(4, Designs.Get<CornerRadius>("YtmCardRadius").TopLeft - CardPadding);
        var picture = new Border
        {
            CornerRadius = new(radius),
            Child = new Image { Source = _pictures[index], Stretch = Stretch.UniformToFill },
        };
        var tick = new FontIcon { Glyph = "\uE73E", FontSize = 18, HorizontalAlignment = HorizontalAlignment.Right, Foreground = Ui.AppBrush("YtmPrimaryBrush") };
        var head = new Grid();
        head.Children.Add(new TextBlock { Text = name, FontSize = 18, Style = (Style)Application.Current.Resources["HeadingTextStyle"] });
        head.Children.Add(tick);
        var text = new StackPanel { Margin = new(8, 14, 8, 8), Spacing = 4 };
        text.Children.Add(head);
        text.Children.Add(new TextBlock
        {
            Text = hint,
            FontSize = 13,
            Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 0,
        });
        var content = new StackPanel();
        content.Children.Add(picture);
        content.Children.Add(text);

        var card = new RadioButton
        {
            Style = (Style)Resources["DesignCardStyle"],
            GroupName = "Design",
            Content = content,
            IsChecked = design == _settings.Current.Design,
        };
        AutomationProperties.SetName(card, name);
        AutomationProperties.SetHelpText(card, hint);
        tick.Opacity = Ui.Opacity(card.IsChecked == true);
        card.Checked += (_, _) => { tick.Opacity = 1; Choose(design); };
        card.Unchecked += (_, _) => tick.Opacity = 0;
        Cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new(1, GridUnitType.Star) });
        Grid.SetColumn(card, index);
        Cards.Children.Add(card);
    }

    private void Choose(AppDesign design)
    {
        if (_loading || design == _settings.Current.Design) return;
        _settings.Update(s => s with { Design = design });
        Reload(() => App.MainWindow.ApplyDesign(design));
    }

    private void UiLanguage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || UiLanguageBox.SelectedIndex < 0) return;
        var tag = _languages[UiLanguageBox.SelectedIndex].Tag;
        _settings.Update(s => s with { UiLanguage = tag });
        Reload(() => Loc.Apply(tag));
    }

    /// <summary>XAML reads colours and texts only while it loads, so the page is built again (see <see cref="Designs.Load"/>).</summary>
    private void Reload(Action change)
    {
        var args = new OnboardingArgs(SettingsStep.Visibility == Visibility.Visible, _pictures, IsReload: true);
        DispatcherQueue.TryEnqueue(() => { change(); App.MainWindow.ShowOnboarding(args); });
    }

    private void Quality_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (QualityBox.SelectedIndex < 0) return;
        var quality = _qualities[QualityBox.SelectedIndex];
        QualityHint.Text = quality.Hint;
        if (!_loading) _settings.Update(s => s with { Quality = quality.Value });
    }

    private void SyncedLyrics_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _settings.Update(s => s with { SyncedLyrics = SyncedLyricsSwitch.IsOn });
    }

    private void Discord_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading) _settings.Update(s => s with { DiscordPresence = DiscordSwitch.IsOn });
    }

    private void Show(bool settings)
    {
        LookStep.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        SettingsStep.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        Fade.In(settings ? SettingsStep : LookStep);
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        Show(settings: true);
        SignInButton.Focus(FocusState.Programmatic);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        Show(settings: false);
        NextButton.Focus(FocusState.Programmatic);
    }

    private void SignIn_Click(object sender, RoutedEventArgs e) => App.MainWindow.FinishOnboarding();
}
