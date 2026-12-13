using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

public class ToolboxViewTests
{
    [Theory]
    [InlineData(4, 4)]
    [InlineData(5, 4)]
    [InlineData(8, 4)]
    [InlineData(3, 3)]
    [InlineData(2, 2)]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    [InlineData(11, 4)]
    public void StripColumns_FourForFourToEightAndFewerForSmallStrips(int toolCount, int expected)
    {
        Assert.Equal(expected, ToolboxView.StripColumns(toolCount));
    }

    [Fact]
    public void StripColumns_FitTheRealStrips()
    {
        Assert.Equal(4, ToolboxView.StripColumns(TaskCatalog.Get(TaskId.Read).Tools.Count));
        Assert.Equal(4, ToolboxView.StripColumns(TaskCatalog.Get(TaskId.MarkUp).Tools.Count));
    }

    [Theory]
    // Left to right: +1 moves forward, -1 back, both wrap.
    [InlineData(0, 8, 1, false, 1)]
    [InlineData(7, 8, 1, false, 0)]
    [InlineData(0, 8, -1, false, 7)]
    // Right to left: the arrow keys are mirrored, so the same delta moves the other way.
    [InlineData(0, 8, 1, true, 7)]
    [InlineData(7, 8, -1, true, 0)]
    [InlineData(3, 8, -1, true, 4)]
    // A whole row (Up / Down pass the column count) wraps too.
    [InlineData(6, 8, 4, false, 2)]
    [InlineData(1, 8, -4, false, 5)]
    public void NextIndex_WrapsAndMirrorsForRtl(int current, int count, int delta, bool rtl, int expected)
    {
        Assert.Equal(expected, ToolboxView.NextIndex(current, count, delta, rtl));
    }

    [Fact]
    public void NextIndex_EmptyStripHasNoIndexAndAStrayIndexStartsAtTheFirstTool()
    {
        Assert.Equal(-1, ToolboxView.NextIndex(0, 0, 1, false));
        Assert.Equal(0, ToolboxView.NextIndex(-1, 4, 1, false));
        Assert.Equal(0, ToolboxView.NextIndex(9, 4, -1, true));
    }

    [Theory]
    [InlineData(TaskId.MarkUp, "Highlight", "highlight")]
    [InlineData(TaskId.MarkUp, "Text", "text")]
    [InlineData(TaskId.MarkUp, "Draw", "draw")]
    [InlineData(TaskId.MarkUp, "Line", "line")]
    [InlineData(TaskId.MarkUp, "Image", "image")]
    [InlineData(TaskId.MarkUp, "Measure", "measure")]
    [InlineData(TaskId.Organize, "Crop", "crop")]
    public void ToolForCanvasTool_MapsArmedCanvasToolsToTheirToolboxTool(TaskId task, string editTool, string expected)
    {
        Assert.Equal(expected, ToolboxView.ToolForCanvasTool(task, editTool));
    }

    [Theory]
    [InlineData(TaskId.MarkUp, "Select")]
    [InlineData(TaskId.MarkUp, "Signature")]
    [InlineData(TaskId.MarkUp, "Crop")]        // Crop belongs to Organize
    [InlineData(TaskId.Organize, "Highlight")]
    [InlineData(TaskId.Read, "Highlight")]
    [InlineData(TaskId.MarkUp, "NoSuchTool")]
    public void ToolForCanvasTool_IsNullForSelectAndToolsOfOtherTasks(TaskId task, string editTool)
    {
        Assert.Null(ToolboxView.ToolForCanvasTool(task, editTool));
    }

    [Fact]
    public void CanvasToolName_IsTheInverseForEveryArmingTool()
    {
        foreach (var task in TaskCatalog.All.Where(t => t.IsToolbox))
        {
            foreach (var tool in task.Tools)
            {
                string? name = ToolboxView.CanvasToolName(task.Id, tool.Id);
                // Exactly the tools that arm the canvas have a canvas tool, and it maps back.
                Assert.Equal(tool.ArmsCanvasTool, name is not null);
                if (name is not null) Assert.Equal(tool.Id, ToolboxView.ToolForCanvasTool(task.Id, name));
            }
        }
    }

    [Fact]
    public void Activate_ArmingToolTogglesBetweenArmAndPutDown()
    {
        var highlight = TaskCatalog.ToolFor(TaskId.MarkUp, "highlight")!;
        Assert.Equal(ToolActivation.Arm, ToolboxView.Activate(highlight, isSelected: false, PanelLayout.IconStrip));
        Assert.Equal(ToolActivation.PutDown, ToolboxView.Activate(highlight, isSelected: true, PanelLayout.IconStrip));
    }

    [Fact]
    public void Activate_PanelToolStaysSelectedInAStripAndFoldsInAList()
    {
        var comments = TaskCatalog.ToolFor(TaskId.MarkUp, "comments")!;
        Assert.Equal(ToolActivation.Select, ToolboxView.Activate(comments, isSelected: false, PanelLayout.IconStrip));
        Assert.Equal(ToolActivation.Keep, ToolboxView.Activate(comments, isSelected: true, PanelLayout.IconStrip));

        var merge = TaskCatalog.ToolFor(TaskId.Organize, "merge")!;
        Assert.Equal(ToolActivation.Select, ToolboxView.Activate(merge, isSelected: false, PanelLayout.ActionList));
        Assert.Equal(ToolActivation.Deselect, ToolboxView.Activate(merge, isSelected: true, PanelLayout.ActionList));
    }

