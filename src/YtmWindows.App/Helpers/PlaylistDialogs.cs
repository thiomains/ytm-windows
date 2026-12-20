using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Helpers;

/// <summary>Titel, Beschreibung und Sichtbarkeit einer Playlist, wie der Nutzer sie im Dialog eingibt.</summary>
public sealed record PlaylistDetails(string Title, string Description, PlaylistPrivacy Privacy);

/// <summary>
/// Dialoge für eigene Playlists (3B). WinUI zeigt nur einen ContentDialog zur Zeit: <see cref="ShowAsync"/> gibt
/// <see cref="ContentDialogResult.None"/> zurück, wenn schon einer offen ist.
/// </summary>
public static class PlaylistDialogs
{
    private static bool _open;

    /// <summary>Zeigt einen Dialog, falls gerade keiner offen ist.</summary>
    public static async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (_open) return ContentDialogResult.None;
        _open = true;
        try { return await dialog.ShowAsync(); }
        finally { _open = false; }
    }

    public static bool IsOpen => _open;

    /// <summary>
    /// Fragt Titel, Beschreibung und Sichtbarkeit ab (Neue Playlist, Bearbeiten). null bei Abbruch.
    /// Neue Playlists sind wie im Web zunächst privat.
    /// </summary>
    public static async Task<PlaylistDetails?> AskDetailsAsync(XamlRoot root, string heading, string primaryText,
        PlaylistDetails? initial = null)
    {
        var title = new TextBox { Header = "Titel", Text = initial?.Title ?? "", MaxLength = 150 };
        var description = new TextBox
        {
            Header = "Beschreibung",
            Text = initial?.Description ?? "",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 96,
            MaxLength = 5000,
        };
        var privacy = new ComboBox { Header = "Sichtbarkeit", HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var p in Enum.GetValues<PlaylistPrivacy>())
            privacy.Items.Add(new ComboBoxItem { Content = PrivacyText(p), Tag = p });
        privacy.SelectedIndex = (int)(initial?.Privacy ?? PlaylistPrivacy.Private);
        var hint = new TextBlock { Style = (Style)Application.Current.Resources["SecondaryTextStyle"], FontSize = 12 };
        void UpdateHint() => hint.Text = privacy.SelectedItem is ComboBoxItem { Tag: PlaylistPrivacy p } ? PrivacyHint(p) : "";
        privacy.SelectionChanged += (_, _) => UpdateHint();
        UpdateHint();

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = heading,
            Content = new StackPanel { Spacing = 12, Width = 380, Children = { title, description, privacy, hint } },
            PrimaryButtonText = primaryText,
            CloseButtonText = "Abbrechen",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = title.Text.Trim().Length > 0,
        };
        title.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = title.Text.Trim().Length > 0;
        title.Loaded += (_, _) => title.Focus(FocusState.Programmatic);

        if (await ShowAsync(dialog) != ContentDialogResult.Primary) return null;
        var chosen = privacy.SelectedItem is ComboBoxItem { Tag: PlaylistPrivacy sel } ? sel : PlaylistPrivacy.Private;
        return new PlaylistDetails(title.Text.Trim(), description.Text.Trim(), chosen);
    }

    public static string PrivacyText(PlaylistPrivacy privacy) => privacy switch
    {
        PlaylistPrivacy.Public => "Öffentlich",
        PlaylistPrivacy.Unlisted => "Nicht gelistet",
        _ => "Privat",
    };

    private static string PrivacyHint(PlaylistPrivacy privacy) => privacy switch
    {
        PlaylistPrivacy.Public => "Uneingeschränkt find- und aufrufbar",
        PlaylistPrivacy.Unlisted => "Für jeden aufrufbar, der den Link hat",
        _ => "Nur für dich aufrufbar",
    };
}
