using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DeskBar.Items;

/// <summary>Recently copied texts. <see cref="ClipboardHistory"/> keeps them; this shows them.</summary>
[BarItem("clipboard", "Clipboard history", Description = "Text you copied. Click one to copy it again.", Glyph = "\uE77F")]
public sealed class ClipboardItem : BarItem
{
    readonly TextBlock _text = Ui.Text("", 12);
    // _attached: this copy counts as a user of the history, and must be taken off once.
    bool _preview, _attached;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ChoiceSetting("count", "Texts to keep", "20", "10", "20", "50"),
        new ToggleSetting("preview", "Show the last text on the bar", false),
    ];

    public override FrameworkElement CreateView()
    {
        _preview = Context.GetBool("preview");
        _text.MaxWidth = 140;
        ClipboardHistory.Attach(int.Parse(Context.GetString("count", "20"), CultureInfo.InvariantCulture));
        _attached = true;
        ClipboardHistory.Changed += Update;
        Update();
        Button b = null!;
        b = Ui.Button(Ui.Row(7, Ui.Glyph("\uE77F"), _text), "Clipboard history", () => Context.ShowFlyout(b, Flyout));
        return b;
    }

    void Update()
    {
        var show = _preview && ClipboardHistory.Entries.Count > 0;
        _text.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) _text.Text = OneLine(ClipboardHistory.Entries[0]);
    }

    StackPanel Flyout()
    {
        var panel = Ui.Column(10, Ui.Text("Clipboard history", 15, bold: true));
        panel.Width = 320;
        if (ClipboardHistory.Entries.Count == 0)
        {
            var hint = Ui.Text("Text you copy appears here. It is kept in memory only, and is gone when DeskBar closes.", 12, ThemeKeys.SubText);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(hint);
            return panel;
        }
        var list = new StackPanel();
        foreach (var entry in ClipboardHistory.Entries)
        {
            var b = Ui.Button(Ui.Text(OneLine(entry), 12.5), "Copy again", () => { ClipboardHistory.Copy(entry); Context.CloseFlyout(); });
            System.Windows.Automation.AutomationProperties.SetName(b, OneLine(entry));
            b.ToolTip = entry.Length > 600 ? entry[..600] + "…" : entry;
            b.Height = 32;
            b.Margin = new Thickness(0, 0, 0, 2);
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            list.Children.Add(b);
        }
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 380, Margin = new Thickness(0, 10, 0, 10), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(Ui.DialogButton("Clear history", () => { ClipboardHistory.Clear(); Context.CloseFlyout(); }));
        return panel;
    }

    /// <summary>A short version for a single line; long texts are cut first, as only the start is seen.</summary>
    static string OneLine(string s) =>
        string.Join(' ', (s.Length > 200 ? s[..200] : s).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public override void Dispose()
    {
        ClipboardHistory.Changed -= Update;
        if (_attached) ClipboardHistory.Detach();
        _attached = false;
        base.Dispose();
    }
}

/// <summary>
/// One history for every display, in memory only. It listens only while the item is on a bar, and skips
/// what password managers and other apps mark as private. UI thread only.
/// </summary>
static class ClipboardHistory
{
    // Longest text kept, and WM_CLIPBOARDUPDATE, the message Windows sends after each copy.
    const int MaxLength = 100_000, ClipboardUpdate = 0x031D;
    static readonly List<string> Texts = [];
    static HwndSource? _window;
    // Displays showing the item, and how many texts to keep.
    static int _users, _max = 20;

    public static IReadOnlyList<string> Entries => Texts;
    public static event Action? Changed;

    /// <summary>Starts listening with the first user.</summary>
    public static void Attach(int max)
    {
        _users++;
        _max = max;
        Trim();
        if (_window is not null) return;
        _window = new HwndSource(new HwndSourceParameters("DeskBar clipboard") { ParentWindow = -3, WindowStyle = 0 }); // message-only
        _window.AddHook(WndProc);
        Native.AddClipboardFormatListener(_window.Handle);
    }

    /// <summary>Stops and forgets everything with the last user.</summary>
    public static void Detach()
    {
        _users--;
        // Items are recreated when settings change, so only stop when nobody comes back.
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_users > 0 || _window is null) return;
            Native.RemoveClipboardFormatListener(_window.Handle);
            _window.Dispose();
            _window = null;
            Texts.Clear();
        });
    }

    public static void Clear() { Texts.Clear(); Changed?.Invoke(); }

    /// <summary>Puts a text back on the clipboard.</summary>
    public static async void Copy(string text)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            try { Clipboard.SetDataObject(text, true); return; }
            catch (ExternalException) { await Task.Delay(60); } // another app has the clipboard open
        }
    }

    static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == ClipboardUpdate) Read();
        return 0;
    }

    /// <summary>Takes the new text, unless it is private. Tries again while another app has the clipboard open.</summary>
    static async void Read()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await Task.Delay(60); // let the app that copied finish
            try
            {
                if (_window is not null && Clipboard.GetDataObject() is { } data && !IsPrivate(data)
                    && data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text) Add(text);
                return;
            }
            catch (Exception e) when (e is ExternalException or OutOfMemoryException) { }
        }
    }

    /// <summary>The formats Windows documents for keeping content out of clipboard history.</summary>
    static bool IsPrivate(IDataObject data)
    {
        if (data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("Clipboard Viewer Ignore")) return true;
        const string allowed = "CanIncludeInClipboardHistory";
        if (!data.GetDataPresent(allowed)) return false;
        return data.GetData(allowed) is not MemoryStream s || s.Length < 4 || BitConverter.ToInt32(s.ToArray()) == 0;
    }

    /// <summary>Adds a text at the top; one that is already there moves up.</summary>
    static void Add(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength) return;
        Texts.Remove(text);
        Texts.Insert(0, text);
        Trim();
        Changed?.Invoke();
    }

    static void Trim() { if (Texts.Count > _max) Texts.RemoveRange(_max, Texts.Count - _max); }
}
