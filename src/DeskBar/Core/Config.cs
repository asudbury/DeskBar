using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;

namespace DeskBar.Core;

public enum BarEdge { Top, Bottom }
public enum BarShape { Full, Floating, Dock }

public sealed class MonitorConfig
{
    public bool Enabled { get; set; } = true;
    /// <summary>Null follows the general setting.</summary>
    public BarEdge? Edge { get; set; }
}

public sealed class ItemConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "";
    public BarZone Zone { get; set; }
    public List<string> HiddenOn { get; set; } = [];
    public Dictionary<string, string> Settings { get; set; } = [];
}

public sealed class AppConfig
{
    public string Theme { get; set; } = "midnight";
    /// <summary>"theme", "windows" or #RRGGBB.</summary>
    public string Accent { get; set; } = "theme";
    public double Opacity { get; set; } = 0.72;
    public bool Blur { get; set; } = true;
    public double Height { get; set; } = 44;
    public BarEdge Edge { get; set; } = BarEdge.Top;
    public BarShape Shape { get; set; } = BarShape.Floating;
    public bool ReserveSpace { get; set; } = true;
    public bool AutoHide { get; set; }
    public bool HideOnFullscreen { get; set; } = true;
    public Dictionary<string, MonitorConfig> Monitors { get; set; } = [];
    public List<ItemConfig> Items { get; set; } = [];
    /// <summary>Item types already offered once, so a removed item is not added again.</summary>
    public HashSet<string> KnownTypes { get; set; } = [];

    public MonitorConfig For(string monitorId)
    {
        if (!Monitors.TryGetValue(monitorId, out var m)) Monitors[monitorId] = m = new MonitorConfig();
        return m;
    }

    public static AppConfig CreateDefault()
    {
        var c = new AppConfig();
        void Add(BarZone zone, params string[] types)
        {
            foreach (var t in types) c.Items.Add(new ItemConfig { Type = t, Zone = zone });
        }
        Add(BarZone.Center, "clock");
        Add(BarZone.Right, "weather", "performance", "capslock", "settings");
        return c;
    }
}

public sealed class ConfigStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>DESKBAR_HOME overrides the data folder (portable use, testing).</summary>
    public static string Folder { get; } = Environment.GetEnvironmentVariable("DESKBAR_HOME") is { Length: > 0 } h
        ? Path.GetFullPath(h)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DeskBar");

    static string FilePath => Path.Combine(Folder, "config.json");

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    public AppConfig Current { get; }
    public bool IsFirstRun { get; }

    public ConfigStore()
    {
        Directory.CreateDirectory(Folder);
        _timer.Tick += (_, _) => Flush();
        if (File.Exists(FilePath))
        {
            try
            {
                Current = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), Json) ?? AppConfig.CreateDefault();
                Current.Height = Math.Clamp(Current.Height, 32, 72);
                Current.Opacity = Math.Clamp(Current.Opacity, 0, 1);
                return;
            }
            catch (JsonException e)
            {
                Log.Write("config.json could not be read; a copy was kept as config.bad.json", e);
                File.Copy(FilePath, Path.Combine(Folder, "config.bad.json"), true);
            }
        }
        IsFirstRun = true;
        Current = AppConfig.CreateDefault();
    }

    public void Save() { _timer.Stop(); _timer.Start(); }

    public void Flush()
    {
        _timer.Stop();
        try
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Saving settings failed", e); }
    }
}

public static class Log
{
    static readonly Lock Gate = new();
    public static string FilePath => Path.Combine(ConfigStore.Folder, "deskbar.log");

    public static void Write(string message, Exception? e = null)
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:s}  {message}{(e is null ? "" : Environment.NewLine + e)}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
