using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Discord;
using YtmWindows.Core.Remote;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;
using YtmWindows.Core.Updates;

namespace YtmWindows.App.Views;

public sealed partial class SettingsPage : Page
{
    // Languages and regions music.youtube.com offers (a selection; null follows Windows). Language names are shown in their own language.
    private readonly (string? Code, string Name)[] Languages =
    [
        (null, Loc.Get("Settings_FollowWindows")), ("de", "Deutsch"), ("en", "English"), ("fr", "Français"), ("es", "Español"),
        ("it", "Italiano"), ("pt", "Português"), ("nl", "Nederlands"), ("pl", "Polski"), ("tr", "Türkçe"),
        ("ru", "Русский"), ("ja", "日本語"), ("ko", "한국어"),
    ];

    private static readonly string?[] RegionCodes =
        [null, "DE", "AT", "CH", "US", "GB", "FR", "ES", "IT", "NL", "PL", "TR", "BR", "JP"];

    // Region names come from Windows in the language of the UI
    private readonly (string? Code, string Name)[] Regions =
        [.. RegionCodes.Select(c => (c, c is null ? Loc.Get("Settings_FollowWindows") : new RegionInfo(c).DisplayName))];

    private readonly (AudioQuality Value, string Name, string Hint)[] Qualities = Choices.Qualities();

    private readonly (PreloadLevel Value, string Name, string Hint)[] Preloads =
    [
        (PreloadLevel.Off, Loc.Get("Preload.Off"), Loc.Get("Preload.OffHint")),
        (PreloadLevel.Low, Loc.Get("Preload.Low"), Loc.Get("Preload.LowHint")),
        (PreloadLevel.Medium, Loc.Get("Preload.Medium"), Loc.Get("Preload.MediumHint")),
        (PreloadLevel.High, Loc.Get("Preload.High"), Loc.Get("Preload.HighHint")),
    ];

    private readonly (StartView Value, string Name)[] Starts =
    [
        (StartView.Home, Loc.Get("NavHome.Text")), (StartView.Explore, Loc.Get("Explore.Content")),
        (StartView.Playlists, Loc.Get("Playlists.Content")), (StartView.Liked, Loc.Get("LikedSongs.Content")),
        (StartView.History, Loc.Get("History.Text")),
    ];

    private readonly (AppDesign Value, string Name, string Hint)[] DesignChoices = Choices.Designs();
    private readonly (string? Tag, string Name)[] UiLanguages = Choices.UiLanguages();

    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly DiscordPresenceService _discord = App.Services.GetRequiredService<DiscordPresenceService>();
    private readonly PhoneRemoteService _phone = App.Services.GetRequiredService<PhoneRemoteService>();
    private bool _loading;

    public SettingsPage()
    {
        InitializeComponent();
        _loading = true;
        foreach (var q in Qualities) QualityBox.Items.Add(q.Name);
        foreach (var p in Preloads) PreloadBox.Items.Add(p.Name);
        foreach (var mb in AppSettings.CacheSizes) SongCacheBox.Items.Add(mb < 1024 ? $"{mb} MB" : $"{mb / 1024} GB");
        foreach (var l in Languages) LanguageBox.Items.Add(l.Name);
        foreach (var r in Regions) RegionBox.Items.Add(r.Name);
        foreach (var s in Starts) StartBox.Items.Add(s.Name);
        foreach (var d in DesignChoices) DesignBox.Items.Add(d.Name);
        foreach (var u in UiLanguages) UiLanguageBox.Items.Add(u.Name);
        Show(_settings.Current);
        PhoneNameBox.MaxLength = AppSettings.MaxPhoneName;
        PhoneNameBox.PlaceholderText = PhoneRemoteService.DefaultName;
        DataPath.Text = App.DataDirectory;
        VersionText.Text = Loc.Get("Settings_Version", App.Version);
        ShowUpdateState();
        Loaded += (_, _) => { _discord.StatusChanged += ShowDiscordState; ShowDiscordState(); };
        Unloaded += (_, _) => _discord.StatusChanged -= ShowDiscordState;
        Loaded += (_, _) => { _phone.StatusChanged += ShowPhoneState; ShowPhoneState(); };
        CastSign.Loaded += (_, _) =>
        {
            if (Ui.FindDescendant<Image>(CastSign) is { } sign) Ui.Unread(sign);
        };
        Unloaded += (_, _) => _phone.StatusChanged -= ShowPhoneState;
        AccountText.Text = App.Services.GetRequiredService<ShellViewModel>().Account?.Name is { Length: > 0 } name
            ? Loc.Get("Settings_SignedInAs", name) : Loc.Get("Settings_Account");
        _loading = false;
    }

