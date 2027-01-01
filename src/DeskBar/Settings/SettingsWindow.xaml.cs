using System.Windows;
using System.Windows.Controls;

namespace DeskBar.Settings;

/// <summary>A page in the list on the left.</summary>
/// <param name="Id">Used in code, and after "--settings" on the command line.</param>
/// <param name="Create">Pages are made anew each time they open, so they always show current settings.</param>
public sealed record PageInfo(string Id, string Title, string Note, string Glyph, Func<UserControl> Create);

/// <summary>The settings window. To add a page, add a line to <see cref="Pages"/>.</summary>
public partial class SettingsWindow : Window
{
    static readonly PageInfo[] Pages =
    [
        new("displays", "Displays", "Choose which displays have a bar.", "\uE7F4", () => new DisplaysPage()),
        new("items", "Items", "Drag to arrange. The numbers show which displays an item is on.", "\uECA5", () => new ItemsPage()),
        new("look", "Appearance", "Theme, accent color and size.", "\uE771", () => new LookPage()),
        new("behavior", "Behavior", "Where the bar sits and when it gets out of the way.", "\uE9E9", () => new BehaviorPage()),
        new("shortcuts", "Shortcuts", "Keys that work in any app, even when the bar is hidden.", "\uE765", () => new ShortcutsPage()),
        new("plugins", "Plugins", "Add new items by dropping in a file. No restart needed.", "\uEA86", () => new PluginsPage()),
    ];

    public SettingsWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {App.Version}";
        Nav.ItemsSource = Pages;
        Nav.SelectedIndex = 0;
        // A maximized window with a custom frame extends past the screen by the frame's width.
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
    }

    /// <summary>Shows a page by its id, or the first page if there is no such id.</summary>
    public void Open(string page) => Nav.SelectedItem = Pages.FirstOrDefault(p => p.Id == page) ?? Pages[0];
    public void Expand(ItemConfig item) => (Page.Content as ItemsPage)?.Expand(item);

    void Nav_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is not PageInfo p) return;
        PageTitle.Text = p.Title;
        PageNote.Text = p.Note;
        Page.Content = p.Create();
        Scroller.ScrollToTop();
    }

    void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}

/// <summary>Base for pages that follow changes made elsewhere, such as the bar's right-click menu.</summary>
public abstract class LivePage : UserControl
{
    protected LivePage()
    {
        Loaded += (_, _) => { Host.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => Host.Changed -= Refresh;
    }

    protected abstract void Refresh();
}
