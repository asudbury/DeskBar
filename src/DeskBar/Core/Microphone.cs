using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace DeskBar.Core;

/// <param name="Found">There is a microphone.</param>
/// <param name="Muted">Every microphone is muted, so nothing can hear you.</param>
/// <param name="MainMuted">The microphone apps use by default is muted, whatever the others are.</param>
/// <param name="Apps">Programs recording right now.</param>
sealed record MicState(bool Found, bool Muted, bool MainMuted, IReadOnlyList<string> Apps);

/// <summary>
/// Mutes every connected microphone at once: an app may be using one that is not the Windows default.
/// One reader serves every display. Call from the UI thread.
/// </summary>
static class Microphone
{
    // Core Audio's numbers: recording devices, plugged in and switched on, and CLSCTX_ALL.
    const int Capture = 1, Active = 1, AllContexts = 23;

    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(1) };
    // Readings run in the background; only one may touch the microphones and the sets below at a time.
    static readonly Lock Gate = new();
    static event Action? Listeners;
    static bool _busy;
    // The number of the newest reading shown. Readings can finish out of order, and an old one must not win.
    static long _shown;

    // Guarded by Gate.
    static readonly HashSet<string> Silenced = []; // muted by DeskBar, so unmuting leaves alone what was muted before
    static readonly HashSet<string> Owed = []; // muted by DeskBar but unplugged when the rest were unmuted; Windows keeps them muted
    static HashSet<string>? _held; // while muted from here: the microphones already dealt with
    static readonly Dictionary<uint, string> Names = [];
    static long _reads;

    /// <summary>The last reading; null until the first one.</summary>
    public static MicState? State { get; private set; }

    static Microphone() => Timer.Tick += (_, _) => { if (!_busy) _ = Run(false); };

    /// <summary>Calls back after each reading. The microphones are only watched while someone listens.</summary>
    public static void Subscribe(Action changed)
    {
        Listeners += changed;
        if (!Timer.IsEnabled) { Timer.Start(); _ = Run(false); }
    }

    public static void Unsubscribe(Action changed)
    {
        Listeners -= changed;
        if (Listeners is null) Timer.Stop();
    }

    /// <summary>Mutes all microphones, or unmutes when all are muted. Returns what Windows then says, or null if that failed.</summary>
    public static Task<MicState?> Toggle() => Run(true);

    /// <summary>Reads in the background, as audio calls can be slow, then tells the listeners on the UI thread.</summary>
    static async Task<MicState?> Run(bool toggle)
    {
        _busy = true;
        try
        {
            var (number, state) = await Task.Run(() => Read(toggle));
            if (number < _shown) return State; // a click finished after this reading began
            _shown = number;
            State = state;
            Listeners?.Invoke();
            return state;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or UnauthorizedAccessException) { Log.Write("The microphone could not be read", e); return null; }
        finally { _busy = false; }
    }

    /// <summary>One microphone during a reading.</summary>
    sealed record Mic(string Id, Audio.IMMDevice Device, Audio.IAudioEndpointVolume Volume)
    {
        public bool Muted { get; private set; } = IsMuted(Volume);

        public void Mute(bool mute)
        {
            if (Muted == mute) return;
            var g = Guid.Empty;
            Volume.SetMute(mute, ref g);
            Muted = IsMuted(Volume); // what Windows says, not what was asked
        }

        // When unsure, say it is on.
        static bool IsMuted(Audio.IAudioEndpointVolume v) => v.GetMute(out var m) == 0 && m;
    }

    /// <summary>Switches the mute if asked, otherwise keeps it in place, and returns the state with the reading's number.</summary>
    static (long, MicState) Read(bool toggle)
    {
        lock (Gate)
        {
            var mics = new List<Mic>();
            try
            {
                var devices = (Audio.IMMDeviceEnumerator)new Audio.MMDeviceEnumerator();
                Collect(devices, mics);
                // Windows has separate defaults for recording (0) and for calls (2).
                string? main = DefaultId(devices, 0), calls = DefaultId(devices, 2);
                Marshal.ReleaseComObject(devices);

                if (toggle)
                {
                    if (mics.Count > 0 && mics.All(m => m.Muted)) Unmute(mics, main, calls);
                    else
                    {
                        Silenced.UnionWith(Owed);
                        Owed.Clear();
                        foreach (var m in mics) Silence(m);
                        _held = [.. mics.Select(m => m.Id)];
                    }
                }
                else if (_held is not null)
                {
                    _held.IntersectWith(mics.Select(m => m.Id));
                    if (mics.Any(m => _held.Contains(m.Id) && !m.Muted)) _held = null; // unmuted in Windows or another app
                    else foreach (var m in mics) if (_held.Add(m.Id)) Silence(m); // plugged in while muted
                }
                else foreach (var m in mics) if (Owed.Remove(m.Id)) m.Mute(false); // back after the rest were unmuted

                var apps = mics.SelectMany(m => Recording(m.Device)).Distinct().ToList();
                if (apps.Count == 0) Names.Clear();
                return (++_reads, new MicState(mics.Count > 0, mics.Count > 0 && mics.All(m => m.Muted),
                    mics.Any(m => m.Muted && (m.Id == main || m.Id == calls)), apps));
            }
            finally { foreach (var m in mics) { Marshal.ReleaseComObject(m.Volume); Marshal.ReleaseComObject(m.Device); } }
        }
    }

    /// <summary>Mutes one and remembers that DeskBar did it.</summary>
    static void Silence(Mic m)
    {
        if (m.Muted) return;
        m.Mute(true);
        Silenced.Add(m.Id);
    }

    /// <summary>Unmutes what DeskBar muted, and always the default microphones, so that you can be heard.</summary>
    static void Unmute(List<Mic> mics, string? main, string? calls)
    {
        // Nothing remembered means they were muted before DeskBar started.
        foreach (var m in mics)
            if (Silenced.Count == 0 || Silenced.Contains(m.Id) || Owed.Contains(m.Id) || m.Id == main || m.Id == calls) m.Mute(false);
        Owed.UnionWith(Silenced);
        Owed.ExceptWith(mics.Select(m => m.Id));
        Silenced.Clear();
        _held = null;
    }

    /// <summary>Adds every connected microphone to the list. <see cref="Read"/> releases them.</summary>
    static void Collect(Audio.IMMDeviceEnumerator devices, List<Mic> mics)
    {
        Marshal.ThrowExceptionForHR(devices.EnumAudioEndpoints(Capture, Active, out var list));
        list.GetCount(out var count);
        for (var i = 0; i < count; i++)
        {
            if (list.Item(i, out var device) != 0) continue;
            var iid = typeof(Audio.IAudioEndpointVolume).GUID;
            if (device.GetId(out var id) == 0 && device.Activate(ref iid, AllContexts, 0, out var o) == 0) mics.Add(new Mic(id, device, (Audio.IAudioEndpointVolume)o));
            else Marshal.ReleaseComObject(device);
        }
        Marshal.ReleaseComObject(list);
    }

    /// <summary>The id of a default microphone; null if there is none.</summary>
    static string? DefaultId(Audio.IMMDeviceEnumerator devices, int role)
    {
        if (devices.GetDefaultAudioEndpoint(Capture, role, out var device) != 0) return null;
        var found = device.GetId(out var id) == 0 ? id : null;
        Marshal.ReleaseComObject(device);
        return found;
    }

    /// <summary>Names of the programs using this microphone now.</summary>
    static List<string> Recording(Audio.IMMDevice device)
    {
        var apps = new List<string>();
        var iid = typeof(IAudioSessionManager2).GUID;
        if (device.Activate(ref iid, AllContexts, 0, out var o) != 0) return apps;
        var manager = (IAudioSessionManager2)o;
        if (manager.GetSessionEnumerator(out var sessions) == 0)
        {
            sessions.GetCount(out var count);
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0) continue;
                if (session.GetState(out var state) == 0 && state == Active) { session.GetProcessId(out var pid); apps.Add(Name(pid)); }
                Marshal.ReleaseComObject(session);
            }
            Marshal.ReleaseComObject(sessions);
        }
        Marshal.ReleaseComObject(manager);
        return apps;
    }

    /// <summary>A program's name as people know it, such as "Zoom Meetings" rather than "Zoom".</summary>
    static string Name(uint pid)
    {
        if (Names.TryGetValue(pid, out var known)) return known;
        var name = "an app";
        try
        {
            using var p = Process.GetProcessById((int)pid);
            name = p.ProcessName;
            if (p.MainModule?.FileVersionInfo.FileDescription is { } d && !string.IsNullOrWhiteSpace(d)) name = d.Trim();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or IOException) { }
        return Names[pid] = name;
    }

    // Methods must stay in vtable order; unused ones only hold their place.
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr id, int flags, out IntPtr session);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr id, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int GetSession(int i, out IAudioSessionControl2 session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr ctx);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr ctx);
        [PreserveSig] int GetGroupingParam(out Guid id);
        [PreserveSig] int SetGroupingParam(IntPtr id, IntPtr ctx);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr n);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
    }
}
