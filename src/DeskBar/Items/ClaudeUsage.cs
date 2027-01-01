using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DeskBar.Items;

/// <summary>A ring that fills clockwise, and changes color when nearly full.</summary>
sealed class UsageRing(double percent, double thickness) : FrameworkElement
{
    // From 80% and from 95%.
    static readonly SolidColorBrush High = Frozen(0xE5, 0xA0, 0x0D), Full = Frozen(0xE5, 0x48, 0x4D);

    static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (TryFindResource(ThemeKeys.Accent) is not Brush accent || TryFindResource(ThemeKeys.Line) is not Brush line) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = (Math.Min(ActualWidth, ActualHeight) - thickness) / 2;
        if (radius <= 0) return;
        dc.DrawEllipse(null, new Pen(line, thickness), center, radius, radius);
        var pen = new Pen(percent >= 95 ? Full : percent >= 80 ? High : accent, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (percent >= 100) dc.DrawEllipse(null, pen, center, radius, radius);
        else if (percent > 0)
        {
            // The arc starts at the top. ArcTo needs to know when to take the long way round: above half.
            var angle = percent / 100 * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                c.ArcTo(new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)), new Size(radius, radius), 0, percent > 50, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
        }
    }
}

/// <summary>Plan limits on the bar, and details with costs in a flyout. <see cref="ClaudeUsageService"/> gets the numbers.</summary>
[BarItem("claude", "Claude usage", Description = "How much of your Claude plan limits you have used. Needs Claude Code.", Glyph = "\uEC4A")]
public sealed class ClaudeUsageItem : BarItem
{
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(30) };
    readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    Button? _view;
    // Null while the flyout is closed.
    StackPanel? _flyout;
    // The last good readings, and the last error. Limits can be old while there is an error.
    ClaudeLimits? _limits;
    ClaudeSpend? _spend;
    string? _error;
    bool _busy, _disposed;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new ToggleSetting("icon", "Show the Claude icon", true),
        new ToggleSetting("session", "Show the 5-hour limit", true),
        new ToggleSetting("week", "Show the weekly limit", true),
        new ToggleSetting("rings", "Show rings", true),
        new ToggleSetting("reset", "Show the time until the 5-hour limit resets", false),
        new ChoiceSetting("alert", "Alert me when a limit passes", "80% and 95%", "Never", "80%", "95%", "80% and 95%"),
    ];

    public override FrameworkElement CreateView()
    {
        _view = Ui.Button(_row, "Claude usage", () =>
        {
            Context.ShowFlyout(_view!, Flyout);
            _ = Refresh(TimeSpan.FromMinutes(1));
        });
        _view.Padding = new Thickness(4, 0, 4, 0);
        Update();
        _timer.Tick += (_, _) => _ = Refresh(ClaudeUsageService.Fresh);
        _timer.Start();
        _ = Refresh(ClaudeUsageService.Fresh);
        return _view;
    }

    /// <summary>Gets the limits, shows them and alerts if one has passed a level.</summary>
    /// <param name="maxAge">How old a reading may be before asking again.</param>
    async Task Refresh(TimeSpan maxAge)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            try
            {
                _limits = await ClaudeUsageService.Limits(maxAge);
                _error = null;
            }
            catch (ClaudeUsageException e) { _error = e.Message; } // the last good reading stays, with its time
            if (_disposed) return;
            Update();
            Fill();
            if (_error is null && _limits is not null) ClaudeAlerts.Check(_limits, Context.GetString("alert", "80% and 95%"), DateTime.Now);
        }
        finally { _busy = false; }
    }

    /// <summary>Adds up the costs; slow the first time, so only when the flyout opens.</summary>
    async Task LoadSpend()
    {
        _spend = await ClaudeUsageService.Spend();
        if (!_disposed) Fill();
    }

    /// <summary>The part on the bar.</summary>
    void Update()
    {
        var now = DateTime.Now;
        bool session = Context.GetBool("session", true), week = Context.GetBool("week", true), rings = Context.GetBool("rings", true);
        _row.Children.Clear();
        if (session && _limits?.Session is { } s)
        {
            Meter("5h", s, rings);
            if (Context.GetBool("reset") && s.Resets is { } at && at > now)
            {
                var left = Ui.Text(Left(at - now), 11, ThemeKeys.SubText);
                left.Margin = new Thickness(0, 0, 6, 0);
                _row.Children.Add(left);
            }
        }
        if (week && _limits?.Week is { } w) Meter("Week", w, rings);
        var empty = _row.Children.Count == 0;
        if (Context.GetBool("icon", true) && ClaudeUsageService.Icon is { } icon)
        {
            var image = new Image { Source = icon, Width = 18, Height = 18, Margin = new Thickness(6, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            _row.Children.Insert(0, image);
        }
        if (empty)
        {
            var text = Ui.Text(_limits is null && _error is null ? "Claude …" : _error is null ? "Claude" : "Claude ?", 12);
            text.Margin = new Thickness(6, 0, 6, 0);
            _row.Children.Add(text);
        }

        var tip = new List<string>();
        if (_limits?.Session is { } a) tip.Add($"5-hour limit {a.Percent:0}% used");
        if (_limits?.Week is { } b) tip.Add($"weekly limit {b.Percent:0}% used");
        var name = tip.Count > 0 ? "Claude: " + string.Join(", ", tip) : "Claude usage";
        _view!.ToolTip = _error is null ? name : $"{name}. {_error}";
        System.Windows.Automation.AutomationProperties.SetName(_view, name);
    }

    /// <summary>One limit on the bar.</summary>
    void Meter(string label, ClaudeLimit limit, bool ring)
    {
        var value = Ui.Text($"{limit.Percent:0}%", 12, bold: true);
        var name = Ui.Text(label, 11, ThemeKeys.SubText);
        var row = ring
            ? Ui.Row(5, new UsageRing(limit.Percent, 3) { Width = 17, Height = 17, VerticalAlignment = VerticalAlignment.Center }, name, value)
            : Ui.Row(5, name, value);
        row.Margin = new Thickness(6, 0, 6, 0);
        _row.Children.Add(row);
    }

    /// <summary>Opens with what is known; <see cref="Fill"/> runs again when more arrives.</summary>
    StackPanel Flyout()
    {
        var panel = new StackPanel { Width = 340 };
        _flyout = panel;
        panel.Unloaded += (_, _) => { if (_flyout == panel) _flyout = null; };
        Fill();
        _ = LoadSpend();
        return panel;
    }

    /// <summary>Builds the content of the flyout.</summary>
    void Fill()
    {
        if (_flyout is null) return;
        var now = DateTime.Now;
        _flyout.Children.Clear();
        Add(Ui.Text("Claude usage", 15, bold: true), 0);

        var cards = new List<UIElement>();
        if (_limits?.Session is { } s) cards.Add(LimitCard("5-hour limit", s, now, null));
        if (_limits?.Week is { } w) cards.Add(LimitCard("Weekly limit", w, now, TimeSpan.FromDays(7)));
        if (cards.Count > 0) Add(Columns(cards), 10);
        else if (_error is null) Add(Ui.Text("Loading…", 12.5, ThemeKeys.SubText), 10);
        if (_error is not null) Add(Note(_error), 10);

        Add(Ui.Text("Estimated API cost", 13, bold: true), 16);
        if (_spend is null) Add(Ui.Text("Adding up…", 12, ThemeKeys.SubText), 8);
        else
        {
            Add(Columns([SpendCard("Today", _spend.Today), SpendCard("7 days", _spend.Week), SpendCard("30 days", _spend.Month)]), 8);
            Add(Note("What Claude Code on this PC would have cost at API prices. It is not a bill, and leaves out the Claude apps and other computers."
                + (_spend.Unpriced ? " Some models have no known price, so the real figure is higher." : "")), 8);
        }
        if (_limits is not null) Add(Note($"Limits updated {_limits.Read.ToString("t", CultureInfo.CurrentCulture)}"), 8);

        void Add(FrameworkElement e, double top) { e.Margin = new Thickness(0, top, 0, 0); _flyout.Children.Add(e); }
    }

    /// <summary>A large ring with the time left.</summary>
    /// <param name="length">The length of the period, to work out a pace; null leaves that out.</param>
    static Border LimitCard(string title, ClaudeLimit limit, DateTime now, TimeSpan? length)
    {
        var percent = Ui.Text($"{limit.Percent:0}%", 17, bold: true);
        percent.HorizontalAlignment = HorizontalAlignment.Center;
        var ring = new Grid { Width = 76, Height = 76, Children = { new UsageRing(limit.Percent, 7), percent } };
        var column = Ui.Column(4, ring, Centered(title, 12.5, ThemeKeys.Text));
        if (limit.Resets is { } at && at > now)
        {
            var left = at - now;
            column.Children.Add(Centered($"{Left(left)} left", 12));
            column.Children.Add(Centered($"Resets {at.ToString(left.TotalHours < 20 ? "t" : "ddd HH:mm", CultureInfo.CurrentCulture)}", 12));
            if (length is { } whole && left < whole)
            {
                // Compared with spreading the limit evenly over the week.
                var pace = limit.Percent - (1 - left / whole) * 100;
                column.Children.Add(Centered(Math.Abs(pace) < 1 ? "On an even pace" : $"{Math.Abs(pace):0}% {(pace > 0 ? "over" : "under")} an even pace", 12));
                if (left.TotalDays >= 1) column.Children.Add(Centered($"{Math.Max(0, 100 - limit.Percent) / left.TotalDays:0}% a day to spare", 12));
            }
        }
        else if (limit.ResetText.Length > 0) column.Children.Add(Centered(limit.ResetText, 12));
        return Card(column);
    }

    /// <summary>A cost and its number of tokens.</summary>
    static Border SpendCard(string title, ClaudeTotal total)
    {
        var cost = Centered(total.Cost.ToString("$#,0.00", CultureInfo.InvariantCulture), 15, ThemeKeys.Text);
        cost.FontWeight = FontWeights.SemiBold;
        var card = Card(Ui.Column(3, Centered(title, 12), cost, Centered($"{Short(total.Tokens)} tokens", 11)));
        card.ToolTip = $"{total.Tokens:N0} tokens, including cached ones";
        return card;
    }

    static Border Card(UIElement content)
    {
        var card = new Border { Child = content, CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 10, 8, 10) };
        card.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Card);
        return card;
    }

    /// <summary>Cells of equal width next to each other.</summary>
    static Grid Columns(List<UIElement> cells)
    {
        var grid = new Grid();
        for (var i = 0; i < cells.Count; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(cells[i], i * 2);
            grid.Children.Add(cells[i]);
        }
        return grid;
    }

    static TextBlock Centered(string text, double size, string brush = ThemeKeys.SubText)
    {
        var t = Ui.Text(text, size, brush);
        t.TextAlignment = TextAlignment.Center;
        t.TextWrapping = TextWrapping.Wrap;
        t.Margin = new Thickness(0, 4, 0, 0);
        return t;
    }

    static TextBlock Note(string text)
    {
        var t = Ui.Text(text, 11.5, ThemeKeys.SubText);
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    /// <summary>Time left, such as "2d 5h", "3h 12m" or "8m".</summary>
    internal static string Left(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : $"{Math.Max(1, (int)t.TotalMinutes)}m";

    /// <summary>A large number, such as "1.2M".</summary>
    static string Short(long n) => n switch
    {
        >= 1_000_000_000 => $"{n / 1e9:0.0}B",
        >= 1_000_000 => $"{n / 1e6:0.0}M",
        >= 1_000 => $"{n / 1e3:0.0}K",
        _ => $"{n}",
    };

    public override void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        base.Dispose();
    }
}