    [Fact]
    public void PutsDownCanvasToolFirst_ForMarkUpAndOrganizeOnly()
    {
        // Picking Comments or Clear (or an Organize action) puts the pen down; Read's tools leave it armed.
        Assert.True(ToolboxView.PutsDownCanvasToolFirst(TaskId.MarkUp));
        Assert.True(ToolboxView.PutsDownCanvasToolFirst(TaskId.Organize));
        Assert.False(ToolboxView.PutsDownCanvasToolFirst(TaskId.Read));
    }

    [Fact]
    public void EveryToolboxTaskHasItsTipAndToolStringsInEnglish()
    {
        var english = TaskStringTests.ReadEnglishKeys();
        var needed = new List<string> { ToolboxView.PlaceholderKey };
        foreach (var task in TaskCatalog.All.Where(t => t.IsToolbox))
        {
            needed.Add(ToolboxView.TipKey(task.Id));
            foreach (var tool in task.Tools)
            {
                needed.Add(tool.TitleKey);
                needed.Add(tool.HintKey);
                if (tool.GroupKey is not null) needed.Add(tool.GroupKey);
            }
        }
        var missing = needed.Distinct().Where(k => !english.Contains(k)).OrderBy(k => k).ToArray();
        Assert.True(missing.Length == 0, "en-US.xaml is missing: " + string.Join(", ", missing));
    }

    private static WizardState MarkUpOf(WizardSessionState s) => s.For(TaskCatalog.Get(TaskId.MarkUp));
    private static WizardState OrganizeOf(WizardSessionState s) => s.For(TaskCatalog.Get(TaskId.Organize));
    private static WizardState ReadOf(WizardSessionState s) => s.For(TaskCatalog.Get(TaskId.Read));

    [Fact]
    public void TabSwitch_IncomingPanelToolIsKeptAndTheCanvasToolPutDown()
    {
        // Draw armed in tab A; tab B shows Comments in Mark up.
        var incoming = new WizardSessionState();
        MarkUpOf(incoming).SelectTool("comments");

        Assert.True(ToolboxView.PutsDownCanvasToolOnSwitch(incoming, "Draw"));
        Assert.Equal("comments", MarkUpOf(incoming).SelectedToolId);
    }

    [Fact]
    public void TabSwitch_IncomingOrganizeActionKeepsItsRowAndPutsCropDown()
    {
        var incoming = new WizardSessionState();
        OrganizeOf(incoming).SelectTool("merge");

        Assert.True(ToolboxView.PutsDownCanvasToolOnSwitch(incoming, "Crop"));
        Assert.Equal("merge", OrganizeOf(incoming).SelectedToolId);
    }

    [Fact]
    public void TabSwitch_NothingOrAnArmingToolSelectedFollowsTheArmedTool()
    {
        var empty = new WizardSessionState();
        Assert.False(ToolboxView.PutsDownCanvasToolOnSwitch(empty, "Draw"));
        Assert.Equal("draw", MarkUpOf(empty).SelectedToolId);

        var armed = new WizardSessionState();
        MarkUpOf(armed).SelectTool("highlight");
        Assert.False(ToolboxView.PutsDownCanvasToolOnSwitch(armed, "Draw"));
        Assert.Equal("draw", MarkUpOf(armed).SelectedToolId);
    }

    [Fact]
    public void TabSwitch_APanelToolOfAnotherTaskDoesNotPutTheToolDown()
    {
        // Read always has a tool (Search by default), but Read does not own Draw.
        var incoming = new WizardSessionState();
        Assert.Equal("search", ReadOf(incoming).SelectedToolId);
        OrganizeOf(incoming).SelectTool("merge");

        Assert.False(ToolboxView.PutsDownCanvasToolOnSwitch(incoming, "Draw"));
        Assert.Equal("draw", MarkUpOf(incoming).SelectedToolId);
        Assert.Equal("search", ReadOf(incoming).SelectedToolId);
        Assert.Equal("merge", OrganizeOf(incoming).SelectedToolId);
    }

    [Fact]
    public void TabSwitch_SelectOrAToolWithoutAToolboxClearsStaleArmedToolsOnly()
    {
        foreach (var tool in new[] { "Select", "Signature" })
        {
            var incoming = new WizardSessionState();
            MarkUpOf(incoming).SelectTool("draw");
            OrganizeOf(incoming).SelectTool("crop");

            Assert.False(ToolboxView.PutsDownCanvasToolOnSwitch(incoming, tool));
            Assert.Null(MarkUpOf(incoming).SelectedToolId);
            Assert.Null(OrganizeOf(incoming).SelectedToolId);

            var withPanelTool = new WizardSessionState();
            MarkUpOf(withPanelTool).SelectTool("comments");
            Assert.False(ToolboxView.PutsDownCanvasToolOnSwitch(withPanelTool, tool));
            Assert.Equal("comments", MarkUpOf(withPanelTool).SelectedToolId);
        }
    }

    [Fact]
    public void SyncToCanvasTool_ReportsWhetherASelectionChanged()
    {
        var s = new WizardSessionState();
        Assert.True(ToolboxView.SyncToCanvasTool(s, "Highlight"));
        Assert.Equal("highlight", MarkUpOf(s).SelectedToolId);
        Assert.False(ToolboxView.SyncToCanvasTool(s, "Highlight"));
        Assert.True(ToolboxView.SyncToCanvasTool(s, "Select"));
        Assert.Null(MarkUpOf(s).SelectedToolId);
    }

    [Fact]
    public void TipKey_FollowsTheTaskName()
    {
        Assert.Equal("Str_Toolbox_MarkUp_Tip", ToolboxView.TipKey(TaskId.MarkUp));
        Assert.Equal("Str_Toolbox_Read_Tip", ToolboxView.TipKey(TaskId.Read));
    }
}
