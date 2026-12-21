using System.Runtime.InteropServices;
using Microsoft.Win32;
using YtmWindows.App.Services;
using YtmWindows.Core;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Zurück, Wiedergabe/Pause und Weiter in der Fenstervorschau der Taskleiste (4.4): ITaskbarList3-Schaltflächen,
/// Klicks kommen als WM_COMMAND/THBN_CLICKED beim Fenster an. Die Symbole werden ohne Bilddateien selbst gezeichnet.
/// </summary>
public sealed class TaskbarButtons : IDisposable
{
    private const int Previous = 1, PlayPause = 2, Next = 3;
    private const uint WM_COMMAND = 0x0111, THBN_CLICKED = 0x1800;
    private const uint THB_ICON = 2, THB_TOOLTIP = 4, THB_FLAGS = 8;
    private const uint THBF_ENABLED = 0, THBF_DISABLED = 1;
    private const nuint SubclassId = 0x59544D; // "YTM"

    private readonly IntPtr _hwnd;
    private readonly PlaybackService _playback;
    private readonly SubclassProc _proc; // Referenz halten, sonst räumt der GC den Rückruf ab
    private readonly uint _buttonCreatedMessage = RegisterWindowMessage("TaskbarButtonCreated");
    private ITaskbarList3? _taskbar;
    private IntPtr _iconPrevious, _iconPlay, _iconPause, _iconNext;
    private bool _added;

    public TaskbarButtons(IntPtr hwnd, PlaybackService playback)
    {
        _hwnd = hwnd;
        _playback = playback;
        _proc = WndProc;
        SetWindowSubclass(hwnd, _proc, SubclassId, 0);
        playback.PropertyChanged += OnPlaybackChanged;
        TryAdd(); // das Fenster ist meist schon in der Taskleiste; sonst kommt TaskbarButtonCreated
    }

