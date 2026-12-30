using System.Globalization;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskBar.Sdk;

namespace FocusTimer;

/// <summary>Sample plugin: a countdown that is shared by every display.</summary>
[BarItem("sample.focus", "Focus timer", Description = "Click to start or pause, right side to reset", Glyph = "\uE916")]
public sealed class FocusTimerItem : BarItem
{
    // Each display has its own copy of the item, so the countdown itself is static.
    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    static DateTime _end;
    static TimeSpan? _left;
    static event Action? Changed;

    static FocusTimerItem() => Timer.Tick += (_, _) =>
    {
        _left = _end - DateTime.UtcNow;
        if (_left <= TimeSpan.Zero)
        {
            Timer.Stop();
            _left = null;
            SystemSounds.Exclamation.Play();
        }
        Changed?.Invoke();
    };

    readonly TextBlock _time = Ui.Text("", 12, bold: true);
    readonly TextBlock _icon = Ui.Glyph("\uE916", 14);
    Button? _reset;
    TimeSpan _length;

    public override IReadOnlyList<ItemSetting> Settings =>
        [new ChoiceSetting("minutes", "Length in minutes", "25", "5", "15", "25", "45", "60")];

    public override FrameworkElement CreateView()
    {
        _length = TimeSpan.FromMinutes(int.Parse(Context.GetString("minutes", "25"), CultureInfo.InvariantCulture));
        _reset = Ui.Button(Ui.Glyph("\uE72C", 12), "Reset timer", () => { Timer.Stop(); _left = null; Changed?.Invoke(); });
        var main = Ui.Button(Ui.Row(7, _icon, _time), "Start or pause the focus timer", Toggle);
        Changed += Update;
        Update();
        return Ui.Row(0, main, _reset);
    }

    void Toggle()
    {
        if (Timer.IsEnabled) Timer.Stop();
        else { _end = DateTime.UtcNow + (_left ?? _length); Timer.Start(); }
        Changed?.Invoke();
    }

    void Update()
    {
        var t = _left ?? _length;
        _time.Text = $"{(int)t.TotalMinutes}:{t.Seconds:00}";
        _icon.SetResourceReference(TextBlock.ForegroundProperty, Timer.IsEnabled ? ThemeKeys.Accent : ThemeKeys.Text);
        _reset!.Visibility = _left is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public override void Dispose() { Changed -= Update; base.Dispose(); }
}
