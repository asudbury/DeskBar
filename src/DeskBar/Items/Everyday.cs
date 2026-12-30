using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace DeskBar.Items;

[BarItem("clock", "Clock", Description = "Time and date, with a calendar", Glyph = "\uE823", Zone = BarZone.Center)]
public sealed class ClockItem : BarItem
{
    readonly TextBlock _time = Ui.Text("", 14, bold: true), _date = Ui.Text("", 12, ThemeKeys.SubText);
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ToggleSetting("24h", "24-hour clock", true),
        new ToggleSetting("seconds", "Show seconds", false),
        new ToggleSetting("date", "Show date", true),
    ];

    public override FrameworkElement CreateView()
    {
        var seconds = Context.GetBool("seconds") ? ":ss" : "";
        var format = Context.GetBool("24h", true) ? $"HH:mm{seconds}" : $"h:mm{seconds} tt";
        _date.Visibility = Context.GetBool("date", true) ? Visibility.Visible : Visibility.Collapsed;
        void Update()
        {
            var now = DateTime.Now;
            _time.Text = now.ToString(format, CultureInfo.CurrentCulture);
            _date.Text = now.ToString("ddd d MMM", CultureInfo.CurrentCulture);
        }
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
        Button b = null!;
        b = Ui.Button(Ui.Row(9, _time, _date), "Calendar", () => Context.ShowFlyout(b, () => new MonthView()));
        return b;
    }

    public override void Dispose() { _timer.Stop(); base.Dispose(); }

    sealed class MonthView : StackPanel
    {
        DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

        public MonthView() { Width = 266; Build(); }

        void Build()
        {
            Children.Clear();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var nav = Ui.Row(0,
                Ui.Button(Ui.Glyph("\uE70E", 11), "Previous month", () => Go(-1)),
                Ui.Button(Ui.Glyph("\uE70D", 11), "Next month", () => Go(1)));
            foreach (Button b in nav.Children) b.Height = 30;
            DockPanel.SetDock(nav, Dock.Right);
            head.Children.Add(nav);
            head.Children.Add(Ui.Text(_month.ToString("MMMM yyyy", CultureInfo.CurrentCulture), 15, bold: true));
            Children.Add(head);

            var f = CultureInfo.CurrentCulture.DateTimeFormat;
            var first = (int)f.FirstDayOfWeek;
            var grid = new UniformGrid { Columns = 7 };
            for (var i = 0; i < 7; i++) grid.Children.Add(Cell(f.ShortestDayNames[(first + i) % 7], ThemeKeys.SubText, false));
            var day = _month.AddDays(-(((int)_month.DayOfWeek - first + 7) % 7));
            for (var i = 0; i < 42; i++, day = day.AddDays(1))
            {
                var today = day == DateTime.Today;
                var c = Cell(day.Day.ToString(CultureInfo.CurrentCulture), today ? ThemeKeys.AccentText : ThemeKeys.Text, today);
                if (day.Month != _month.Month) c.Opacity = 0.35;
                grid.Children.Add(c);
            }
            Children.Add(grid);
        }

        void Go(int by) { _month = _month.AddMonths(by); Build(); }

        static Border Cell(string text, string brush, bool filled)
        {
            var t = Ui.Text(text, 12.5, brush, filled);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new Border { Child = t, Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Margin = new Thickness(1) };
            if (filled) b.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Accent);
            return b;
        }
    }
}

[BarItem("volume", "Volume", Description = "Scroll to change it, click for a slider", Glyph = "\uE767")]
public sealed class VolumeItem : BarItem
{
    readonly TextBlock _glyph = Ui.Glyph("\uE767", 16), _text = Ui.Text("", 12);
    Slider? _slider;
    TextBlock? _percent;
    bool _updating;

    public override FrameworkElement CreateView()
    {
        _text.MinWidth = 24;
        Button b = null!;
        b = Ui.Button(Ui.Row(7, _glyph, _text), "Volume", () => Context.ShowFlyout(b, Flyout));
        b.MouseWheel += (_, e) =>
        {
            if (Audio.Get() is not { } v) return;
            Audio.SetLevel(Math.Round(v.Level * 50 + Math.Sign(e.Delta)) / 50);
            if (v.Muted && e.Delta > 0) Audio.SetMute(false);
            Update();
            e.Handled = true;
        };
        SystemStats.Updated += Update;
        Update();
        return b;
    }

