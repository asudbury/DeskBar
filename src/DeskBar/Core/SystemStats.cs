using System.Net.NetworkInformation;
using System.Windows;

namespace DeskBar.Core;

/// <summary>One sampler shared by every meter on every display.</summary>
static class SystemStats
{
    public const int History = 32;

    public static double Cpu { get; private set; }
    public static double Memory { get; private set; }
    public static double MemoryUsedGb { get; private set; }
    public static double MemoryTotalGb { get; private set; }
    public static double DownBytes { get; private set; }
    public static double UpBytes { get; private set; }
    public static readonly Queue<double> CpuHistory = new(Enumerable.Repeat(0d, History));
    public static readonly Queue<double> MemoryHistory = new(Enumerable.Repeat(0d, History));

    /// <summary>Raised about once a second on the UI thread.</summary>
    public static event Action? Updated;

    static long _idle, _busyTotal, _rx, _tx, _stamp;

    static SystemStats() => _ = Run();

    static async Task Run()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            var s = await Task.Run(Sample).ConfigureAwait(false);
            if (Application.Current is not { } app) return;
            _ = app.Dispatcher.BeginInvoke(() =>
            {
                (Cpu, Memory, MemoryUsedGb, MemoryTotalGb, DownBytes, UpBytes) = s;
                Push(CpuHistory, Cpu);
                Push(MemoryHistory, Memory);
                Updated?.Invoke();
            });
        } while (await timer.WaitForNextTickAsync().ConfigureAwait(false));
    }

    static void Push(Queue<double> q, double v) { q.Enqueue(v); while (q.Count > History) q.Dequeue(); }

    static (double, double, double, double, double, double) Sample()
    {
        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        var total = kernel + user; // kernel time includes idle time
        var span = total - _busyTotal;
        var cpu = _busyTotal == 0 || span <= 0 ? 0 : 100.0 * (span - (idle - _idle)) / span;
        (_idle, _busyTotal) = (idle, total);

        var m = new Native.MEMORYSTATUSEX { dwLength = 64 };
        Native.GlobalMemoryStatusEx(ref m);
        const double gb = 1 << 30;

        long rx = 0, tx = 0;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Only adapters with a gateway: virtual switches would count the same traffic twice.
                if (n.OperationalStatus != OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                var st = n.GetIPStatistics();
                rx += st.BytesReceived;
                tx += st.BytesSent;
            }
        }
        catch (NetworkInformationException) { }
        var now = Environment.TickCount64;
        var secs = Math.Max(0.1, (now - _stamp) / 1000.0);
        var first = _stamp == 0;
        double down = first ? 0 : Math.Max(0, rx - _rx) / secs, up = first ? 0 : Math.Max(0, tx - _tx) / secs;
        (_rx, _tx, _stamp) = (rx, tx, now);

        return (Math.Clamp(cpu, 0, 100), m.dwMemoryLoad, (m.ullTotalPhys - m.ullAvailPhys) / gb, m.ullTotalPhys / gb, down, up);
    }
}
