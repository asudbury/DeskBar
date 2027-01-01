using System.Windows;
using System.Windows.Media;

namespace DeskBar.Core;

/// <summary>
/// A set of colors, and the code that turns it into the brushes the app uses. To add a theme, add a line to <see cref="All"/>.
/// </summary>
/// <param name="Bar">Left end of the bar's color.</param>
/// <param name="Bar2">Right end; the same as Bar for a plain color.</param>
/// <param name="Surface">Flyouts and the settings window.</param>
/// <param name="Sub">Less important text.</param>
public sealed record Theme(string Id, string Name, string Bar, string Bar2, string Surface, string Text, string Sub, string Accent)
{
    public static readonly Theme[] All =
    [
        new("midnight", "Midnight", "#14161C", "#14161C", "#1A1C24", "#F4F6FA", "#9AA1B0", "#4C9BFF"),
        new("graphite", "Graphite", "#232323", "#232323", "#2A2A2A", "#FFFFFF", "#ABABAB", "#60CDFF"),
        new("frost", "Frost", "#F4F6FA", "#F4F6FA", "#FAFBFD", "#1A1C22", "#5F6675", "#0067C0"),
        new("aurora", "Aurora", "#0E2A33", "#2B2250", "#152633", "#F0FBFF", "#9DB6C6", "#5EE6C5"),
        new("ember", "Ember", "#2A1410", "#3A1B24", "#26161A", "#FFF3EC", "#C4A096", "#FF8A4C"),
        new("orchid", "Orchid", "#251538", "#3B1B45", "#22162F", "#FBF2FF", "#B8A2C8", "#D58BFF"),
        new("moss", "Moss", "#12211A", "#1A2E20", "#16241C", "#F0FAF2", "#99B3A1", "#7FD069"),
        new("blossom", "Blossom", "#FFEFF4", "#F1E8FF", "#FFF7FA", "#3A1A2A", "#8A6275", "#D6336C"),
        new("console", "Console", "#050805", "#050805", "#0A0F0A", "#B9F6C5", "#5E9A6B", "#35E06A"),
        new("dune", "Dune", "#F6EEDC", "#EADFC6", "#FBF6EA", "#33291A", "#7D6E55", "#A8660F"),
    ];

    public static Color Parse(string s) => (Color)ColorConverter.ConvertFromString(s);
    // Small color tools: make see-through, blend two colors, and judge how light one looks (0 to 1).
    static Color Alpha(Color c, double a) => Color.FromArgb((byte)(a * 255), c.R, c.G, c.B);
    static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;

    /// <summary>
    /// Fills the app's resources. Anything that uses these keys through SetResourceReference or DynamicResource
    /// changes color at once, so no window has to be rebuilt.
    /// </summary>
    public static void Apply(AppConfig config)
    {
        var t = All.FirstOrDefault(x => x.Id == config.Theme) ?? All[0];
        Color text = Parse(t.Text), sub = Parse(t.Sub), surface = Parse(t.Surface), accent = Parse(t.Accent);
        if (config.Accent == "windows") accent = SystemParameters.WindowGlassColor with { A = 255 };
        else if (config.Accent.StartsWith('#'))
            try { accent = Parse(config.Accent); } catch (FormatException) { }

        var r = Application.Current.Resources;
        void Solid(string key, Color c) { var b = new SolidColorBrush(c); b.Freeze(); r[key] = b; }
        void Gradient(string key, Color a, Color b, Point end)
        {
            var g = new LinearGradientBrush(a, b, new Point(0, 0), end);
            g.Freeze();
            r[key] = g;
        }

        Solid(ThemeKeys.Text, text);
        Solid(ThemeKeys.SubText, sub);
        Solid(ThemeKeys.Accent, accent);
        // Dark text on a light accent and white on a dark one.
        Solid(ThemeKeys.AccentText, Luma(accent) > 0.55 ? Color.FromRgb(16, 18, 22) : Colors.White);
        // Shades are see-through text color, so they suit dark and light themes alike.
        Solid(ThemeKeys.Card, Alpha(text, 0.06));
        Solid(ThemeKeys.Hover, Alpha(text, 0.11));
        Solid("Bar.Pressed", Alpha(text, 0.18));
        Solid(ThemeKeys.Line, Alpha(text, 0.13));
        Solid("Bar.PillLine", Alpha(text, config.Outline ? config.OutlineStrength : 0));
        Solid("Bar.AccentSoft", Alpha(accent, 0.22));
        Solid("Bar.Flyout", surface);
        // Without blur there is nothing to soften what is behind the bar, so keep it readable.
        var opacity = config.Blur ? config.Opacity : Math.Max(config.Opacity, 0.35);
        Gradient("Bar.Background", Alpha(Parse(t.Bar), opacity), Alpha(Parse(t.Bar2), opacity), new Point(1, 0));
        Gradient("Bar.Window", Mix(surface, accent, 0.10), Mix(surface, Parse(t.Bar2), 0.7), new Point(1, 1));
    }
}
