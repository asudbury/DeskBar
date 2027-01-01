using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace DeskBar.Items;

/// <summary>A list of short notes. <see cref="NoteStore"/> keeps them; this shows them.</summary>
[BarItem("notes", "Quick notes", Description = "Jot down a note or a to-do, and tick it off when done.", Glyph = "\uE9D5")]
public sealed class NotesItem : BarItem
{
    const string Count = "Number left", Latest = "Latest note", IconOnly = "Icon only";

    static string _draft = ""; // clicking elsewhere closes the flyout, which must not lose what was typed

    readonly TextBlock _text = Ui.Text("", 12);
    // Parts of the flyout that are filled again after each change.
    readonly StackPanel _list = new(), _footer = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
    string _show = Count;
    Button? _view;

    public override IReadOnlyList<ItemSetting> Settings => [new ChoiceSetting("show", "Show on the bar", Count, Count, Latest, IconOnly)];

    public override FrameworkElement CreateView()
    {
        _show = Context.GetString("show", Count);
        _text.MaxWidth = 170;
        _view = Ui.Button(Ui.Row(7, Ui.Glyph("\uE9D5"), _text), "Quick notes", () => Context.ShowFlyout(_view!, Flyout));
        NoteStore.Changed += Update;
        Update();
        return _view;
    }

    /// <summary>The part on the bar.</summary>
    void Update()
    {
        var open = NoteStore.Notes.Where(n => !n.Done).ToList();
        _text.Text = _show == Latest ? open.FirstOrDefault()?.Text ?? "" : _show == Count && open.Count > 0 ? $"{open.Count}" : "";
        _text.Visibility = _text.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var name = open.Count == 0 ? "Quick notes" : $"Quick notes, {open.Count} left";
        _view!.ToolTip = name;
        AutomationProperties.SetName(_view, name);
    }

    /// <summary>The panel, also opened by the keyboard shortcut. It must not use Context: a shortcut has no bar.</summary>
    internal StackPanel Flyout()
    {
        var hint = Ui.Text("Type a note and press Enter", 12.5, ThemeKeys.SubText);
        hint.IsHitTestVisible = false;
        hint.Margin = new Thickness(12, 0, 12, 0);
        var input = Box(_draft, "New note");
        void ShowHint() => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowHint();
        input.TextChanged += (_, _) => { _draft = input.Text; ShowHint(); };
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (NoteStore.Add(input.Text)) input.Clear();
            Fill();
        };
        input.Loaded += (_, _) => { input.Focus(); input.CaretIndex = input.Text.Length; };

        Detach(_list);
        Detach(_footer);
        Fill();
        var scroll = new ScrollViewer { Content = _list, MaxHeight = 380, Margin = new Thickness(0, 10, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return new StackPanel { Width = 320, Children = { Ui.Text("Quick notes", 15, bold: true), new Grid { Margin = new Thickness(0, 10, 0, 0), Children = { input, hint } }, scroll, _footer } };
    }

    // The same list is shown again each time the flyout opens.
    static void Detach(FrameworkElement e)
    {
        if (e.Parent is Panel p) p.Children.Remove(e);
        else if (e.Parent is ContentControl c) c.Content = null;
    }

    /// <summary>Shows the notes, unfinished ones first, and the buttons that apply now.</summary>
    void Fill()
    {
        _list.Children.Clear();
        foreach (var note in NoteStore.Notes.OrderBy(n => n.Done)) _list.Children.Add(Row(note));
        if (_list.Children.Count == 0) _list.Children.Add(Ui.Text("Nothing here yet", 12, ThemeKeys.SubText));

        _footer.Children.Clear();
        if (NoteStore.Notes.Any(n => n.Done)) AddButton("Clear done", NoteStore.ClearDone);
        if (NoteStore.CanUndo) AddButton("Undo delete", NoteStore.Undo);
        if (NoteStore.Problem is { } problem)
        {
            var text = Ui.Text(problem, 12, ThemeKeys.SubText);
            text.TextWrapping = TextWrapping.Wrap;
            text.MaxWidth = 300 - _footer.Children.Count * 110;
            _footer.Children.Add(text);
        }

        void AddButton(string label, Action action)
        {
            var b = Ui.DialogButton(label, () => { action(); Fill(); });
            b.Margin = new Thickness(0, 0, 8, 0);
            _footer.Children.Add(b);
        }
    }

    /// <summary>One note: tick, text and delete.</summary>
    DockPanel Row(Note note)
    {
        var tick = SmallButton(note.Done ? "\uE73D" : "\uE739", note.Done ? $"Not done: {note.Text}" : $"Done: {note.Text}", note.Done ? "Mark as not done" : "Mark as done", () => NoteStore.SetDone(note, !note.Done));
        var delete = SmallButton("\uE711", $"Delete: {note.Text}", "Delete", () => NoteStore.Delete(note));
        DockPanel.SetDock(tick, Dock.Left);
        DockPanel.SetDock(delete, Dock.Right);

        var label = Ui.Text(note.Text, 13, note.Done ? ThemeKeys.SubText : ThemeKeys.Text);
        label.TextWrapping = TextWrapping.Wrap;
        if (note.Done) label.TextDecorations = TextDecorations.Strikethrough;
        var text = Ui.Button(label, "Click to edit", () => { });
        AutomationProperties.SetName(text, $"Edit: {note.Text}");
        text.Height = double.NaN;
        text.MinHeight = 30;
        text.Padding = new Thickness(6, 5, 6, 5);
        text.HorizontalContentAlignment = HorizontalAlignment.Left;
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2), Children = { tick, delete, text } };
        text.Click += (_, _) => Edit(row, text, label, note);
        return row;
    }

    /// <summary>A square icon button that shows the list again afterwards.</summary>
    Button SmallButton(string glyph, string name, string tip, Action action)
    {
        var b = Ui.Button(Ui.Glyph(glyph, 13, ThemeKeys.SubText), tip, () => { action(); Fill(); });
        AutomationProperties.SetName(b, name);
        b.Width = b.Height = 30;
        b.MinWidth = 0;
        b.Padding = default;
        b.VerticalAlignment = VerticalAlignment.Top;
        return b;
    }

    /// <summary>Turns a note into a text box. Enter and leaving the box save; Escape does not.</summary>
    static void Edit(DockPanel row, Button text, TextBlock label, Note note)
    {
        var box = Box(note.Text, "Edit note");
        var finished = false;
        // Only this row changes, so a click on another row's button, which ends the edit, still lands.
        void Finish(bool save)
        {
            if (finished) return;
            finished = true;
            if (save) NoteStore.Edit(note, box.Text);
            label.Text = note.Text;
            row.Children.Remove(box);
            row.Children.Add(text);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true; // Escape would close the flyout
            Finish(e.Key == Key.Enter);
            text.Focus();
        };
        // The right-click menu borrows the focus; ending the edit then would leave it nowhere to paste.
        box.LostKeyboardFocus += (_, e) => { if (e.NewFocus is not ContextMenu) Finish(true); };
        box.Unloaded += (_, _) => Finish(true);
        row.Children.Remove(text);
        row.Children.Add(box);
        box.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
    }

    /// <summary>A text box for one note.</summary>
    static TextBox Box(string text, string name)
    {
        var box = new TextBox { Text = text, MaxLength = NoteStore.MaxLength };
        AutomationProperties.SetName(box, name);
        // A one-line box would drop everything after the first line of a paste.
        DataObject.AddPastingHandler(box, (_, e) =>
        {
            if (e.DataObject.GetDataPresent(DataFormats.UnicodeText) && e.DataObject.GetData(DataFormats.UnicodeText) is string s && s.AsSpan().IndexOfAny('\r', '\n') >= 0)
                e.DataObject = new DataObject(DataFormats.UnicodeText, NoteStore.OneLine(s));
        });
        return box;
    }

    public override void Dispose()
    {
        NoteStore.Changed -= Update;
        base.Dispose();
    }
}

