using System.Runtime.InteropServices;
using System.Text;

namespace DeskBar.Core;

/// <summary>A Windows rectangle in physical pixels. Right and Bottom are just outside it.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct RECT
{
    public int Left, Top, Right, Bottom;
    public readonly int Width => Right - Left;
    public readonly int Height => Bottom - Top;
    public readonly bool Contains(POINT p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
}

/// <summary>A point in physical pixels.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct POINT { public int X, Y; }

/// <summary>
/// Windows functions that .NET and WPF do not offer, with the names and numbers from the Windows headers.
/// Look any of them up on learn.microsoft.com. Keep field order and sizes as they are: Windows reads this memory directly.
/// </summary>
static class Native
{
    // Which value GetWindowLongPtr and SetWindowLongPtr work on.
    public const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
    // Extended window styles: tool windows stay out of Alt+Tab, no-activate windows never take the focus,
    // transparent ones let clicks through.
    public const long WS_EX_TOOLWINDOW = 0x80, WS_EX_APPWINDOW = 0x40000, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TRANSPARENT = 0x20;
    // SetWindowPos: what to leave alone.
    public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    public static readonly IntPtr HWND_TOPMOST = -1;

    public delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr l);
    public delegate bool MonitorEnumProc(IntPtr mon, IntPtr dc, IntPtr rect, IntPtr l);

    [DllImport("user32")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
    [DllImport("user32")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc cb, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFOEX mi);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool EnumDisplayDevices(string? dev, uint i, ref DISPLAY_DEVICE dd, uint flags);
    [DllImport("shcore")] public static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
    [DllImport("user32")] public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int i);
    [DllImport("user32", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int i, IntPtr v);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] public static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hwnd, StringBuilder s, int n);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? title);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
    [DllImport("user32", EntryPoint = "GetClassLongPtrW")] public static extern IntPtr GetClassLongPtr(IntPtr hwnd, int i);
    [DllImport("user32", CharSet = CharSet.Unicode)] public static extern uint RegisterWindowMessage(string s);
    [DllImport("user32")] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32")] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
    [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32")] public static extern bool LockWorkStation();
    [DllImport("user32")] public static extern short GetKeyState(int key);
    [DllImport("user32")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("powrprof")] public static extern bool SetSuspendState(bool hibernate, bool force, bool disableWake);
    // Continuous makes the request last; on its own it withdraws the earlier one.
    public const uint ES_SYSTEM_REQUIRED = 1, ES_DISPLAY_REQUIRED = 2, ES_CONTINUOUS = 0x80000000;
    [DllImport("kernel32")] public static extern uint SetThreadExecutionState(uint flags);
    [DllImport("user32")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WINCOMPATTRDATA data);
    [DllImport("dwmapi")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int v, int size);
    [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int v, int size);
    [DllImport("dwmapi")] public static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref RECT margins);
    [DllImport("shell32")] public static extern IntPtr SHAppBarMessage(uint msg, ref APPBARDATA d);
    [DllImport("kernel32")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
    [DllImport("kernel32")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32")] public static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, uint flags, StringBuilder s, ref int n);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern int GetApplicationUserModelId(IntPtr h, ref int n, StringBuilder s);
    [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr h);
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)]
    public static extern void SHCreateItemFromParsingName(string path, IntPtr ctx, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX { public uint dwLength, dwMemoryLoad; public ulong ullTotalPhys, ullAvailPhys, a, b, c, d, e; }

    [StructLayout(LayoutKind.Sequential)] struct ACCENTPOLICY { public int State, Flags; public uint Color; public int Animation; }
    [StructLayout(LayoutKind.Sequential)] struct WINCOMPATTRDATA { public int Attribute; public IntPtr Data; public int Size; }

    [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm); }

    /// <summary>
    /// Acrylic that stays on while the window is inactive. The documented DWM backdrop turns solid on
    /// inactive windows, and the bar never takes focus.
    /// </summary>
    public static void SetAcrylic(IntPtr hwnd, bool on)
    {
        // State 4 is acrylic and 0 is none. The color is almost clear, as the theme colors the bar itself.
        var policy = new ACCENTPOLICY { State = on ? 4 : 0, Color = 0x01000000 };
        var size = Marshal.SizeOf(policy);
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, ptr, false);
            // 19 is WCA_ACCENT_POLICY.
            var data = new WINCOMPATTRDATA { Attribute = 19, Data = ptr, Size = size };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    /// <summary>Presses and releases a key, as if on the keyboard. 2 means key up.</summary>
    public static void PressKey(byte key)
    {
        keybd_event(key, 0, 0, 0);
        keybd_event(key, 0, 2, 0);
    }

    /// <summary>The kind of window, such as "Progman" for the desktop.</summary>
    public static string ClassName(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
    /// <summary>The window's title; empty if it has none.</summary>
    public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString(); }
}
