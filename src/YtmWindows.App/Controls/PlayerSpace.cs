using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace YtmWindows.App.Controls;

/// <summary>
/// Empty space at the end of scrolling content, as high as the player bar that floats over it, so that the last entry
/// can be scrolled clear of the bar. Zero in designs whose bar stands below the page.
/// </summary>
public sealed partial class PlayerSpace : Grid
{
    private static double _size;
    private static event Action? Changed;

    /// <summary>Set by the shell when the player bar comes, goes or changes its height.</summary>
    public static double Size
    {
        get => _size;
        set
        {
            if (_size == value) return;
            _size = value;
            Changed?.Invoke();
        }
    }

    public PlayerSpace()
    {
        IsHitTestVisible = false;
        Height = Size;
        Loaded += (_, _) => { Changed -= Apply; Changed += Apply; Apply(); };
        Unloaded += (_, _) => Changed -= Apply;
    }

    private void Apply() => Height = Size;
}
