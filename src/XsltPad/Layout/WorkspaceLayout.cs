using System.Text.Json.Serialization;

namespace XsltPad.Layout;

public enum WorkspaceArea
{
    Stylesheet,
    Input,
    Output,
    Tools,
}

/// <summary>Where to put an area, seen from the area under the pointer.</summary>
public enum DropPlace
{
    Left,
    Right,
    Top,
    Bottom,

    /// <summary>Both areas change places.</summary>
    Swap,
}

/// <summary>How the areas share the window: either one area, or two layouts next to each other.</summary>
[JsonDerivedType(typeof(SingleArea), "area")]
[JsonDerivedType(typeof(Split), "split")]
public abstract record WorkspaceLayout
{
    public abstract IEnumerable<WorkspaceArea> ListAreas();

    /// <summary>Whether every area is there exactly once; a damaged settings file could break that.</summary>
    [JsonIgnore]
    public bool IsComplete => ListAreas().Order().SequenceEqual(Enum.GetValues<WorkspaceArea>());

    /// <summary>Compares only the order of the areas, not their sizes.</summary>
    public abstract bool IsArrangedLike(WorkspaceLayout other);

    public WorkspaceLayout Move(WorkspaceArea area, WorkspaceArea target, DropPlace place)
    {
        if (area == target)
        {
            return this;
        }

        if (place == DropPlace.Swap)
        {
            return Replace(single =>
                single.Area == area ? new SingleArea(target)
                : single.Area == target ? new SingleArea(area)
                : single
            );
        }

        var moved = new SingleArea(area);
        bool isSideBySide = place is DropPlace.Left or DropPlace.Right;
        bool isFirst = place is DropPlace.Left or DropPlace.Top;
        // Never null, because the target stays.
        return Without(area)!
            .Replace(single =>
                single.Area != target ? single
                : isFirst ? new Split(isSideBySide, 0.5, moved, single)
                : new Split(isSideBySide, 0.5, single, moved)
            );
    }

    protected abstract WorkspaceLayout Replace(Func<SingleArea, WorkspaceLayout> replacement);

    /// <returns>Null when nothing is left.</returns>
    protected abstract WorkspaceLayout? Without(WorkspaceArea area);

    public sealed record SingleArea(WorkspaceArea Area) : WorkspaceLayout
    {
        public override IEnumerable<WorkspaceArea> ListAreas() => [Area];

        public override bool IsArrangedLike(WorkspaceLayout other) => Equals(other);

        protected override WorkspaceLayout Replace(Func<SingleArea, WorkspaceLayout> replacement) =>
            replacement(this);

        protected override WorkspaceLayout? Without(WorkspaceArea area) => Area == area ? null : this;
    }

    /// <param name="IsSideBySide">Otherwise the first part is above the second one.</param>
    /// <param name="FirstShare">How much of the space the first part takes, from 0 to 1.</param>
    public sealed record Split(
        bool IsSideBySide,
        double FirstShare,
        WorkspaceLayout First,
        WorkspaceLayout Second
    ) : WorkspaceLayout
    {
        public override IEnumerable<WorkspaceArea> ListAreas() => First.ListAreas().Concat(Second.ListAreas());

        public override bool IsArrangedLike(WorkspaceLayout other) =>
            other is Split split
            && split.IsSideBySide == IsSideBySide
            && First.IsArrangedLike(split.First)
            && Second.IsArrangedLike(split.Second);

        protected override WorkspaceLayout Replace(Func<SingleArea, WorkspaceLayout> replacement) =>
            this with
            {
                First = First.Replace(replacement),
                Second = Second.Replace(replacement),
            };

        protected override WorkspaceLayout? Without(WorkspaceArea area) =>
            (First.Without(area), Second.Without(area)) switch
            {
                (null, var second) => second,
                (var first, null) => first,
                var (first, second) => this with { First = first, Second = second },
            };
    }
}
