using System.Text.Json;
using Xunit;
using XsltPad.Layout;

namespace XsltPad.Tests;

public sealed class WorkspaceLayoutTests
{
    [Fact]
    public void EveryMoveKeepsAllAreas()
    {
        foreach (var (_, layout) in LayoutTemplates.All)
        {
            foreach (WorkspaceArea area in Enum.GetValues<WorkspaceArea>())
            {
                foreach (WorkspaceArea target in Enum.GetValues<WorkspaceArea>())
                {
                    foreach (DropPlace place in Enum.GetValues<DropPlace>())
                    {
                        Assert.True(layout.Move(area, target, place).IsComplete);
                    }
                }
            }
        }
    }

    [Fact]
    public void SurvivesBeingSaved()
    {
        foreach (var (_, layout) in LayoutTemplates.All)
        {
            Assert.Equal(layout, JsonSerializer.Deserialize<WorkspaceLayout>(JsonSerializer.Serialize(layout)));
        }
    }

    [Fact]
    public void CyclesThroughAllTemplates()
    {
        WorkspaceLayout layout = LayoutTemplates.Standard;
        foreach (var (_, expected) in LayoutTemplates.All.Skip(1).Append(LayoutTemplates.All[0]))
        {
            layout = LayoutTemplates.After(layout);
            Assert.Equal(expected, layout);
        }
    }
}
