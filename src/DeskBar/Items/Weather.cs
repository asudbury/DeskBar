using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DeskBar.Items;

/// <summary>Weather from Open-Meteo. The only thing sent is the city typed in the settings.</summary>
[BarItem("weather", "Weather", Description = "Current weather and a five-day forecast", Glyph = "\uE753")]
public sealed class WeatherItem : BarItem
{
    readonly TextBlock _glyph = Ui.Glyph("\uE753", 16), _text = Ui.Text("", 14, bold: true);
    // The details: sky over place, then high and low over feels-like and wind.
    readonly TextBlock _sky = Ui.Text("", 10.5), _place = Ui.Text("", 10.5, ThemeKeys.SubText);
    readonly TextBlock _range = Ui.Text("", 10.5), _feel = Ui.Text("", 10.5, ThemeKeys.SubText);
    StackPanel? _details;
    // Looks every minute; WeatherService only asks the internet every 15 minutes.
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    Button? _view;
    WeatherReport? _report;
    string _city = "";
    bool _fahrenheit, _busy, _disposed;

    public override IReadOnlyList<ItemSetting> Settings =>
    [
        new TextSetting("city", "City, for example Leeds or Paris, France", ""),
        new ChoiceSetting("unit", "Temperature", "°C", "°C", "°F"),
        new ToggleSetting("details", "Show details on the bar", true),
    ];

    public override FrameworkElement CreateView()
    {
        _city = Context.GetString("city").Trim();
        _fahrenheit = Context.GetString("unit", "°C") == "°F";
        _place.MaxWidth = 110;
        _details = Ui.Row(12, Ui.Column(0, _sky, _place), Ui.Column(0, _range, _feel));
        _details.Visibility = Visibility.Collapsed; // until there is something to show
        _view = Ui.Button(Ui.Row(8, _glyph, _text, _details), "Weather", () =>
        {
            if (_city.Length == 0 || _report is null) Context.OpenItemSettings();
            else Context.ShowFlyout(_view!, Flyout);
        });
        if (_city.Length == 0)
        {
            _text.Text = "Set city";
            _view.ToolTip = "Choose a city for the weather";
            return _view;
        }
        _text.Text = "…";
        _timer.Tick += (_, _) => _ = Refresh();
        _timer.Start();
        _ = Refresh();
        return _view;
    }

    /// <summary>Shows the latest weather. If that fails, the last one stays.</summary>
    async Task Refresh()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var report = await WeatherService.Get(_city, _fahrenheit);
            if (_disposed) return;
            _report = report;
            _glyph.Text = Glyph(report.Code, report.IsDay);
            _text.Text = $"{report.Temperature:0}°";
            _sky.Text = Describe(report.Code);
            _place.Text = report.Place.Split(',')[0];
            _range.Text = $"High {report.Days[0].High:0}°  Low {report.Days[0].Low:0}°";
            _feel.Text = $"Feels {report.FeelsLike:0}°  Wind {report.Wind:0} {report.WindUnit}";
            if (Context.GetBool("details", true)) _details!.Visibility = Visibility.Visible;
            _view!.ToolTip = $"{report.Place}: {Describe(report.Code)}, {report.Temperature:0}°";
            System.Windows.Automation.AutomationProperties.SetName(_view, (string)_view.ToolTip);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            if (_disposed) return;
            if (_report is null) _text.Text = e is CityNotFoundException ? "City?" : "–";
            _view!.ToolTip = e is CityNotFoundException ? e.Message : "Weather is not available right now";
        }
        finally { _busy = false; }
    }

    /// <summary>The weather now, then today and the four days after it.</summary>
    StackPanel Flyout()
    {
        var r = _report!;
        var now = Ui.Row(14, Ui.Glyph(Glyph(r.Code, r.IsDay), 38, ThemeKeys.Accent), Ui.Text($"{r.Temperature:0}°", 34, bold: true),
            Ui.Column(2, Ui.Text(Describe(r.Code), 14, bold: true), Ui.Text($"Feels like {r.FeelsLike:0}°", 12, ThemeKeys.SubText)));
        var detail = Ui.Text($"Humidity {r.Humidity:0}%   Wind {r.Wind:0} {r.WindUnit}", 12, ThemeKeys.SubText);
        var days = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var d in r.Days)
        {
            var cell = Ui.Column(6,
                Center(Ui.Text(d.Date == r.Days[0].Date ? "Today" : d.Date.ToString("ddd", CultureInfo.CurrentCulture), 12, ThemeKeys.SubText)),
                Center(Ui.Glyph(Glyph(d.Code, true), 18)),
                Center(Ui.Text($"{d.High:0}°", 13, bold: true)),
                Center(Ui.Text($"{d.Low:0}°", 12, ThemeKeys.SubText)));
            cell.Width = 58;
            cell.ToolTip = Describe(d.Code);
            days.Children.Add(cell);
        }
        var card = new Border { Child = days, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 10, 4, 10) };
        card.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Card);
        // Open-Meteo's license asks for this credit.
        return Ui.Column(12, Ui.Text(r.Place, 15, bold: true), now, detail, card, Ui.Text("Weather data by Open-Meteo.com", 11, ThemeKeys.SubText));
    }

    static TextBlock Center(TextBlock t)
    {
        t.HorizontalAlignment = HorizontalAlignment.Center;
        return t;
    }

    // WMO weather codes
    // https://open-meteo.com/en/docs lists them. Glyph gives the icon and Describe the words.
    static string Glyph(int code, bool day) => code switch
    {
        0 or 1 => day ? "\uE706" : "\uE708",
        2 or 3 or 45 or 48 => "\uE753",
        >= 71 and <= 77 or 85 or 86 => "\uE9CA",
        >= 95 => "\uE945",
        _ => "\uEB42",
    };

    static string Describe(int code) => code switch
    {
        0 => "Clear",
        1 => "Mostly clear",
        2 => "Partly cloudy",
        3 => "Overcast",
        45 or 48 => "Fog",
        >= 51 and <= 57 => "Drizzle",
        >= 61 and <= 67 => "Rain",
        >= 71 and <= 77 or 85 or 86 => "Snow",
        >= 80 and <= 82 => "Showers",
        >= 95 => "Thunderstorm",
        _ => "Unknown",
    };

    public override void Dispose()
    {
        _disposed = true;
        _timer.Stop();
        base.Dispose();
    }
}