/// <summary>Resets is null when the time could not be understood; ResetText then has Claude Code's own words.</summary>
sealed record ClaudeLimit(double Percent, DateTime? Resets, string ResetText);
/// <summary>Both limits; null for one that was not reported. Read is when.</summary>
sealed record ClaudeLimits(ClaudeLimit? Session, ClaudeLimit? Week, DateTime Read);
/// <summary>Cost in dollars.</summary>
sealed record ClaudeTotal(double Cost, long Tokens);
/// <summary>Week and Month are the last 7 and 30 days. Unpriced: some models had no known price.</summary>
sealed record ClaudeSpend(ClaudeTotal Today, ClaudeTotal Week, ClaudeTotal Month, bool Unpriced);
/// <summary>The message is shown to the user.</summary>
sealed class ClaudeUsageException(string message) : Exception(message);

/// <summary>
/// Limits come from asking the installed Claude Code for "/usage", which uses no tokens. DeskBar never reads the sign-in itself.
/// Costs are added up from the session files Claude Code keeps on this PC. Call from the UI thread; one reading serves every display.
/// </summary>
static partial class ClaudeUsageService
{
    /// <summary>How long a reading is good for on the bar.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);
    // The running or finished requests, shared by every display.
    static Task<ClaudeLimits>? _limits;
    static DateTime _asked;
    static Task<ClaudeSpend>? _spend;
    // An old Claude Code took "/usage" for a question and used tokens. Never ask it again.
    static bool _unsupported;
    static readonly Lazy<ImageSource?> ProgramIcon = new(() => FindProgram() is { } program && Shell.Icon(program, 256) is BitmapSource icon ? WithoutTile(icon) : null);

