using System.Windows;
using DeskBar.Settings;
using Forms = System.Windows.Forms;

namespace DeskBar;

public partial class App : Application
{
    static SettingsWindow? _settings;
    Mutex? _single;
    EventWaitHandle? _openSignal;
    Forms.NotifyIcon? _tray;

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
        _tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, 32, 32), Text = "DeskBar", Visible = true, ContextMenuStrip = menu };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) ShowSettings(); };
    }

    public static void ShowItemSettings(ItemConfig item)
    {
        ItemVm.Expand(item);
        ShowSettings("items");
    }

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
