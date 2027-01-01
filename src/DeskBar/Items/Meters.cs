using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskBar.Items;

/// <summary>A small line chart of the last half minute.</summary>
sealed class Sparkline(IEnumerable<double> values) : FrameworkElement
{
    protected override void OnRender(DrawingContext dc)
    {
        if (TryFindResource(ThemeKeys.Accent) is not SolidColorBrush accent) return;
        // X and Y turn a position in the list and a percentage into a point; the edge of 1 keeps the line inside.
        var v = values.ToArray();
        double Y(double p) => 1 + (ActualHeight - 2) * (1 - p / 100);
        double X(int i) => i * ActualWidth / (v.Length - 1);
        // The line, or the closed shape below it for the fill.
        StreamGeometry Path(bool fill)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, fill ? ActualHeight : Y(v[0])), fill, fill);
                for (var i = 0; i < v.Length; i++) c.LineTo(new Point(X(i), Y(v[i])), true, true);
                if (fill) c.LineTo(new Point(ActualWidth, ActualHeight), true, false);
            }
            g.Freeze();
            return g;
        }
        dc.DrawGeometry(new SolidColorBrush(accent.Color) { Opacity = 0.22 }, null, Path(true));
        dc.DrawGeometry(null, new Pen(accent, 1.4) { LineJoin = PenLineJoin.Round }, Path(false));
    }
}

/// <summary>CPU, memory and network. All displays share the readings of <see cref="SystemStats"/>.</summary>
[BarItem("performance", "Performance monitor", Description = "CPU and memory at a glance. Click for charts and network speed.", Glyph = "\uE9D9")]
public sealed class PerformanceItem : BarItem
{
    // What to refresh each second: on the bar, and in the flyout while it is open.
    readonly List<Action> _updates = [];
    readonly List<Action> _flyoutUpdates = [];

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ToggleSetting("cpu", "Show CPU", true),
        new ToggleSetting("memory", "Show memory", true),
        new ChoiceSetting("memoryUnit", "Memory in", "GB", "GB", "%"),
        new ToggleSetting("network", "Show network speed", false),
        new ToggleSetting("charts", "Show small charts", true),
    ];

    public override FrameworkElement CreateView()
    {
        var charts = Context.GetBool("charts", true);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (Context.GetBool("cpu", true)) row.Children.Add(Meter("CPU", () => $"{SystemStats.Cpu:0}%", 32, SystemStats.CpuHistory, charts));
        if (Context.GetBool("memory", true))
        {
            row.Children.Add(Context.GetString("memoryUnit", "GB") == "%"
                ? Meter("RAM", () => $"{SystemStats.Memory:0}%", 32, SystemStats.MemoryHistory, charts)
                : Meter("RAM", () => $"{SystemStats.MemoryUsedGb:0} GB", 38, SystemStats.MemoryHistory, charts));
        }
        if (Context.GetBool("network", false)) row.Children.Add(Network());
        if (row.Children.Count == 0) row.Children.Add(Ui.Glyph("\uE9D9"));

        Button view = null!;
        view = Ui.Button(row, "Performance", () => Context.ShowFlyout(view, Flyout));
        view.Padding = new Thickness(4, 0, 4, 0);
        SystemStats.Updated += Update;
        Update();
        return view;
    }

    /// <summary>A name, an optional chart and a number, and the refresh that goes with them.</summary>
    StackPanel Meter(string label, Func<string> value, double width, IEnumerable<double> points, bool chart)
    {
        var text = Ui.Text("", 12, bold: true);
        text.MinWidth = width; // keeps the bar still while the number changes
        text.TextAlignment = TextAlignment.Right;
        _updates.Add(() => text.Text = value());
        var name = Ui.Text(label, 11, ThemeKeys.SubText);
        var row = chart ? Ui.Row(6, name, Chart(points, 36, 16, _updates), text) : Ui.Row(4, name, text);
        row.Margin = new Thickness(6, 0, 6, 0);
        return row;
    }

    /// <summary>Two small lines, with a fixed width so the bar stays still.</summary>
    StackPanel Network()
    {
        TextBlock down = Ui.Text("", 10.5), up = Ui.Text("", 10.5, ThemeKeys.SubText);
        _updates.Add(() =>
        {
            down.Text = "↓ " + Speed(SystemStats.DownBytes);
            up.Text = "↑ " + Speed(SystemStats.UpBytes);
        });
        var column = Ui.Column(0, down, up);
        column.Width = 68;
        column.Margin = new Thickness(6, 0, 4, 0);
        return column;
    }

    StackPanel Flyout()
    {
        _flyoutUpdates.Clear();
        var panel = Ui.Column(10, Ui.Text("Performance", 15, bold: true),
            Panel("Processor", () => $"{SystemStats.Cpu:0}%", SystemStats.CpuHistory),
            Panel("Memory", () => $"{SystemStats.MemoryUsedGb:0.0} of {SystemStats.MemoryTotalGb:0} GB", SystemStats.MemoryHistory),
            Panel("Network", () => $"↓ {Speed(SystemStats.DownBytes)}   ↑ {Speed(SystemStats.UpBytes)}", null),
            Ui.DialogButton("Open Task Manager", () =>
            {
                Context.CloseFlyout();
                Shell.Open("taskmgr.exe");
            }));
        panel.Unloaded += (_, _) => _flyoutUpdates.Clear();
        Update();
        return panel;
    }

    /// <summary>A card in the flyout; without points it has no chart.</summary>
    Border Panel(string title, Func<string> value, IEnumerable<double>? points)
    {
        var text = Ui.Text("", 12.5, bold: true);
        DockPanel.SetDock(text, Dock.Right);
        _flyoutUpdates.Add(() => text.Text = value());
        var head = new DockPanel { Children = { text, Ui.Text(title, 12.5, ThemeKeys.SubText) } };
        var content = points is null ? Ui.Column(0, head) : Ui.Column(8, head, Chart(points, 256, 48, _flyoutUpdates));
        var card = new Border { Child = content, Width = 280, Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(8) };
        card.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Card);
        return card;
    }

    static Sparkline Chart(IEnumerable<double> points, double width, double height, List<Action> updates)
    {
        var chart = new Sparkline(points) { Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center };
        updates.Add(chart.InvalidateVisual);
        return chart;
    }

    void Update()
    {
        foreach (var u in _updates) u();
        foreach (var u in _flyoutUpdates) u();
    }

    /// <summary>Bytes a second as text.</summary>
    static string Speed(double b) => b >= 1 << 20 ? $"{b / (1 << 20):0.0} MB/s" : $"{b / 1024:0} KB/s";

    public override void Dispose()
    {
        SystemStats.Updated -= Update;
        base.Dispose();
    }
}

