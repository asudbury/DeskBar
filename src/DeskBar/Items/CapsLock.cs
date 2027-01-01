using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeskBar.Items;

[BarItem("capslock", "Caps Lock", Description = "Lights up while Caps Lock is on. Click to switch it.", Glyph = "\uE8E9")]
public sealed class CapsLockItem : BarItem
{
    // Windows' codes for the two keys.
    const int Caps = 0x14, Num = 0x90;

    // Windows does not announce these keys, so look often enough to seem immediate.
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly List<(int Key, Button Button, Border Pill, TextBlock Text)> _keys = [];
    // From the settings: take no room while off.
    bool _onlyWhenOn;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ToggleSetting("onlyOn", "Hide while off", false),
        new ToggleSetting("num", "Also show Num Lock", false),
    ];

    public override FrameworkElement CreateView()
    {
        _onlyWhenOn = Context.GetBool("onlyOn");
        var row = Ui.Row(0, Key(Caps, "Caps Lock"));
        if (Context.GetBool("num")) row.Children.Add(Key(Num, "Num Lock"));
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
        return row;
    }

    /// <summary>Makes the button for one key. Clicking it presses that key.</summary>
    Button Key(int key, string name)
    {
        var text = Ui.Text("", 11, bold: true);
        text.MinWidth = 78; // the same width on and off, so the items beside it stay put
        text.TextAlignment = TextAlignment.Center;
        var pill = new Border { Child = text, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 3, 7, 3) };
        var button = Ui.Button(pill, name, () => Native.PressKey((byte)key));
        button.Padding = new Thickness(3, 0, 3, 0);
        _keys.Add((key, button, pill, text));
        return button;
    }

    void Update()
    {
        foreach (var (key, button, pill, text) in _keys)
        {
            // The lowest bit is on or off; the highest is whether the key is down.
            var on = (Native.GetKeyState(key) & 1) != 0;
            if (button.Tag is bool was && was == on) continue;
            button.Tag = on;
            text.Text = $"{(key == Caps ? "Caps Lock" : "Num Lock")} {(on ? "ON" : "Off")}";
            if (on) pill.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Accent);
            else pill.ClearValue(Border.BackgroundProperty);
            text.SetResourceReference(TextBlock.ForegroundProperty, on ? ThemeKeys.AccentText : ThemeKeys.SubText);
            button.Visibility = on || !_onlyWhenOn ? Visibility.Visible : Visibility.Collapsed;
            var state = $"{(key == Caps ? "Caps Lock" : "Num Lock")} is {(on ? "on" : "off")}";
            button.ToolTip = state;
            System.Windows.Automation.AutomationProperties.SetName(button, state);
        }
    }

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}
