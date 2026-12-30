using System.Windows.Controls;

namespace DeskBar.Settings;

public partial class BehaviorPage : UserControl
{
    public BehaviorPage()
    {
        InitializeComponent();
        DataContext = new BehaviorVm();
    }
}
