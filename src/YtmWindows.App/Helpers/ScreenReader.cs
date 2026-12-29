using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace YtmWindows.App.Helpers;

/// <summary>Whether a program reads the screen out. It can move the focus without a key that the app could see.</summary>
public static class ScreenReader
{
    public static bool IsRunning => HasFlag || IsNarratorRunning;

    /// <summary>Screen readers such as NVDA and JAWS set this for as long as they run.</summary>
    private static bool HasFlag => SystemParametersInfo(SPI_GETSCREENREADER, 0, out var isOn, 0) && isOn != 0;

    /// <summary>
    /// Narrator does not set the flag (https://learn.microsoft.com/windows/win32/winauto/screen-reader-parameter), but notes in the
    /// registry that it runs. The note would stay behind after a crash, hence the look at the process.
    /// </summary>
    private static bool IsNarratorRunning
    {
        get
        {
            if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Narrator\NoRoam", "RunningState", 0) is not 1) return false;
            var processes = Process.GetProcessesByName("Narrator");
            foreach (var process in processes) process.Dispose();
            return processes.Length > 0;
        }
    }

    private const uint SPI_GETSCREENREADER = 0x46;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint size, out int isOn, uint flags);
}
