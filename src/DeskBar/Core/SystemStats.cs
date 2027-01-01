using System.Net.NetworkInformation;
using System.Windows;

namespace DeskBar.Core;

/// <summary>One sampler shared by every meter on every display.</summary>
static class SystemStats
{
    /// <summary>Seconds kept for the charts.</summary>
    public const int History = 32;

    /// <summary>Percent in use across all cores.</summary>
    public static double Cpu { get; private set; }
    /// <summary>Percent in use.</summary>
    public static double Memory { get; private set; }
    public static double MemoryUsedGb { get; private set; }
    public static double MemoryTotalGb { get; private set; }
    /// <summary>Bytes a second received, and below it sent, over all adapters.</summary>
    public static double DownBytes { get; private set; }
    public static double UpBytes { get; private set; }
    // Start full of zeros, so a chart has its full width from the first second.
    public static readonly Queue<double> CpuHistory = new(Enumerable.Repeat(0d, History));
    public static readonly Queue<double> MemoryHistory = new(Enumerable.Repeat(0d, History));

    /// <summary>Raised about once a second on the UI thread.</summary>
    public static event Action? Updated;

    // The last reading. Windows only gives running totals, so a speed is the difference between two readings.
    static long _idle, _busyTotal, _stamp;
    static Dictionary<string, (long Rx, long Tx)> _adapters = [];

    // Starts when the first meter uses this class; a bar without meters costs nothing.
    static SystemStats() => _ = Run();

    /// <summary>Measures on a background thread and hands the result to the UI thread, for as long as the app runs.</summary>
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

    /// <summary>Adds a value and drops the oldest.</summary>
    static void Push(Queue<double> q, double v) { q.Enqueue(v); while (q.Count > History) q.Dequeue(); }

    /// <summary>CPU %, memory %, GB used, GB in total, bytes/s down, bytes/s up.</summary>
    static (double, double, double, double, double, double) Sample()
    {
        Native.GetSystemTimes(out var idle, out var kernel, out var user);
        var total = kernel + user; // kernel time includes idle time
        var span = total - _busyTotal;
        var cpu = _busyTotal == 0 || span <= 0 ? 0 : 100.0 * (span - (idle - _idle)) / span;
        (_idle, _busyTotal) = (idle, total);

        // 64 is the size of the structure, which Windows checks.
        var m = new Native.MEMORYSTATUSEX { dwLength = 64 };
        Native.GlobalMemoryStatusEx(ref m);
        const double gb = 1 << 30;

        long rx = 0, tx = 0; // since the last sample
        var adapters = new Dictionary<string, (long Rx, long Tx)>();
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Only adapters with a gateway: virtual switches would count the same traffic twice.
                if (n.OperationalStatus != OperationalStatus.Up || n.GetIPProperties().GatewayAddresses.Count == 0) continue;
                var st = n.GetIPStatistics();
                adapters[n.Id] = (st.BytesReceived, st.BytesSent);
                // One that has just connected starts from its own total, which is not traffic of this second.
                if (!_adapters.TryGetValue(n.Id, out var last)) continue;
                rx += Math.Max(0, st.BytesReceived - last.Rx);
                tx += Math.Max(0, st.BytesSent - last.Tx);
            }
        }
        catch (NetworkInformationException) { }
        var now = Environment.TickCount64;
        // Use the time that really passed: a busy PC can be late.
        var secs = Math.Max(0.1, (now - _stamp) / 1000.0);
        double down = rx / secs, up = tx / secs;
        (_adapters, _stamp) = (adapters, now);

        return (Math.Clamp(cpu, 0, 100), m.dwMemoryLoad, (m.ullTotalPhys - m.ullAvailPhys) / gb, m.ullTotalPhys / gb, down, up);
    }
}
