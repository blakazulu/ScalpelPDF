using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

public class ToolboxModelTests
{
    private static WizardState StateFor(TaskId id) => new WizardSessionState().For(TaskCatalog.Get(id));

    [Fact]
    public void SelectTool_UnknownId_ReturnsFalseAndKeepsSelection()
    {
        var state = StateFor(TaskId.MarkUp);
        Assert.True(state.SelectTool("comments"));

        Assert.False(state.SelectTool("no-such-tool"));
        Assert.Equal("comments", state.SelectedToolId);
    }

    [Fact]
    public void SelectTool_Null_Deselects()
    {
        var state = StateFor(TaskId.MarkUp);
        Assert.True(state.SelectTool("highlight"));

        Assert.True(state.SelectTool(null));
        Assert.Null(state.SelectedToolId);
        Assert.Null(state.SelectedTool);
    }

    [Fact]
    public void ClearArmedTool_DeselectsOnlyArmingTools()
    {
        var state = StateFor(TaskId.MarkUp);

        // Comments does not arm a canvas tool, so Esc leaves it selected.
        state.SelectTool("comments");
        state.ClearArmedTool();
        Assert.Equal("comments", state.SelectedToolId);

        // Highlight arms the canvas, so clearing puts it down and deselects it.
        state.SelectTool("highlight");
        state.ClearArmedTool();
        Assert.Null(state.SelectedToolId);
    }

    [Fact]
    public void SelectedTool_IsPerSession()
    {
        var first = new WizardSessionState().For(TaskCatalog.Get(TaskId.MarkUp));
        var second = new WizardSessionState().For(TaskCatalog.Get(TaskId.MarkUp));

        first.SelectTool("draw");
        second.SelectTool("text");

        Assert.Equal("draw", first.SelectedToolId);
        Assert.Equal("text", second.SelectedToolId);
    }

    [Fact]
    public void Reset_KeepsSelectedTool()
    {
        // Reset is for wizard steps; the selected tool survives it.
        var state = StateFor(TaskId.MarkUp);
        state.SelectTool("line");

        state.Reset();

        Assert.Equal("line", state.SelectedToolId);
    }

    [Fact]
    public void Read_DefaultsToSearchAndMarkUpHasNoDefault()
    {
        Assert.Equal("search", StateFor(TaskId.Read).SelectedToolId);
        Assert.Null(StateFor(TaskId.MarkUp).SelectedToolId);
    }

    [Fact]
    public void SelectedTool_ReturnsTheToolObjectOrNull()
    {
        var state = StateFor(TaskId.MarkUp);
        Assert.Null(state.SelectedTool);

        state.SelectTool("measure");
        Assert.Equal("measure", state.SelectedTool!.Id);
        Assert.True(state.SelectedTool.ArmsCanvasTool);
    }

    [Fact]
    public void ToolboxTasks_ReportToolsAndLayout()
    {
        Assert.True(TaskCatalog.Get(TaskId.Read).IsToolbox);
        Assert.Equal(PanelLayout.IconStrip, TaskCatalog.Get(TaskId.Read).Layout);
        Assert.Equal(PanelLayout.IconStrip, TaskCatalog.Get(TaskId.MarkUp).Layout);
        Assert.Equal(PanelLayout.ActionList, TaskCatalog.Get(TaskId.Organize).Layout);

        Assert.False(TaskCatalog.Get(TaskId.Home).IsToolbox);
        Assert.Equal(PanelLayout.Steps, TaskCatalog.Get(TaskId.Home).Layout);
        Assert.False(TaskCatalog.Get(TaskId.FillSign).IsToolbox);
    }

    [Fact]
    public void ToolFor_FindsToolsByTaskAndId()
    {
        Assert.Equal("highlight", TaskCatalog.ToolFor(TaskId.MarkUp, "highlight")!.Id);
        Assert.Null(TaskCatalog.ToolFor(TaskId.MarkUp, "delete"));   // a tool of another task
        Assert.Null(TaskCatalog.ToolFor(TaskId.Home, "search"));
    }
}