    FrameworkElement Flyout()
    {
        _slider = new Slider { Width = 210, Maximum = 100, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true, SmallChange = 2, LargeChange = 10 };
        _slider.ValueChanged += (_, e) => { if (!_updating) { Audio.SetLevel(e.NewValue / 100); Update(); } };
        _percent = Ui.Text("", 13, bold: true);
        _percent.Width = 36;
        _percent.TextAlignment = TextAlignment.Right;
        var mute = Ui.Button(Ui.Glyph("\uE74F"), "Mute or unmute", () => { if (Audio.Get() is { } v) { Audio.SetMute(!v.Muted); Update(); } });
        mute.Height = 34;
        Update();
        var panel = Ui.Column(12, Ui.Text("Volume", 15, bold: true), Ui.Row(8, mute, _slider, _percent),
            Ui.DialogButton("Sound settings", () => { Context.CloseFlyout(); Shell.Open("ms-settings:sound"); }));
        return panel;
    }

    void Update()
    {
        var v = Audio.Get();
        var level = (v?.Level ?? 0) * 100;
        _glyph.Text = v is null || v.Value.Muted ? "\uE74F" : level switch { 0 => "\uE992", < 34 => "\uE993", < 67 => "\uE994", _ => "\uE995" };
        _text.Text = v is null ? "–" : $"{level:0}";
        if (_slider is null || _percent is null) return;
        _updating = true;
        if (!_slider.IsMouseCaptureWithin) _slider.Value = level;
        _updating = false;
        _percent.Text = $"{level:0}%";
    }

    public override void Dispose() { SystemStats.Updated -= Update; base.Dispose(); }
}

[BarItem("search", "Search", Description = "Opens Windows Search", Glyph = "\uE721", Zone = BarZone.Left)]
public sealed class SearchItem : BarItem
{
    public override FrameworkElement CreateView() => Ui.Button(Ui.Glyph("\uE721"), "Search", () => Shell.Open("ms-search:"));
}

[BarItem("desktop", "Show desktop", Description = "Hides all windows; click again to bring them back", Glyph = "\uE8FC")]
public sealed class DesktopItem : BarItem
{
    public override FrameworkElement CreateView() => Ui.Button(Ui.Glyph("\uE8FC"), "Show desktop", () =>
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            shell.ToggleDesktop();
        }
        catch (Exception e) { Log.Write("Show desktop failed", e); }
    });
}

[BarItem("screenshot", "Screenshot", Description = "Opens the Windows snipping bar", Glyph = "\uE722")]
public sealed class ScreenshotItem : BarItem
{
    public override FrameworkElement CreateView() => Ui.Button(Ui.Glyph("\uE722"), "Take a screenshot", () => Shell.Open("ms-screenclip:"));
}

[BarItem("settings", "DeskBar settings", Description = "Opens this window", Glyph = "\uE713")]
public sealed class SettingsItem : BarItem
{
    public override FrameworkElement CreateView() => Ui.Button(Ui.Glyph("\uE713"), "DeskBar settings", Context.OpenSettings);
}

[BarItem("separator", "Separator", Description = "A thin line between items. Add as many as you like.", Glyph = "\uE76F")]
public sealed class SeparatorItem : BarItem
{
    public override FrameworkElement CreateView()
    {
        var b = new Border { Width = 1, Height = 20, Margin = new Thickness(7, 0, 7, 0) };
        b.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Line);
        return new Border { Child = b, Background = System.Windows.Media.Brushes.Transparent };
    }
}

[BarItem("power", "Power", Description = "Lock, sleep, restart or shut down", Glyph = "\uE7E8")]
public sealed class PowerItem : BarItem
{
    public override FrameworkElement CreateView()
    {
        Button b = null!;
        b = Ui.Button(Ui.Glyph("\uE7E8"), "Power", () => Context.ShowFlyout(b, Flyout));
        return b;
    }

    FrameworkElement Flyout()
    {
        var panel = new StackPanel { Width = 190 };
        void Add(string glyph, string label, bool confirm, Action run)
        {
            var text = Ui.Text(label, 13);
            var armed = !confirm;
            var icon = Ui.Glyph(glyph);
            icon.Width = 20;
            var b = Ui.Button(Ui.Row(12, icon, text), label, () =>
            {
                // Restart and shut down need a second click.
                if (!armed) { armed = true; text.Text = $"Click again to {label.ToLowerInvariant()}"; return; }
                Context.CloseFlyout();
                run();
            });
            b.Height = 38;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            panel.Children.Add(b);
        }
        Add("\uE72E", "Lock", false, () => Native.LockWorkStation());
        Add("\uE708", "Sleep", false, () => Task.Run(() => Native.SetSuspendState(false, false, false)));
        Add("\uE777", "Restart", true, () => Shutdown("/r"));
        Add("\uE7E8", "Shut down", true, () => Shutdown("/s"));
        return panel;
    }

    static void Shutdown(string mode) =>
        Process.Start(new ProcessStartInfo("shutdown.exe", $"{mode} /t 0") { CreateNoWindow = true })?.Dispose();
}