/// <summary>The forecast for one day.</summary>
sealed record WeatherDay(DateTime Date, int Code, double High, double Low);

/// <summary>Everything shown, in the units asked for.</summary>
sealed record WeatherReport(string Place, double Temperature, double FeelsLike, double Humidity, double Wind, string WindUnit, int Code, bool IsDay, List<WeatherDay> Days);

sealed class CityNotFoundException(string city) : InvalidOperationException($"No city called \"{city}\" was found");

/// <summary>One request serves every display. UI thread only.</summary>
static class WeatherService
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    static readonly string[] PlaceFields = ["country", "country_code", "admin1", "admin2"];
    // By city and unit. Keeps the request itself, so displays asking at the same moment share it.
    static readonly Dictionary<(string, bool), (DateTime Until, Task<WeatherReport> Task)> Cache = [];

    public static Task<WeatherReport> Get(string city, bool fahrenheit)
    {
        var key = (city.ToLowerInvariant(), fahrenheit);
        if (Cache.TryGetValue(key, out var c) && DateTime.UtcNow < (c.Task.IsFaulted || c.Task.IsCanceled ? c.Until.AddMinutes(-13) : c.Until)) return c.Task;
        var task = Load(city, fahrenheit);
        Cache[key] = (DateTime.UtcNow.AddMinutes(15), task); // failures are tried again after two minutes
        return task;
    }

    /// <summary>Finds the city's position, then asks for the weather there.</summary>
    static async Task<WeatherReport> Load(string city, bool fahrenheit)
    {
        // The search takes a plain name; anything after a comma picks between places with that name.
        var parts = city.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) throw new CityNotFoundException(city);
        using var geo = await Fetch($"https://geocoding-api.open-meteo.com/v1/search?count=20&name={Uri.EscapeDataString(parts[0])}");
        if (!geo.RootElement.TryGetProperty("results", out var results)) throw new CityNotFoundException(city);
        static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
        var matches = results.EnumerateArray().Where(r => parts.Skip(1).All(p =>
            PlaceFields.Any(f => Text(r, f).Contains(p, StringComparison.OrdinalIgnoreCase)))).ToList();
        if (matches.Count == 0) throw new CityNotFoundException(city);
        var place = matches[0];

        var unit = fahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "";
        using var doc = await Fetch(string.Create(CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={place.GetProperty("latitude").GetDouble()}&longitude={place.GetProperty("longitude").GetDouble()}&current=temperature_2m,apparent_temperature,relative_humidity_2m,wind_speed_10m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&forecast_days=5&timezone=auto{unit}"));
        var now = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");
        double Now(string name) => now.GetProperty(name).GetDouble();
        double Day(string name, int i) => daily.GetProperty(name)[i].GetDouble();
        var days = Enumerable.Range(0, daily.GetProperty("time").GetArrayLength())
            .Select(i => new WeatherDay(daily.GetProperty("time")[i].GetDateTime(), (int)Day("weather_code", i), Day("temperature_2m_max", i), Day("temperature_2m_min", i)))
            .ToList();
        return new WeatherReport($"{Text(place, "name")}, {Text(place, "country")}", Now("temperature_2m"), Now("apparent_temperature"),
            Now("relative_humidity_2m"), Now("wind_speed_10m"), fahrenheit ? "mph" : "km/h", (int)Now("weather_code"), Now("is_day") > 0, days);
    }

    /// <summary>Gets a web address as JSON.</summary>
    static async Task<JsonDocument> Fetch(string url)
    {
        using var response = await Http.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}
