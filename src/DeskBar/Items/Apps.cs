using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskBar.Items;

/// <summary>Pinned apps, files, folders and web addresses. The pins are one text setting, a line for each.</summary>
[BarItem("launcher", "App launcher", Description = "Your apps, files and folders. Drop them on the bar to pin.", Glyph = "\uE71D", Zone = BarZone.Left)]
public sealed class LauncherItem : BarItem
{
    // Explorer, Terminal and Windows Settings: on every Windows 11 PC.
    const string DefaultPins =
        "C:\\Windows\\explorer.exe\n" +
        "shell:AppsFolder\\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App\n" +
        "shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";

    public override IReadOnlyList<ItemSetting> Settings =>
        [new TextSetting("pins", "Pinned items, one path or address per line", DefaultPins)];

    List<string> Pins => Context.GetString("pins", DefaultPins)
        .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();

    public override FrameworkElement CreateView()
    {
        // Without a background, drops between the icons would fall through.
        var row = new StackPanel { Orientation = Orientation.Horizontal, AllowDrop = true, Background = Brushes.Transparent };
        foreach (var pin in Pins) row.Children.Add(PinButton(pin));
        if (row.Children.Count == 0)
        {
            var hint = Ui.Text("Drop apps here", 12, ThemeKeys.SubText);
            hint.Margin = new Thickness(10, 0, 10, 0);
            row.Children.Add(hint);
        }
        row.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        row.Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Save(Pins.Union(files, StringComparer.OrdinalIgnoreCase));
        };
        return row;
    }

    // Saving recreates this item on every display, which shows the new pins.
    void Save(IEnumerable<string> pins) => Context.Save("pins", string.Join('\n', pins));

    /// <summary>One pin, with its own right-click menu to unpin it.</summary>
    Button PinButton(string pin)
    {
        var web = pin.Contains("://");
        object content = !web && Shell.Icon(pin) is { } icon ? AppIcon(icon) : Ui.Glyph(web ? "\uE774" : "\uE8A5");
        var b = Ui.Button(content, NameOf(pin), () => Shell.Open(pin));
        var unpin = new MenuItem { Header = "Unpin", Icon = Ui.Glyph("\uE77A", 13) };
        unpin.Click += (_, _) => Save(Pins.Where(p => p != pin));
        b.ContextMenu = new ContextMenu { Items = { unpin } };
        return b;
    }

    /// <summary>A readable name for the tooltip and for screen readers.</summary>
    static string NameOf(string pin)
    {
        if (pin.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase)) return "File Explorer";
        if (pin.Contains("WindowsTerminal")) return "Terminal";
        if (pin.Contains("immersivecontrolpanel")) return "Windows Settings";
        if (pin.Contains("://")) return pin;
        var name = Path.GetFileNameWithoutExtension(pin.TrimEnd('\\'));
        return name.Length > 0 ? name : pin;
    }

    /// <summary>An app icon at the size used on the bar.</summary>
    internal static Image AppIcon(ImageSource source)
    {
        var i = new Image { Source = source, Width = 22, Height = 22 };
        RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
        return i;
    }
}

/// <summary>A button for each open window, much like the taskbar.</summary>
[BarItem("windows", "Open windows", Description = "Switch between windows. Middle-click closes one.", Glyph = "\uE7C4", Zone = BarZone.Left)]
public sealed class WindowsItem : BarItem
{
    /// <summary>The button of one window. Text is the title last shown, so unchanged ones are left alone.</summary>
    sealed record Entry(Button Button, TextBlock Title, Border Dot) { public string? Text; }

    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    readonly Dictionary<IntPtr, Entry> _entries = [];
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    bool _titles, _all;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ToggleSetting("titles", "Show window titles", false),
        new ToggleSetting("all", "Show windows from every display", false),
    ];

    public override FrameworkElement CreateView()
    {
        _titles = Context.GetBool("titles");
        _all = Context.GetBool("all");
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
        return _row;
    }

    public override void Dispose() { _timer.Stop(); base.Dispose(); }

    /// <summary>Compares the open windows with the buttons, and adds, removes and updates what differs.</summary>
    void Refresh()
    {
        var open = new List<IntPtr>();
        Native.EnumWindows((h, _) => { if (IsAppWindow(h)) open.Add(h); return true; }, 0);

        foreach (var gone in _entries.Keys.Except(open).ToList())
        {
            _row.Children.Remove(_entries[gone].Button);
            _entries.Remove(gone);
        }
        var active = Native.GetForegroundWindow();
        // EnumWindows goes from front to back; keep existing buttons where they are and append new ones.
        foreach (var h in open)
        {
            if (!_entries.TryGetValue(h, out var e)) _entries[h] = e = Add(h);
            var title = Native.Title(h);
            if (e.Text != title)
            {
                e.Text = title;
                e.Title.Text = title;
                e.Button.ToolTip = title;
                System.Windows.Automation.AutomationProperties.SetName(e.Button, title);
            }
            e.Dot.Width = h == active ? 14 : 5;
            e.Dot.SetResourceReference(Border.BackgroundProperty, h == active ? ThemeKeys.Accent : ThemeKeys.SubText);
        }
    }

    /// <summary>Makes the button for a window. Click: switch to it, or minimize it if it is in front.</summary>
    Entry Add(IntPtr h)
    {
        var title = Ui.Text("", 12);
        title.MaxWidth = 130;
        title.Margin = new Thickness(8, 0, 2, 0);
        title.Visibility = _titles ? Visibility.Visible : Visibility.Collapsed;
        FrameworkElement icon = Shell.WindowIcon(h) is { } i ? LauncherItem.AppIcon(i) : Ui.Glyph("\uE737");
        var dot = new Border { Height = 3, Width = 5, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, -3) };
        var grid = new Grid { Children = { Ui.Row(0, icon, title), dot } };
        var b = Ui.Button(grid, "", () =>
        {
            if (Native.GetForegroundWindow() == h && !Native.IsIconic(h)) Native.ShowWindowAsync(h, 6);
            else
            {
                if (Native.IsIconic(h)) Native.ShowWindowAsync(h, 9);
                Native.SetForegroundWindow(h);
            }
        });
        b.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) Native.PostMessage(h, 0x10, 0, 0); };
        _row.Children.Add(b);
        return new Entry(b, title, dot);
    }

    /// <summary>Whether a window belongs on a taskbar. Follows the rules Windows uses for its own.</summary>
    bool IsAppWindow(IntPtr h)
    {
        if (!Native.IsWindowVisible(h)) return false;
        var ex = Native.GetWindowLongPtr(h, Native.GWL_EXSTYLE).ToInt64();
        // An app can insist with APPWINDOW. Otherwise tool windows and windows owned by another (4 = GW_OWNER) are left out.
        var forced = (ex & Native.WS_EX_APPWINDOW) != 0;
        if (!forced && ((ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0 || Native.GetWindow(h, 4) != 0)) return false;
        // Cloaked: on another virtual desktop, or a suspended Store app.
        if (Native.DwmGetWindowAttribute(h, 14, out var cloaked, 4) == 0 && cloaked != 0) return false;
        // 2 counts a window as being on the display nearest to it.
        if (!_all && Native.MonitorFromWindow(h, 2) != Context.Monitor) return false;
        return Native.Title(h).Length > 0 && Native.ClassName(h) is not ("Progman" or "WorkerW");
    }
}
