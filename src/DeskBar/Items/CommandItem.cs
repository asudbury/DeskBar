using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace DeskBar.Items;

/// <summary>Contents of a *.bar.json file: a button, a live text, or both, without writing C#.</summary>
public sealed class CommandDefinition
{
    public string Name { get; set; } = "";
    public string? Glyph { get; set; }
    public string? Tooltip { get; set; }
    public BarZone Zone { get; set; } = BarZone.Right;
    /// <summary>Program, file, folder or address opened on click.</summary>
    public string? Command { get; set; }
    public string Arguments { get; set; } = "";
    /// <summary>Program whose first line of output is shown on the bar.</summary>
    public string? TextCommand { get; set; }
    public string TextArguments { get; set; } = "";
    public int IntervalSeconds { get; set; } = 60;
}

/// <summary>The item made from such a file.</summary>
sealed class CommandItem(CommandDefinition d) : BarItem
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(Math.Max(1, d.IntervalSeconds)) };
    readonly System.Windows.Controls.TextBlock _text = Ui.Text("", 12);
    readonly CancellationTokenSource _stop = new();
    bool _busy;

    public override FrameworkElement CreateView()
    {
        _text.MaxWidth = 260;
        var glyph = Ui.Glyph(d.Glyph ?? "\uE756");
        if (d.TextCommand is not null)
        {
            _timer.Tick += (_, _) => _ = Refresh();
            _timer.Start();
            _ = Refresh();
        }
        return Ui.Button(d.TextCommand is null ? glyph : Ui.Row(7, glyph, _text), d.Tooltip ?? d.Name, () =>
        {
            if (!string.IsNullOrWhiteSpace(d.Command)) Shell.Open(Environment.ExpandEnvironmentVariables(d.Command), Environment.ExpandEnvironmentVariables(d.Arguments));
            else _ = Refresh();
        });
    }

    /// <summary>Runs the program and shows its first line. One that takes longer than 15 seconds is stopped.</summary>
    async Task Refresh()
    {
        if (_busy) return;
        _busy = true;
        Process? p = null;
        try
        {
            p = Process.Start(new ProcessStartInfo(Environment.ExpandEnvironmentVariables(d.TextCommand!), Environment.ExpandEnvironmentVariables(d.TextArguments))
            { RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false, StandardOutputEncoding = System.Text.Encoding.UTF8 });
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(TimeSpan.FromSeconds(15));
            var line = await p!.StandardOutput.ReadLineAsync(limit.Token);
            _text.Text = line?.Trim() ?? "";
            await p.StandardOutput.ReadToEndAsync(limit.Token); // a program waits if nobody reads the rest
            await p.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            try { p?.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException) { } // already gone
        }
        catch (Exception e) { _text.Text = "error"; Log.Write($"{d.Name}: text command failed", e); }
        finally { p?.Dispose(); _busy = false; }
    }

    public override void Dispose() { _timer.Stop(); _stop.Cancel(); base.Dispose(); }
}