/// <summary>One note, as saved in notes.json.</summary>
sealed class Note
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

/// <summary>One list for every display, newest first, saved to notes.json after each change. UI thread only.</summary>
static class NoteStore
{
    public const int MaxLength = 1000;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    // _notes is null until the file has been read. _undo is the whole list from before the last delete.
    static readonly List<Note> Empty = [];
    static List<Note>? _notes;
    static List<Note>? _undo;

    static string FilePath => Path.Combine(ConfigStore.Folder, "notes.json");

    /// <summary>A note was added, changed or removed.</summary>
    public static event Action? Changed;
    /// <summary>What went wrong with the file, to show to the user; null if all is well.</summary>
    public static string? Problem { get; private set; }
    public static bool CanUndo => _undo is not null;
    public static IReadOnlyList<Note> Notes => Load() ?? Empty;

    /// <summary>Makes line breaks and repeated spaces into single spaces.</summary>
    public static string OneLine(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>False if nothing was added, so the caller can keep the text.</summary>
    public static bool Add(string text)
    {
        text = OneLine(text);
        if (text.Length == 0 || Load() is not { } notes) return false;
        notes.Insert(0, new Note { Text = text });
        Save();
        return true;
    }

    public static void Edit(Note note, string text)
    {
        text = OneLine(text);
        if (text.Length == 0 || text == note.Text) return;
        note.Text = text;
        Save();
    }

    public static void SetDone(Note note, bool done) { note.Done = done; Save(); }
    public static void Delete(Note note) => Remove(n => n == note);
    public static void ClearDone() => Remove(n => n.Done);

    /// <summary>Deletes the matching notes and remembers the list for <see cref="Undo"/>.</summary>
    static void Remove(Predicate<Note> which)
    {
        if (Load() is not { } notes) return;
        _undo = [.. notes];
        notes.RemoveAll(which);
        Save();
    }

    /// <summary>Brings back what was last deleted, and keeps notes added since.</summary>
    public static void Undo()
    {
        if (_undo is null || Load() is not { } notes) return;
        _notes = [.. notes.Except(_undo), .. _undo];
        _undo = null;
        Save();
    }

    /// <summary>Null while the file cannot be opened: starting empty then would overwrite the notes.</summary>
    static List<Note>? Load()
    {
        if (_notes is not null) return _notes;
        try
        {
            _notes = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(FilePath), Json) ?? [] : [];
            _notes.RemoveAll(n => n is null || string.IsNullOrWhiteSpace(n.Text));
            Problem = null;
        }
        // A damaged file: keep a copy, as the next save replaces it.
        catch (JsonException e)
        {
            try
            {
                File.Copy(FilePath, Path.Combine(ConfigStore.Folder, $"notes.bad-{DateTime.Now:yyyyMMdd-HHmmss}.json"), true);
                _notes = [];
                Problem = "The old notes could not be read. A copy is in the DeskBar folder.";
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Problem = "The notes could not be read."; }
            Log.Write("notes.json could not be read", e);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = "The notes could not be opened. Try again in a moment.";
            Log.Write("notes.json could not be opened", e);
        }
        return _notes;
    }

    /// <summary>Writes the file at once. The notes stay in memory if that fails, and the next save includes them.</summary>
    static void Save()
    {
        try
        {
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_notes, Json));
            File.Move(tmp, FilePath, true);
            Problem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = "The last change could not be saved.";
            Log.Write("Saving notes failed", e);
        }
        Changed?.Invoke();
    }
}
