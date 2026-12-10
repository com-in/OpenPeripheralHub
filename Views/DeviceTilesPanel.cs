using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace OpenPeripheralHub.Views;

public sealed class DeviceTilesPanel : Panel
{
    private const double Gap = 12;
    private const double MinimumTile = 168;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumTile;
        var (columns, side) = GetGeometry(width);
        foreach (var child in Children)
            child.Measure(new Size(side, side));

        int rows = (Children.Count + columns - 1) / columns;
        return new Size(width, rows == 0 ? 0 : rows * side + (rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (columns, side) = GetGeometry(finalSize.Width);
        for (int i = 0; i < Children.Count; i++)
        {
            double x = i % columns * (side + Gap);
            double y = i / columns * (side + Gap);
            Children[i].Arrange(new Rect(x, y, side, side));
        }
        return finalSize;
    }

    private static (int Columns, double Side) GetGeometry(double width)
    {
        int columns = Math.Max(1, (int)((width + Gap) / (MinimumTile + Gap)));
        double side = Math.Max(0, (width - (columns - 1) * Gap) / columns);
        return (columns, side);
    }
}
