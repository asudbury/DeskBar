using System.Globalization;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using NodaTime;
using NodaTime.TimeZones;

namespace DeskBar.Items;

/// <summary>The next meeting from calendars published as iCal (ICS), as Google, Outlook and iCloud offer.</summary>
[BarItem("meeting", "Next meeting", Description = "What is next in your calendar, with a join button", Glyph = "\uE787")]
public sealed class MeetingItem : BarItem
{
    readonly TextBlock _glyph = Ui.Glyph("\uE787", 16), _title = Ui.Text("", 12), _when = Ui.Text("", 10.5, ThemeKeys.SubText);
    // Keeps "In 5 min" and alerts on time; the calendars themselves are only read every five minutes.
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(15) };
    Button? _view;
    string[] _calendars = [];
    readonly Dictionary<string, List<Meeting>> _read = []; // the last good reading of each calendar
    List<Meeting>? _meetings;
    // How long before the start to alert; null for never.
    TimeSpan? _alert;
    bool _showTitle, _hideEmpty, _busy, _failed, _disposed;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new TextSetting("calendars", "Calendar links (iCal or .ics), one per line. Keep them private: anyone with a link can read that calendar.", ""),
        new ToggleSetting("title", "Show the meeting title on the bar and in alerts", true),
        new ToggleSetting("hideEmpty", "Hide when there is no meeting today or tomorrow", false),
        new ChoiceSetting("alert", "Alert me", "5 minutes before", "Never", "At the start", "1 minute before", "5 minutes before", "10 minutes before"),
    ];

    public override FrameworkElement CreateView()
    {
        _calendars = Context.GetString("calendars").Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        _showTitle = Context.GetBool("title", true);
        _hideEmpty = Context.GetBool("hideEmpty");
        _alert = Context.GetString("alert", "5 minutes before") switch
        {
            "Never" => null,
            "At the start" => TimeSpan.Zero,
            "1 minute before" => TimeSpan.FromMinutes(1),
            "10 minutes before" => TimeSpan.FromMinutes(10),
            _ => TimeSpan.FromMinutes(5),
        };
        _title.MaxWidth = 170;
        _view = Ui.Button(Ui.Row(8, _glyph, Ui.Column(0, _title, _when)), "Next meeting", () =>
        {
            if (_calendars.Length == 0 || (_failed && _meetings is not { Count: > 0 })) Context.OpenItemSettings();
            else Context.ShowFlyout(_view!, Flyout);
        });
        _when.Visibility = Visibility.Collapsed;
        if (_calendars.Length == 0)
        {
            _title.Text = "Set calendar";
            _view.ToolTip = "Add a calendar link to see your next meeting";
            return _view;
        }
        _title.Text = "…";
        _timer.Tick += (_, _) => _ = Refresh();
        _timer.Start();
        _ = Refresh();
        return _view;
    }

    /// <summary>Reads the calendars, shows the next meeting and alerts if one is due.</summary>
    async Task Refresh()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var failed = false;
            foreach (var calendar in _calendars)
            {
                // A calendar that cannot be reached keeps what it last had. HttpClient throws InvalidOperationException for an unknown character set.
                try { _read[calendar] = await MeetingService.Get(calendar); }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException) { failed = true; }
            }
            if (_disposed) return;
            _failed = failed;
            _meetings = _read.Values.SelectMany(m => m).DistinctBy(m => (m.Title, m.Start)).OrderBy(m => m.Start).ToList();
            Update();
            if (_alert is { } lead) MeetingAlerts.Check(_meetings, lead, _showTitle, DateTime.Now);
        }
        finally { _busy = false; }
    }

    /// <summary>Today's and tomorrow's meetings that have not ended.</summary>
    static List<Meeting> Upcoming(IEnumerable<Meeting> all, DateTime now) =>
        all.Where(m => m.End > now && m.Start < now.Date.AddDays(2)).ToList();

    /// <summary>A meeting that has been running for five minutes makes way for the one after it.</summary>
    static Meeting? Next(List<Meeting> upcoming, DateTime now) =>
        upcoming.FirstOrDefault(m => m.Start > now.AddMinutes(-5)) ?? upcoming.FirstOrDefault();

    /// <summary>The part on the bar. It has the accent color from five minutes before the start.</summary>
    void Update()
    {
        var now = DateTime.Now;
        var next = Next(Upcoming(_meetings!, now), now);
        _view!.Visibility = next is null && _hideEmpty && !_failed ? Visibility.Collapsed : Visibility.Visible;
        var soon = next is not null && next.Start < now.AddMinutes(5);
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, soon ? ThemeKeys.Accent : ThemeKeys.Text);
        _when.SetResourceReference(TextBlock.ForegroundProperty, soon ? ThemeKeys.Accent : ThemeKeys.SubText);
        _when.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        _title.Text = next is not null ? _showTitle ? next.Title : "Meeting" : _failed ? "Calendar?" : "No meetings";
        if (next is not null) _when.Text = When(next, now);
        var tip = next is null ? _title.Text : _showTitle ? $"{next.Title}, {_when.Text}" : $"Next meeting {_when.Text}";
        _view.ToolTip = _failed ? $"{tip}. A calendar could not be read; check its link." : tip;
        System.Windows.Automation.AutomationProperties.SetName(_view, tip);
    }

    static string Time(DateTime t) => t.ToString("t", CultureInfo.CurrentCulture);

    static string When(Meeting m, DateTime now)
    {
        if (m.Start <= now) return $"Now, until {Time(m.End)}";
        var minutes = Math.Ceiling((m.Start - now).TotalMinutes);
        if (minutes <= 60) return $"In {minutes:0} min, {Time(m.Start)}";
        return m.Start.Date == now.Date ? $"{Time(m.Start)} – {Time(m.End)}" : $"Tomorrow {Time(m.Start)}";
    }

    /// <summary>Today and tomorrow, with a button for each meeting that has a link.</summary>
    StackPanel Flyout()
    {
        var now = DateTime.Now;
        var panel = Ui.Column(0, Ui.Text("Meetings", 15, bold: true));
        panel.Width = 320;
        var upcoming = Upcoming(_meetings ?? [], now);
        if (upcoming.Count == 0) Add(Ui.Text(_meetings is null ? "Loading…" : "Nothing today or tomorrow", 12.5, ThemeKeys.SubText), 10);
        var list = new StackPanel();
        foreach (var day in upcoming.GroupBy(m => m.Start.Date <= now.Date ? "Today" : "Tomorrow"))
        {
            var head = Ui.Text(day.Key, 12, ThemeKeys.SubText);
            head.Margin = new Thickness(0, 12, 0, 0);
            list.Children.Add(head);
            foreach (var m in day)
            {
                var row = new DockPanel();
                if (m.Link is { } link)
                {
                    var join = Ui.DialogButton("Join", () => { Context.CloseFlyout(); Shell.Open(link); });
                    join.ToolTip = new Uri(link).Host;
                    join.VerticalAlignment = VerticalAlignment.Center;
                    join.Margin = new Thickness(10, 0, 0, 0);
                    DockPanel.SetDock(join, Dock.Right);
                    row.Children.Add(join);
                }
                row.Children.Add(Ui.Column(2, Ui.Text(m.Title, 13, bold: true), Ui.Text($"{Time(m.Start)} – {Time(m.End)}", 12, ThemeKeys.SubText)));
                var card = new Border { Child = row, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 10, 8), Margin = new Thickness(0, 6, 0, 0), ToolTip = m.Title };
                card.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Card);
                list.Children.Add(card);
            }
        }
        if (list.Children.Count > 0) panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        if (_failed) Add(Ui.Text("A calendar could not be read; check its link.", 12, ThemeKeys.SubText), 12);
        return panel;

        void Add(TextBlock t, double top) { t.Margin = new Thickness(0, top, 0, 0); panel.Children.Add(t); }
    }

    public override void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        base.Dispose();
    }
}

