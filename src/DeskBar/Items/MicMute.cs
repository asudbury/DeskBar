using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskBar.Items;

/// <summary>Shows and switches the microphones; <see cref="Microphone"/> does the work.</summary>
[BarItem("mic", "Mic mute", Description = "Click to mute every microphone. Red means nobody can hear you.", Glyph = "\uE720")]
public sealed class MicMuteItem : BarItem
{
    /// <summary>White text on it is easy to read, on light and dark themes.</summary>
    internal static readonly SolidColorBrush Red = Frozen(0xC4, 0x2B, 0x1C);

    readonly TextBlock _glyph = Ui.Glyph("\uE720", 16), _text = Ui.Text("", 12, bold: true);
    Button? _view;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ToggleSetting("text", "Show \"Muted\" or \"Live\" next to the icon", true),
        new ToggleSetting("hide", "Hide while no app is using the microphone. It stays while muted.", false),
    ];

    // Frozen brushes cannot change, which lets every display share them.
    static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public override FrameworkElement CreateView()
    {
        _view = Ui.Button(Ui.Row(6, _glyph, _text), "Microphone", () => _ = Microphone.Toggle());
        Microphone.Subscribe(Update);
        Update();
        return _view;
    }

    void Update() => Show(Microphone.State);

    /// <summary>Muted is solid red. In use, or only partly muted, has the accent color, as you may be heard.</summary>
    void Show(MicState? s)
    {
        var inUse = s is { Apps.Count: > 0 };
        var muted = s is { Muted: true };
        var partly = s is { Muted: false, MainMuted: true };
        _glyph.Text = muted || partly ? "\uF781" : "\uE720";
        _text.Text = muted ? "Muted" : partly ? "Partly muted" : inUse ? "Live" : "";
        _text.Visibility = _text.Text.Length > 0 && Context.GetBool("text", true) ? Visibility.Visible : Visibility.Collapsed;
        if (muted) _view!.Background = Red; else _view!.ClearValue(Control.BackgroundProperty);
        foreach (var t in new[] { _glyph, _text })
            if (muted) t.Foreground = Brushes.White;
            else t.SetResourceReference(TextBlock.ForegroundProperty, s is { Found: false } ? ThemeKeys.SubText : inUse || partly ? ThemeKeys.Accent : ThemeKeys.Text);
        _view.Visibility = Context.GetBool("hide") && !inUse && !muted && !partly ? Visibility.Collapsed : Visibility.Visible;

        var use = inUse ? $" In use by {string.Join(", ", s!.Apps)}." : "";
        var tip = s is null ? "Microphone"
            : !s.Found ? "No microphone found"
            : muted ? $"Microphone muted.{use} Click to unmute."
            : partly ? $"Your main microphone is muted, but another one is on.{use} Click to mute them all."
            : $"Microphone on.{use} Click to mute.";
        _view.ToolTip = tip + Shortcuts.Hint("mic");
        System.Windows.Automation.AutomationProperties.SetName(_view, tip);
    }

    public override void Dispose() { Microphone.Unsubscribe(Update); base.Dispose(); }
}
