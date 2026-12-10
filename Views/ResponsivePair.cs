using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace OpenPeripheralHub.Views;

public sealed class ResponsivePair : Panel
{
    public double MinimumColumnWidth { get; set; } = 300;
    public double Spacing { get; set; } = 14;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return new Size();
        bool twoColumns = UseTwoColumns(availableSize.Width);
        double width = twoColumns ? (availableSize.Width - Spacing) / 2 : availableSize.Width;
        double height = 0;
        double desiredWidth = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(width, double.PositiveInfinity));
            desiredWidth = Math.Max(desiredWidth, child.DesiredSize.Width);
            height = twoColumns ? Math.Max(height, child.DesiredSize.Height) : height + child.DesiredSize.Height;
        }
        return new Size(twoColumns ? 2 * desiredWidth + Spacing : desiredWidth,
            twoColumns ? height : height + (Children.Count - 1) * Spacing);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        bool twoColumns = UseTwoColumns(finalSize.Width);
        double width = twoColumns ? (finalSize.Width - Spacing) / 2 : finalSize.Width;
        double x = 0;
        double y = 0;
        foreach (var child in Children)
        {
            child.Arrange(new Rect(x, y, width, twoColumns ? finalSize.Height : child.DesiredSize.Height));
            if (twoColumns)
                x += width + Spacing;
            else
                y += child.DesiredSize.Height + Spacing;
        }
        return finalSize;
    }

    private bool UseTwoColumns(double width) =>
        Children.Count == 2 && double.IsFinite(width) && width >= 2 * MinimumColumnWidth + Spacing;
}
