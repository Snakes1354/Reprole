using System.Runtime.InteropServices;

namespace Reprole.Services;

/// <summary>
/// Mutes and unmutes Roblox clients through Windows' per-app volume (the same switch as in
/// the Volume Mixer). Only clients that Reprole muted are ever unmuted again.
/// </summary>
public sealed class AudioMuter : IDisposable
{
    private readonly HashSet<int> _mutedByUs = new();
    private IMMDeviceEnumerator? _enumerator;

    /// <summary>Mutes the given clients and unmutes every other client that Reprole muted.</summary>
    public void Apply(ICollection<int> robloxPids, ICollection<int> pidsToMute)
    {
        foreach (var (pid, volume) in RobloxSessions(robloxPids))
        {
            var mute = pidsToMute.Contains(pid);
            if (mute)
            {
                volume.SetMute(true, Guid.Empty);
                _mutedByUs.Add(pid);
            }
            else if (_mutedByUs.Contains(pid))
            {
                volume.SetMute(false, Guid.Empty);
            }
        }
        _mutedByUs.IntersectWith(pidsToMute);
    }

    /// <summary>Unmutes everything Reprole muted.</summary>
    public void RestoreAll()
    {
        if (_mutedByUs.Count == 0) return;
        try
        {
            foreach (var (pid, volume) in RobloxSessions(_mutedByUs.ToList()))
                volume.SetMute(false, Guid.Empty);
        }
        catch (Exception) { /* no audio device */ }
        _mutedByUs.Clear();
    }

    public void Dispose() => RestoreAll();

    private List<(int Pid, ISimpleAudioVolume Volume)> RobloxSessions(ICollection<int> pids)
    {
        var result = new List<(int, ISimpleAudioVolume)>();
        _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
        _enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out var device);

        var iid = typeof(IAudioSessionManager2).GUID;
        device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var obj);
        var manager = (IAudioSessionManager2)obj;
        manager.GetSessionEnumerator(out var sessions);
        sessions.GetCount(out var count);

        for (var i = 0; i < count; i++)
        {
            try
            {
                sessions.GetSession(i, out var control);
                control.GetProcessId(out var pid);
                if (pids.Contains((int)pid) && control is ISimpleAudioVolume volume)
                    result.Add(((int)pid, volume));
            }
            catch (COMException) { /* session went away */ }
        }
        return result;
    }

    // ----- Core Audio COM interop -----

    private const int CLSCTX_ALL = 0x17;

    private enum EDataFlow { Render = 0 }
    private enum ERole { Multimedia = 1 }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IntPtr devices);
        void GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl(IntPtr sessionGuid, int flags, out IntPtr control);
        void GetSimpleAudioVolume(IntPtr sessionGuid, int flags, out IntPtr volume);
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        // IAudioSessionControl
        void GetState(out int state);
        void GetDisplayName(out IntPtr name);
        void SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid context);
        void GetIconPath(out IntPtr path);
        void SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid context);
        void GetGroupingParam(out Guid group);
        void SetGroupingParam(ref Guid group, ref Guid context);
        void RegisterAudioSessionNotification(IntPtr client);
        void UnregisterAudioSessionNotification(IntPtr client);
        // IAudioSessionControl2
        void GetSessionIdentifier(out IntPtr id);
        void GetSessionInstanceIdentifier(out IntPtr id);
        void GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, [MarshalAs(UnmanagedType.LPStruct)] Guid context);
        void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, [MarshalAs(UnmanagedType.LPStruct)] Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
