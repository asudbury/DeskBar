using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeskBar.Settings;

// View models: what the settings pages show and change. A property reads from Host.Config. Setting one
// changes the config and calls the Host method that updates the bars. There is no OK button.

/// <summary>Tells the page that a property changed, so it shows the new value.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>A value with the words the user sees for it.</summary>
public sealed record Choice<T>(string Label, T Value)
{
    // Read out by screen readers
    public override string ToString() => Label;
}

// ---- Displays ------------------------------------------------------------------------------

/// <summary>One display on the map, which is a scaled-down copy of how they are arranged.</summary>
public sealed class DisplayVm(MonitorInfo m, double scale, double left, double top) : Observable
{
    static readonly Choice<BarEdge?>[] AllEdges = [new("Default", null), new("Top", BarEdge.Top), new("Bottom", BarEdge.Bottom)];
    public Choice<BarEdge?>[] Edges => AllEdges;

    public int Number => m.Number;
    public string Title => $"Display {m.Number}" + (m.Primary ? " (main)" : "");
    public string Detail => $"{m.Name}, {m.Bounds.Width} × {m.Bounds.Height}, {m.Scale * 100:0}% scale";
    public double X => (m.Bounds.Left - left) * scale;
    public double Y => (m.Bounds.Top - top) * scale;
    public double W => m.Bounds.Width * scale - 6;
    public double H => m.Bounds.Height * scale - 6;
    public VerticalAlignment BarSide => (Host.Config.For(m.Id).Edge ?? Host.Config.Edge) == BarEdge.Top ? VerticalAlignment.Top : VerticalAlignment.Bottom;

    public bool Enabled
    {
        get => Host.Config.For(m.Id).Enabled;
        set { Host.Config.For(m.Id).Enabled = value; Raise(); Host.RefreshBars(); }
    }

    public Choice<BarEdge?>? Edge
    {
        get => AllEdges.First(e => e.Value == Host.Config.For(m.Id).Edge);
        set { if (value is null) return; Host.Config.For(m.Id).Edge = value.Value; Raise(); Raise(nameof(BarSide)); Host.RefreshBars(); }
    }
}

/// <summary>The Displays page.</summary>
public sealed class DisplaysVm
{
    public DisplaysVm()
    {
        var all = Host.Monitors;
        if (all.Count == 0) return;
        int l = all.Min(m => m.Bounds.Left), t = all.Min(m => m.Bounds.Top);
        double w = all.Max(m => m.Bounds.Right) - l, h = all.Max(m => m.Bounds.Bottom) - t;
        // Fit all displays in a 620 by 190 map.
        var scale = Math.Min(620 / w, 190 / h);
        MapWidth = w * scale;
        MapHeight = h * scale;
        Displays = all.Select(m => new DisplayVm(m, scale, l, t)).ToList();
    }

    public List<DisplayVm> Displays { get; } = [];
    public double MapWidth { get; }
    public double MapHeight { get; }
}

// ---- Items ---------------------------------------------------------------------------------

/// <summary>A numbered button that shows or hides an item on one display.</summary>
public sealed class DisplayChipVm(ItemConfig item, MonitorInfo m) : Observable
{
    public string Label => m.Number.ToString(System.Globalization.CultureInfo.CurrentCulture);
    public string Tip => $"Show on display {m.Number}";
    public bool Shown
    {
        get => !item.HiddenOn.Contains(m.Id);
        set
        {
            if (value) item.HiddenOn.Remove(m.Id);
            else if (!item.HiddenOn.Contains(m.Id)) item.HiddenOn.Add(m.Id);
            Raise();
            Host.RebuildItems();
        }
    }
}

/// <summary>One option of an item. Below is a class for each kind, and ItemsPage.xaml has a template for each.</summary>
public abstract class SettingVm(ItemConfig item, ItemSetting s) : Observable
{
    public string Label => s.Label;
    // Null until the user changes it. Saving recreates the item, which then reads the new value.
    protected string? Stored { get => item.Settings.GetValueOrDefault(s.Key); set { item.Settings[s.Key] = value!; Host.RebuildItem(item); } }
}

/// <summary>A switch.</summary>
public sealed class ToggleVm(ItemConfig i, ToggleSetting s) : SettingVm(i, s)
{
    public bool Value { get => bool.TryParse(Stored, out var b) ? b : s.Default; set { Stored = value.ToString(); Raise(); } }
}

/// <summary>A text box.</summary>
public sealed class TextVm(ItemConfig i, TextSetting s) : SettingVm(i, s)
{
    public string Value { get => Stored ?? s.Default; set { Stored = value.Replace("\r", ""); Raise(); } }
}

/// <summary>A drop-down list.</summary>
public sealed class ChoiceVm(ItemConfig i, ChoiceSetting s) : SettingVm(i, s)
{
    public string[] Options => s.Options;
    public string? Value { get => Stored ?? s.Default; set { if (value is null) return; Stored = value; Raise(); } }
}

