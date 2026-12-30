using System.Runtime.InteropServices;

namespace DeskBar.Core;

/// <param name="Id">Device path of the display and its port; survives reboots, unlike \\.\DISPLAYn.</param>
/// <param name="Number">Position from left to right, starting at 1.</param>
public sealed record MonitorInfo(string Id, int Number, string Name, RECT Bounds, RECT Work, bool Primary, double Scale, IntPtr Handle)
{
    public static List<MonitorInfo> All()
    {
        var found = new List<MonitorInfo>();
        Native.EnumDisplayMonitors(0, 0, (h, _, _, _) =>
        {
            var mi = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (!Native.GetMonitorInfo(h, ref mi)) return true;
            var dd = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            var ok = Native.EnumDisplayDevices(mi.szDevice, 0, ref dd, 1);
            var id = ok && dd.DeviceID.Length > 0 ? dd.DeviceID : mi.szDevice;
            var scale = Native.GetDpiForMonitor(h, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
            found.Add(new(id, 0, ok ? dd.DeviceString : mi.szDevice, mi.rcMonitor, mi.rcWork, (mi.dwFlags & 1) != 0, scale, h));
            return true;
        }, 0);
        return found.OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).Select((m, i) => m with { Number = i + 1 }).ToList();
    }
}