/// <summary>Times are local.</summary>
sealed record Meeting(string Title, DateTime Start, DateTime End, string? Link);

/// <summary>One request serves every display. UI thread only.</summary>
static partial class MeetingService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 50_000_000 };
    // By address. Keeps the request itself, so displays share it. Failures are kept as long, and then tried again.
    static readonly Dictionary<string, (DateTime Until, Task<List<Meeting>> Task)> Cache = [];
    [ThreadStatic] static Dictionary<string, DateTimeZone>? _zones; // zones the calendar being read describes itself
    static bool _logged;

    static MeetingService() => TimeZoneResolvers.TimeZoneResolver = id => _zones?.GetValueOrDefault(id) ?? TimeZoneResolvers.Default(id);

    // Only known meeting services: calendar text comes from other people.
    [GeneratedRegex(@"https://(?:teams\.microsoft\.com|teams\.live\.com|meet\.google\.com|(?:[\w-]+\.)*zoom\.us|(?:[\w-]+\.)*webex\.com)/[^\s<>""'\\]+", RegexOptions.IgnoreCase)]
    private static partial Regex JoinLink();

    /// <summary>The meetings of one calendar, at most five minutes old.</summary>
    public static Task<List<Meeting>> Get(string address)
    {
        if (Cache.TryGetValue(address, out var c) && DateTime.UtcNow < c.Until) return c.Task;
        var task = Load(address);
        Cache[address] = (DateTime.UtcNow.AddMinutes(5), task);
        return task;
    }

    /// <summary>Reads a calendar from a web address or a file. Plain http is refused, as calendars are private.</summary>
    static async Task<List<Meeting>> Load(string address)
    {
        if (address.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) address = "https://" + address[9..];
        string text;
        if (address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(address, UriKind.Absolute, out var uri)) text = await Http.GetStringAsync(uri);
        else if (Path.IsPathFullyQualified(address)) text = await File.ReadAllTextAsync(address);
        else throw new InvalidDataException("Not a calendar link");
        return await Task.Run(() => Parse(text, DateTime.Now));
    }

    /// <summary>Turns a calendar file into meetings. Runs in the background: large calendars take a while.</summary>
    static List<Meeting> Parse(string text, DateTime now)
    {
        try
        {
            var calendar = Ical.Net.Calendar.Load(text) ?? throw new InvalidDataException("Not a calendar");
            _zones = [];
            foreach (var z in calendar.TimeZones)
                if (z.TzId is { } id && !IsKnown(id) && Similar(z, now.Year) is { } zone) _zones[id] = zone;
            try { return Read(calendar, now); }
            catch (Exception e) when (e is not OutOfMemoryException) { return ReadEach(calendar, now, e); }
        }
        catch (Exception e) when (e is not (InvalidDataException or OutOfMemoryException)) { throw new InvalidDataException("The calendar could not be read", e); }
        finally { _zones = null; }
    }

    /// <summary>Repeating meetings are worked out for a few days only. All-day and cancelled events are left out.</summary>
    static List<Meeting> Read(Ical.Net.Calendar calendar, DateTime now)
    {
        var from = new CalDateTime(now.AddDays(-1).ToUniversalTime());
        var to = now.Date.AddDays(3).ToUniversalTime();
        var found = new List<Meeting>();
        foreach (var o in calendar.GetOccurrences<CalendarEvent>(from).TakeWhile(o => o.Period.StartTime.AsUtc < to))
        {
            if (o.Source is not CalendarEvent e || e.IsAllDay || string.Equals(e.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;
            var link = JoinLink().Match($"{e.Url} {e.Location} {e.Description}");
            var start = Local(o.Period.StartTime);
            found.Add(new Meeting(string.IsNullOrWhiteSpace(e.Summary) ? "Meeting" : e.Summary.Trim(), start,
                o.Period.EffectiveEndTime is { } end ? Local(end) : start, link.Success ? link.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']') : null));
        }
        return found;
    }

    /// <summary>Leaves out only the events that cannot be read. A series stays together with its moved and cancelled meetings.</summary>
    static List<Meeting> ReadEach(Ical.Net.Calendar calendar, DateTime now, Exception why)
    {
        var found = new List<Meeting>();
        var good = false;
        foreach (var series in calendar.Events.GroupBy(e => e.Uid).ToList())
        {
            var part = new Ical.Net.Calendar();
            part.Events.AddRange(series);
            try { found.AddRange(Read(part, now)); good = true; }
            catch (Exception e) when (e is not OutOfMemoryException) { }
        }
        if (!good) throw new InvalidDataException("The calendar could not be read", why);
        if (!_logged) Log.Write("Some events of a calendar could not be read and are left out", why);
        _logged = true;
        return found;
    }

    /// <summary>Whether the library knows this time zone by name.</summary>
    static bool IsKnown(string id)
    {
        try { return TimeZoneResolvers.Default(id) is not null; }
        catch (ArgumentException) { return false; }
    }

    /// <summary>Outlook makes up names such as "Customized Time Zone". Finds a zone that has the same time in winter and in summer.</summary>
    static BclDateTimeZone? Similar(VTimeZone zone, int year)
    {
        VTimeZoneInfo? Latest(string name) => zone.TimeZoneInfos.Where(i => i.Name == name).MaxBy(i => i.DtStart?.Value);
        if (Latest("STANDARD")?.OffsetTo is not { } standard) return null;
        TimeSpan january = standard.Offset, july = january;
        if (Latest("DAYLIGHT") is { OffsetTo: { } daylight, RecurrenceRule: { Until: null } rule } summer)
        {
            var month = rule.ByMonth is [var m, ..] ? m : summer.DtStart?.Value.Month ?? 3;
            if (month < 7) july = daylight.Offset; else january = daylight.Offset; // south of the equator
        }
        var same = TimeZoneInfo.GetSystemTimeZones().Prepend(TimeZoneInfo.Local)
            .FirstOrDefault(t => t.GetUtcOffset(new DateTime(year, 1, 1)) == january && t.GetUtcOffset(new DateTime(year, 7, 1)) == july);
        return same is null ? null : BclDateTimeZone.FromTimeZoneInfo(same);
    }

    // A time without a zone means the time on the wall, wherever you are.
    static DateTime Local(CalDateTime t) => t.IsFloating ? DateTime.SpecifyKind(t.Value, DateTimeKind.Local) : t.AsUtc.ToLocalTime();
}

