using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DeskBar.Settings;

/// <summary>Theme, accent color, transparency, outline and sizes. The values are in <see cref="LookVm"/>.</summary>
public partial class LookPage : UserControl
{
    public LookPage()
    {
        InitializeComponent();
        DataContext = new LookVm();
    }

    /// <summary>A list swallows the wheel even with nothing to scroll; hand it to the page.</summary>
    void PassWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        ((UIElement)((FrameworkElement)sender).Parent).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }
}
