using System.Windows.Threading;
using Microsoft.Win32;

namespace DeskBar.Core;

/// <summary>Shared services and the bars themselves. UI thread only.</summary>
static class Host
{
    /// <summary>Reads and writes config.json.</summary>
    public static ConfigStore Store { get; private set; } = null!;
    /// <summary>The settings in use. Change them here, then call the method below that shows the change.</summary>
    public static AppConfig Config => Store.Current;
    /// <summary>Every kind of item that can be on a bar, built in or from a plugin.</summary>
    public static PluginManager Plugins { get; private set; } = null!;
    /// <summary>The connected displays, from left to right.</summary>
    public static List<MonitorInfo> Monitors { get; private set; } = [];

    // One bar for each display that has one, by display id.
    static readonly Dictionary<string, BarWindow> Bars = [];
    // Drives auto-hide and stepping aside for full-screen apps; short enough to feel immediate.
    static readonly DispatcherTimer Watch = new() { Interval = TimeSpan.FromMilliseconds(120) };
    // Windows reports several changes while displays settle; wait for the last one.
    static readonly DispatcherTimer DisplayDebounce = new() { Interval = TimeSpan.FromMilliseconds(600) };

    /// <summary>The list of items, displays or plugins changed; the settings window listens.</summary>
    public static event Action? Changed;

    /// <summary>Loads the settings and plugins, then opens the bars. The order matters: items need both.</summary>
    public static void Start()
    {
        Store = new ConfigStore();
        Plugins = new PluginManager();
        // On a first start the built-in items count as already offered, so only later plugins add themselves.
        if (Store.IsFirstRun)
            foreach (var t in Plugins.Types.Values.Where(t => t.BuiltIn)) Config.KnownTypes.Add(t.Id);
        AdoptNewPlugins();
        Theme.Apply(Config);

        Plugins.Changed += () => { AdoptNewPlugins(); RebuildItems(); };
        DisplayDebounce.Tick += (_, _) => { DisplayDebounce.Stop(); RefreshBars(); Changed?.Invoke(); };
        SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
        SystemEvents.UserPreferenceChanged += OnPreferences;
        SystemEvents.TimeChanged += OnTimeChanged;
        Watch.Tick += (_, _) => { foreach (var b in Bars.Values) b.Watch(); };
        Watch.Start();
        RefreshBars();
        Shortcuts.Start();
        Store.Save();
    }

    // SystemEvents can call from another thread, so these handlers go through the dispatcher.
    static void OnDisplaysChanged(object? s, EventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { DisplayDebounce.Stop(); DisplayDebounce.Start(); });

    static void OnPreferences(object s, UserPreferenceChangedEventArgs e)
    {
        if (Config.Accent == "windows")
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Theme.Apply(Config));
    }

    // .NET remembers the time zone, so without this the clock and meetings stay in the old one after a trip.
    static void OnTimeChanged(object? s, EventArgs e) => TimeZoneInfo.ClearCachedData();

    /// <summary>Undoes <see cref="Start"/>. SystemEvents are static and would otherwise keep their handlers.</summary>
    public static void Stop()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        SystemEvents.UserPreferenceChanged -= OnPreferences;
        SystemEvents.TimeChanged -= OnTimeChanged;
        Shortcuts.Stop();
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

    /// <summary>Adds an item to the end of its zone, or to the inner end on the right.</summary>
    static void Insert(ItemConfig item)
    {
        // On the right, new items go to the inner end so the ones at the screen edge stay put.
        var at = item.Zone == BarZone.Right ? Config.Items.FindIndex(i => i.Zone == BarZone.Right) : -1;
        if (at < 0) Config.Items.Add(item); else Config.Items.Insert(at, item);
    }

    /// <summary>Puts a new item on every bar, in the zone it prefers.</summary>
    public static void AddItem(ItemType type)
    {
        Insert(new ItemConfig { Type = type.Id, Zone = type.Zone });
        RebuildItems();
    }

    /// <summary>Creates, updates or closes bars so they match the connected displays and the settings.</summary>
    public static void RefreshBars()
    {
        Monitors = MonitorInfo.All();
        // Close bars whose display is gone or switched off, then update or open the rest.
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

    /// <summary>Shows changed colors. Everything on screen follows by itself, because it uses resource references.</summary>
    public static void ApplyTheme()
    {
        Theme.Apply(Config);
        foreach (var b in Bars.Values) b.ApplyBackdrop();
        Store.Save();
    }

    /// <summary>Recreates all items on every bar after the list changed: one added, removed, moved or hidden.</summary>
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