    private void OnPlaybackChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaybackService.IsPlaying) or nameof(PlaybackService.Current)) Update();
    }

    private IntPtr WndProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data)
    {
        if (message == _buttonCreatedMessage) { _added = false; TryAdd(); }
        else if (message == WM_COMMAND && ((uint)wParam >> 16) == THBN_CLICKED)
        {
            switch ((int)((uint)wParam & 0xFFFF))
            {
                case Previous: _playback.Previous(); break;
                case PlayPause: _playback.TogglePlayPause(); break;
                case Next: _playback.Next(); break;
            }
            return IntPtr.Zero;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void TryAdd()
    {
        if (_added) return;
        try
        {
            _taskbar ??= (ITaskbarList3)new CTaskbarList();
            _taskbar.HrInit();
            CreateIcons();
            var buttons = Buttons();
            _taskbar.ThumbBarAddButtons(_hwnd, (uint)buttons.Length, buttons);
            _added = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            Log.Error("Taskleisten-Schaltflächen nicht angelegt", ex);
        }
    }

    private void Update()
    {
        if (!_added || _taskbar is null) return;
        try { _taskbar.ThumbBarUpdateButtons(_hwnd, 3, Buttons()); }
        catch (COMException ex) { Log.Error("Taskleisten-Schaltflächen nicht aktualisiert", ex); }
    }

    private THUMBBUTTON[] Buttons()
    {
        var enabled = _playback.HasTrack ? THBF_ENABLED : THBF_DISABLED;
        return
        [
            Button(Previous, _iconPrevious, Loc.Get("Previous.ToolTipService.ToolTip"), enabled),
            Button(PlayPause, _playback.IsPlaying ? _iconPause : _iconPlay, _playback.IsPlaying ? Loc.Get("Taskbar.Pause") : Loc.Get("Taskbar.Play"), enabled),
            Button(Next, _iconNext, Loc.Get("Next.ToolTipService.ToolTip"), enabled),
        ];
    }

    private static THUMBBUTTON Button(int id, IntPtr icon, string tip, uint flags) => new()
    {
        dwMask = THB_ICON | THB_TOOLTIP | THB_FLAGS,
        iId = (uint)id,
        hIcon = icon,
        szTip = tip,
        dwFlags = flags,
    };

    // ---------- Symbole ----------

    private void CreateIcons()
    {
        if (_iconPlay != IntPtr.Zero) return;
        var size = GetSystemMetrics(49 /* SM_CXSMICON */);
        if (size < 16) size = 16;
        var light = IsLightTaskbar();
        _iconPrevious = Icon(size, light, (0.2, 0.25, 0.3, 0.75), [(0.82, 0.25), (0.82, 0.75), (0.38, 0.5)]);
        _iconNext = Icon(size, light, (0.7, 0.25, 0.8, 0.75), [(0.18, 0.25), (0.18, 0.75), (0.62, 0.5)]);
        _iconPlay = Icon(size, light, null, [(0.3, 0.18), (0.3, 0.82), (0.8, 0.5)]);
        _iconPause = Icon(size, light, (0.24, 0.2, 0.42, 0.8), null, (0.58, 0.2, 0.76, 0.8));
    }

    private static bool IsLightTaskbar()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "SystemUsesLightTheme", 0) is 1;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException) { return false; }
    }

    /// <summary>Einfarbiges Symbol aus bis zu zwei Rechtecken und einem Dreieck, 4×4-fach geglättet.</summary>
    private static IntPtr Icon(int size, bool dark, (double X0, double Y0, double X1, double Y1)? rect,
        (double X, double Y)[]? triangle, (double X0, double Y0, double X1, double Y1)? rect2 = null)
    {
        const int sub = 4;
        var pixels = new byte[size * size * 4];
        byte color = dark ? (byte)0x20 : (byte)0xFF;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var hit = 0;
                for (var sy = 0; sy < sub; sy++)
                    for (var sx = 0; sx < sub; sx++)
                    {
                        var u = (x + (sx + 0.5) / sub) / size;
                        var v = (y + (sy + 0.5) / sub) / size;
                        if (Inside(rect, u, v) || Inside(rect2, u, v) || (triangle is not null && InTriangle(triangle, u, v))) hit++;
                    }
                var alpha = (byte)(hit * 255 / (sub * sub));
                var i = (y * size + x) * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = color; // BGRA, nicht vormultipliziert
                pixels[i + 3] = alpha;
            }
        var color32 = CreateBitmap(size, size, 1, 32, pixels);
        var mask = CreateBitmap(size, size, 1, 1, null);
        var info = new ICONINFO { fIcon = true, hbmColor = color32, hbmMask = mask };
        var icon = CreateIconIndirect(ref info);
        DeleteObject(color32);
        DeleteObject(mask);
        return icon;
    }

    private static bool Inside((double X0, double Y0, double X1, double Y1)? r, double u, double v) =>
        r is { } q && u >= q.X0 && u <= q.X1 && v >= q.Y0 && v <= q.Y1;

    private static bool InTriangle((double X, double Y)[] t, double u, double v)
    {
        static double Side((double X, double Y) a, (double X, double Y) b, double u, double v) =>
            (u - b.X) * (a.Y - b.Y) - (a.X - b.X) * (v - b.Y);
        var d1 = Side(t[0], t[1], u, v);
        var d2 = Side(t[1], t[2], u, v);
        var d3 = Side(t[2], t[0], u, v);
        var negative = d1 < 0 || d2 < 0 || d3 < 0;
        var positive = d1 > 0 || d2 > 0 || d3 > 0;
        return !(negative && positive);
    }

    public void Dispose()
    {
        _playback.PropertyChanged -= OnPlaybackChanged;
        RemoveWindowSubclass(_hwnd, _proc, SubclassId);
        foreach (var icon in new[] { _iconPrevious, _iconPlay, _iconPause, _iconNext })
            if (icon != IntPtr.Zero) DestroyIcon(icon);
        _iconPrevious = _iconPlay = _iconPause = _iconNext = IntPtr.Zero;
    }

    // ---------- Win32 ----------

    private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct THUMBBUTTON
    {
        public uint dwMask;
        public uint iId;
        public uint iBitmap;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szTip;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public uint xHotspot, yHotspot;
        public IntPtr hbmMask, hbmColor;
    }

    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class CTaskbarList;

    // Reihenfolge der Methoden ist die der vtable (ITaskbarList bis ITaskbarList3), nicht ändern
    [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
        void SetProgressState(IntPtr hwnd, int flags);
        void RegisterTab(IntPtr hwndTab, IntPtr hwndMdi);
        void UnregisterTab(IntPtr hwndTab);
        void SetTabOrder(IntPtr hwndTab, IntPtr hwndInsertBefore);
        void SetTabActive(IntPtr hwndTab, IntPtr hwndMdi, uint reserved);
        void ThumbBarAddButtons(IntPtr hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] buttons);
        void ThumbBarUpdateButtons(IntPtr hwnd, uint count, [MarshalAs(UnmanagedType.LPArray)] THUMBBUTTON[] buttons);
    }

    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO info);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitsPerPixel, byte[]? bits);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
}
