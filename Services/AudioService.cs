using System.Runtime.InteropServices;

namespace Dock.Services;

/// <summary>
/// Controla o volume do dispositivo de saída padrão via Core Audio (WASAPI).
/// </summary>
public sealed class AudioService : IDisposable
{
    private IMMDeviceEnumerator? _enumerator;
    private IAudioEndpointVolume? _volume;
    private bool _failed;

    public bool IsAvailable => EnsureVolume() != null;

    public (int Percent, bool Muted) GetState()
    {
        IAudioEndpointVolume? volume = EnsureVolume();
        if (volume == null) return (0, false);

        try
        {
            if (volume.GetMasterVolumeLevelScalar(out float level) != 0) return (0, false);
            volume.GetMute(out bool muted);
            return ((int)Math.Round(level * 100), muted);
        }
        catch
        {
            return (0, false);
        }
    }

    public void SetPercent(int percent)
    {
        IAudioEndpointVolume? volume = EnsureVolume();
        if (volume == null) return;

        try
        {
            percent = Math.Clamp(percent, 0, 100);
            Guid context = Guid.Empty;
            volume.SetMasterVolumeLevelScalar(percent / 100f, ref context);

            // Volume acima de zero desfaz o mudo, como no Windows.
            if (percent > 0 && volume.GetMute(out bool muted) == 0 && muted)
                volume.SetMute(false, ref context);
        }
        catch
        {
            // melhor esforço
        }
    }

    public void ToggleMute()
    {
        IAudioEndpointVolume? volume = EnsureVolume();
        if (volume == null) return;

        try
        {
            if (volume.GetMute(out bool muted) != 0) return;
            Guid context = Guid.Empty;
            volume.SetMute(!muted, ref context);
        }
        catch
        {
            // melhor esforço
        }
    }

    public void ToggleMute(bool muted)
    {
        IAudioEndpointVolume? volume = EnsureVolume();
        if (volume == null) return;

        try
        {
            Guid context = Guid.Empty;
            volume.SetMute(muted, ref context);
        }
        catch
        {
            // melhor esforço
        }
    }

    private IAudioEndpointVolume? EnsureVolume()
    {
        if (_volume != null) return _volume;
        if (_failed) return null;

        try
        {
            _enumerator ??= (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

            if (_enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 0 /* eConsole */, out IMMDevice? device) != 0 ||
                device == null)
            {
                _failed = true;
                return null;
            }

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 0x17 /* CLSCTX_ALL */, IntPtr.Zero, out object? obj) != 0 ||
                obj is not IAudioEndpointVolume volume)
            {
                _failed = true;
                return null;
            }

            _volume = volume;
            return volume;
        }
        catch
        {
            _failed = true;
            return null;
        }
    }

    public void Dispose()
    {
        if (_volume != null && Marshal.IsComObject(_volume))
            Marshal.ReleaseComObject(_volume);
        if (_enumerator != null && Marshal.IsComObject(_enumerator))
            Marshal.ReleaseComObject(_enumerator);

        _volume = null;
        _enumerator = null;
    }

    // -----------------------------------------------------------------
    // Interop Core Audio
    // -----------------------------------------------------------------

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice? device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IntPtr client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object? iface);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
        [PreserveSig] int VolumeStepUp(ref Guid eventContext);
        [PreserveSig] int VolumeStepDown(ref Guid eventContext);
        [PreserveSig] int QueryHardwareSupport(out uint mask);
        [PreserveSig] int GetVolumeRange(out float min, out float max, out float increment);
    }
}