    /// <summary>The icon of the installed Claude Code, without its dark tile; null without it.</summary>
    public static ImageSource? Icon => ProgramIcon.Value;

    /// <summary>Makes the dark tile behind the mark see-through, and trims the empty edge.</summary>
    static ImageSource WithoutTile(BitmapSource icon)
    {
        var source = new FormatConvertedBitmap(icon, PixelFormats.Bgra32, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight, left = w, top = h, right = -1, bottom = -1;
        var pixels = new byte[w * h * 4];
        source.CopyPixels(pixels, w * 4, 0);
        int middle = (h / 2 * w + w / 2) * 4, corner = (h / 5 * w + w / 5) * 4;
        byte blue = pixels[middle], green = pixels[middle + 1], red = pixels[middle + 2];
        int dark = pixels[corner + 2], span = red - dark; // red tells the orange mark from the near-black tile
        if (span < 80 || pixels[corner + 3] < 255) return icon; // another design: leave it as it is
        (dark, span) = (dark + span * 2 / 5, span * 2 / 5); // the tile glows a little towards the bottom
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3] < 250 ? 0 : Math.Clamp((pixels[i + 2] - dark) * 255 / span, 0, 255);
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (blue, green, red, (byte)alpha);
            if (alpha < 128) continue;
            int x = i / 4 % w, y = i / 4 / w;
            (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        }
        if (right < left) return icon;
        var clear = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        var mark = new CroppedBitmap(clear, new Int32Rect(left, top, right - left + 1, bottom - top + 1));
        mark.Freeze();
        return mark;
    }

