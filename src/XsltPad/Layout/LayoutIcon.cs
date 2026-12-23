using Avalonia;
using Avalonia.Media;

namespace XsltPad.Layout;

/// <summary>Draws a small picture of a layout, on the same 16 x 16 grid as the other icons.</summary>
public static class LayoutIcon
{
    private const double GapSize = 1.6;

    public static Geometry Create(WorkspaceLayout layout)
    {
        var icon = new GeometryGroup();
        AddAreas(icon, layout, new Rect(1, 2, 14, 12));
        return icon;
    }

    private static void AddAreas(GeometryGroup icon, WorkspaceLayout layout, Rect space)
    {
        if (layout is not WorkspaceLayout.Split split)
        {
            icon.Children.Add(new RectangleGeometry(space, 1, 1));
            return;
        }

        Rect first = split.IsSideBySide
            ? space.WithWidth((space.Width - GapSize) * split.FirstShare)
            : space.WithHeight((space.Height - GapSize) * split.FirstShare);
        Rect second = split.IsSideBySide
            ? new Rect(first.Right + GapSize, space.Y, space.Right - first.Right - GapSize, space.Height)
            : new Rect(space.X, first.Bottom + GapSize, space.Width, space.Bottom - first.Bottom - GapSize);
        AddAreas(icon, split.First, first);
        AddAreas(icon, split.Second, second);
    }
}