/// <summary>Free space on one drive. Click to open it.</summary>
[BarItem("disk", "Disk space", Description = "Free space on a drive", Glyph = "\uEDA2")]
public sealed class DiskItem : BarItem
{
    readonly TextBlock _text = Ui.Text("", 12);
    string _drive = "C";

    public override IReadOnlyList<ItemSetting> Settings =>
        [new ChoiceSetting("drive", "Drive", "C", DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed).Select(d => d.Name[..1]).ToArray())];

    public override FrameworkElement CreateView()
    {
        _drive = Context.GetString("drive", "C");
        SystemStats.Updated += Update;
        Update();
        return Ui.Button(Ui.Row(7, Ui.Glyph("\uEDA2", 14, ThemeKeys.SubText), _text), $"Free space on {_drive}:", () => Shell.Open(_drive + ":\\"));
    }

    void Update()
    {
        try { _text.Text = $"{_drive}: {new DriveInfo(_drive).AvailableFreeSpace / (double)(1 << 30):0} GB free"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _text.Text = $"{_drive}: not ready"; }
    }

    public override void Dispose() { SystemStats.Updated -= Update; base.Dispose(); }
}

/// <summary>Charge of the battery.</summary>
[BarItem("battery", "Battery", Description = "Charge level. Hidden on PCs without a battery.", Glyph = "\uE83F")]
public sealed class BatteryItem : BarItem
{
    readonly TextBlock _text = Ui.Text("", 12), _glyph = Ui.Glyph("\uE83F");
    Button? _view;

    public override FrameworkElement CreateView()
    {
        _view = Ui.Button(Ui.Row(7, _glyph, _text), "Battery", () => Shell.Open("ms-settings:powersleep"));
        SystemStats.Updated += Update;
        Update();
        return _view;
    }

    void Update()
    {
        var p = System.Windows.Forms.SystemInformation.PowerStatus;
        // Above 1 means Windows does not know the charge.
        var has = (p.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) == 0 && p.BatteryLifePercent <= 1;
        _view!.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        _text.Text = $"{p.BatteryLifePercent * 100:0}%";
        _glyph.Text = p.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? "\uE83E" : "\uE83F";
    }

    public override void Dispose() { SystemStats.Updated -= Update; base.Dispose(); }
}
