using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Helpers;

/// <summary>Titel, Beschreibung und Sichtbarkeit einer Playlist, wie der Nutzer sie im Dialog eingibt.</summary>
public sealed record PlaylistDetails(string Title, string Description, PlaylistPrivacy Privacy);

/// <summary>Ergebnis von „Bearbeiten“: neue Angaben und, falls mitgeschickt, der neue Seitenkopf.</summary>
public sealed record EditedPlaylist(PlaylistEditInfo Edit, TrackListHeader? Header);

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
        ApplyLook(dialog);
        try { return await dialog.ShowAsync(); }
        finally { _open = false; }
    }

    public static bool IsOpen => _open;

    /// <summary>
    /// YouTube Music look for a dialog. A dialog made in code does not pick up implicit styles or theme overrides
    /// from the app resources, so the style, the colours and the corners are set on the dialog itself.
    /// </summary>
    private static void ApplyLook(ContentDialog dialog)
    {
        dialog.Style = (Style)Application.Current.Resources["YtmContentDialogStyle"];
        var surface = (Brush)Application.Current.Resources["YtmSurfaceBrush"];
        dialog.Resources["ContentDialogBackground"] = surface;
        dialog.Resources["ContentDialogTopOverlay"] = surface;
        dialog.Resources["ContentDialogBorderBrush"] = new SolidColorBrush(Colors.Transparent);
        dialog.Resources["ContentDialogSeparatorBorderBrush"] = new SolidColorBrush(Colors.Transparent);
        // What scrolls in a dialog reaches no rounded corner, so the scroll bar can use the full height (Islands)
        dialog.Resources["ScrollBarTopGap"] = dialog.Resources["ScrollBarBottomGap"] = 4.0;
        // Its fields and buttons
        dialog.Resources["ControlCornerRadius"] = Designs.Get<CornerRadius>("YtmControlRadius");
        dialog.Resources["TextControlThemeMinHeight"] = Designs.Get<double>("DialogFieldHeight");
        dialog.Resources["TextControlThemePadding"] = Designs.Get<Thickness>("DialogFieldPadding");
        // Set on the buttons themselves: the default one gets another style from the template
        dialog.Loaded += (_, _) =>
        {
            foreach (var button in Ui.Descendants<Button>(dialog))
                if (button.Name is "PrimaryButton" or "SecondaryButton" or "CloseButton") button.MinHeight = Designs.Get<double>("DialogButtonHeight");
        };
        // Fields in the dialog: light fill without the Fluent bottom line, a thin white edge while typing (6D.13)
        var fill = (Brush)Application.Current.Resources["YtmFill10Brush"];
        var none = new SolidColorBrush(Colors.Transparent);
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "ComboBoxBackground", "ComboBoxBackgroundPointerOver" })
            dialog.Resources[key] = fill;
        dialog.Resources["TextControlBackgroundFocused"] = surface;
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlElevationBorderBrush", "ComboBoxBorderBrush", "ComboBoxBorderBrushPointerOver" })
            dialog.Resources[key] = none;
        dialog.Resources["TextControlBorderBrushFocused"] = dialog.Resources["TextControlElevationBorderFocusedBrush"] =
            (Brush)Application.Current.Resources["YtmStroke20Brush"];
    }

    /// <summary>
    /// Fragt Titel, Beschreibung und Sichtbarkeit ab (Neue Playlist, Bearbeiten). null bei Abbruch.
    /// Neue Playlists sind wie im Web zunächst privat.
    /// </summary>
    public static async Task<PlaylistDetails?> AskDetailsAsync(XamlRoot root, string heading, string primaryText,
        PlaylistDetails? initial = null)
    {
        var title = new TextBox { Header = Loc.Get("Dialog.TitleField"), Text = initial?.Title ?? "", MaxLength = 150 };
        var description = new TextBox
        {
            Header = Loc.Get("Dialog_Description"),
            Text = initial?.Description ?? "",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 64 + Designs.Get<double>("DialogFieldHeight"), // its label and one line more than the title
            MaxLength = 5000,
        };
        var privacy = new ComboBox { Header = Loc.Get("Dialog_Visibility"), HorizontalAlignment = HorizontalAlignment.Stretch };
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
            CloseButtonText = Loc.Get("Dialog.Cancel"),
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
        PlaylistPrivacy.Public => Loc.Get("Privacy.Public"),
        PlaylistPrivacy.Unlisted => Loc.Get("Privacy.Unlisted"),
        _ => Loc.Get("Privacy.Private"),
    };

    private static string PrivacyHint(PlaylistPrivacy privacy) => privacy switch
    {
        PlaylistPrivacy.Public => Loc.Get("Privacy.PublicHint"),
        PlaylistPrivacy.Unlisted => Loc.Get("Privacy.UnlistedHint"),
        _ => Loc.Get("Privacy.PrivateHint"),
    };

    /// <summary>Was im Dialog „Zu Playlist hinzufügen“ gewählt wurde: eine Playlist oder „Neue Playlist“.</summary>
    public sealed record AddChoice(PlaylistTarget? Target, bool CreateNew);

    /// <summary>
    /// Dialog „Zu Playlist hinzufügen“: Liste der eigenen Playlists (Cover, Titel, Anzahl) und „Neue Playlist“.
    /// Ein Klick wählt und schließt. null bei Abbruch.
    /// </summary>
    public static async Task<AddChoice?> PickPlaylistAsync(XamlRoot root, IReadOnlyList<PlaylistTarget> targets)
    {
        AddChoice? choice = null;
        var dialog = new ContentDialog { XamlRoot = root, Title = Loc.Get("Menu.AddToPlaylist"), CloseButtonText = Loc.Get("Dialog.Cancel") };

        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.None,
            IsItemClickEnabled = true,
            MaxHeight = 420,
            Width = 380,
            Padding = Designs.Get<Thickness>("YtmDialogScrollPadding"),
            Margin = Designs.Get<Thickness>("YtmDialogScrollMargin"),
        };
        foreach (var target in targets) list.Items.Add(TargetRow(target));
        list.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is FrameworkElement { Tag: PlaylistTarget t })
            {
                choice = new AddChoice(t, false);
                dialog.Hide();
            }
        };

        var create = new Button { HorizontalAlignment = HorizontalAlignment.Left, MinHeight = Designs.Get<double>("DialogButtonHeight") };
        AutomationProperties.SetName(create, Loc.Get("NewPlaylist.Text"));
        create.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { new FontIcon { Glyph = "\uE710", FontSize = 14 }, new TextBlock { Text = Loc.Get("NewPlaylist.Text") } },
        };
        create.Click += (_, _) =>
        {
            choice = new AddChoice(null, true);
            dialog.Hide();
        };

        dialog.Content = new StackPanel { Spacing = 12, Children = { create, list } };
        await ShowAsync(dialog);
        return choice;
    }

    private static Grid TargetRow(PlaylistTarget target)
    {
        var row = new Grid { Tag = target, ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cover = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = Designs.Get<CornerRadius>("YtmCoverSmallRadius"),
            Background = (Brush)Application.Current.Resources["ControlFillColorSecondaryBrush"],
            Child = new Image { Source = Ui.Image(Thumbnails.Best(target.Thumbnails, 88), 44), Stretch = Stretch.UniformToFill },
        };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = target.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!string.IsNullOrEmpty(target.Subtitle))
            text.Children.Add(new TextBlock
            {
                Text = target.Subtitle,
                FontSize = 12,
                Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
            });
        Grid.SetColumn(text, 1);
        row.Children.Add(cover);
        row.Children.Add(text);
        AutomationProperties.SetName(row, target.Title);
        return row;
    }

    /// <summary>Rückfrage, wenn der Titel schon in der Playlist steht (Hinweis des Webs). true = trotzdem hinzufügen.</summary>
    public static async Task<bool> ConfirmDuplicateAsync(XamlRoot root, string? message, string playlistTitle)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = playlistTitle,
            Content = new TextBlock { Text = message ?? Loc.Get("Dialog.AlreadyInPlaylist"), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Loc.Get("Dialog.AddAnyway"),
            CloseButtonText = Loc.Get("Dialog.Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }
}