    // No tools, servers or settings, nothing saved. The budget is a safety net should "/usage" ever be taken for a question.
    static readonly string[] Arguments = ["-p", "/usage", "--output-format", "json", "--no-session-persistence", "--tools", "", "--strict-mcp-config", "--setting-sources", "", "--max-budget-usd", "0.01"];
    // Where editor extensions keep their own copy of Claude Code.
    static readonly string[] Editors = [".vscode", ".vscode-insiders", ".cursor", ".windsurf"];

    /// <summary>The plan limits. Asks again only if the last reading is older than maxAge.</summary>
    public static Task<ClaudeLimits> Limits(TimeSpan maxAge)
    {
        if (_limits is not null && (!_limits.IsCompleted || DateTime.UtcNow - _asked < maxAge)) return _limits;
        _asked = DateTime.UtcNow;
        return _limits = Task.Run(Ask);
    }

    /// <summary>The costs, added up again each time; files that have not changed are not read twice.</summary>
    public static Task<ClaudeSpend> Spend() => _spend is { IsCompleted: false } ? _spend : _spend = Task.Run(() => AddUp(DateTime.Now));

    /// <summary>Runs Claude Code and reads its answer. Every failure becomes a <see cref="ClaudeUsageException"/>.</summary>
    static async Task<ClaudeLimits> Ask()
    {
        if (_unsupported) throw new ClaudeUsageException("This version of Claude Code cannot report usage. Update it, then restart DeskBar.");
        var program = FindProgram() ?? throw new ClaudeUsageException("Claude Code was not found on this PC.");
        var info = new ProcessStartInfo(program)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = ConfigStore.Folder,
        };
        foreach (var a in Arguments)
            info.ArgumentList.Add(a);
        info.Environment["DISABLE_AUTOUPDATER"] = "1";
        try
        {
            using var p = Process.Start(info) ?? throw new ClaudeUsageException("Claude Code could not be started.");
            p.StandardInput.Close();
            var output = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            try
            {
                await p.WaitForExitAsync(limit.Token);
                // Limited too: a program it started can outlive it and keep the output open.
                return Read(await output.WaitAsync(limit.Token), DateTime.Now);
            }
            catch (OperationCanceledException)
            {
                p.Kill(true);
                throw new ClaudeUsageException("Claude Code did not answer in time.");
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or AggregateException)
        {
            Log.Write("Asking Claude Code for usage failed", e);
            throw new ClaudeUsageException("Claude Code could not be started.");
        }
    }

