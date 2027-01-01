using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskBar.Sdk;

/// <summary>Resource keys that follow the user's theme. Use with SetResourceReference or DynamicResource.</summary>
public static class ThemeKeys
{
    public const string Text = "Bar.Text";
    public const string SubText = "Bar.SubText";
    public const string Accent = "Bar.Accent";
    public const string AccentText = "Bar.AccentText";
    public const string Card = "Bar.Card";
    public const string Hover = "Bar.Hover";
    public const string Line = "Bar.Line";
    public const string ButtonStyle = "Bar.Button";
    public const string DialogButtonStyle = "Ui.Button";
}

/// <summary>Small helpers that produce elements matching the rest of the bar.</summary>
public static class Ui
{
    /// <summary>Windows 11's icon font, with the Windows 10 one as a fallback.</summary>
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    /// <summary>An icon: one character of the icon font. The brush is a key from <see cref="ThemeKeys"/>.</summary>
    public static TextBlock Glyph(string glyph, double size = 15, string brush = ThemeKeys.Text)
    {
        var t = new TextBlock
        {
            Text = glyph,
            FontFamily = IconFont,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>A text in a theme color, cut off with "…" if it is too long.</summary>
    public static TextBlock Text(string text, double size = 12.5, string brush = ThemeKeys.Text, bool bold = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>Elements side by side. Note that this replaces the margin of every element but the first.</summary>
    public static StackPanel Row(double gap, params UIElement[] children) => Stack(Orientation.Horizontal, gap, children);
    /// <summary>Elements below each other. Note that this replaces the margin of every element but the first.</summary>
    public static StackPanel Column(double gap, params UIElement[] children) => Stack(Orientation.Vertical, gap, children);

    static StackPanel Stack(Orientation o, double gap, UIElement[] children)
    {
        var p = new StackPanel { Orientation = o };
        for (var i = 0; i < children.Length; i++)
        {
            if (i > 0 && children[i] is FrameworkElement f)
                f.Margin = o == Orientation.Horizontal ? new Thickness(gap, 0, 0, 0) : new Thickness(0, gap, 0, 0);
            p.Children.Add(children[i]);
        }
        return p;
    }

    /// <summary>A flat button for the bar.</summary>
    public static Button Button(object content, string tooltip, Action click)
    {
        var b = new Button { Content = content, ToolTip = tooltip };
        System.Windows.Automation.AutomationProperties.SetName(b, tooltip);
        b.SetResourceReference(FrameworkElement.StyleProperty, ThemeKeys.ButtonStyle);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>An outlined button for flyouts.</summary>
    public static Button DialogButton(object content, Action click)
    {
        var b = new Button { Content = content };
        b.SetResourceReference(FrameworkElement.StyleProperty, ThemeKeys.DialogButtonStyle);
        b.Click += (_, _) => click();
        return b;
    }
}
