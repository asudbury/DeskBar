using System.Windows;
using DeskBar.Settings;
using Forms = System.Windows.Forms;

namespace DeskBar;

/// <summary>
/// The program itself: starts once, shows the tray icon and opens the settings window.
/// The bars and everything on them are managed by <see cref="Host"/>.
/// </summary>
public partial class App : Application
{
    /// <summary>Set by Version in Directory.Build.props.</summary>
    public static string Version { get; } = typeof(App).Assembly.GetName().Version!.ToString(3);

    static SettingsWindow? _settings;
    // Held for as long as DeskBar runs; a second copy finds it taken and closes.
    Mutex? _single;
    // A second copy sets this to ask the running one to show its settings.
    EventWaitHandle? _openSignal;
    Forms.NotifyIcon? _tray;
    // What a click on the notification showing now should do. Windows shows one at a time.
    Action? _alertClick;

    /// <summary>Stops if DeskBar already runs, otherwise starts the bars, the tray icon and the settings signal.</summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "DeskBar.OpenSettings");
        _single = new Mutex(true, "DeskBar.SingleInstance", out var first);
        if (!first)
        {
            _openSignal.Set(); // already running: ask that copy to show its settings
            Shutdown();
            return;
        }

        // One broken item or plugin should not take the whole bar down: log the error and carry on.
        DispatcherUnhandledException += (_, a) => { Log.Write("Unhandled error", a.Exception); a.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Write("Fatal error", a.ExceptionObject as Exception);

        try { Host.Start(); }
        catch (Exception ex)
        {
            Log.Write("DeskBar could not start", ex);
            MessageBox.Show($"DeskBar could not start.\n\n{ex.Message}\n\nDetails: {Log.FilePath}", "DeskBar", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        CreateTray();
        ThreadPool.RegisterWaitForSingleObject(_openSignal, (_, _) => Dispatcher.BeginInvoke(() => ShowSettings()), null, -1, false);

        // "--settings items" opens that settings page straight away.
        var i = Array.IndexOf(e.Args, "--settings");
        if (i >= 0) ShowSettings(i + 1 < e.Args.Length ? e.Args[i + 1] : "displays");
    }

    /// <summary>The tray icon keeps DeskBar reachable when it is off on every display.</summary>
    void CreateTray()
    {
        using var icon = GetResourceStream(new Uri("pack://application:,,,/app.ico"))!.Stream;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Settings", null, (_, _) => ShowSettings());
        menu.Items.Add("Exit DeskBar", null, (_, _) => Shutdown());
        _tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, 32, 32), Text = $"DeskBar {Version}", Visible = true, ContextMenuStrip = menu };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) ShowSettings(); };
        _tray.BalloonTipClicked += (_, _) => _alertClick?.Invoke();
        Alerts.Sink = (title, text, click) => { _alertClick = click; _tray.ShowBalloonTip(10_000, title, text, Forms.ToolTipIcon.None); };
    }

    /// <summary>Opens the Items page with this item's options unfolded.</summary>
    public static void ShowItemSettings(ItemConfig item)
    {
        ItemVm.Expand(item);
        ShowSettings("items");
        _settings?.Expand(item); // when that page was already open
    }

    /// <summary>Opens the settings window, or brings the open one to the front.</summary>
    /// <param name="page">A page id from <see cref="SettingsWindow"/>; null keeps the page that is showing.</param>
    public static void ShowSettings(string? page = null)
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow();
            _settings.Closed += (_, _) => _settings = null;
        }
        if (page is not null) _settings.Open(page);
        _settings.Show();
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    /// <summary>Removes the tray icon, closes the bars and saves. A second copy never made a tray icon, so it skips that.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            Host.Stop();
        }
        _single?.Dispose();
        base.OnExit(e);
    }
}
