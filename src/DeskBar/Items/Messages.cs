using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace DeskBar.Items;

[BarItem("slack", "Slack", Description = "Counts new Slack notifications. Click to open Slack.", Glyph = "\uE8BD")]
public sealed class SlackItem() : MessagesItem("Slack", "com.squirrel.slack.slack", "91750D7E.Slack_8she8kybcnzg4!Slack");

[BarItem("teams", "Microsoft Teams", Description = "Counts new Teams notifications. Click to open Teams.", Glyph = "\uE902")]
public sealed class TeamsItem() : MessagesItem("Teams", "MSTeams_8wekyb3d8bbwe!MSTeams", "MicrosoftTeams_8wekyb3d8bbwe!MicrosoftTeams");

/// <summary>An app's icon with the number of its notifications waiting in Windows.</summary>
public abstract class MessagesItem : BarItem
{
    readonly string _name;
    readonly string[] _apps;
    readonly TextBlock _count = new() { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _badge;
    // The id of the installed version; null if there is none.
    string? _app;
    Button? _view;

    /// <param name="name">Shown to the user.</param>
    /// <param name="apps">Windows app ids, the usual one first.</param>
    protected MessagesItem(string name, params string[] apps)
    {
        (_name, _apps) = (name, apps);
        _badge = new Border { Child = _count, MinWidth = 18, Height = 18, CornerRadius = new CornerRadius(9), Padding = new Thickness(5, 0, 5, 1), Background = MicMuteItem.Red, VerticalAlignment = VerticalAlignment.Center };
    }

    public override IReadOnlyList<ItemSetting> Settings => [new ToggleSetting("hide", "Hide while there is nothing new", false)];

    public override FrameworkElement CreateView()
    {
        _app = _apps.FirstOrDefault(a => Shell.Icon(Address(a)) is not null);
        FrameworkElement icon = _app is not null ? LauncherItem.AppIcon(Shell.Icon(Address(_app))!) : Ui.Glyph("\uE8BD", 16);
        _view = Ui.Button(Ui.Row(6, icon, _badge), _name, Open);
        NotificationCounts.Subscribe(Update);
        Update();
        return _view;
    }

    // What Explorer opens, and what an icon can be asked for.
    static string Address(string app) => "shell:AppsFolder\\" + app;

    /// <summary>Opens the app and counts from zero, or opens the Windows setting if access is blocked.</summary>
    void Open()
    {
        if (NotificationCounts.Blocked) { Shell.Open("ms-settings:privacy-notifications"); return; }
        if (_app is null) return;
        NotificationCounts.MarkSeen(_apps);
        Shell.Open(Address(_app));
    }

    void Update()
    {
        var n = NotificationCounts.Count(_apps);
        _count.Text = NotificationCounts.Blocked ? "?" : n > 99 ? "99+" : $"{n}";
        _badge.Visibility = n > 0 || NotificationCounts.Blocked ? Visibility.Visible : Visibility.Collapsed;
        _view!.Visibility = n == 0 && !NotificationCounts.Blocked && Context.GetBool("hide") ? Visibility.Collapsed : Visibility.Visible;
        var tip = NotificationCounts.Blocked ? $"{_name}: Windows does not let DeskBar see notifications. Click to change that."
            : _app is null ? $"{_name} is not installed"
            : n == 0 ? $"{_name}: nothing new"
            : $"{_name}: {n} new notification{(n == 1 ? "" : "s")}";
        _view.ToolTip = tip;
        System.Windows.Automation.AutomationProperties.SetName(_view, tip);
    }

    public override void Dispose()
    {
        NotificationCounts.Unsubscribe(Update);
        base.Dispose();
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Which apps have notifications waiting in the Windows notification center. Only the sending app is looked at, never the text.
/// One reader serves every item on every display. UI thread only.
/// </summary>
static class NotificationCounts
{
    // Windows only tells packaged apps about changes, so ask.
    static readonly DispatcherTimer Timer = new() { Interval = TimeSpan.FromSeconds(3) };
    // Notifications you have already dealt with by opening the app.
    static readonly HashSet<uint> Seen = [];
    static List<(uint Id, string App)> _waiting = [];
    static event Action? Listeners;
    static bool _busy, _logged;

    /// <summary>Windows' privacy settings do not let DeskBar read notifications.</summary>
    public static bool Blocked { get; private set; }

    static NotificationCounts() => Timer.Tick += (_, _) => _ = Refresh();

    /// <summary>Calls back after each look. Windows is only asked while someone listens.</summary>
    public static void Subscribe(Action changed)
    {
        Listeners += changed;
        if (!Timer.IsEnabled) { Timer.Start(); _ = Refresh(); }
    }

    public static void Unsubscribe(Action changed)
    {
        Listeners -= changed;
        if (Listeners is null) Timer.Stop();
    }

    /// <summary>Notifications waiting from any of these apps, without the seen ones.</summary>
    public static int Count(string[] apps) => _waiting.Count(w => !Seen.Contains(w.Id) && Matches(w.App, apps));

    /// <summary>Opening the app counts as seeing what was waiting; some apps leave old notifications behind.</summary>
    public static void MarkSeen(string[] apps)
    {
        Seen.UnionWith(_waiting.Where(w => Matches(w.App, apps)).Select(w => w.Id));
        Listeners?.Invoke();
    }

    // Teams adds to its id for each account type, such as "MSTeams_8wekyb3d8bbwe!MSTeams.Work".
    static bool Matches(string id, string[] apps) => apps.Any(a => id.Equals(a, StringComparison.OrdinalIgnoreCase) || id.StartsWith(a + ".", StringComparison.OrdinalIgnoreCase));

    static async Task Refresh()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var listener = UserNotificationListener.Current;
            var access = listener.GetAccessStatus();
            if (access == UserNotificationListenerAccessStatus.Unspecified) access = await listener.RequestAccessAsync();
            Blocked = access != UserNotificationListenerAccessStatus.Allowed;
            _waiting = Blocked ? [] : await Task.Run(() => Read(listener));
            // Forget those that are gone, so the set does not grow.
            Seen.IntersectWith(_waiting.Select(w => w.Id));
            Listeners?.Invoke();
        }
        catch (Exception e)
        {
            // The notification service can restart; the next round tries again.
            if (!_logged) Log.Write("Notifications could not be read", e);
            _logged = true;
        }
        finally { _busy = false; }
    }

    /// <summary>The id and the app of each waiting notification.</summary>
    static async Task<List<(uint, string)>> Read(UserNotificationListener listener)
    {
        var found = new List<(uint, string)>();
        foreach (var n in await listener.GetNotificationsAsync(NotificationKinds.Toast))
        {
            try { if (n.AppInfo?.AppUserModelId is { Length: > 0 } app) found.Add((n.Id, app)); }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException or FileNotFoundException) { } // the app is gone
        }
        return found;
    }
}
