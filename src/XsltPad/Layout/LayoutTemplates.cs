using static XsltPad.Layout.WorkspaceLayout;

namespace XsltPad.Layout;

/// <summary>The layouts offered in the menu.</summary>
public static class LayoutTemplates
{
    private static readonly SingleArea Stylesheet = new(WorkspaceArea.Stylesheet);
    private static readonly SingleArea Input = new(WorkspaceArea.Input);
    private static readonly SingleArea Output = new(WorkspaceArea.Output);
    private static readonly SingleArea Tools = new(WorkspaceArea.Tools);

    public static IReadOnlyList<(string Name, WorkspaceLayout Layout)> All { get; } =
    [
        ("Standard", SideBySide(0.55, Stacked(0.77, Stylesheet, Tools), Stacked(0.5, Input, Output))),
        (
            "Side by side",
            Stacked(0.77, SideBySide(0.36, Stylesheet, SideBySide(0.5, Input, Output)), Tools)
        ),
        ("Stacked", SideBySide(0.72, Stacked(0.4, Stylesheet, Stacked(0.5, Input, Output)), Tools)),
        (
            "Stylesheet on top",
            Stacked(0.8, Stacked(0.55, Stylesheet, SideBySide(0.5, Input, Output)), Tools)
        ),
        (
            "Large output",
            SideBySide(0.5, Stacked(0.45, Stylesheet, Stacked(0.6, Input, Tools)), Output)
        ),
    ];

    public static WorkspaceLayout Standard => All[0].Layout;

    /// <returns>The template after the given layout, or the first one when it is none of them.</returns>
    public static WorkspaceLayout After(WorkspaceLayout layout)
    {
        int index = All.ToList().FindIndex(template => template.Layout.IsArrangedLike(layout));
        return All[(index + 1) % All.Count].Layout;
    }

    private static Split SideBySide(double firstShare, WorkspaceLayout first, WorkspaceLayout second) =>
        new(IsSideBySide: true, firstShare, first, second);

    private static Split Stacked(double firstShare, WorkspaceLayout first, WorkspaceLayout second) =>
        new(IsSideBySide: false, firstShare, first, second);
}
