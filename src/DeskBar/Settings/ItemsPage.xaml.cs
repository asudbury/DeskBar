using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskBar.Settings;

/// <summary>Arranging items by dragging or with buttons, changing their options, and adding new ones.</summary>
public partial class ItemsPage : LivePage
{
    readonly ItemsVm _vm = new();

    public ItemsPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    protected override void Refresh() => _vm.Refresh();

    /// <summary>Opens an item's options without rebuilding the list, which would lose text being typed.</summary>
    public void Expand(ItemConfig item)
    {
        if (_vm.Zones.SelectMany(z => z.Items).FirstOrDefault(i => i.Config == item) is { } row) row.Expanded = true;
    }

    // The view model behind the row or button that was used.
    static T Data<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    void Up_Click(object s, RoutedEventArgs e) => ItemsVm.Step(Data<ItemVm>(s).Config, -1);
    void Down_Click(object s, RoutedEventArgs e) => ItemsVm.Step(Data<ItemVm>(s).Config, 1);
    void Options_Click(object s, RoutedEventArgs e) { var i = Data<ItemVm>(s); i.Expanded = !i.Expanded; }
    void Remove_Click(object s, RoutedEventArgs e) { Host.Config.Items.Remove(Data<ItemVm>(s).Config); Host.RebuildItems(); }
    void Add_Click(object s, RoutedEventArgs e) => Host.AddItem(Data<ItemType>(s));

    // Dragging starts at the grip. A row can be dropped on another row, to go before it, or on a zone, to go last.
    void Grip_MouseMove(object s, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
            DragDrop.DoDragDrop((DependencyObject)s, new DataObject(typeof(ItemVm), Data<ItemVm>(s)), DragDropEffects.Move);
    }

    static ItemVm? Dragged(DragEventArgs e) => e.Data.GetData(typeof(ItemVm)) as ItemVm;

    void Row_DragOver(object s, DragEventArgs e)
    {
        if (Dragged(e) is null) return;
        ((Border)s).SetResourceReference(Border.BorderBrushProperty, ThemeKeys.Accent); // line where it will land
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    void Row_DragLeave(object s, DragEventArgs e) => ((Border)s).BorderBrush = Brushes.Transparent;

    void Row_Drop(object s, DragEventArgs e)
    {
        ((Border)s).BorderBrush = Brushes.Transparent;
        if (Dragged(e) is not { } item) return;
        var target = Data<ItemVm>(s).Config;
        e.Handled = true;
        // Later, because the move rebuilds the very row this event comes from.
        Dispatcher.BeginInvoke(() => ItemsVm.Move(item.Config, target.Zone, target));
    }

    void Zone_DragOver(object s, DragEventArgs e)
    {
        e.Effects = Dragged(e) is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    void Zone_Drop(object s, DragEventArgs e)
    {
        if (Dragged(e) is not { } item) return;
        var zone = Data<ZoneVm>(s).Zone;
        e.Handled = true;
        Dispatcher.BeginInvoke(() => ItemsVm.Move(item.Config, zone, null));
    }
}
