using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Threading;

namespace DeskBar.Core;

/// <summary>The side of the screen a bar is on.</summary>
public enum BarEdge { Top, Bottom }
/// <summary>Full touches the screen edges, Floating has a gap around it, Dock is only as wide as its items.</summary>
public enum BarShape { Full, Floating, Dock }

/// <summary>Settings for one display.</summary>
public sealed class MonitorConfig
{
    public bool Enabled { get; set; } = true;
    /// <summary>Null follows the general setting.</summary>
    public BarEdge? Edge { get; set; }
}

/// <summary>One item on the bar: what it is, where it is, and its options. The same one is used on every display.</summary>
public sealed class ItemConfig
{
    /// <summary>Tells two items of the same type apart.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>The id in the item's <see cref="BarItemAttribute"/>, such as "clock".</summary>
    public string Type { get; set; } = "";
    public BarZone Zone { get; set; }
    /// <summary>Hidden on every display; its settings and place are kept.</summary>
    public bool Hidden { get; set; }
    /// <summary>Ids of the displays it is hidden on.</summary>
    public List<string> HiddenOn { get; set; } = [];
    /// <summary>Only options that were changed; the item supplies the defaults.</summary>
    public Dictionary<string, string> Settings { get; set; } = [];
}

/// <summary>
/// Everything saved in config.json. Property names are the names in the file, so renaming one loses
/// that setting for existing users. A property missing from the file keeps the default given here.
/// </summary>
public sealed class AppConfig
{
    public string Theme { get; set; } = "midnight";
    /// <summary>"theme", "windows" or #RRGGBB.</summary>
    public string Accent { get; set; } = "theme";
    /// <summary>0 is clear, 1 is solid.</summary>
    public double Opacity { get; set; } = 0.72;
    /// <summary>Blur what is behind the bar (acrylic).</summary>
    public bool Blur { get; set; } = true;
    /// <summary>The line around each item.</summary>
    public bool Outline { get; set; } = true;
    public double OutlineStrength { get; set; } = 0.35;
    /// <summary>Height at the normal font size; see <see cref="BarHeight"/>.</summary>
    public double Height { get; set; } = 44;
    /// <summary>Size of the text and icons on the bar. 1 is normal.</summary>
    public double FontScale { get; set; } = 1;
    /// <summary>The height in use: the bar grows with larger text, but smaller text does not shrink it.</summary>
    [JsonIgnore]
    public double BarHeight => Math.Round(Height * Math.Max(1, FontScale));
    public BarEdge Edge { get; set; } = BarEdge.Top;
    public BarShape Shape { get; set; } = BarShape.Floating;
    /// <summary>Maximized windows stop at the bar. Not used with <see cref="AutoHide"/>.</summary>
    public bool ReserveSpace { get; set; } = true;
    public bool AutoHide { get; set; }
    public bool HideOnFullscreen { get; set; } = true;
    /// <summary>By display id; use <see cref="For"/>, which adds missing ones.</summary>
    public Dictionary<string, MonitorConfig> Monitors { get; set; } = [];
    /// <summary>In the order they are on the bar. The three zones share one list.</summary>
    public List<ItemConfig> Items { get; set; } = [];
    /// <summary>Keys by action, such as "Ctrl+Shift+Alt+M". Missing means the standard keys, empty means off.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = [];
    /// <summary>Item types already offered once, so a removed item is not added again.</summary>
    public HashSet<string> KnownTypes { get; set; } = [];

    /// <summary>The settings of a display, created the first time it is seen.</summary>
    public MonitorConfig For(string monitorId)
    {
        if (!Monitors.TryGetValue(monitorId, out var m)) Monitors[monitorId] = m = new MonitorConfig();
        return m;
    }

    /// <summary>What a new user starts with.</summary>
    public static AppConfig CreateDefault()
    {
        var c = new AppConfig();
        void Add(BarZone zone, params string[] types)
        {
            foreach (var t in types) c.Items.Add(new ItemConfig { Type = t, Zone = zone });
        }
        Add(BarZone.Right, "weather", "performance", "capslock", "settings", "clock");
        return c;
    }
}

/// <summary>
/// Loads config.json once and keeps it in memory. Changes are written shortly after the last one,
/// so dragging a slider does not write the file dozens of times.
/// </summary>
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

    // Restarted by each Save; writes the file once changes stop.
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    public AppConfig Current { get; }
    /// <summary>There was no readable config file.</summary>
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
                // The file can be edited by hand: keep values that would make the bar unusable within limits.
                Current.Height = Math.Clamp(Current.Height, 32, 72);
                Current.FontScale = Math.Clamp(Current.FontScale, 0.8, 2);
                Current.OutlineStrength = Math.Clamp(Current.OutlineStrength, 0, 1);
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

    /// <summary>Writes the file soon. Call after every change.</summary>
    public void Save() { _timer.Stop(); _timer.Start(); }

    /// <summary>Writes the file now.</summary>
    public void Flush()
    {
        _timer.Stop();
        try
        {
            // Write a new file and then swap it in, so a crash halfway cannot leave a broken one.
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("Saving settings failed", e); }
    }
}

/// <summary>deskbar.log in the data folder. Safe from any thread, and never throws: logging must not cause errors.</summary>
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
                // Start again at about 1 MB instead of growing for ever.
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:s}  {message}{(e is null ? "" : Environment.NewLine + e)}{Environment.NewLine}");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