    private void Show(AppSettings s)
    {
        QualityBox.SelectedIndex = Array.FindIndex(Qualities, q => q.Value == s.Quality);
        QualityHint.Text = Qualities[Math.Max(0, QualityBox.SelectedIndex)].Hint;
        // A size from an edited file shows as the next larger one
        SongCacheBox.SelectedIndex = Array.FindIndex(AppSettings.CacheSizes, mb => mb >= s.SongCacheMegabytes);
        ShowSongCache();
        LanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(Languages, l => l.Code == s.Language));
        RegionBox.SelectedIndex = Math.Max(0, Array.FindIndex(Regions, r => r.Code == s.Region));
        StartBox.SelectedIndex = Array.FindIndex(Starts, x => x.Value == s.Start);
        DesignBox.SelectedIndex = Array.FindIndex(DesignChoices, d => d.Value == s.Design);
        DesignHint.Text = DesignChoices[Math.Max(0, DesignBox.SelectedIndex)].Hint;
        UiLanguageBox.SelectedIndex = Math.Max(0, Array.FindIndex(UiLanguages, u => u.Tag == s.UiLanguage));
        NormalizeSwitch.IsOn = s.NormalizeVolume;
        AutoplaySwitch.IsOn = s.Autoplay;
        QueueBeforeListSwitch.IsOn = s.QueueBeforeList;
        ReportSwitch.IsOn = s.ReportPlayback;
        PreloadBox.SelectedIndex = Array.FindIndex(Preloads, p => p.Value == s.Preload);
        PreloadHint.Text = Preloads[Math.Max(0, PreloadBox.SelectedIndex)].Hint;
        SyncedLyricsSwitch.IsOn = s.SyncedLyrics;
        TraySwitch.IsOn = s.KeepInTray;
        OnTopSwitch.IsOn = s.MiniPlayerOnTop;
        AutoUpdateSwitch.IsOn = s.AutoUpdate;
        DiscordSwitch.IsOn = s.DiscordPresence;
        PhoneSwitch.IsOn = s.PhoneRemote;
        PhoneNameBox.Text = s.PhoneName ?? "";
    }

    private void ShowPhoneState()
    {
        PhoneSwitch.IsOn = _settings.Current.PhoneRemote; // the menu in the header can turn it off
        PhoneState.Visibility = _settings.Current.PhoneRemote ? Visibility.Visible : Visibility.Collapsed;
        PhoneState.Text = !_phone.IsReady && _phone.Phones.Count == 0 ? Loc.Get("Phone_Waiting") : Loc.Get("Phone_Ready", _phone.ScreenName);
        if (_settings.Current.KnownPhones.Count == 0) PhoneState.Text += " " + Loc.Get("Phone_FirstTime");
        ShowKnownPhones();
    }

    private sealed record PhoneRow(string Id, string Name, TextBlock Status, ComboBox Access);
    private readonly List<PhoneRow> _phoneRows = [];
    private bool _showingPhones;

    /// <summary>Only a phone that comes or goes builds the table again: the focus stays in the row whose access changes.</summary>
    private void ShowKnownPhones()
    {
        var phones = _settings.Current.KnownPhones;
        _showingPhones = true;
        if (!_phoneRows.Select(r => (r.Id, r.Name)).SequenceEqual(phones.Select(p => (p.Id, p.Name)))) BuildPhones(phones);
        foreach (var (row, phone) in _phoneRows.Zip(phones))
        {
            var status = Loc.Get(_phone.IsConnected(phone.Id) ? "Phone_IsConnected" : "Phone_IsAway");
            if (row.Status.Text != status) row.Status.Text = status; // read out only when it changes
            row.Access.SelectedIndex = phone.IsAllowed ? 0 : 1;
        }
        _showingPhones = false;
        PhoneTable.Visibility = phones.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildPhones(IReadOnlyList<KnownPhone> phones)
    {
        _phoneRows.Clear();
        PhoneList.Children.Clear();
        PhoneList.RowDefinitions.Clear();
        PhoneList.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var (column, title) in new[] { (0, "Phone_Device"), (1, "Phone_Status"), (2, "Phone_Access") })
            Place(new TextBlock { Text = Loc.Get(title), FontSize = 12, Style = (Style)Application.Current.Resources["SecondaryTextStyle"] }, 0, column);
        foreach (var phone in phones)
        {
            PhoneList.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = PhoneList.RowDefinitions.Count - 1;
            var name = PhoneRemoteService.NameOf(phone.Name);
            Place(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, row, 0);

            var status = new TextBlock { FontSize = 12, Style = (Style)Application.Current.Resources["SecondaryTextStyle"], VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            Place(status, row, 1);

            var access = new ComboBox { MinWidth = 130, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center };
            access.Items.Add(Loc.Get("Phone_IsAllowed"));
            access.Items.Add(Loc.Get("Phone_IsDeclined"));
            AutomationProperties.SetName(access, $"{Loc.Get("Phone_Access")}: {name}");
            access.SelectionChanged += (_, _) =>
            {
                if (!_showingPhones && access.SelectedIndex >= 0) _phone.Decide(new(phone.Id, phone.Name), access.SelectedIndex == 0);
            };
            Place(access, row, 2);

            var remove = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 16 }, Style = (Style)Application.Current.Resources["IconButtonStyle"] };
            ToolTipService.SetToolTip(remove, Loc.Get("Phone_Remove"));
            AutomationProperties.SetName(remove, $"{Loc.Get("Phone_Remove")}: {name}");
            remove.Click += (_, _) =>
            {
                _phone.Forget(phone.Id);
                if (!FocusFrame.IsByPointer) PhoneNameBox.Focus(FocusState.Programmatic); // the row with this button is gone
            };
            Place(remove, row, 3);
            _phoneRows.Add(new(phone.Id, phone.Name, status, access));
        }

        void Place(FrameworkElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            PhoneList.Children.Add(element);
        }
    }

    private void ShowDiscordState()
    {
        DiscordState.Visibility = _settings.Current.DiscordPresence ? Visibility.Visible : Visibility.Collapsed;
        DiscordState.Text = Loc.Get(_discord.Status switch
        {
            DiscordStatus.Connected => "Discord_Connected",
            DiscordStatus.NotFound => "Discord_NotFound",
            _ => "Discord_Waiting",
        });
    }

    private void ShowUpdateState()
    {
        var updates = App.Services.GetRequiredService<UpdateService>();
        AutoUpdateSwitch.IsEnabled = UpdateButton.IsEnabled = updates.IsInstalled;
        UpdateStatus.Text = !updates.IsInstalled ? Loc.Get("Update_NotInstalled")
            : updates.ReadyVersion is { } v ? Loc.Get("Update_Ready", v)
            : Loc.Get("Update_Hint");
    }

    private void AutoUpdate_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { AutoUpdate = AutoUpdateSwitch.IsOn });

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        var updates = App.Services.GetRequiredService<UpdateService>();
        if (updates.ReadyVersion is not null)
        {
            App.MainWindow.RestartForUpdate();
            return;
        }
        UpdateButton.IsEnabled = false;
        UpdateStatus.Text = Loc.Get("Update_Checking");
        var result = await updates.CheckNowAsync();
        UpdateButton.IsEnabled = true;
        UpdateStatus.Text = result switch
        {
            UpdateCheckResult.Ready => Loc.Get("Update_Ready", updates.ReadyVersion),
            UpdateCheckResult.UpToDate => Loc.Get("Update_UpToDate", App.Version),
            UpdateCheckResult.Failed => Loc.Get("Update_Failed"),
            _ => Loc.Get("Update_NotInstalled"),
        };
        if (result == UpdateCheckResult.Ready) UpdateButton.Content = Loc.Get("UpdateRestart.Content");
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

    private void Preload_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PreloadBox.SelectedIndex < 0) return;
        var p = Preloads[PreloadBox.SelectedIndex];
        PreloadHint.Text = p.Hint;
        Change(s => s with { Preload = p.Value });
    }

    private void SongCache_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SongCacheBox.SelectedIndex >= 0) { var mb = AppSettings.CacheSizes[SongCacheBox.SelectedIndex]; Change(s => s with { SongCacheMegabytes = mb }); }
    }

    private void ShowSongCache() =>
        SongCacheHint.Text = Loc.Get("Settings_SongCache", App.Services.GetRequiredService<StreamHeads>().TotalBytes / 1024.0 / 1024.0);

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (LanguageBox.SelectedIndex >= 0) { var l = Languages[LanguageBox.SelectedIndex]; Change(s => s with { Language = l.Code }); }
    }

    private void Region_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RegionBox.SelectedIndex >= 0) { var r = Regions[RegionBox.SelectedIndex]; Change(s => s with { Region = r.Code }); }
    }

    private void UiLanguage_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (UiLanguageBox.SelectedIndex >= 0) { var u = UiLanguages[UiLanguageBox.SelectedIndex]; Change(s => s with { UiLanguage = u.Tag }); if (!_loading) ReloadUi(() => Loc.Apply(u.Tag)); }
    }

    private void Design_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DesignBox.SelectedIndex < 0) return;
        var design = DesignChoices[DesignBox.SelectedIndex].Value;
        Change(s => s with { Design = design });
        ReloadUi(() => App.MainWindow.ApplyDesign(design));
    }

    /// <summary>Builds the shell again, so that every text and colour is loaded anew (language, design).</summary>
    private void ReloadUi(Action change)
    {
        var account = ShellPage.Current?.VM.Account;
        DispatcherQueue.TryEnqueue(() => { change(); App.MainWindow.ShowShell(account); ShellPage.Current?.OpenSettings(); });
    }

    private void Start_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (StartBox.SelectedIndex >= 0) { var x = Starts[StartBox.SelectedIndex]; Change(s => s with { Start = x.Value }); }
    }

    private void Normalize_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { NormalizeVolume = NormalizeSwitch.IsOn });
    private void Autoplay_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { Autoplay = AutoplaySwitch.IsOn });
    private void QueueBeforeList_Toggled(object sender, RoutedEventArgs e) =>
        Change(s => s with { QueueBeforeList = QueueBeforeListSwitch.IsOn });
    private void Report_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { ReportPlayback = ReportSwitch.IsOn });
    private void SyncedLyrics_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { SyncedLyrics = SyncedLyricsSwitch.IsOn });
    private void Discord_Toggled(object sender, RoutedEventArgs e)
    {
        Change(s => s with { DiscordPresence = DiscordSwitch.IsOn });
        if (!_loading) ShowDiscordState();
    }

    private void Phone_Toggled(object sender, RoutedEventArgs e)
    {
        Change(s => s with { PhoneRemote = PhoneSwitch.IsOn });
        if (!_loading) ShowPhoneState();
    }

    /// <summary>Only once the name is finished: every new one connects again. An empty box means the default.</summary>
    private void SavePhoneName()
    {
        var name = PhoneNameBox.Text.Trim();
        Change(s => s with { PhoneName = name == PhoneRemoteService.DefaultName ? null : name });
        PhoneNameBox.Text = _settings.Current.PhoneName ?? "";
        ShowPhoneState();
    }

    private void PhoneName_LostFocus(object sender, RoutedEventArgs e) => SavePhoneName();

    private void PhoneName_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        SavePhoneName();
    }

    private void Tray_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { KeepInTray = TraySwitch.IsOn });
    private void OnTop_Toggled(object sender, RoutedEventArgs e) => Change(s => s with { MiniPlayerOnTop = OnTopSwitch.IsOn });

    private void Cache_Click(object sender, RoutedEventArgs e)
    {
        App.Services.GetRequiredService<StreamUrlCache>().Clear();
        var freed = App.Services.GetRequiredService<StreamHeads>().Clear();
        ShowSongCache();
        foreach (var folder in new[] { "tmp", "dumps" })
            freed += DeleteFolder(Path.Combine(App.DataDirectory, folder));
        CacheHint.Text = freed > 0
            ? Loc.Get("Settings_CacheClearedFreed", freed / 1024.0 / 1024.0)
            : Loc.Get("Settings_CacheCleared");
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
        catch (Exception ex) { Log.Error("Data folder could not be opened", ex); }
    }

    private async void Report_Click(object sender, RoutedEventArgs e)
    {
        try { await ReportDialog.ShowAsync(XamlRoot); }
        catch (Exception ex) { Log.Error("Could not show the report", ex); }
    }

    private void SignOut_Click(object sender, RoutedEventArgs e) =>
        App.Services.GetRequiredService<ShellViewModel>().SignOutCommand.Execute(null);
}
