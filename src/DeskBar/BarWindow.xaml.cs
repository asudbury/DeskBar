using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace DeskBar;

/// <summary>The bar on one display.</summary>
public partial class BarWindow : Window
{
    const int FloatMargin = 6;
    const uint ABM_NEW = 0, ABM_REMOVE = 1, ABM_QUERYPOS = 2, ABM_SETPOS = 3;
    static readonly uint AppBarMessage = Native.RegisterWindowMessage("DeskBar.AppBar");
    static readonly uint TaskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");

    sealed record Slot(ItemConfig Config, BarItem? Item, ContentControl View);

    readonly List<Slot> _slots = [];
    MonitorInfo _monitor;
    IntPtr _hwnd;
    RECT _reserved;
    bool _registered, _collapsed, _closing, _positioning;
    DateTime _lastInside = DateTime.UtcNow;

    static AppConfig Config => Host.Config;
    BarEdge Edge => Config.For(_monitor.Id).Edge ?? Config.Edge;

    public BarWindow(MonitorInfo monitor)
    {
        _monitor = monitor;
        InitializeComponent();
        foreach (var zone in new[] { LeftZone, CenterZone, RightZone })
            zone.SizeChanged += (_, _) => { if (Config.Shape == BarShape.Dock) Place(); };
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

    public void Apply(MonitorInfo monitor)
    {
        _monitor = monitor;
        var dock = Config.Shape == BarShape.Dock;
        LeftColumn.Width = RightColumn.Width = dock ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        ApplyBackdrop();
        Place();
    }

    public void ApplyBackdrop()
    {
        if (_hwnd == 0) return;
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

    int Px(double dip) => (int)Math.Round(dip * _monitor.Scale);

    void Place()
    {
        if (_hwnd == 0 || _closing || _positioning) return;
        _positioning = true;
        try
        {
            var floating = Config.Shape != BarShape.Full;
            var gap = floating ? Px(FloatMargin) : 0;
            var height = Px(Config.Height);
            var strip = Reserve(height + 2 * gap);

            var r = new RECT { Left = strip.Left + gap, Right = strip.Right - gap, Top = strip.Top + gap };
            if (Config.Shape == BarShape.Dock)
            {
                var w = Math.Min(Px(ContentWidth()), r.Width);
                r.Left += (r.Width - w) / 2;
                r.Right = r.Left + w;
            }
            r.Bottom = r.Top + height;

            if (_collapsed)
            {
                if (Edge == BarEdge.Top) { r.Top = strip.Top; r.Bottom = r.Top + 2; }
                else { r.Bottom = strip.Bottom; r.Top = r.Bottom - 2; }
            }
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOACTIVATE);
        }
        finally { _positioning = false; }
    }

    double ContentWidth()
    {
        double w = Zones.Margin.Left + Zones.Margin.Right + CenterZone.Margin.Left + CenterZone.Margin.Right + 2;
        foreach (var zone in new[] { LeftZone, CenterZone, RightZone })
        {
            zone.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            w += zone.DesiredSize.Width - zone.Margin.Left - zone.Margin.Right;
        }
        return Math.Ceiling(w);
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
            if (now.Contains(p) || IsKeyboardFocusWithin || FlyoutWindow.IsOpenFor(this)) _lastInside = DateTime.UtcNow;
            collapse = (DateTime.UtcNow - _lastInside).TotalMilliseconds > 700;
        }
        if (collapse == _collapsed) return;
        _collapsed = collapse;
        Zones.Visibility = collapse ? Visibility.Hidden : Visibility.Visible;
        ApplyBackdrop();
        Place();
    }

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

    public void BuildItems()
    {
        Clear();
        foreach (var c in Config.Items.Where(i => !i.HiddenOn.Contains(_monitor.Id)))
            if (Create(c) is { } slot) { _slots.Add(slot); ZoneOf(c).Children.Add(slot.View); }
    }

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

    StackPanel ZoneOf(ItemConfig c) => c.Zone switch { BarZone.Left => LeftZone, BarZone.Center => CenterZone, _ => RightZone };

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
            view.Content = item.CreateView();
        }
        catch (Exception e)
        {
            Log.Write($"Item {config.Type} failed to start", e);
            var icon = Ui.Glyph("\uE7BA", 15, ThemeKeys.SubText);
            icon.Margin = new Thickness(8, 0, 8, 0);
            icon.ToolTip = $"{type.Name} failed: {e.Message}";
            view.Content = icon;
        }
        return new Slot(config, item, view);
    }

    static void Release(Slot s)
    {
        s.View.Content = null;
        try { s.Item?.Dispose(); }
        catch (Exception e) { Log.Write($"Item {s.Config.Type} failed to stop", e); }
    }

    void Clear()
    {
        foreach (var s in _slots) Release(s);
        _slots.Clear();
        LeftZone.Children.Clear();
        CenterZone.Children.Clear();
        RightZone.Children.Clear();
    }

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
