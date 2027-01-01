using System.Windows;
using System.Windows.Controls;

namespace DeskBar;

/// <summary>The outline around one item on the bar. It takes no room while the item shows nothing.</summary>
/// <remarks>A panel rather than a Border, because a Border around an empty item would still take room and be seen.</remarks>
public sealed class ItemPill : Panel
{
    // Gap on each side of the outline, so neighbours do not touch.
    const double Side = 2;
    readonly Border _outline = new() { CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Margin = new Thickness(Side, 5, Side, 5) };
    readonly UIElement _content;

    public ItemPill(UIElement content)
    {
        _content = content;
        _outline.SetResourceReference(Border.BackgroundProperty, ThemeKeys.Card);
        _outline.SetResourceReference(Border.BorderBrushProperty, "Bar.PillLine");
        Children.Add(_outline);
        Children.Add(content);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _content.Measure(availableSize);
        _outline.Measure(availableSize);
        var size = _content.DesiredSize;
        // Items hide by collapsing their own view, such as Now playing when nothing plays.
        var empty = size.Width == 0;
        _outline.Opacity = empty ? 0 : 1;
        return empty ? default : new Size(size.Width + 2 * Side, size.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _outline.Arrange(new Rect(finalSize));
        _content.Arrange(new Rect(Side, 0, Math.Max(0, finalSize.Width - 2 * Side), finalSize.Height));
        return finalSize;
    }
}
