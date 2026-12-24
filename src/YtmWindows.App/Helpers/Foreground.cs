using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Brings a window to the front after an update. The updater starts the app from the background, and Windows only lets a
/// program come to the front that the user has just used; the window would open behind all others.
/// </summary>
public static class Foreground
{
    public static void Take(Window window)
    {
        // An empty mouse event moves and clicks nothing, but makes this the program with the latest input
        var nothing = new Input { Type = INPUT_MOUSE };
        SendInput(1, ref nothing, Marshal.SizeOf<Input>());
        SetForegroundWindow(Win32Interop.GetWindowFromWindowId(window.AppWindow.Id));
    }

    private const uint INPUT_MOUSE = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, ref Input input, int size);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);
}
