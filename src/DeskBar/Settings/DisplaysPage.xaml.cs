namespace DeskBar.Settings;

public partial class DisplaysPage : LivePage
{
    public DisplaysPage() => InitializeComponent();
    protected override void Refresh() => DataContext = new DisplaysVm();
}
