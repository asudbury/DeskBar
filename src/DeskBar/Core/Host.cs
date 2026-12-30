using System.Windows.Threading;
using Microsoft.Win32;

namespace DeskBar.Core;

/// <summary>Shared services and the bars themselves. UI thread only.</summary>
static class Host
{
    public static ConfigStore Store { get; private set; } = null!;
    public static AppConfig Config => Store.Current;
    public static PluginManager Plugins { get; private set; } = null!;
    public static List<MonitorInfo> Monitors { get; private set; } = [];

    static readonly Dictionary<string, BarWindow> Bars = [];
    static readonly DispatcherTimer Watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    static readonly DispatcherTimer DisplayDebounce = new() { Interval = TimeSpan.FromMilliseconds(600) };

    /// <summary>The list of items, displays or plugins changed; the settings window listens.</summary>
    public static event Action? Changed;

    public static void Start()
    {
        Store = new ConfigStore();
        Plugins = new PluginManager();
        if (Store.IsFirstRun)
            foreach (var t in Plugins.Types.Values.Where(t => t.BuiltIn)) Config.KnownTypes.Add(t.Id);
        AdoptNewPlugins();
        Theme.Apply(Config);

        Plugins.Changed += () => { AdoptNewPlugins(); RebuildItems(); };
        DisplayDebounce.Tick += (_, _) => { DisplayDebounce.Stop(); RefreshBars(); Changed?.Invoke(); };
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        SystemEvents.UserPreferenceChanged += OnPreferences;
        Watch.Tick += (_, _) => { foreach (var b in Bars.Values) b.Watch(); };
        Watch.Start();
        RefreshBars();
        Store.Save();
    }

    static void OnDisplaysChanged(object? s, EventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { DisplayDebounce.Stop(); DisplayDebounce.Start(); });

    static void OnPreferences(object s, UserPreferenceChangedEventArgs e)
    {
        if (Config.Accent == "windows")
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Theme.Apply(Config));
    }

    public static void Stop()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        SystemEvents.UserPreferenceChanged -= OnPreferences;
        Watch.Stop();
        foreach (var b in Bars.Values.ToList()) b.Close();
        Bars.Clear();
        Plugins.Dispose();
        Store.Flush();
    }

    /// <summary>Puts items from newly found plugins on the bar, once.</summary>
    static void AdoptNewPlugins()
    {
        foreach (var t in Plugins.Types.Values.Where(t => Config.KnownTypes.Add(t.Id) && !t.BuiltIn))
            Insert(new ItemConfig { Type = t.Id, Zone = t.Zone });
        Store.Save();
    }

    static void Insert(ItemConfig item)
    {
        // On the right, new items go to the inner end so the ones at the screen edge stay put.
        var at = item.Zone == BarZone.Right ? Config.Items.FindIndex(i => i.Zone == BarZone.Right) : -1;
        if (at < 0) Config.Items.Add(item); else Config.Items.Insert(at, item);
    }

    public static void AddItem(ItemType type)
    {
        Insert(new ItemConfig { Type = type.Id, Zone = type.Zone });
        RebuildItems();
    }

    /// <summary>Creates, updates or closes bars so they match the connected displays and the settings.</summary>
    public static void RefreshBars()
    {
        Monitors = MonitorInfo.All();
        var wanted = Monitors.Where(m => Config.For(m.Id).Enabled).ToDictionary(m => m.Id);
        foreach (var (id, bar) in Bars.ToList())
            if (!wanted.ContainsKey(id)) { Bars.Remove(id); bar.Close(); }
        foreach (var (id, m) in wanted)
        {
            if (Bars.TryGetValue(id, out var bar)) bar.Apply(m);
            else { Bars[id] = bar = new BarWindow(m); bar.Show(); }
        }
        Store.Save();
    }

    public static void ApplyTheme()
    {
        Theme.Apply(Config);
        foreach (var b in Bars.Values) b.ApplyBackdrop();
        Store.Save();
    }

    public static void RebuildItems()
    {
        foreach (var b in Bars.Values) b.BuildItems();
        Store.Save();
        Changed?.Invoke();
    }

    /// <summary>Recreates one item on every bar after its settings changed.</summary>
    public static void RebuildItem(ItemConfig item)
    {
        foreach (var b in Bars.Values) b.RebuildItem(item);
        Store.Save();
    }
}
