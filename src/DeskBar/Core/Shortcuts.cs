using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace DeskBar.Core;

/// <summary>Keys pressed together, such as Ctrl+Shift+Alt+M.</summary>
readonly record struct KeyCombo(ModifierKeys Modifiers, Key Key)
{
    static readonly (ModifierKeys Modifier, string Name)[] Names = [(ModifierKeys.Control, "Ctrl"), (ModifierKeys.Shift, "Shift"), (ModifierKeys.Alt, "Alt")];

    /// <summary>One modifier is not enough: a shortcut is taken from every app, and Ctrl+C or Alt+F4 would be lost.</summary>
    public bool IsValid => Key is (>= Key.F13 and <= Key.F24)
        || (Key is (>= Key.A and <= Key.Z) or (>= Key.D0 and <= Key.D9) or (>= Key.F1 and <= Key.F12) && Held(Modifiers).Count() >= 2);

    public static IEnumerable<string> Held(ModifierKeys modifiers) => Names.Where(n => modifiers.HasFlag(n.Modifier)).Select(n => n.Name);

    public override string ToString() => string.Join('+', Held(Modifiers).Append(Key is >= Key.D0 and <= Key.D9 ? Key.ToString()[1..] : Key.ToString()));

    /// <summary>The opposite of ToString; null for text that is not a usable combination.</summary>
    public static KeyCombo? Parse(string text)
    {
        var modifiers = ModifierKeys.None;
        var key = Key.None;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (Names.FirstOrDefault(n => n.Name.Equals(part, StringComparison.OrdinalIgnoreCase)) is { Name: not null } m) modifiers |= m.Modifier;
            else if (key != Key.None || !Enum.TryParse(part is [>= '0' and <= '9'] ? "D" + part : part, true, out key)) return null;
        }
        var combo = new KeyCombo(modifiers, key);
        return combo.IsValid ? combo : null;
    }
}

/// <summary>Something that can be started from the keyboard.</summary>
/// <param name="id">Name in config.json; do not change it.</param>
/// <param name="standard">The keys until the user picks others.</param>
sealed class Shortcut(string id, string title, string note, string standard, Action run)
{
    public string Id => id;
    public string Title => title;
    public string Note => note;
    public string Standard => standard;
    public Action Run => run;

    /// <summary>Null when turned off.</summary>
    public KeyCombo? Combo => KeyCombo.Parse(Host.Config.Shortcuts.GetValueOrDefault(id, standard));
    /// <summary>Windows accepted it, so pressing the keys works.</summary>
    public bool Active { get; set; }
}

/// <summary>Keys that work in any app. UI thread only.</summary>
static class Shortcuts
{
    // WM_HOTKEY is the message Windows sends. NoRepeat ignores a key that is held down. MessageOnly makes a window nobody can see.
    const int WM_HOTKEY = 0x312;
    const uint NoRepeat = 0x4000;
    const IntPtr MessageOnly = -3;

    // Three modifiers, because Ctrl+Alt types characters on many keyboards and Ctrl+Alt+M adds a comment in Word and Google Docs.
    /// <summary>To add a shortcut, add it here; the settings page lists it by itself. Its place is its number for Windows.</summary>
    public static IReadOnlyList<Shortcut> All { get; } =
    [
        new("mic", "Mute or unmute the microphone", "Mutes every microphone. A message on the screen says whether you can be heard.", "Ctrl+Shift+Alt+M", () => _ = ToggleMic()),
        new("note", "Write a quick note", "Opens your notes in the middle of the screen. Type, press Enter to add it, then Esc to go back.", "Ctrl+Shift+Alt+N", OpenNotes),
    ];

    // Windows delivers the keys to this window.
    static HwndSource? _window;
    static bool _followingMic;

