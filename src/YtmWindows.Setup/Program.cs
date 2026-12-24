using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace YtmWindows.Setup;

/// <summary>
/// One program for both: the installer people download, and Uninstall.exe in the folder of the app, which is the same
/// without the app inside.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Windows shows a box of its own when a program cannot be started. As an error it ends up in our window instead.
        // Programs started from here inherit the setting.
        const uint SEM_FAILCRITICALERRORS = 1;
        SetErrorMode(SEM_FAILCRITICALERRORS);

        if (args.Length == 2 && args[0] == "--uninstall")
        {
            new Application().Run(new UninstallWindow(args[1]));
            return 0;
        }
        if (Path.GetFileName(Process.GetCurrentProcess().MainModule.FileName).Equals(UninstallEntry.FileName, StringComparison.OrdinalIgnoreCase))
        {
            Uninstaller.ContinueInCopy();
            return 0;
        }
        if (args.Any(a => a is "--silent" or "-s"))
            return Installer.RunSilently(string.Join(" ", args.Select(a => a.Contains(' ') ? $"\"{a.TrimEnd('\\')}\"" : a)));

        new Application().Run(new SetupWindow());
        return 0;
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
