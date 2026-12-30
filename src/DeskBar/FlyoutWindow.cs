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
    const double Shadow = 16;
    static FlyoutWindow? _current;

    readonly FrameworkElement _anchor;
    bool _closing;

    public static bool IsOpenFor(Window bar) => _current?.Owner == bar;
    public static void CloseFor(Window bar) { if (IsOpenFor(bar)) _current!.Dismiss(); }

    public static void Toggle(Window bar, FrameworkElement anchor, Func<FrameworkElement> content, MonitorInfo monitor, BarEdge edge)
    {
        var same = _current?._anchor == anchor;
        _current?.Dismiss();
        if (same) return;
        _current = new FlyoutWindow(bar, anchor, content());
        _current.Open(monitor, edge);
    }

    FlyoutWindow(Window bar, FrameworkElement anchor, FrameworkElement content)
    {
        _anchor = anchor;
        Owner = bar;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "DeskBar flyout";
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = bar.FontFamily;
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
        Deactivated += (_, _) => Dismiss();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Dismiss(); };
    }

    void Open(MonitorInfo m, BarEdge edge)
    {
        var a = _anchor.PointToScreen(new Point(_anchor.ActualWidth / 2, 0));
        Native.GetWindowRect(new WindowInteropHelper(Owner).Handle, out var bar);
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
            var y = edge == BarEdge.Top ? bar.Bottom + gap - shadow : bar.Top - gap - r.Height + shadow;
            Native.SetWindowPos(hwnd, 0, x, y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        Place();
        SizeChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        Activate();
        var slide = new TranslateTransform();
        ((Border)Content).RenderTransform = slide;
        var time = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 160 : 0);
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(edge == BarEdge.Top ? -10 : 10, 0, time) { EasingFunction = new CubicEase() });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
    }

    void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        if (_current == this) _current = null;
        Close();
    }
}
