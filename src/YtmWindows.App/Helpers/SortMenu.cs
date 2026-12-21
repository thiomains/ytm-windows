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
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, Loc.Get("Menu.Sort"));
    }

    /// <summary>The same choices as a submenu (the ⋮ menu of a list page); null when there is nothing to sort.</summary>
    public static MenuFlyoutSubItem? SubItem(IReadOnlyList<SortOption> sorts, Action<SortOption> choose)
    {
        if (sorts.Count == 0) return null;
        var sub = new MenuFlyoutSubItem { Text = Loc.Get("Menu.Sort"), Icon = new FontIcon { Glyph = "\uE8CB" } };
        foreach (var sort in sorts)
        {
            var item = new RadioMenuFlyoutItem { Text = sort.Title, GroupName = "sort", IsChecked = sort.IsSelected };
            item.Click += (_, _) => { if (!sort.IsSelected) choose(sort); };
            sub.Items.Add(item);
        }
        return sub;
    }
}