/// <summary>Tells you once about each meeting, however many displays show it. UI thread only.</summary>
static class MeetingAlerts
{
    // Alerts already given. A meeting that is moved gets a new one.
    static readonly HashSet<(string, DateTime)> Told = [];
    static readonly TimeSpan Late = TimeSpan.FromMinutes(5); // after sleep or a restart, a meeting that has just begun still counts

    /// <summary>Alerts for meetings that are due. Called several times a minute.</summary>
    public static void Check(IEnumerable<Meeting> meetings, TimeSpan lead, bool showTitle, DateTime now)
    {
        var due = meetings.Where(m => now >= m.Start - lead && now < m.Start + Late && m.End > now && Told.Add((m.Title, m.Start))).ToList();
        if (due.Count == 0) return;
        if (due is [var one])
        {
            var join = one.Link is { } link ? () => Shell.Open(link) : (Action?)null;
            Alerts.Show(showTitle ? one.Title : "Meeting", When(one, now) + (join is null ? "" : ". Click to join."), join);
            return;
        }
        // One notification replaces another, so meetings at the same time share one.
        Alerts.Show($"{due.Count} meetings", string.Join("\n", due.Select(m => showTitle ? $"{m.Title}: {When(m, now)}" : When(m, now))));
    }

    static string When(Meeting m, DateTime now)
    {
        var minutes = (int)Math.Round((m.Start - now).TotalMinutes);
        var time = m.Start.ToString("t", CultureInfo.CurrentCulture);
        return minutes >= 1 ? $"Starts in {minutes} min, at {time}" : minutes >= 0 ? $"Starting now, {time}" : $"Started at {time}";
    }
}
