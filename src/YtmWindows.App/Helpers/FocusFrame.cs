using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace YtmWindows.App.Helpers;

/// <summary>
/// The frame around the focused control belongs to the keyboard, like <c>:focus-visible</c> on the web: it shows once a
/// key has moved the focus and goes with the next press of a mouse button. XAML alone also draws it when the focus is set
/// after a click, for example by a program that controls the window.
/// </summary>
public static class FocusFrame
{
    private static readonly VirtualKey[] MovingKeys =
    [
        VirtualKey.Tab, VirtualKey.Up, VirtualKey.Down, VirtualKey.Left, VirtualKey.Right,
        VirtualKey.Home, VirtualKey.End, VirtualKey.PageUp, VirtualKey.PageDown,
    ];

    private static bool _byKeyboard;
    /// <summary>The last key that came to the window is one that moves the focus. Of Alt+Tab only Alt gets here.</summary>
    private static bool _keyMoves;

    /// <summary>
    /// The mouse was used last. Not the opposite of the above: a screen reader presses buttons without a key that the app could see.
    /// </summary>
    public static bool IsByPointer { get; private set; }

    /// <summary>
    /// The focus is only where it is because of a click: no key has moved it since. Unlike <see cref="IsByPointer"/> this stays while
    /// other keys are pressed, and while the user is in another program.
    /// </summary>
    public static bool IsLeftByPointer { get; private set; }

    /// <summary>Call once, for the content of the main window. The focus events cover menus, dialogs and other windows, too.</summary>
    public static void Attach(UIElement root)
    {
        root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) =>
        {
            _byKeyboard = _keyMoves = false;
            IsByPointer = IsLeftByPointer = true;
            if (root.XamlRoot is { } xamlRoot) Hide(FocusManager.GetFocusedElement(xamlRoot));
        }), handledEventsToo: true);
        root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, _) => IsByPointer = false), handledEventsToo: true);

        root.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, e) =>
            _keyMoves = e.Key is VirtualKey.F6 || MovingKeys.Contains(e.Key)), handledEventsToo: true);

        FocusManager.GettingFocus += (_, e) =>
        {
            if (_keyMoves || e.InputDevice is FocusInputDeviceKind.GameController) IsLeftByPointer = false;
            if (e.InputDevice is FocusInputDeviceKind.GameController || MovingKeys.Any(IsDown)) _byKeyboard = true;
            else if (e.InputDevice is FocusInputDeviceKind.Mouse or FocusInputDeviceKind.Touch or FocusInputDeviceKind.Pen) _byKeyboard = false;
        };
        FocusManager.GotFocus += (_, e) =>
        {
            if (!_byKeyboard) Hide(e.NewFocusedElement);
        };
    }

    // Text fields show their focus with the border and the caret, and never draw the frame
    private static void Hide(object? focused)
    {
        if (focused is UIElement { FocusState: FocusState.Keyboard } element and not (TextBox or PasswordBox or RichEditBox))
            element.Focus(FocusState.Pointer);
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
