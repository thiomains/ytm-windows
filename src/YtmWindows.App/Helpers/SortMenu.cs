using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.Core.Models;

namespace YtmWindows.App.Helpers;

/// <summary>Sortier-Knopf der Mediathek-Seiten (3C.3): zeigt die gewählte Sortierung, das Menü listet alle.</summary>
public static class SortMenu
{
    /// <summary>Befüllt den Knopf neu; ohne Sortierungen (z. B. beim Laden oder bei leerer Liste) ist er unsichtbar.</summary>
    public static void Fill(DropDownButton button, IReadOnlyList<SortOption> sorts, Action<SortOption> choose)
    {
        button.Visibility = sorts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (sorts.Count == 0) return;
        button.Content = (sorts.FirstOrDefault(s => s.IsSelected) ?? sorts[0]).Title;
        var flyout = new MenuFlyout();
        foreach (var sort in sorts)
        {
            var item = new RadioMenuFlyoutItem { Text = sort.Title, GroupName = "sort", IsChecked = sort.IsSelected };
            item.Click += (_, _) => { if (!sort.IsSelected) choose(sort); };
            flyout.Items.Add(item);
        }
        button.Flyout = flyout;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, "Sortieren");
    }
}
