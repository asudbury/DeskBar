using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DeskBar;

/// <summary>A short message near the bottom of the screen, which never takes the focus or a click.</summary>
sealed class Hud : Window
{
    static Hud? _current;

    readonly TextBlock _glyph = Ui.Glyph("", 20), _text = Ui.Text("", 15, bold: true);
    readonly Border _border;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.8) };

    /// <param name="color">Shown with white text. Leave out for the theme's colors.</param>
    public static void Show(string glyph, string text, Brush? color = null)
    {
        // A new window each time, so that it has the scale of the display it opens on.
        _current?.Close();
        _current = new Hud(glyph, text, color);
        _current.Open(Shortcuts.ActiveMonitor());
    }

    /// <summary>Builds the message. Nothing in it can be clicked or focused.</summary>
    Hud(string glyph, string text, Brush? color)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Focusable = false;
        Topmost = true;
        Title = text;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        UseLayoutRounding = true;
        (_glyph.Text, _text.Text) = (glyph, text);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Assertive);
        _border = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(20, 13, 22, 13), Child = Ui.Row(12, _glyph, _text) };
        if (color is null) _border.SetResourceReference(Border.BackgroundProperty, "Bar.Flyout");
        else
        {
            _border.Background = color;
            _glyph.Foreground = _text.Foreground = Brushes.White;
        }
        _border.SetResourceReference(Border.BorderBrushProperty, ThemeKeys.Line);
        Content = _border;
        _timer.Tick += (_, _) => Close();
        Closed += (_, _) => { _timer.Stop(); if (_current == this) _current = null; };
    }

    /// <summary>Shows it in the middle, a little above the bottom of the display, without taking the focus.</summary>
    void Open(MonitorInfo m)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, checked((IntPtr)(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT)));
        Native.SetWindowPos(hwnd, 0, m.Work.Left, m.Work.Top, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Opacity = 0; // until it is in place
        Show();
        UpdateLayout();
        Native.GetWindowRect(hwnd, out var r);
        Native.SetWindowPos(hwnd, 0, m.Work.Left + (m.Work.Width - r.Width) / 2, m.Work.Bottom - r.Height - (int)(90 * m.Scale), 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        Opacity = 1;
        // Screen readers read it out, as it never gets the focus.
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(_text)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        _timer.Start();
    }
}
