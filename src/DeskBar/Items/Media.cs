using System.Windows;
using System.Windows.Controls;
using Windows.Media.Control;

namespace DeskBar.Items;

/// <summary>Track and buttons for whatever Windows considers the current player.</summary>
[BarItem("media", "Now playing", Description = "Track and controls for any media app. Hidden when nothing plays.", Glyph = "\uE8D6")]
public sealed class MediaItem : BarItem
{
    // Windows' list of players. Asked for once and shared by every display.
    static readonly Lazy<Task<GlobalSystemMediaTransportControlsSessionManager>> Manager =
        new(() => GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask());

    readonly TextBlock _title = Ui.Text("", 12), _play = Ui.Glyph("\uE768", 13);
    StackPanel? _view;
    GlobalSystemMediaTransportControlsSession? _session;
    bool _busy, _disposed;

    public override FrameworkElement CreateView()
    {
        _title.MaxWidth = 190;
        _title.Margin = new Thickness(8, 0, 6, 0);
        _view = Ui.Row(0, _title,
            Ui.Button(Ui.Glyph("\uE892", 13), "Previous", () => _ = _session?.TrySkipPreviousAsync()),
            Ui.Button(_play, "Play or pause", () => _ = _session?.TryTogglePlayPauseAsync()),
            Ui.Button(Ui.Glyph("\uE893", 13), "Next", () => _ = _session?.TrySkipNextAsync()));
        _view.Visibility = Visibility.Collapsed;
        SystemStats.Updated += Update;
        Update();
        return _view;
    }

    /// <summary>Runs every second. Hides the item when nothing is playing.</summary>
    async void Update()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            _session = (await Manager.Value).GetCurrentSession();
            var info = _session is null ? null : await _session.TryGetMediaPropertiesAsync();
            if (_disposed) return;
            var show = !string.IsNullOrEmpty(info?.Title);
            _view!.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show) return;
            _title.Text = string.IsNullOrEmpty(info!.Artist) ? info.Title : $"{info.Title} · {info.Artist}";
            _title.ToolTip = _title.Text;
            _play.Text = _session!.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing ? "\uE769" : "\uE768";
        }
        // The player can exit between any two of these calls.
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            if (!_disposed) _view!.Visibility = Visibility.Collapsed;
        }
        finally { _busy = false; }
    }

    public override void Dispose() { _disposed = true; SystemStats.Updated -= Update; base.Dispose(); }
}
