using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.Helpers;
using YtmWindows.App.Views;

namespace YtmWindows.App.Controls;

/// <summary>Tabs and section chips of the library, shared by the library grid and its song list (6D.10).</summary>
public sealed partial class LibraryHeader : UserControl
{
    public static readonly DependencyProperty SectionProperty = DependencyProperty.Register(
        nameof(Section), typeof(string), typeof(LibraryHeader), new PropertyMetadata(null, (d, _) => ((LibraryHeader)d).MarkChip()));

    public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register(
        nameof(Actions), typeof(object), typeof(LibraryHeader), new PropertyMetadata(null));

    /// <summary>Tag of the selected chip: playlists, songs, albums, artists or subscriptions.</summary>
    public string? Section
    {
        get => (string?)GetValue(SectionProperty);
        set => SetValue(SectionProperty, value);
    }

    /// <summary>Buttons on the right of the chips.</summary>
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    public LibraryHeader()
    {
        InitializeComponent();
        Ui.UpperCaseTabs(Tabs);
        if (Designs.Get<bool>("YtmPageHeadings"))
        {
            FindName(nameof(Heading));
            Tabs.Visibility = Visibility.Collapsed; // the only tab says the same
        }
        MarkChip();
    }

    private void MarkChip()
    {
        if (Chips is null) return;
        foreach (var chip in Chips.Children.OfType<Button>())
        {
            var selected = Section is not null && Section.Equals(chip.Tag);
            chip.Background = Ui.ChipBackground(selected);
            chip.Foreground = Ui.ChipForeground(selected);
            Connected.SetIsSelected(chip, selected);
        }
    }

    // Each chip is its own place in the history, as the side bar entries were before
    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && tag != Section) ShellPage.Current?.Show(tag);
    }
}
