using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace DeskBar;

/// <summary>
/// The panel an item opens next to the bar. A real window rather than a Popup, because the bar never
/// takes focus and a Popup would then not notice clicks elsewhere.
/// </summary>
sealed class FlyoutWindow : Window
{
    // Empty room around the panel for its shadow; part of the window, so positions must allow for it.
    const double Shadow = 16;
    // Only one panel is open at a time, apart from the one an item in the "more" panel opens.
    static FlyoutWindow? _current;
    // The item whose panel closed because the focus went elsewhere, and when.
    static (FrameworkElement? Anchor, DateTime Time) _lostFocus;

    readonly Window? _bar; // null when opened by a shortcut, in the middle of the screen
    readonly FrameworkElement? _anchor;
    readonly IntPtr _before; // the window to go back to, for a shortcut
    readonly FlyoutWindow? _host; // the "more" panel this was opened from
    // For a "more" panel: what an item in it has opened, what closed last, and when.
    FlyoutWindow? _child;
    FrameworkElement? _justClosed;
    DateTime _closedAt;
    bool _closing;

    /// <summary>Whether this bar has a panel open.</summary>
    public static bool IsOpenFor(Window bar) => _current?._bar == bar;
    public static void CloseFor(Window bar) { if (IsOpenFor(bar)) _current!.Dismiss(); }

    /// <param name="closed">Runs when the flyout closes, for whatever reason.</param>
    /// <summary>Opens a panel next to an item; a second click on the same item closes it.</summary>
    /// <param name="anchor">The element it belongs to; the panel is centered on it.</param>
    /// <param name="content">Makes what is inside. Only called if the panel opens.</param>
    public static void Toggle(Window bar, FrameworkElement anchor, Func<FrameworkElement> content, MonitorInfo monitor, BarEdge edge, Action? closed = null)
    {
        // From an item in the "more" panel: that panel stays open behind it.
        var host = GetWindow(anchor) as FlyoutWindow;
        var open = host is null ? _current : host._child;
        // When a screen reader or similar tool presses an item, its panel loses the focus and closes just before the press arrives.
        var closedByThis = host is null && _lostFocus.Anchor == anchor && DateTime.UtcNow - _lostFocus.Time < TimeSpan.FromMilliseconds(400);
        _lostFocus = default;
        var same = closedByThis || open?._anchor == anchor || (host is not null && host._justClosed == anchor);
        open?.Dismiss();
        if (host is not null) host._justClosed = null;
        if (same) return;
        var flyout = new FlyoutWindow(bar, host, anchor, content());
        if (closed is not null) flyout.Closed += (_, _) => closed();
        if (host is null) _current = flyout; else host._child = flyout;
        flyout.Open(monitor, edge);
    }

    /// <summary>Opens away from the bar, for a shortcut. The same shortcut closes it and returns to the app you were in.</summary>
    public static void ToggleCentered(Func<FrameworkElement> content, MonitorInfo monitor)
    {
        var open = _current;
        open?.Dismiss();
        if (open is { _anchor: null }) return;
        _current = new FlyoutWindow(null, null, null, content());
        _current.Open(monitor, BarEdge.Top);
    }

    FlyoutWindow(Window? bar, FlyoutWindow? host, FrameworkElement? anchor, FrameworkElement content)
    {
        (_bar, _host, _anchor) = (bar, host, anchor);
        Owner = host ?? bar;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "DeskBar flyout";
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = bar?.FontFamily ?? new FontFamily("Segoe UI Variable Text, Segoe UI");
        if (bar is null) _before = Native.GetForegroundWindow();
        UseLayoutRounding = true;
        var border = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            Margin = new Thickness(Shadow),
            Child = content,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35 },
        };
        border.SetResourceReference(Border.BackgroundProperty, "Bar.Flyout");
        border.SetResourceReference(Border.BorderBrushProperty, ThemeKeys.Line);
        Content = border;
        Deactivated += (_, _) =>
        {
            if (_child is not null || _closing) return;
            if (_host is null) _lostFocus = (_anchor, DateTime.UtcNow);
            Dismiss();
        };
        // A click on the item that opened a flyout first takes the focus, which closes it; the click should then not open it again.
        PreviewMouseDown += (_, _) => { if (DateTime.UtcNow - _closedAt > TimeSpan.FromMilliseconds(250)) _justClosed = null; };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Dismiss();
            if (_host is not null) _host._justClosed = null; // no click is on its way, so the next one opens it again
        };
    }

    /// <summary>Shows the window unseen, measures it, moves it into place and only then fades it in.</summary>
    void Open(MonitorInfo m, BarEdge edge)
    {
        var a = _anchor?.PointToScreen(new Point(_anchor.ActualWidth / 2, 0)) ?? default;
        var bar = m.Work;
        if (_anchor is not null) Native.GetWindowRect(new WindowInteropHelper(Owner).Handle, out bar);
        if (_host is not null)
        {
            var edgeOnly = (int)(Shadow * m.Scale); // its window includes room for the shadow
            (bar.Top, bar.Bottom) = (bar.Top + edgeOnly, bar.Bottom - edgeOnly);
        }
        Opacity = 0;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        Native.SetWindowPos(hwnd, 0, bar.Left, bar.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Show();
        UpdateLayout();
        void Place()
        {
            if (_closing) return;
            Native.GetWindowRect(hwnd, out var r);
            int shadow = (int)(Shadow * m.Scale), gap = (int)(6 * m.Scale);
            var x = Math.Clamp((int)a.X - r.Width / 2, m.Bounds.Left + gap - shadow, Math.Max(m.Bounds.Left, m.Bounds.Right - r.Width - gap + shadow));
            if (_anchor is null) x = m.Work.Left + (m.Work.Width - r.Width) / 2;
            var y = _anchor is null ? Math.Min(m.Work.Top + m.Work.Height / 5, Math.Max(m.Work.Top, m.Work.Bottom - r.Height + shadow)) : edge == BarEdge.Top ? bar.Bottom + gap - shadow : bar.Top - gap - r.Height + shadow;
            Native.SetWindowPos(hwnd, 0, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        Place();
        // Content can load later, such as Claude's costs.
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Activate();
        var slide = new TranslateTransform();
        ((Border)Content).RenderTransform = slide;
        var time = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 160 : 0);
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(edge == BarEdge.Top ? -10 : 10, 0, time) { EasingFunction = new CubicEase() });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
    }

    /// <summary>Closes the panel. Safe to call twice.</summary>
    void Dismiss()
    {
        if (_closing) return;
        Leave();
        Close();
    }

    /// <summary>Also runs when something else closes the window: Alt+F4, or the bar that owns it closing.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        Leave();
    }

    /// <summary>Tidies up once, whichever way the window closes, and gives the focus back after a shortcut.</summary>
    void Leave()
    {
        if (_closing) return;
        _closing = true;
        _child?.Dismiss();
        if (_current == this) _current = null;
        if (_host is not null)
        {
            (_host._child, _host._justClosed, _host._closedAt) = (null, _anchor, DateTime.UtcNow);
            // Clicking elsewhere closes both; Escape only this one, as the focus then returns to the host.
            Dispatcher.BeginInvoke(() => { if (!_host.IsActive && _host._child is null) _host.Dismiss(); }, System.Windows.Threading.DispatcherPriority.Background);
        }
        if (_before != 0 && IsActive) Native.SetForegroundWindow(_before);
    }
}
