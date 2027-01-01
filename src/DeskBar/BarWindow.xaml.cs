using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DeskBar;

/// <summary>The bar on one display.</summary>
/// <remarks>
/// Two coordinate systems meet here. WPF sizes are in units of 1/96 inch; Windows positions are in physical
/// pixels. <see cref="Px"/> converts from the first to the second.
/// </remarks>
public partial class BarWindow : Window
{
    // Gap around a floating bar, in WPF units.
    const int FloatMargin = 6;
    // Messages for SHAppBarMessage, which reserves a strip of the screen.
    const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    static readonly uint AppBarMessage = Native.RegisterWindowMessage("DeskBar.AppBar");
    // Explorer sends this when it has restarted, and has then forgotten every reserved strip.
    static readonly uint TaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

    /// <summary>One item on this bar. Item is null if it failed to start, and View then shows a warning.</summary>
    sealed record Slot(ItemConfig Config, BarItem? Item, ContentControl View);

    readonly List<Slot> _slots = [];
    // The display, the window handle, and the strip last reserved.
    MonitorInfo _monitor;
    IntPtr _hwnd;
    RECT _reserved;
    // Registered: the strip is reserved. Collapsed: auto-hide has slid the bar away. Positioning: Place is running.
    bool _registered, _collapsed, _closing, _positioning;
    // When the pointer was last on the bar, for auto-hide.
    DateTime _lastInside = DateTime.UtcNow;
    WrapPanel? _more; // open while not null

    static AppConfig Config => Host.Config;
    // The display's own choice, or else the general one.
    BarEdge Edge => Config.For(_monitor.Id).Edge ?? Config.Edge;

    public BarWindow(MonitorInfo monitor)
    {
        _monitor = monitor;
        InitializeComponent();
        CreateMore();
        Zones.FullWidthChanged += () => { if (Config.Shape == BarShape.Dock) Dispatcher.BeginInvoke(Place); };
        ContentRendered += (_, _) => Place();
        // Menus only close on an outside click if the bar has focus while they are open.
        PreviewMouseRightButtonUp += (_, _) => Native.SetForegroundWindow(_hwnd);
        MouseRightButtonUp += (_, e) => OpenMenu(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
        Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, checked((IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)));
        var source = HwndSource.FromHwnd(_hwnd)!;
        source.CompositionTarget!.BackgroundColor = Colors.Transparent;
        source.AddHook(WndProc);
        var all = new RECT { Left = -1, Top = -1, Right = -1, Bottom = -1 };
        Native.DwmExtendFrameIntoClientArea(_hwnd, ref all);
        BuildItems();
        Apply(_monitor);
    }

    /// <summary>Shows changed settings or a changed display.</summary>
    public void Apply(MonitorInfo monitor)
    {
        _monitor = monitor;
        ApplyFontScale();
        ApplyBackdrop();
        Place();
    }

    /// <summary>Scales everything on the bar, so text, icons and charts keep their proportions, also in plugins.</summary>
    void ApplyFontScale()
    {
        var scale = Config.FontScale;
        if (Zones.LayoutTransform is ScaleTransform t && t.ScaleX == scale) return;
        Zones.LayoutTransform = new ScaleTransform(scale, scale);
        // "Display" text is fitted to whole pixels before scaling, which looks rough at other sizes.
        TextOptions.SetTextFormattingMode(this, scale == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
    }

    public void ApplyBackdrop()
    {
        if (_hwnd == 0) return;
        // A full-width bar is square and only needs a line on its inner side.
        var full = Config.Shape == BarShape.Full;
        // Rounded by DWM so the blur is clipped to the same shape. 1 = square, 2 = round.
        var corner = full ? 1 : 2;
        Native.DwmSetWindowAttribute(_hwnd, 33, ref corner, 4);
        var noBorder = unchecked((int)0xFFFFFFFE);
        Native.DwmSetWindowAttribute(_hwnd, 34, ref noBorder, 4);
        Native.SetAcrylic(_hwnd, Config.Blur && !_collapsed);
        Chrome.CornerRadius = new CornerRadius(full ? 0 : 8);
        Chrome.BorderThickness = !full ? new Thickness(1)
            : Edge == BarEdge.Top ? new Thickness(0, 0, 0, 1) : new Thickness(0, 1, 0, 0);
    }

    // ---- Placement -------------------------------------------------------------------------

    /// <summary>WPF units to physical pixels on this display.</summary>
    int Px(double dip) => (int)Math.Round(dip * _monitor.Scale);

    /// <summary>Puts the window where it belongs. Moving it can cause events that call this again, so those are ignored.</summary>
    void Place()
    {
        if (_hwnd == 0 || _closing || _positioning) return;
        _positioning = true;
        try
        {
            var floating = Config.Shape != BarShape.Full;
            var gap = floating ? Px(FloatMargin) : 0;
            var height = Px(Config.BarHeight);
            var strip = Reserve(height + 2 * gap);

            var r = new RECT { Left = strip.Left + gap, Right = strip.Right - gap, Top = strip.Top + gap };
            if (Config.Shape == BarShape.Dock)
            {
                // Items only move to the "more" panel when the bar is as wide as it gets; keep that width while they are out.
                var w = _more is null ? Math.Min(Px(ContentWidth()), r.Width) : r.Width;
                r.Left += (r.Width - w) / 2;
                r.Right = r.Left + w;
            }
            r.Bottom = r.Top + height;

            // Leave two pixels at the screen edge to catch the pointer.
            if (_collapsed)
            {
                if (Edge == BarEdge.Top) { r.Top = strip.Top; r.Bottom = r.Top + 2; }
                else { r.Bottom = strip.Bottom; r.Top = r.Bottom - 2; }
            }
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE);
        }
        finally { _positioning = false; }
    }

