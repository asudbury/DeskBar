using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DeskBar.Settings;

/// <summary>Choosing keys: click a shortcut, and the next combination pressed becomes the new one.</summary>
public partial class ShortcutsPage : UserControl
{
    readonly List<ShortcutVm> _all = [.. Shortcuts.All.Select(s => new ShortcutVm(s))];

    public ShortcutsPage()
    {
        InitializeComponent();
        List.ItemsSource = _all;
        // Closing the window does not always move the focus first.
        Unloaded += (_, _) => { foreach (var s in _all) s.Cancel(); };
    }

    static ShortcutVm Vm(object sender) => (ShortcutVm)((FrameworkElement)sender).DataContext;

    void Keys_Click(object sender, RoutedEventArgs e) { if (!Vm(sender).Recording) Vm(sender).Record(); }
    void Keys_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => Vm(sender).Cancel();
    void Off_Click(object sender, RoutedEventArgs e) => Vm(sender).Set(null);

    /// <summary>While recording, takes every key before the button or the window can use it.</summary>
    void Keys_KeyDown(object sender, KeyEventArgs e)
    {
        var vm = Vm(sender);
        if (!vm.Recording) return;
        // With Alt held, Windows reports "System" and keeps the real key apart.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Tab) return; // moves on, which cancels
        e.Handled = true;
        if (key == Key.Escape) vm.Cancel();
        else if (!e.IsRepeat) vm.Press(e.KeyboardDevice.Modifiers, key);
    }

    void Keys_KeyUp(object sender, KeyEventArgs e)
    {
        if (!Vm(sender).Recording) return;
        e.Handled = true; // the space bar would click the button
        Vm(sender).Press(e.KeyboardDevice.Modifiers, Key.None);
    }

    void Standard_Click(object sender, RoutedEventArgs e)
    {
        // All off first, so that swapped shortcuts do not get in each other's way.
        foreach (var s in _all) s.Set(null);
        foreach (var s in _all) s.SetStandard();
    }
}

/// <summary>One shortcut on the page.</summary>
sealed class ShortcutVm(Shortcut shortcut) : Observable
{
    // What is held down so far, such as "Ctrl+…".
    string _pressed = "";

    public string Title => shortcut.Title;
    public string Note => shortcut.Note;
    public bool Recording { get; private set; }
    public bool IsOn => shortcut.Combo is not null;
    public string Text => Recording ? _pressed.Length > 0 ? _pressed : "Press the new keys" : shortcut.Combo?.ToString() ?? "Off";
    public string KeysName => $"{Title}: {Text}";
    public string OffName => $"Turn off: {Title}";
    public string Problem { get; private set; } = shortcut is { Combo: { } c, Active: false } ? $"{c} does not work, because another app uses it. Choose different keys." : "";

    /// <summary>Starts waiting for keys. All shortcuts pause, or pressing the old one would run it.</summary>
    public void Record()
    {
        Shortcuts.Pause();
        (Recording, _pressed, Problem) = (true, "", "");
        Update();
    }

    /// <summary>Stops waiting and keeps the old keys.</summary>
    public void Cancel()
    {
        if (!Recording) return;
        Recording = false;
        Shortcuts.Resume();
        Update();
    }

    /// <summary>Takes a usable combination, or shows what is held and what is missing.</summary>
    public void Press(ModifierKeys modifiers, Key key)
    {
        var combo = new KeyCombo(modifiers & ~ModifierKeys.Windows, key);
        if (combo.IsValid && !modifiers.HasFlag(ModifierKeys.Windows)) { Set(combo); return; }
        var onlyModifiers = key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt;
        _pressed = string.Join("+", KeyCombo.Held(modifiers).Append("…"));
        if (_pressed == "…") _pressed = "";
        if (!onlyModifiers) Problem = "Hold at least two of Ctrl, Shift and Alt, then press a letter, a number or F1 to F12.";
        Update();
    }

    /// <summary>Changes the keys, or turns the shortcut off with null.</summary>
    public void Set(KeyCombo? combo)
    {
        Recording = false;
        Problem = Shortcuts.Set(shortcut, combo) ?? "";
        Update();
    }

    public void SetStandard() => Set(KeyCombo.Parse(shortcut.Standard));

    void Update()
    {
        foreach (var name in new[] { nameof(Text), nameof(KeysName), nameof(IsOn), nameof(Problem) }) Raise(name);
    }
}
