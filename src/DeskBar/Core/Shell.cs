using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskBar.Core;

/// <summary>Starting things and getting their icons.</summary>
static class Shell
{
    static readonly Dictionary<string, ImageSource?> Icons = new(StringComparer.OrdinalIgnoreCase);

    public static void Open(string target, string args = "")
    {
        try
        {
            var psi = target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                ? new ProcessStartInfo("explorer.exe") { ArgumentList = { target }, UseShellExecute = true }
                : new ProcessStartInfo(target, args) { UseShellExecute = true };
            if (Path.IsPathRooted(target) && File.Exists(target)) psi.WorkingDirectory = Path.GetDirectoryName(target);
            Process.Start(psi)?.Dispose();
        }
        catch (Exception e)
        {
            Log.Write($"Could not open {target}", e);
            MessageBox.Show($"Could not open {target}\n\n{e.Message}", "DeskBar", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Icon of a file, folder or shell: path; null if it has none.</summary>
    public static ImageSource? Icon(string path)
    {
        if (Icons.TryGetValue(path, out var cached)) return cached;
        ImageSource? icon = null;
        try
        {
            Native.SHCreateItemFromParsingName(path, 0, typeof(Native.IShellItemImageFactory).GUID, out var factory);
            if (factory.GetImage(new Native.SIZE { W = 48, H = 48 }, 4 /* icon only */, out var bmp) == 0 && bmp != 0)
            {
                try
                {
                    icon = Imaging.CreateBitmapSourceFromHBitmap(bmp, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    icon.Freeze();
                }
                finally { Native.DeleteObject(bmp); }
            }
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or IOException or ArgumentException or UnauthorizedAccessException) { }
        return Icons[path] = icon;
    }

    /// <summary>Icon of an open window: its app's icon for Store apps, then its own, then its program's.</summary>
    public static ImageSource? WindowIcon(IntPtr hwnd)
    {
        var core = Native.ClassName(hwnd) == "ApplicationFrameWindow" ? Native.FindWindowEx(hwnd, 0, "Windows.UI.Core.CoreWindow", null) : hwnd;
        if (core == 0) core = hwnd;
        var (path, app) = ProcessOf(core);
        if (app is not null && Icon("shell:AppsFolder\\" + app) is { } store) return store;

        foreach (var kind in new[] { 1, 2, 0 }) // large, small2, small
        {
            Native.SendMessageTimeout(hwnd, 0x7F, kind, 0, 2 /* skip hung windows */, 50, out var h);
            if (FromHIcon(h) is { } i) return i;
        }
        return FromHIcon(Native.GetClassLongPtr(hwnd, -14)) ?? (path is null ? null : Icon(path));
    }

    static BitmapSource? FromHIcon(IntPtr h)
    {
        if (h == 0) return null;
        try
        {
            var i = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            i.Freeze();
            return i;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException) { return null; }
    }

    static (string? Path, string? AppId) ProcessOf(IntPtr hwnd)
    {
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        var h = Native.OpenProcess(0x1000, false, pid);
        if (h == 0) return (null, null);
        try
        {
            var path = new StringBuilder(1024);
            int n = path.Capacity, m = 256;
            var id = new StringBuilder(m);
            return (Native.QueryFullProcessImageName(h, 0, path, ref n) ? path.ToString() : null,
                Native.GetApplicationUserModelId(h, ref m, id) == 0 ? id.ToString() : null);
        }
        finally { Native.CloseHandle(h); }
    }
}
