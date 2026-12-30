using System.Windows;
using System.Windows.Controls;

namespace DeskBar.Settings;

public sealed record PageInfo(string Id, string Title, string Note, string Glyph, Func<UserControl> Create);

public partial class SettingsWindow : Window
{
    static readonly PageInfo[] Pages =
    [
        new("displays", "Displays", "Choose which displays have a bar.", "\uE7F4", () => new DisplaysPage()),
        new("items", "Items", "Drag to arrange. The numbers show which displays an item is on.", "\uECA5", () => new ItemsPage()),
        new("look", "Appearance", "Theme, accent color and size.", "\uE771", () => new LookPage()),
        new("behavior", "Behavior", "Where the bar sits and when it gets out of the way.", "\uE9E9", () => new BehaviorPage()),
        new("plugins", "Plugins", "Add new items by dropping in a file. No restart needed.", "\uEA86", () => new PluginsPage()),
    ];

    public SettingsWindow()
    {
        InitializeComponent();
        Nav.ItemsSource = Pages;
        Nav.SelectedIndex = 0;
        // A maximized window with a custom frame extends past the screen by the frame's width.
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : default;
    }

    public void Open(string page) => Nav.SelectedItem = Pages.FirstOrDefault(p => p.Id == page) ?? Pages[0];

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
