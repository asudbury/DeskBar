using System.Runtime.InteropServices;

namespace DeskBar.Core;

/// <summary>Volume of the default output device (Core Audio).</summary>
static class Audio
{
    /// <summary>Asked for each time, because the default device changes when headphones are plugged in.</summary>
    static IAudioEndpointVolume? Endpoint()
    {
        try
        {
            var e = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            // 0 is output, 1 is the device for music and video.
            if (e.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            // 23 is CLSCTX_ALL: any way of creating the object will do.
            return device.Activate(ref iid, 23, 0, out var o) == 0 ? (IAudioEndpointVolume)o : null;
        }
        catch (COMException) { return null; }
    }

    /// <summary>Null when there is no output device.</summary>
    public static (double Level, bool Muted)? Get()
    {
        if (Endpoint() is not { } v) return null;
        return v.GetMasterVolumeLevelScalar(out var level) == 0 && v.GetMute(out var mute) == 0 ? (level, mute) : null;
    }

    /// <summary>0 is silent, 1 is the loudest.</summary>
    public static void SetLevel(double level) { var g = Guid.Empty; Endpoint()?.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), ref g); }
    public static void SetMute(bool mute) { var g = Guid.Empty; Endpoint()?.SetMute(mute, ref g); }

    // The Windows interfaces themselves. Each call returns 0 when it worked (PreserveSig), instead of throwing.
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] internal class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int Item(int i, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    // Methods must stay in vtable order; unused ones only hold their place.
    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr n);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr n);
        [PreserveSig] int GetChannelCount(out uint n);
        [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float db);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint ch, float db, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint ch, out float db);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
