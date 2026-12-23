using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace XsltPad.Layout;

/// <summary>Arranges the areas of the window; they can be resized and dragged to other places.</summary>
public sealed class WorkspacePanel : Panel
{
    private const double GapSize = 8;
    private const double MinimumAreaSize = 90;

    /// <summary>How far the pointer has to move before an area is dragged.</summary>
    private const double DragThreshold = 6;

    /// <summary>The part of an area, along each edge, in which a drop puts the other area there.</summary>
    private const double EdgeShare = 0.28;

    private readonly Dictionary<WorkspaceArea, Control> areaControls = [];
    private readonly Border dropPreview = new() { IsVisible = false, IsHitTestVisible = false };
    private WorkspaceLayout currentLayout = LayoutTemplates.Standard;
    private Point? pressPosition;
    private bool isDragging;

    public WorkspacePanel()
    {
        dropPreview.Classes.Add("dropPreview");
        dropPreview.HorizontalAlignment = HorizontalAlignment.Left;
        dropPreview.VerticalAlignment = VerticalAlignment.Top;
    }

    /// <summary>Includes the sizes that were chosen with the mouse.</summary>
    public WorkspaceLayout CurrentLayout
    {
        get => Children.OfType<Grid>().FirstOrDefault() is { } grid ? ReadSizes(currentLayout, grid) : currentLayout;
        set
        {
            currentLayout = value;
            foreach (Control area in areaControls.Values)
            {
                (area.Parent as Panel)?.Children.Remove(area);
            }

            Children.Clear();
            Children.Add(CreateControl(value));
            Children.Add(dropPreview);
        }
    }

    public void AddArea(WorkspaceArea area, Control control) => areaControls.Add(area, control);

    /// <param name="handle">A part of the area with which it can be dragged.</param>
    public void AddHandle(WorkspaceArea area, Control handle)
    {
        handle.Cursor = new Cursor(StandardCursorType.SizeAll);
        handle.PointerPressed += (_, eventArguments) =>
        {
            if (eventArguments.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)
            {
                pressPosition = eventArguments.GetPosition(this);
                eventArguments.Pointer.Capture(handle);
            }
        };
        handle.PointerMoved += (_, eventArguments) =>
        {
            Point position = eventArguments.GetPosition(this);
            if (pressPosition is { } start && Point.Distance(start, position) > DragThreshold)
            {
                isDragging = true;
            }

            if (isDragging)
            {
                ShowDropPreview(FindDropTarget(area, position));
            }
        };
        handle.PointerReleased += (_, eventArguments) =>
        {
            DropTarget? target = isDragging ? FindDropTarget(area, eventArguments.GetPosition(this)) : null;
            EndDragging();
            if (target is not null)
            {
                CurrentLayout = CurrentLayout.Move(area, target.Area, target.Place);
            }
        };
        handle.PointerCaptureLost += (_, _) => EndDragging();
    }

    private void EndDragging()
    {
        pressPosition = null;
        isDragging = false;
        ShowDropPreview(null);
    }

    private DropTarget? FindDropTarget(WorkspaceArea draggedArea, Point position)
    {
        foreach (var (area, control) in areaControls)
        {
            Point? corner = control.TranslatePoint(default, this);
            if (area == draggedArea || corner is null)
            {
                continue;
            }

            var bounds = new Rect(corner.Value, control.Bounds.Size);
            if (!bounds.Contains(position))
            {
                continue;
            }

            double horizontal = (position.X - bounds.X) / bounds.Width;
            double vertical = (position.Y - bounds.Y) / bounds.Height;
            var (distance, place) = new[]
            {
                (Distance: horizontal, Place: DropPlace.Left),
                (Distance: 1 - horizontal, Place: DropPlace.Right),
                (Distance: vertical, Place: DropPlace.Top),
                (Distance: 1 - vertical, Place: DropPlace.Bottom),
            }.MinBy(edge => edge.Distance);
            return new DropTarget(area, distance < EdgeShare ? place : DropPlace.Swap, bounds);
        }

        return null;
    }

    private void ShowDropPreview(DropTarget? target)
    {
        dropPreview.IsVisible = target is not null;
        if (target is null)
        {
            return;
        }

        Rect area = target.Bounds;
        Rect preview = target.Place switch
        {
            DropPlace.Left => area.WithWidth(area.Width / 2),
            DropPlace.Right => new Rect(area.Center.X, area.Y, area.Width / 2, area.Height),
            DropPlace.Top => area.WithHeight(area.Height / 2),
            DropPlace.Bottom => new Rect(area.X, area.Center.Y, area.Width, area.Height / 2),
            _ => area,
        };
        dropPreview.Margin = new Thickness(preview.X, preview.Y, 0, 0);
        dropPreview.Width = preview.Width;
        dropPreview.Height = preview.Height;
    }

    private Control CreateControl(WorkspaceLayout layout)
    {
        if (layout is not WorkspaceLayout.Split split)
        {
            return areaControls[layout.ListAreas().Single()];
        }

        Control first = CreateControl(split.First);
        Control second = CreateControl(split.Second);
        var firstLength = new GridLength(split.FirstShare, GridUnitType.Star);
        var secondLength = new GridLength(1 - split.FirstShare, GridUnitType.Star);
        var splitter = new GridSplitter();
        var grid = new Grid { Children = { first, splitter, second } };
        if (split.IsSideBySide)
        {
            splitter.Classes.Add("vertical");
            splitter.ResizeDirection = GridResizeDirection.Columns;
            grid.ColumnDefinitions =
            [
                new ColumnDefinition(firstLength) { MinWidth = MinimumAreaSize },
                new ColumnDefinition(GapSize, GridUnitType.Pixel),
                new ColumnDefinition(secondLength) { MinWidth = MinimumAreaSize },
            ];
        }
        else
        {
            splitter.Classes.Add("horizontal");
            splitter.ResizeDirection = GridResizeDirection.Rows;
            grid.RowDefinitions =
            [
                new RowDefinition(firstLength) { MinHeight = MinimumAreaSize },
                new RowDefinition(GapSize, GridUnitType.Pixel),
                new RowDefinition(secondLength) { MinHeight = MinimumAreaSize },
            ];
        }

        foreach (var (control, index) in new[] { (first, 0), (splitter, 1), (second, 2) })
        {
            Grid.SetColumn(control, split.IsSideBySide ? index : 0);
            Grid.SetRow(control, split.IsSideBySide ? 0 : index);
        }

        return grid;
    }

    private static WorkspaceLayout ReadSizes(WorkspaceLayout layout, Control control)
    {
        if (layout is not WorkspaceLayout.Split split || control is not Grid grid)
        {
            return layout;
        }

        Control first = grid.Children[0];
        Control second = grid.Children[2];
        double firstSize = split.IsSideBySide ? first.Bounds.Width : first.Bounds.Height;
        double secondSize = split.IsSideBySide ? second.Bounds.Width : second.Bounds.Height;
        return split with
        {
            // Without a size, the window has not been shown yet.
            FirstShare =
                firstSize > 0 && secondSize > 0 ? firstSize / (firstSize + secondSize) : split.FirstShare,
            First = ReadSizes(split.First, first),
            Second = ReadSizes(split.Second, second),
        };
    }

    private sealed record DropTarget(WorkspaceArea Area, DropPlace Place, Rect Bounds);
}
