using System.Windows;
using System.Windows.Controls;

namespace DeskBar;

/// <summary>One row of items. Items that do not fit stay in it, unseen, until there is room again.</summary>
public sealed class Zone : Panel
{
    readonly HashSet<UIElement> _hidden = [];

    /// <summary>Width with every item showing.</summary>
    internal double FullWidth => InternalChildren.Cast<UIElement>().Sum(c => c.DesiredSize.Width) + Margin.Left + Margin.Right;

    /// <summary>Sets which items are not shown. They stay children, so they keep running and keep their size.</summary>
    internal void Hide(IEnumerable<UIElement> items)
    {
        var next = items.ToHashSet();
        if (_hidden.SetEquals(next)) return;
        _hidden.Clear();
        _hidden.UnionWith(next);
        InvalidateMeasure();
    }

    // A hidden item that changes size does not change this row, but the bar must look again at what fits.
    protected override void OnChildDesiredSizeChanged(UIElement child)
    {
        base.OnChildDesiredSizeChanged(child);
        (Parent as UIElement)?.InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            if (_hidden.Contains(c)) continue;
            width += c.DesiredSize.Width;
            height = Math.Max(height, c.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (UIElement c in InternalChildren)
        {
            if (_hidden.Contains(c)) { c.Arrange(default); continue; }
            c.Arrange(new Rect(x, 0, c.DesiredSize.Width, finalSize.Height));
            x += c.DesiredSize.Width;
        }
        return finalSize;
    }
}

/// <summary>
/// Lays out the left, center and right zones, then the "more" button. The center stays in the middle while there
/// is room, and a wide zone may use the space the others leave free. What does not fit goes behind the button:
/// first the right zone from its inner end, then the left from its inner end, then the center. The item at the
/// right edge goes last.
/// </summary>
public sealed class ZonePanel : Panel
{
    // Rounding: pixels a layout may be over without meaning it. Slack: see MeasureOverride.
    const double Rounding = 1.5, Slack = 16;
    // From the last layout: the width available, the width everything needs, and how many items were hidden.
    double _width = -1, _full = -1;
    int _count;
    bool _pinned;

    /// <summary>Items behind the "more" button, in no particular order.</summary>
    internal IReadOnlyList<UIElement> Overflow { get; private set; } = [];

    /// <summary>Whether an item is only decoration, so not worth a "more" button.</summary>
    internal Func<UIElement, bool> IsDecoration { get; set; } = _ => false;

    /// <summary>The width with every item showing changed.</summary>
    internal event Action? FullWidthChanged;

    internal double FullWidth => Zones.Sum(z => z.FullWidth);

    /// <summary>Keeps the button while the items behind it are shown elsewhere.</summary>
    internal bool Pinned
    {
        get => _pinned;
        set { _pinned = value; InvalidateMeasure(); }
    }

    IEnumerable<Zone> Zones => InternalChildren.OfType<Zone>();
    UIElement More => InternalChildren[3];
    bool ShowMore => _pinned || Overflow.Any(i => !IsDecoration(i));

    protected override Size MeasureOverride(Size availableSize)
    {
        var endless = new Size(double.PositiveInfinity, availableSize.Height);
        foreach (UIElement c in InternalChildren) c.Measure(endless);

        var full = FullWidth;
        var order = HideOrder();
        var least = Needed(order, full, availableSize.Width + Rounding);
        // An item whose text changes width should not come and go, so returning needs some room to spare.
        _count = availableSize.Width == _width ? Math.Clamp(_count, least, Needed(order, full, availableSize.Width - Slack)) : least;
        _width = availableSize.Width;
        Overflow = order.GetRange(0, _count);
        foreach (var z in Zones)
        {
            z.Hide(Overflow);
            z.Measure(endless);
        }
        if (full != _full)
        {
            _full = full;
            FullWidthChanged?.Invoke();
        }
        return new Size(Math.Min(availableSize.Width, Zones.Sum(z => z.DesiredSize.Width) + MoreWidth), InternalChildren.Cast<UIElement>().Max(c => c.DesiredSize.Height));
    }

    // The button only takes room while it shows.
    double MoreWidth => ShowMore ? More.DesiredSize.Width : 0;

    /// <summary>The items in the order they give way; see the summary of this class.</summary>
    List<UIElement> HideOrder()
    {
        var (left, center, right) = (Items(0), Items(1), Items(2));
        left.Reverse();
        center.Reverse();
        List<UIElement> order = [.. right.SkipLast(1), .. left, .. center, .. right.TakeLast(1)];
        return order;
    }

    /// <summary>The items of a zone that show something.</summary>
    List<UIElement> Items(int zone) => ((Zone)InternalChildren[zone]).Children.Cast<UIElement>().Where(c => c.DesiredSize.Width > 0).ToList();

    /// <summary>How many items to hide, in order, to fit the width.</summary>
    int Needed(List<UIElement> order, double full, double width)
    {
        var button = _pinned;
        var n = 0;
        // The last one stays, cut off if it must be: a bar with only the button says nothing.
        while (full + (button ? More.DesiredSize.Width : 0) > width && n < order.Count - 1)
        {
            full -= order[n].DesiredSize.Width;
            button |= !IsDecoration(order[n]);
            n++;
        }
        return n;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Left, center, right and the button. The center is pushed aside only if a neighbour needs the room.
        double l = InternalChildren[0].DesiredSize.Width, c = InternalChildren[1].DesiredSize.Width, r = InternalChildren[2].DesiredSize.Width, m = MoreWidth;
        var x = Math.Max(l, Math.Min((finalSize.Width - c) / 2, finalSize.Width - r - m - c));
        InternalChildren[0].Arrange(new Rect(0, 0, l, finalSize.Height));
        InternalChildren[1].Arrange(new Rect(x, 0, c, finalSize.Height));
        InternalChildren[2].Arrange(new Rect(Math.Max(0, finalSize.Width - r), 0, r, finalSize.Height));
        More.Arrange(m == 0 ? default : new Rect(Math.Max(0, finalSize.Width - r - m), 0, m, finalSize.Height));
        return finalSize;
    }
}