    /// <summary>Width of a dock that shows every item.</summary>
    double ContentWidth()
    {
        foreach (var zone in new[] { LeftZone, CenterZone, RightZone }) zone.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return Math.Ceiling(Zones.FullWidth * Config.FontScale + Zones.Margin.Left + Zones.Margin.Right + 2);
    }

    /// <summary>
    /// Returns the strip the bar lives in. With "reserve space" on, it is registered with Windows as an
    /// app bar so maximized windows stop at its edge.
    /// </summary>
    RECT Reserve(int thickness)
    {
        var top = Edge == BarEdge.Top;
        var d = new Native.APPBARDATA
        {
            cbSize = Marshal.SizeOf<Native.APPBARDATA>(),
            hWnd = _hwnd,
            uCallbackMessage = AppBarMessage,
            uEdge = top ? 1u : 3u,
        };
        if (!Config.ReserveSpace || Config.AutoHide)
        {
            Unreserve();
            var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            var area = Native.GetMonitorInfo(_monitor.Handle, ref info) ? info.rcWork : _monitor.Work;
            if (top) area.Bottom = area.Top + thickness; else area.Top = area.Bottom - thickness;
            return area;
        }

        if (!_registered)
        {
            Native.SHAppBarMessage(ABM_NEW, ref d);
            _registered = true;
            _reserved = default;
        }
        d.rc = _monitor.Bounds;
        if (top) d.rc.Bottom = d.rc.Top + thickness; else d.rc.Top = d.rc.Bottom - thickness;
        Native.SHAppBarMessage(ABM_QUERYPOS, ref d); // moves it clear of the taskbar and other bars
        if (top) d.rc.Bottom = d.rc.Top + thickness; else d.rc.Top = d.rc.Bottom - thickness;
        if (!d.rc.Equals(_reserved))
        {
            Native.SHAppBarMessage(ABM_SETPOS, ref d);
            _reserved = d.rc;
        }
        return d.rc;
    }

    void Unreserve()
    {
        if (!_registered) return;
        var d = new Native.APPBARDATA { cbSize = Marshal.SizeOf<Native.APPBARDATA>(), hWnd = _hwnd };
        Native.SHAppBarMessage(ABM_REMOVE, ref d);
        _registered = false;
    }