/// <summary>One row on the Items page.</summary>
public sealed class ItemVm : Observable
{
    // Remembered so a row stays open when the list is rebuilt after a change.
    static readonly HashSet<string> Open = [];

    public ItemVm(ItemConfig config)
    {
        Config = config;
        Displays = Host.Monitors.Select(m => new DisplayChipVm(config, m)).ToList();
        if (!Host.Plugins.Types.TryGetValue(config.Type, out var type))
        {
            Name = config.Type;
            Description = "Plugin not found. It comes back when the plugin does.";
            Glyph = "\uE7BA";
            return;
        }
        (Name, Description, Glyph) = (type.Name, type.Description, type.Glyph);
        try
        {
            // A copy that is never shown, only to ask which options it has.
            using var item = type.Create();
            Settings = item.Settings.Select(s => (SettingVm)(s switch
            {
                ToggleSetting t => new ToggleVm(config, t),
                TextSetting t => new TextVm(config, t),
                ChoiceSetting c => new ChoiceVm(config, c),
                _ => throw new NotSupportedException(s.GetType().Name),
            })).ToList();
        }
        catch (Exception e) { Log.Write($"Reading settings of {config.Type} failed", e); }
    }

    /// <summary>Unfolds a row the next time the list is built.</summary>
    public static void Expand(ItemConfig item) => Open.Add(item.Id);

    public ItemConfig Config { get; }
    public string Name { get; }
    public string Description { get; }
    public string Glyph { get; }
    public List<DisplayChipVm> Displays { get; }
    public List<SettingVm> Settings { get; } = [];
    public bool HasSettings => Settings.Count > 0;
    public string ShownTip => $"Show {Name} on the bar";
    public bool Shown { get => !Config.Hidden; set { Config.Hidden = !value; Raise(); Host.RebuildItems(); } }
    public bool Expanded
    {
        get => Open.Contains(Config.Id);
        set { if (value) Open.Add(Config.Id); else Open.Remove(Config.Id); Raise(); }
    }
}

/// <summary>Left, center or right, with its items.</summary>
public sealed class ZoneVm(BarZone zone, string title)
{
    public BarZone Zone => zone;
    public string Title => title;
    public ObservableCollection<ItemVm> Items { get; } = [];
}

/// <summary>The Items page: the three zones, and the gallery of items to add.</summary>
public sealed class ItemsVm
{
    public ZoneVm[] Zones { get; } = [new(BarZone.Left, "Left"), new(BarZone.Center, "Center"), new(BarZone.Right, "Right")];
    public ObservableCollection<ItemType> Gallery { get; } = [];

    /// <summary>Builds the lists again; called after every change to the items. Plugins come first in the gallery.</summary>
    public void Refresh()
    {
        foreach (var z in Zones)
        {
            z.Items.Clear();
            foreach (var i in Host.Config.Items.Where(i => i.Zone == z.Zone)) z.Items.Add(new ItemVm(i));
        }
        Gallery.Clear();
        foreach (var t in Host.Plugins.Types.Values.OrderBy(t => !t.BuiltIn ? 0 : 1).ThenBy(t => t.Name)) Gallery.Add(t);
    }

    /// <summary>Moves an item into a zone, before another item or to the end.</summary>
    public static void Move(ItemConfig item, BarZone zone, ItemConfig? before)
    {
        if (item == before) return;
        var items = Host.Config.Items;
        items.Remove(item);
        item.Zone = zone;
        var at = before is null ? -1 : items.IndexOf(before);
        if (at < 0) items.Add(item); else items.Insert(at, item);
        Host.RebuildItems();
    }

    /// <summary>Steps an item up or down, crossing into the next zone at the ends.</summary>
    public static void Step(ItemConfig item, int by)
    {
        var zone = Host.Config.Items.Where(i => i.Zone == item.Zone).ToList();
        var to = zone.IndexOf(item) + by;
        if (to >= 0 && to < zone.Count)
        {
            Move(item, item.Zone, by < 0 ? zone[to] : to + 1 < zone.Count ? zone[to + 1] : null);
            return;
        }
        var next = item.Zone + by;
        if (next is < BarZone.Left or > BarZone.Right) return;
        Move(item, next, by > 0 ? Host.Config.Items.FirstOrDefault(i => i.Zone == next) : null);
    }
}

// ---- Look and behavior ---------------------------------------------------------------------

/// <summary>A small preview of a theme.</summary>
public sealed class ThemeTile(Theme t)
{
    static SolidColorBrush B(string c) => new(Theme.Parse(c));
    public string Id => t.Id;
    public string Name => t.Name;
    public Brush Surface => B(t.Surface);
    public Brush Bar => new LinearGradientBrush(Theme.Parse(t.Bar), Theme.Parse(t.Bar2), 0);
    public Brush Text => B(t.Text);
    public Brush Sub => B(t.Sub);
    public Brush Accent => B(t.Accent);
}

