using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using YtmWindows.App.ViewModels;

namespace YtmWindows.App.Helpers;

/// <summary>Keys on the focused song row of a list.</summary>
public static class RowKeys
{
    /// <summary>
    /// Enter plays the focused row. A list marks Enter as handled itself, so a plain <c>KeyDown</c> handler never sees
    /// it; the buttons inside a row keep their own Enter.
    /// </summary>
    public static void PlayOnEnter(ListView list, Action<TrackItemViewModel> play) =>
        list.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown) return;
            if (e.OriginalSource is not SelectorItem { Content: TrackItemViewModel item }) return;
            e.Handled = true;
            play(item);
        }), handledEventsToo: true);
}
