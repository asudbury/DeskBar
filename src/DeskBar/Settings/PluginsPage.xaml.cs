using System.Windows;

namespace DeskBar.Settings;

/// <summary>Lists the plugin files with any errors, and installs files dropped on it by copying them to the plugins folder.</summary>
public partial class PluginsPage : LivePage
{
    public PluginsPage() => InitializeComponent();

    protected override void Refresh()
    {
        Files.ItemsSource = Host.Plugins.Files;
        Empty.Visibility = Host.Plugins.Files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Open_Click(object s, RoutedEventArgs e) => Shell.Open(PluginManager.UserFolder);
    void Reload_Click(object s, RoutedEventArgs e) => Host.Plugins.Reload();

    void Files_DragOver(object s, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void Files_Drop(object s, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        foreach (var p in paths)
        {
            try
            {
                var target = Path.Combine(PluginManager.UserFolder, Path.GetFileName(p));
                if (Directory.Exists(p)) CopyFolder(p, target);
                else if (p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".bar.json", StringComparison.OrdinalIgnoreCase)) File.Copy(p, target, true);
                else MessageBox.Show($"{Path.GetFileName(p)} is not a plugin. Use a .dll, a folder or a .bar.json file.", "DeskBar");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Write($"Installing {p} failed", ex);
                MessageBox.Show($"Could not add {Path.GetFileName(p)}.\n\n{ex.Message}", "DeskBar");
            }
        }
        // The folder watcher notices the new files and reloads.
    }

    /// <summary>Copies a folder with everything in it, over an older version.</summary>
    static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(from)) CopyFolder(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