/// <summary>A colored button for an accent color.</summary>
public sealed record AccentTile(string Value, string Tip, Brush Fill, string Letter);

/// <summary>The Appearance page.</summary>
public sealed class LookVm : Observable
{
    public ThemeTile[] Themes { get; } = Theme.All.Select(t => new ThemeTile(t)).ToArray();
    public ObservableCollection<AccentTile> Accents { get; } = [];

    public LookVm() => FillAccents();

    /// <summary>Built again when the theme changes, as the first color is the theme's own.</summary>
    void FillAccents()
    {
        Accents.Clear();
        var theme = Theme.All.FirstOrDefault(t => t.Id == Host.Config.Theme) ?? Theme.All[0];
        Accents.Add(new("theme", "From the theme", new SolidColorBrush(Theme.Parse(theme.Accent)), "T"));
        Accents.Add(new("windows", "Windows accent color", new SolidColorBrush(SystemParameters.WindowGlassColor), "W"));
        foreach (var c in new[] { "#4C9BFF", "#22B8CF", "#2FBF71", "#F2B134", "#FF8A4C", "#F2545B", "#E05299", "#A97BFF" })
            Accents.Add(new(c, c, new SolidColorBrush(Theme.Parse(c)), ""));
        Raise(nameof(Accent));
    }

    public ThemeTile? SelectedTheme
    {
        get => Themes.FirstOrDefault(t => t.Id == Host.Config.Theme) ?? Themes[0];
        set
        {
            if (value is null) return;
            Host.Config.Theme = value.Id;
            Host.ApplyTheme();
            FillAccents();
            Raise();
        }
    }

    public AccentTile? Accent
    {
        get => Accents.FirstOrDefault(a => a.Value == Host.Config.Accent);
        set { if (value is null || value.Value == Host.Config.Accent) return; Host.Config.Accent = value.Value; Host.ApplyTheme(); Raise(); }
    }

    public double Opacity
    {
        get => Host.Config.Opacity * 100;
        set { Host.Config.Opacity = value / 100; Host.ApplyTheme(); Raise(); }
    }

    public bool Blur { get => Host.Config.Blur; set { Host.Config.Blur = value; Host.ApplyTheme(); Raise(); } }

    public bool Outline { get => Host.Config.Outline; set { Host.Config.Outline = value; Host.ApplyTheme(); Raise(); } }

    public double OutlineStrength
    {
        get => Host.Config.OutlineStrength * 100;
        set { Host.Config.OutlineStrength = value / 100; Host.ApplyTheme(); Raise(); }
    }

    public double Height
    {
        get => Host.Config.Height;
        set { Host.Config.Height = Math.Round(value); Host.RefreshBars(); Raise(); Raise(nameof(BarHeight)); }
    }

    public double BarHeight => Host.Config.BarHeight;

    public double FontSize
    {
        get => Host.Config.FontScale * 100;
        set { Host.Config.FontScale = Math.Round(value) / 100; Host.RefreshBars(); Raise(); Raise(nameof(BarHeight)); }
    }
}

/// <summary>The Behavior page.</summary>
public sealed class BehaviorVm : Observable
{
    // Programs listed here start when this user signs in.
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public Choice<BarShape>[] Shapes { get; } = [new("Full width", BarShape.Full), new("Floating", BarShape.Floating), new("Dock", BarShape.Dock)];
    public Choice<BarEdge>[] Edges { get; } = [new("Top", BarEdge.Top), new("Bottom", BarEdge.Bottom)];

    public Choice<BarShape>? Shape
    {
        get => Shapes.First(s => s.Value == Host.Config.Shape);
        set { if (value is null) return; Host.Config.Shape = value.Value; Host.RefreshBars(); Raise(); }
    }

    public Choice<BarEdge>? Edge
    {
        get => Edges.First(s => s.Value == Host.Config.Edge);
        set { if (value is null) return; Host.Config.Edge = value.Value; Host.RefreshBars(); Raise(); }
    }

    public bool ReserveSpace { get => Host.Config.ReserveSpace; set { Host.Config.ReserveSpace = value; Host.RefreshBars(); Raise(); } }
    public bool AutoHide { get => Host.Config.AutoHide; set { Host.Config.AutoHide = value; Host.RefreshBars(); Raise(); Raise(nameof(CanReserve)); } }
    public bool CanReserve => !AutoHide;
    public bool HideOnFullscreen { get => Host.Config.HideOnFullscreen; set { Host.Config.HideOnFullscreen = value; Host.Store.Save(); Raise(); } }

    public bool StartWithWindows
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("DeskBar") is not null; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("DeskBar", $"\"{Environment.ProcessPath}\""); else k.DeleteValue("DeskBar", false);
            Raise();
        }
    }
}