    /// <summary>Begins listening. Call once the settings are loaded.</summary>
    public static void Start()
    {
        _window = new HwndSource(new HwndSourceParameters("DeskBar shortcuts") { ParentWindow = MessageOnly, WindowStyle = 0 });
        _window.AddHook(Hook);
        Resume();
    }

    /// <summary>Gives the keys back to other apps.</summary>
    public static void Stop()
    {
        if (_window is null) return;
        Pause();
        _window.Dispose();
        _window = null;
    }

    /// <summary>The text for a tooltip, or nothing when the shortcut is off or does not work.</summary>
    public static string Hint(string id) => All.First(s => s.Id == id) is { Active: true, Combo: { } keys } ? $" ({keys})" : "";

    /// <summary>Lets go of the keys, so that they can be typed while choosing a new shortcut.</summary>
    public static void Pause()
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i].Active) Native.UnregisterHotKey(_window!.Handle, i);
            All[i].Active = false;
        }
    }

    /// <summary>Asks Windows for the keys in the settings. Ones that another app has are marked as not active.</summary>
    public static void Resume()
    {
        if (_window is null) return;
        Pause();
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i].Combo is not { } c) continue;
            // ModifierKeys has the same values as the MOD_ constants.
            All[i].Active = Native.RegisterHotKey(_window.Handle, i, (uint)c.Modifiers | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(c.Key));
            if (!All[i].Active) Log.Write($"The shortcut {c} is not available (error {Marshal.GetLastPInvokeError()})");
        }
    }

    /// <summary>Changes a shortcut; null turns it off. Returns what went wrong, and then keeps the old one.</summary>
    public static string? Set(Shortcut shortcut, KeyCombo? combo)
    {
        if (combo is { } c && All.FirstOrDefault(s => s != shortcut && s.Combo == c) is { } other)
        {
            Resume();
            return $"{c} is already used for \"{other.Title}\".";
        }
        var old = Host.Config.Shortcuts.GetValueOrDefault(shortcut.Id);
        Host.Config.Shortcuts[shortcut.Id] = combo?.ToString() ?? "";
        Resume();
        if (combo is not null && !shortcut.Active)
        {
            if (old is null) Host.Config.Shortcuts.Remove(shortcut.Id); else Host.Config.Shortcuts[shortcut.Id] = old;
            Resume();
            return $"Windows or another app already uses {combo}.";
        }
        Host.Store.Save();
        return null;
    }

    /// <summary>Receives the key presses; w is the number of the shortcut.</summary>
    static IntPtr Hook(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg != WM_HOTKEY || w < 0 || w >= All.Count) return 0;
        handled = true;
        All[w.ToInt32()].Run();
        return 0;
    }

    /// <summary>Mutes or unmutes, then says what really happened: the bar may be hidden.</summary>
    static async Task ToggleMic()
    {
        // Without the item on the bar nothing else would mute a microphone plugged in later.
        if (!_followingMic) { _followingMic = true; Microphone.Subscribe(() => { }); }
        var state = await Microphone.Toggle();
        if (state is null) Hud.Show("\uE720", "The microphone could not be changed");
        else if (!state.Found) Hud.Show("\uE720", "No microphone found");
        else if (state.Muted) Hud.Show("\uF781", "Microphone muted", Items.MicMuteItem.Red);
        else Hud.Show("\uE720", "Microphone on");
    }

    /// <summary>Shows the same panel as the Quick notes item, which does not have to be on the bar.</summary>
    static void OpenNotes() => FlyoutWindow.ToggleCentered(() => new Items.NotesItem().Flyout(), ActiveMonitor());

    /// <summary>The display you are working on.</summary>
    public static MonitorInfo ActiveMonitor()
    {
        var all = MonitorInfo.All();
        // 1 falls back to the main display.
        var handle = Native.MonitorFromWindow(Native.GetForegroundWindow(), 1);
        return all.FirstOrDefault(m => m.Handle == handle) ?? all.FirstOrDefault(m => m.Primary) ?? all[0];
    }
}
