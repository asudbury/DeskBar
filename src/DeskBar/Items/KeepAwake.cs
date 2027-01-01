using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeskBar.Items;

/// <summary>Stops the PC from going to sleep by itself; <see cref="KeepAwake"/> does the work.</summary>
[BarItem("awake", "Keep awake", Description = "Stops the PC from going to sleep, for a while or until you turn it off", Glyph = "\uEC32")]
public sealed class KeepAwakeItem : BarItem
{
    readonly TextBlock _glyph = Ui.Glyph("\uEC32", 16), _text = Ui.Text("", 12, bold: true);
    Button? _view;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new TextSetting("until", "Also offer this time of day, for example 17:00 or 5pm. Leave empty for none.", "17:00"),
        new ToggleSetting("screen", "Keep the screen on too", true),
    ];

    public override FrameworkElement CreateView()
    {
        _view = Ui.Button(Ui.Row(6, _glyph, _text), "Keep awake", () => Context.ShowFlyout(_view!, Flyout));
        KeepAwake.Subscribe(Update);
        KeepAwake.UseScreen(Context.GetBool("screen", true));
        Update();
        return _view;
    }

    void Update()
    {
        var on = KeepAwake.On;
        _text.Text = !on ? "" : KeepAwake.Left is { } left ? Short(left) : "On";
        _text.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        foreach (var t in new[] { _glyph, _text }) t.SetResourceReference(TextBlock.ForegroundProperty, on ? ThemeKeys.Accent : ThemeKeys.Text);
        var tip = on ? $"Keeping the PC awake {Until()}" : "Keep awake is off. Click to keep the PC awake.";
        _view!.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(_view, tip);
    }

    static string Until() => KeepAwake.Until is { } end ? $"until {Clock(end.ToLocalTime())}" : "until you turn it off";

    /// <summary>A local time as Windows shows it, with "tomorrow" if it is not today.</summary>
    static string Clock(DateTime time) => time.ToString("t", CultureInfo.CurrentCulture) + (time.Date > DateTime.Today ? " tomorrow" : "");

    /// <summary>The next time a clock shows the typed time: today, or tomorrow if it has passed. Null if it is empty or not a time.</summary>
    internal static DateTime? Next(string typed, DateTime now)
    {
        if (!TimeOnly.TryParse(typed, CultureInfo.CurrentCulture, out var time) && !TimeOnly.TryParse(typed, CultureInfo.InvariantCulture, out time)) return null;
        var today = now.Date + time.ToTimeSpan();
        return today > now ? today : today.AddDays(1);
    }

    /// <summary>Rounded up, so it never says 0 min while still on.</summary>
    internal static string Short(TimeSpan left)
    {
        var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
        return minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
    }

    /// <summary>The choices. They are also there while on, to choose another time.</summary>
    StackPanel Flyout()
    {
        var panel = new StackPanel { Width = 210 };
        panel.Children.Add(Ui.Text("Keep awake", 15, bold: true));
        var state = Ui.Text(KeepAwake.On ? $"On {Until()}" : "Off. The PC sleeps as usual.", 12, ThemeKeys.SubText);
        state.Margin = new Thickness(0, 4, 0, 8);
        panel.Children.Add(state);
        void Add(string label, Action run)
        {
            var b = Ui.Button(Ui.Text(label, 13), label, () => { Context.CloseFlyout(); run(); });
            b.Height = 38;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            panel.Children.Add(b);
        }
        if (KeepAwake.On) Add("Turn off", KeepAwake.Stop);
        Add("30 minutes", () => KeepAwake.Start(TimeSpan.FromMinutes(30)));
        Add("1 hour", () => KeepAwake.Start(TimeSpan.FromHours(1)));
        Add("2 hours", () => KeepAwake.Start(TimeSpan.FromHours(2)));
        if (Next(Context.GetString("until", "17:00"), DateTime.Now) is { } end)
            Add($"Until {Clock(end)}", () => KeepAwake.Start(end.ToUniversalTime() - DateTime.UtcNow));
        Add("Until I turn it off", () => KeepAwake.Start(null));
        return panel;
    }

    public override void Dispose() { KeepAwake.Unsubscribe(Update); base.Dispose(); }
}

/// <summary>
/// One state for every display. UI thread only, and that matters: Windows ties the request to the thread that makes it.
/// Windows also drops the request when DeskBar closes, so the PC cannot stay awake by accident.
/// </summary>
static class KeepAwake
{
    // Often enough for the minutes on the bar to be right.
    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(5) };
    static event Action? Listeners;
    static bool _screen = true;

    static KeepAwake() => Timer.Tick += (_, _) => { if (Left <= TimeSpan.Zero) Stop(); else Listeners?.Invoke(); };

    public static bool On { get; private set; }
    /// <summary>When it ends, in UTC; null for no end.</summary>
    public static DateTime? Until { get; private set; }
    public static TimeSpan? Left => Until - DateTime.UtcNow;

    public static void Subscribe(Action changed) => Listeners += changed;

    /// <summary>Without an item on any bar nobody could see or stop it, so it then turns off.</summary>
    public static void Unsubscribe(Action changed)
    {
        Listeners -= changed;
        // Later, because an item that is only being rebuilt is back in a moment.
        Dispatcher.CurrentDispatcher.BeginInvoke(() => { if (Listeners is null && On) Stop(); }, DispatcherPriority.Background);
    }

    /// <summary>Starts, or changes the time if it is already on. Null is until <see cref="Stop"/>.</summary>
    public static void Start(TimeSpan? time)
    {
        Until = DateTime.UtcNow + time;
        On = Request(true);
        if (On) Timer.Start(); else Stop();
        Listeners?.Invoke();
    }

    public static void Stop()
    {
        Timer.Stop();
        (On, Until) = (false, null);
        Request(false);
        Listeners?.Invoke();
    }

    /// <summary>Whether the screen stays on as well.</summary>
    public static void UseScreen(bool screen)
    {
        if (_screen == screen) return;
        _screen = screen;
        if (On) Request(true);
    }

    static bool Request(bool on)
    {
        var flags = Native.ES_CONTINUOUS | (on ? Native.ES_SYSTEM_REQUIRED : 0) | (on && _screen ? Native.ES_DISPLAY_REQUIRED : 0);
        if (Native.SetThreadExecutionState(flags) != 0) return true;
        Log.Write("Windows refused the keep awake request");
        return false;
    }
}
