using System.Runtime.InteropServices;
using YtmWindows.Core.Playback;

namespace YtmWindows.App.Services;

/// <summary>
/// The audio sessions of this process on all output devices. MediaPlayer does not give access to its own, so they are
/// looked up with the Core Audio API.
/// </summary>
internal static class AudioSessions
{
    private const int Render = 0, ActiveDevices = 1, AllContexts = 23;

    /// <exception cref="COMException">A device was taken away in the meantime.</exception>
    public static List<IMixerSession> OfThisProcess()
    {
        var found = new List<IMixerSession>();
        ((IMMDeviceEnumerator)new MMDeviceEnumerator()).EnumAudioEndpoints(Render, ActiveDevices, out var devices);
        devices.GetCount(out var deviceCount);
        for (uint d = 0; d < deviceCount; d++)
        {
            devices.Item(d, out var device);
            var iid = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref iid, AllContexts, IntPtr.Zero, out var manager);
            ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
            sessions.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                sessions.GetSession(i, out var session);
                var control = (IAudioSessionControl2)session;
                control.GetProcessId(out var processId);
                if (processId != Environment.ProcessId) continue;
                control.GetSessionInstanceIdentifier(out var id);
                found.Add(new Session(id, (ISimpleAudioVolume)session));
            }
        }
        return found;
    }

    private sealed class Session(string id, ISimpleAudioVolume volume) : IMixerSession
    {
        public string Id => id;

        public double Volume
        {
            get { volume.GetMasterVolume(out var level); return level; }
            set { var context = Guid.Empty; volume.SetMasterVolume((float)value, ref context); }
        }
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    // The order of the methods is the one of the vtable, do not change it. Methods after the last one used are left out.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        void GetCount(out uint count);
        void Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState();
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
        void GetProcessId(out uint processId);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, ref Guid context);
        void GetMasterVolume(out float level);
    }
}
