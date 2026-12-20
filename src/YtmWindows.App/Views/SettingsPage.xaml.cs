using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.Helpers;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;

namespace YtmWindows.App.Views;

public sealed partial class SettingsPage : Page
{
    // Sprachen und Regionen, die music.youtube.com anbietet (Auswahl; „System“ nimmt die von Windows)
    private static readonly (string? Code, string Name)[] Languages =
    [
        (null, "Wie Windows"), ("de", "Deutsch"), ("en", "English"), ("fr", "Français"), ("es", "Español"),
        ("it", "Italiano"), ("pt", "Português"), ("nl", "Nederlands"), ("pl", "Polski"), ("tr", "Türkçe"),
        ("ru", "Русский"), ("ja", "日本語"), ("ko", "한국어"),
    ];

    private static readonly (string? Code, string Name)[] Regions =
    [
        (null, "Wie Windows"), ("DE", "Deutschland"), ("AT", "Österreich"), ("CH", "Schweiz"), ("US", "USA"),
        ("GB", "Vereinigtes Königreich"), ("FR", "Frankreich"), ("ES", "Spanien"), ("IT", "Italien"),
        ("NL", "Niederlande"), ("PL", "Polen"), ("TR", "Türkei"), ("BR", "Brasilien"), ("JP", "Japan"),
    ];

    private static readonly (AudioQuality Value, string Name, string Hint)[] Qualities =
    [
        (AudioQuality.High, "Hoch", "Beste verfügbare Qualität (mit Premium bis ca. 290 kbit/s)."),
        (AudioQuality.Normal, "Normal", "Etwa 128–160 kbit/s: klingt gut und lädt schneller."),
        (AudioQuality.Low, "Niedrig", "Etwa 50 kbit/s: spart Datenvolumen, hörbar dumpfer."),
    ];

    private static readonly (StartView Value, string Name)[] Starts =
    [
        (StartView.Home, "Startseite"), (StartView.Explore, "Entdecken"), (StartView.Playlists, "Playlists"),
        (StartView.Liked, "Lieblingssongs"), (StartView.History, "Verlauf"),
    ];

    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        _loading = true;
        foreach (var q in Qualities) QualityBox.Items.Add(q.Name);
        foreach (var l in Languages) LanguageBox.Items.Add(l.Name);
        foreach (var r in Regions) RegionBox.Items.Add(r.Name);
        foreach (var s in Starts) StartBox.Items.Add(s.Name);
        Show(_settings.Current);
        DataPath.Text = App.DataDirectory;
        AccountText.Text = App.Services.GetRequiredService<ShellViewModel>().Account?.Name is { Length: > 0 } name
            ? $"Angemeldet als {name}" : "Konto";
        _loading = false;
    }

    private void Show(AppSettings s)
    {
        QualityBox.SelectedIndex = Array.FindIndex(Qualities, q => q.Value == s.Quality);
        QualityHint.Text = Qualities[Math.Max(0, QualityBox.SelectedIndex)].Hint;
        LanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(Languages, l => l.Code == s.Language));
        RegionBox.SelectedIndex = Math.Max(0, Array.FindIndex(Regions, r => r.Code == s.Region));
        StartBox.SelectedIndex = Array.FindIndex(Starts, x => x.Value == s.Start);
        NormalizeSwitch.IsOn = s.NormalizeVolume;
        AutoplaySwitch.IsOn = s.Autoplay;
        ReportSwitch.IsOn = s.ReportPlayback;
        PrefetchSwitch.IsOn = s.PrefetchHome;
        OnTopSwitch.IsOn = s.MiniPlayerOnTop;
    }

    private void Change(Func<AppSettings, AppSettings> change)
    {
        if (!_loading) _settings.Update(change);
    }

    private void Quality_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (QualityBox.SelectedIndex < 0) return;
        var q = Qualities[QualityBox.SelectedIndex];
        QualityHint.Text = q.Hint;
        Change(s => s with { Quality = q.Value });
    }

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedIndex >= 0) { var l = Languages[LanguageBox.SelectedIndex]; Change(s => s with { Language = l.Code }); }
    }

    private void Region_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RegionBox.SelectedIndex >= 0) { var r = Regions[RegionBox.SelectedIndex]; Change(s => s with { Region = r.Code }); }
    }

    private void Start_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (StartBox.SelectedIndex >= 0) { var x = Starts[StartBox.SelectedIndex]; Change(s => s with { Start = x.Value }); }
    }

    private void Normalize_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { NormalizeVolume = NormalizeSwitch.IsOn });
    private void Autoplay_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { Autoplay = AutoplaySwitch.IsOn });
    private void Prefetch_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { PrefetchHome = PrefetchSwitch.IsOn });
    private void Report_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { ReportPlayback = ReportSwitch.IsOn });
    private void OnTop_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { MiniPlayerOnTop = OnTopSwitch.IsOn });

    private void Cache_Click(object sender, RoutedEventArgs e)
    {
        App.Services.GetRequiredService<StreamUrlCache>().Clear();
        long freed = 0;
        foreach (var folder in new[] { "tmp", "dumps" })
            freed += DeleteFolder(Path.Combine(App.DataDirectory, folder));
        CacheHint.Text = freed > 0
            ? $"Geleert: {freed / 1024.0 / 1024.0:0.#} MB freigegeben. Stream-Adressen werden beim Abspielen neu geholt."
            : "Geleert. Stream-Adressen werden beim Abspielen neu geholt.";
    }

    private static long DeleteFolder(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long size = 0;
        foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            try { var length = file.Length; file.Delete(); size += length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return size;
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(App.DataDirectory) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error("Datenordner nicht zu öffnen", ex); }
    }

    private void SignOut_Click(object sender, RoutedEventArgs e) =>
        App.Services.GetRequiredService<ShellViewModel>().SignOutCommand.Execute(null);
}
