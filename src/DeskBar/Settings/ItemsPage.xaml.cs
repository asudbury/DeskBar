using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskBar.Settings;

public partial class ItemsPage : LivePage
{
    readonly ItemsVm _vm = new();

    public ItemsPage()
    {
        InitializeComponent();
        DataContext = _vm;
    }

    protected override void Refresh() => _vm.Refresh();

    static T Data<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    void Up_Click(object s, RoutedEventArgs e) => ItemsVm.Step(Data<ItemVm>(s).Config, -1);
    void Down_Click(object s, RoutedEventArgs e) => ItemsVm.Step(Data<ItemVm>(s).Config, 1);
    void Options_Click(object s, RoutedEventArgs e) { var i = Data<ItemVm>(s); i.Expanded = !i.Expanded; }
    void Remove_Click(object s, RoutedEventArgs e) { Host.Config.Items.Remove(Data<ItemVm>(s).Config); Host.RebuildItems(); }
    void Add_Click(object s, RoutedEventArgs e) => Host.AddItem(Data<ItemType>(s));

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