    /// <summary>Windows messages that mean the bar may have to move.</summary>
    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == AppBarMessage && w == 1) Dispatcher.BeginInvoke(Place); // ABN_POSCHANGED
        else if (msg == TaskbarCreated) { _registered = false; Dispatcher.BeginInvoke(Place); } // Explorer restarted
        else if (msg == 0x02E0) Dispatcher.BeginInvoke(Place); // WM_DPICHANGED: WPF rescales first, then we place
        return 0;
    }

    /// <summary>Runs several times a second: auto-hide, and stepping aside for full-screen apps.</summary>
    public void Watch()
    {
        if (_closing) return;
        var fullscreen = Config.HideOnFullscreen && FullscreenAppHere();
        if (fullscreen == IsVisible)
        {
            if (fullscreen) Hide();
            else { Show(); Place(); }
        }
        if (fullscreen) return;

        var collapse = false;
        if (Config.AutoHide)
        {
            Native.GetCursorPos(out var p);
            Native.GetWindowRect(_hwnd, out var now);
            // Include the strip up to the screen edge, so pushing the pointer against the edge counts.
            if (_collapsed || Config.Shape != BarShape.Full)
            {
                if (Edge == BarEdge.Top) now.Top -= Px(FloatMargin); else now.Bottom += Px(FloatMargin);
            }
            if (now.Contains(p) || IsKeyboardFocusWithin || InputManager.Current.IsInMenuMode || FlyoutWindow.IsOpenFor(this)) _lastInside = DateTime.UtcNow;
            collapse = (DateTime.UtcNow - _lastInside).TotalMilliseconds > 700;
        }
        if (collapse == _collapsed) return;
        _collapsed = collapse;
        Zones.Visibility = collapse ? Visibility.Hidden : Visibility.Visible;
        ApplyBackdrop();
        Place();
    }

    /// <summary>Whether the window in use covers this whole display. The desktop and the Windows shell do too, but do not count.</summary>
    bool FullscreenAppHere()
    {
        var f = Native.GetForegroundWindow();
        if (f == 0 || Native.MonitorFromWindow(f, 2) != _monitor.Handle) return false;
        Native.GetWindowThreadProcessId(f, out var pid);
        if (pid == Environment.ProcessId) return false;
        if (Native.ClassName(f) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "XamlExplorerHostIslandWindow" or "Windows.UI.Core.CoreWindow") return false;
        Native.GetWindowRect(f, out var r);
        var b = _monitor.Bounds;
        return r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
    }

    // ---- Items -----------------------------------------------------------------------------

    /// <summary>Creates all items from the settings.</summary>
    public void BuildItems()
    {
        Clear();
        foreach (var c in Config.Items.Where(i => !i.Hidden && !i.HiddenOn.Contains(_monitor.Id)))
            if (Create(c) is { } slot) { _slots.Add(slot); ZoneOf(c).Children.Add(slot.View); }
    }

    /// <summary>Recreates one item in the same place, also inside the "more" panel.</summary>
    public void RebuildItem(ItemConfig config)
    {
        var i = _slots.FindIndex(s => s.Config == config);
        if (i < 0) return;
        var old = _slots[i];
        var panel = (Panel)old.View.Parent;
        var at = panel.Children.IndexOf(old.View);
        Release(old);
        panel.Children.RemoveAt(at);
        _slots.RemoveAt(i);
        if (Create(config) is not { } slot) return;
        _slots.Insert(i, slot);
        panel.Children.Insert(at, slot.View);
    }

    Zone ZoneOf(ItemConfig c) => c.Zone switch { BarZone.Left => LeftZone, BarZone.Center => CenterZone, _ => RightZone };

    /// <summary>Null when the plugin is missing; its settings are kept in case it comes back.</summary>
    Slot? Create(ItemConfig config)
    {
        if (!Host.Plugins.Types.TryGetValue(config.Type, out var type)) return null;
        var view = new ContentControl { Focusable = false, VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
        BarItem? item = null;
        try
        {
            item = type.Create();
            item.Attach(new ItemContext(this, config));
            var content = item.CreateView();
            view.Content = config.Type == "separator" ? content : new ItemPill(content);
        }
        catch (Exception e)
        {
            Log.Write($"Item {config.Type} failed to start", e);
            var icon = Ui.Glyph("\uE7BA", 15, ThemeKeys.SubText);
            icon.Margin = new Thickness(8, 0, 8, 0);
            icon.ToolTip = $"{type.Name} failed: {e.Message}";
            view.Content = new ItemPill(icon);
        }
        return new Slot(config, item, view);
    }

    /// <summary>Stops an item. An error in a plugin must not keep the others from stopping.</summary>
    static void Release(Slot s)
    {
        s.View.Content = null;
        try { s.Item?.Dispose(); }
        catch (Exception e) { Log.Write($"Item {s.Config.Type} failed to stop", e); }
    }

    /// <summary>Removes all items. The "more" panel goes first, as it holds some of their views.</summary>
    void Clear()
    {
        if (_more is not null) FlyoutWindow.CloseFor(this);
        foreach (var s in _slots) Release(s);
        _slots.Clear();
        LeftZone.Children.Clear();
        CenterZone.Children.Clear();
        RightZone.Children.Clear();
    }

    // ---- The "more" button -----------------------------------------------------------------

    /// <summary>Adds the button; <see cref="ZonePanel"/> decides when it shows.</summary>
    void CreateMore()
    {
        Zones.IsDecoration = v => _slots.Any(s => s.View == v && s.Config.Type == "separator");
        Button button = null!;
        button = Ui.Button(Ui.Glyph("\uE712", 16), "More items", () => FlyoutWindow.Toggle(this, button, OpenMore, _monitor, Edge, CloseMore));
        More.Content = new ItemPill(button);
    }

    /// <summary>Moves the items that do not fit into a panel: the same ones, so they keep what they show.</summary>
    FrameworkElement OpenMore()
    {
        var hidden = _slots.Where(s => Zones.Overflow.Contains(s.View) && !Zones.IsDecoration(s.View)).ToList();
        Zones.Pinned = true;
        _more = new WrapPanel
        {
            ItemHeight = Config.Height,
            MaxWidth = 560,
            Margin = new Thickness(-8),
            Background = Brushes.Transparent,
            LayoutTransform = new ScaleTransform(Config.FontScale, Config.FontScale),
        };
        foreach (var s in hidden)
        {
            ((Panel)s.View.Parent).Children.Remove(s.View);
            _more.Children.Add(s.View);
        }
        _more.MouseRightButtonUp += (_, e) => OpenMenu(e);
        return _more;
    }

    /// <summary>Returns the items to the bar when the panel closes.</summary>
    void CloseMore()
    {
        if (_more is null) return;
        _more.Children.Clear();
        _more = null;
        // Back to where they were, in order.
        foreach (var zone in new[] { LeftZone, CenterZone, RightZone })
        {
            var at = 0;
            foreach (var s in _slots.Where(s => ZoneOf(s.Config) == zone))
            {
                if (!zone.Children.Contains(s.View)) zone.Children.Insert(at, s.View);
                at++;
            }
        }
        Zones.Pinned = false;
    }

    /// <summary>The right-click menu. On an item it starts with choices for that item.</summary>
    void OpenMenu(MouseButtonEventArgs e)
    {
        var slot = _slots.FirstOrDefault(s => s.View.IsMouseOver);
        var menu = new ContextMenu();
        void Add(string glyph, string text, Action run)
        {
            var m = new MenuItem { Header = text, Icon = Ui.Glyph(glyph, 13) };
            m.Click += (_, _) => run();
            menu.Items.Add(m);
        }

        if (slot is not null)
        {
            var name = Host.Plugins.Types.TryGetValue(slot.Config.Type, out var t) ? t.Name : slot.Config.Type;
            Add("\uE76B", "Move left", () => Move(slot, -1));
            Add("\uE76C", "Move right", () => Move(slot, 1));
            Add("\uED1A", $"Hide {name} on this display", () => { slot.Config.HiddenOn.Add(_monitor.Id); Host.RebuildItems(); });
            Add("\uED1A", $"Hide {name}", () => { slot.Config.Hidden = true; Host.RebuildItems(); });
            Add("\uE74D", $"Remove {name}", () => { Config.Items.Remove(slot.Config); Host.RebuildItems(); });
            menu.Items.Add(new Separator());
        }
        Add("\uE710", "Add or arrange items", () => App.ShowSettings("items"));
        Add("\uE7F4", "Displays", () => App.ShowSettings("displays"));
        Add("\uE713", "Settings", () => App.ShowSettings());
        menu.Items.Add(new Separator());
        Add("\uE711", "Exit DeskBar", () => Application.Current.Shutdown());
        menu.PlacementTarget = this;
        menu.IsOpen = true;
        e.Handled = true;
    }

    /// <summary>Moves an item one place within its zone; -1 is left.</summary>
    void Move(Slot slot, int by)
    {
        // Swap with the nearest neighbour that is visible here, not one hidden on this display.
        var zone = _slots.Where(s => s.Config.Zone == slot.Config.Zone).ToList();
        var to = zone.IndexOf(slot) + by;
        if (to < 0 || to >= zone.Count) return;
        var items = Config.Items;
        int a = items.IndexOf(slot.Config), b = items.IndexOf(zone[to].Config);
        (items[a], items[b]) = (items[b], items[a]);
        Host.RebuildItems();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closing = true;
        FlyoutWindow.CloseFor(this);
        Unreserve();
        Clear();
        base.OnClosed(e);
    }

    /// <summary>What this bar offers to one item; see <see cref="IBarContext"/>.</summary>
    sealed class ItemContext(BarWindow bar, ItemConfig config) : IBarContext
    {
        public IntPtr Monitor => bar._monitor.Handle;
        public string GetString(string key, string fallback) => config.Settings.GetValueOrDefault(key, fallback);
        public bool GetBool(string key, bool fallback) =>
            config.Settings.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : fallback;
        public void Save(string key, string value) { config.Settings[key] = value; Host.RebuildItem(config); }
        public void ShowFlyout(FrameworkElement anchor, Func<FrameworkElement> content) =>
            FlyoutWindow.Toggle(bar, anchor, content, bar._monitor, bar.Edge);
        public void CloseFlyout() => FlyoutWindow.CloseFor(bar);
        public void OpenSettings() => App.ShowSettings();
        public void OpenItemSettings() => App.ShowItemSettings(config);
    }
}
