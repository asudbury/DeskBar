using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeskBar.Items;

[BarItem("capslock", "Caps Lock", Description = "Lights up while Caps Lock is on. Click to switch it.", Glyph = "\uE8E9")]
public sealed class CapsLockItem : BarItem
{
    const int Caps = 0x14, Num = 0x90;

    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    readonly List<(int Key, Button Button, Border Pill, TextBlock Text)> _keys = [];
    bool _onlyWhenOn;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ToggleSetting("onlyOn", "Hide while off", false),
        new ToggleSetting("num", "Also show Num Lock", false),
    ];

    public override FrameworkElement CreateView()
    {
        _onlyWhenOn = Context.GetBool("onlyOn");
        var row = Ui.Row(0, Key(Caps, "CAPS", "Caps Lock"));
        if (Context.GetBool("num")) row.Children.Add(Key(Num, "NUM", "Num Lock"));
        _timer.Tick += (_, _) => Update();
        _timer.Start();
        Update();
        return row;
    }

    Button Key(int key, string label, string name)
    {
        var text = Ui.Text(label, 11, bold: true);
        var pill = new Border { Child = text, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 3, 7, 3), BorderThickness = new Thickness(1) };
        pill.SetResourceReference(Border.BorderBrushProperty, ThemeKeys.Line);
        var button = Ui.Button(pill, name, () => Native.PressKey((byte)key));
        button.Padding = new Thickness(3, 0, 3, 0);
        _keys.Add((key, button, pill, text));
        return button;
    }

    void Update()
    {
        foreach (var (key, button, pill, text) in _keys)
        {
            var on = (Native.GetKeyState(key) & 1) != 0;
            if (button.Tag is bool was && was == on) continue;
            button.Tag = on;
            pill.SetResourceReference(Border.BackgroundProperty, on ? ThemeKeys.Accent : ThemeKeys.Card);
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