    /// <summary>Takes the limits out of the text. The wording is Claude Code's and can change; no match means an error, not zero.</summary>
    static ClaudeLimits Read(string json, DateTime now)
    {
        string text;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("num_turns", out var turns) && turns.ValueKind == JsonValueKind.Number && turns.GetDouble() > 0) _unsupported = true;
            text = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : "";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { text = ""; }
        ClaudeLimit? session = null, week = null;
        if (!_unsupported)
        {
            foreach (Match m in LimitLine().Matches(text))
            {
                var limit = new ClaudeLimit(double.Parse(m.Groups["percent"].Value, CultureInfo.InvariantCulture),
                    ParseReset(m.Groups["when"].Value, m.Groups["zone"].Value, now), m.Groups["reset"].Value.Trim());
                if (m.Groups["name"].Value == "session") session = limit;
                else week = limit;
            }
        }
        if (session is null && week is null) throw new ClaudeUsageException("Claude Code gave no plan limits. Check that it is signed in with a Claude plan.");
        return new ClaudeLimits(session, week, now);
    }

    // "Current session: 2% used · 9m of 5h · resets Dec 31, 10:30pm (Europe/London)"
    [GeneratedRegex(@"^Current (?<name>session|week)(?: \(all models\))?: (?<percent>\d+(?:\.\d+)?)% used[^\r\n]*?(?<reset>resets (?<when>[^(\r\n]+?)(?: \((?<zone>[^)\r\n]+)\))?)?[ \t]*\r?$", RegexOptions.Multiline)]
    private static partial Regex LimitLine();

    /// <summary>Turns "Dec 31, 10:30pm" in some time zone into local time; null if it cannot be understood.</summary>
    static DateTime? ParseReset(string when, string zone, DateTime now)
    {
        string[] withDate = ["MMM d, h:mmtt", "MMM d, htt"], withYear = ["MMM d, yyyy, h:mmtt", "MMM d, yyyy, htt"], timeOnly = ["h:mmtt", "htt"];
        TimeZoneInfo from;
        try { from = zone.Length > 0 ? TimeZoneInfo.FindSystemTimeZoneById(zone) : TimeZoneInfo.Local; }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
        var there = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.Local, from);
        DateTime t;
        if (Try(withYear, out t)) { }
        else if (Try(withDate, out t))
        {
            t = new DateTime(there.Year, t.Month, 1, t.Hour, t.Minute, 0).AddDays(t.Day - 1);
            if (t < there.AddDays(-30)) t = t.AddYears(1);
            else if (t > there.AddDays(300)) t = t.AddYears(-1); // just past, on New Year's Day
        }
        else if (Try(timeOnly, out t))
        {
            t = there.Date + t.TimeOfDay;
            if (t < there) t = t.AddDays(1);
        }
        else return null;
        return from.IsInvalidTime(t) ? null : TimeZoneInfo.ConvertTime(t, from, TimeZoneInfo.Local);

        bool Try(string[] formats, out DateTime found) => DateTime.TryParseExact(when.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out found);
    }

    /// <summary>Looks in the usual folder, then on the PATH, then in editor extensions.</summary>
    static string? FindProgram()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // The Claude desktop app is a claude.exe too, and its alias is in WindowsApps.
        var found = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(d => Path.IsPathFullyQualified(d) && !d.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
            .Prepend(Path.Combine(home, ".local", "bin"))
            .Select(d => Path.Combine(d, "claude.exe")).FirstOrDefault(File.Exists);
        if (found is not null) return found;
        try
        {
            return Editors
                .Select(d => Path.Combine(home, d, "extensions")).Where(Directory.Exists)
                .SelectMany(d => Directory.EnumerateDirectories(d, "anthropic.claude-code-*"))
                .Select(d => new FileInfo(Path.Combine(d, "resources", "native-binary", "claude.exe")))
                .Where(f => f.Exists).MaxBy(f => f.LastWriteTimeUtc)?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // One answer from Claude, and one session file with what was found in it.
    sealed record Reply(string Id, DateTime Time, double? Cost, long Tokens, long Output);
    sealed record Session(long Length, DateTime Changed, List<Reply> Replies);

    static readonly Dictionary<string, Session> Sessions = []; // only used by AddUp, which never overlaps itself

    /// <summary>Adds up the last 30 days from the session files, without counting an answer twice.</summary>
    static ClaudeSpend AddUp(DateTime now)
    {
        var home = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } d ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        var folder = new DirectoryInfo(Path.Combine(home, "projects"));
        var from = now.Date.AddDays(-29);
        var seen = new HashSet<string>();
        if (folder.Exists)
        {
            foreach (var file in folder.EnumerateFiles("*.jsonl", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                try
                {
                    if (file.LastWriteTime < from) continue;
                    seen.Add(file.FullName);
                    if (Sessions.TryGetValue(file.FullName, out var old) && old.Length == file.Length && old.Changed == file.LastWriteTimeUtc) continue;
                    Sessions[file.FullName] = new Session(file.Length, file.LastWriteTimeUtc, ReadSession(file.FullName));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // keep what was read before
            }
        }
        foreach (var gone in Sessions.Keys.Where(k => !seen.Contains(k)).ToList()) Sessions.Remove(gone);

        // A reply is written several times as it grows, and copied when a session is continued: count it once, at its fullest.
        var replies = Sessions.Values.SelectMany(s => s.Replies).GroupBy(r => r.Id).Select(g => g.MaxBy(r => r.Output)!).Where(r => r.Time >= from).ToList();
        return new ClaudeSpend(Total(now.Date), Total(now.Date.AddDays(-6)), Total(from), replies.Any(r => r.Cost is null));

        ClaudeTotal Total(DateTime since)
        {
            var part = replies.Where(r => r.Time >= since).ToList();
            return new ClaudeTotal(part.Sum(r => r.Cost ?? 0), part.Sum(r => r.Tokens));
        }
    }

    /// <summary>Reads one session file. Claude Code may be writing to it, so others keep full access.</summary>
    static List<Reply> ReadSession(string path)
    {
        var found = new Dictionary<string, Reply>();
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        while (reader.ReadLine() is { } line)
        {
            // Files can be huge, and a text search is far quicker than reading each line as JSON.
            if (!line.Contains("\"usage\"", StringComparison.Ordinal) || !line.Contains("\"assistant\"", StringComparison.Ordinal)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (ReadReply(doc.RootElement) is { } r && (!found.TryGetValue(r.Id, out var old) || r.Output >= old.Output)) found[r.Id] = r;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { } // a half-written or unknown line
        }
        return [.. found.Values];
    }

    /// <summary>One line as an answer with its tokens and cost; null if it is something else.</summary>
    static Reply? ReadReply(JsonElement line)
    {
        if (!line.TryGetProperty("type", out var type) || type.GetString() != "assistant" || !line.TryGetProperty("message", out var message)
            || !message.TryGetProperty("usage", out var usage) || !message.TryGetProperty("id", out var id) || !message.TryGetProperty("model", out var model)
            || !line.TryGetProperty("timestamp", out var time) || model.GetString() is not { } name || name.StartsWith('<')
            || id.GetString() is not { } key) return null;

        long input = Count(usage, "input_tokens"), output = Count(usage, "output_tokens"), read = Count(usage, "cache_read_input_tokens"), write = Count(usage, "cache_creation_input_tokens");
        var hour = usage.TryGetProperty("cache_creation", out var c) ? Count(c, "ephemeral_1h_input_tokens") : 0;
        var searches = usage.TryGetProperty("server_tool_use", out var s) ? Count(s, "web_search_requests") : 0;
        double? cost = null;
        if (Price(name, input + read + write) is { } price)
        {
            // Writing to the cache costs 1.25 times the input price, or double if it is kept for an hour.
            var tokens = (input * price.Input + (write - hour) * price.Input * 1.25 + hour * price.Input * 2 + read * price.CacheRead + output * price.Output) / 1e6;
            if (Is(usage, "speed", "fast")) tokens *= 2;
            if (Is(usage, "inference_geo", "us")) tokens *= 1.1;
            cost = tokens + searches * 0.01;
        }
        return new Reply(key, time.GetDateTimeOffset().LocalDateTime, cost, input + output + read + write, output);

        static long Count(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
        static bool Is(JsonElement e, string key, string value) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() == value;
    }

    [GeneratedRegex(@"-\d{8}$|\[.*\]$")]
    private static partial Regex ModelSuffix();

    /// <summary>Dollars per million tokens, from platform.claude.com/docs/en/about-claude/pricing on 31 December 2026.</summary>
    static (double Input, double CacheRead, double Output)? Price(string model, long prompt) => ModelSuffix().Replace(model, "") switch
    {
        "claude-fable-5-2" or "claude-mythos-5-2" => (8, 0.2, 40),
        "claude-fable-5-1" or "claude-mythos-5-1" => (10, 0.25, 50),
        "claude-fable-5" or "claude-mythos-5" => (10, 1, 50),
        "claude-opus-5-6" or "claude-opus-5-5" => (4, 0.2, 20),
        "claude-opus-5" or "claude-opus-4-8" or "claude-opus-4-7" or "claude-opus-4-6" or "claude-opus-4-5" => (5, 0.5, 25),
        "claude-opus-4-1" or "claude-opus-4" => (15, 1.5, 75),
        "claude-sonnet-5-6" or "claude-sonnet-5-5" => (2, 0.1, 10),
        "claude-sonnet-5" => (2, 0.2, 10),
        "claude-sonnet-4-6" or "claude-sonnet-4-5" or "claude-sonnet-4" => (3, 0.3, 15),
        "claude-haiku-5-5" => prompt > 100_000 ? (0.5, 0.05, 2.5) : (0.1, 0.01, 0.5),
        "claude-haiku-4-5" => (1, 0.1, 5),
        _ => null,
    };
}

/// <summary>Tells you once when a limit passes a level. A limit already past it when DeskBar starts is not news. UI thread only.</summary>
static class ClaudeAlerts
{
    // The last reading of each limit, to notice when it passes a level.
    static readonly Dictionary<string, ClaudeLimit> Last = [];

    /// <summary>Compares a new reading with the last one. Every display calls this, but only the first sees a change.</summary>
    public static void Check(ClaudeLimits limits, string levels, DateTime now)
    {
        double[] at = levels switch { "Never" => [], "80%" => [80], "95%" => [95], _ => [80, 95] };
        var passed = new List<(string Name, ClaudeLimit Limit)>();
        foreach (var (name, limit) in new[] { ("5-hour limit", limits.Session), ("weekly limit", limits.Week) })
        {
            if (limit is null) continue;
            if (Last.TryGetValue(name, out var was))
            {
                // A later reset time means a new period, which began at zero.
                var before = limit.Resets - was.Resets > TimeSpan.FromHours(1) ? 0 : was.Percent;
                if (at.Any(level => before < level && limit.Percent >= level)) passed.Add((name, limit));
            }
            Last[name] = limit;
        }
        if (passed.Count == 0) return;
        Alerts.Show("Claude: " + string.Join(", ", passed.Select(p => $"{p.Name} {p.Limit.Percent:0}% used")),
            string.Join("\n", passed.Select(p => p.Limit.Resets is { } r && r > now ? $"The {p.Name} resets in {ClaudeUsageItem.Left(r - now)}." : $"The {p.Name} is nearly used up.")));
    }
}
