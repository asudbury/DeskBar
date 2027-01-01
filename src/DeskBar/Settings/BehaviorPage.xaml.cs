using System.Windows.Controls;

namespace DeskBar.Settings;

/// <summary>Shape, screen edge, auto-hide and starting with Windows. All of it is in <see cref="BehaviorVm"/>.</summary>
public partial class BehaviorPage : UserControl
{
    public BehaviorPage()
    {
        InitializeComponent();
        DataContext = new BehaviorVm();
    }
}
