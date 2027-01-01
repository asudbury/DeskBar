namespace DeskBar.Settings;

/// <summary>The map of displays. Built again when displays are connected or removed.</summary>
public partial class DisplaysPage : LivePage
{
    public DisplaysPage() => InitializeComponent();
    protected override void Refresh() => DataContext = new DisplaysVm();
}
