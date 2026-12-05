using System.Linq;
using Scalpel.E2E;
using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests.E2E;

public class CatalogTests
{
    [Fact]
    public void All_ContainsCoreControlsWithCorrectSurfaces()
    {
        Assert.Contains(Catalog.All, c => c.AutomationId == "ZoomInBtn" && c.Surface == Surface.AlwaysVisible);
        Assert.Contains(Catalog.All, c => c.AutomationId == "ToolDrawBtn" && c.Surface == Surface.MarkUp);
        Assert.Contains(Catalog.All, c => c.AutomationId == "ViewGridBtn" && c.Surface == Surface.Read);
        Assert.Contains(Catalog.All, c => c.AutomationId == "ToolCropBtn" && c.Surface == Surface.Organize);
        Assert.Contains(Catalog.All, c => c.AutomationId == "Cmd_ToolsCompress" && c.Surface == Surface.Shrink);
        Assert.Contains(Catalog.All, c => c.AutomationId == "AccentRedRadio" && c.Surface == Surface.SettingsOverlay);
    }

    [Fact]
    public void Find_ReturnsSpecOrNull()
    {
        Assert.NotNull(Catalog.Find("SettingsBtn"));
        Assert.Null(Catalog.Find("NoSuchControl"));
    }

    [Fact]
    public void KnownIds_AreUnique()
    {
        Assert.Equal(Catalog.KnownIds.Count, Catalog.KnownIds.Distinct().Count());
    }

    /// <summary>The E2E task surfaces are named after the app's rail tasks (EnsureSurface selects Rail{Surface}Btn).</summary>
    [Fact]
    public void TaskSurfaces_MatchTheRailTasks()
    {
        var tasks = TaskCatalog.All.Select(t => t.Id.ToString()).OrderBy(x => x).ToList();
        var surfaces = System.Enum.GetNames(typeof(Surface))
            .Where(n => n is not nameof(Surface.AlwaysVisible) and not nameof(Surface.SettingsOverlay) and not nameof(Surface.PageSidebar))
            .OrderBy(x => x).ToList();
        Assert.Equal(tasks, surfaces);
        foreach (var t in TaskCatalog.All)
            Assert.Contains(Catalog.All, c => c.AutomationId == $"Rail{t.Id}Btn" && c.AssertionKey == $"task:{t.Id}");
    }

    /// <summary>
    /// Every command row the app builds (MainWindow.TaskRail.cs BuildCommandRow: the old ribbon name
    /// for the rows that replaced ribbon buttons, else Cmd_&lt;handler stem&gt;) is catalogued under
    /// its own task, so the singles scan clicks it and the coverage check cannot miss a new row.
    /// </summary>
    [Fact]
    public void EveryTaskCommandRow_IsCataloguedUnderItsTask()
    {
        var legacy = new System.Collections.Generic.Dictionary<string, string>
        {
            ["ToolSelect_Click"] = "ToolSelectBtn", ["ToolText_Click"] = "ToolTextBtn",
            ["ToolHighlight_Click"] = "ToolHighlightBtn", ["ToolDraw_Click"] = "ToolDrawBtn",
            ["ToolLine_Click"] = "ToolLineBtn", ["ToolImage_Click"] = "ToolImageBtn",
            ["ToolCrop_Click"] = "ToolCropBtn", ["ToolSignature_Click"] = "ToolSignatureBtn",
            ["ViewSingle_Checked"] = "ViewSingleBtn", ["ViewContinuous_Checked"] = "ViewContinuousBtn",
            ["ViewTwoPage_Checked"] = "ViewTwoPageBtn", ["ViewGrid_Checked"] = "ViewGridBtn",
            ["ViewFit_Click"] = "ViewFitBtn",
        };
        foreach (var task in TaskCatalog.All)
            foreach (var cmd in TaskCatalog.Commands(task.Id))
            {
                string id = legacy.TryGetValue(cmd.Id, out var l) ? l : "Cmd_" + cmd.Id.Substring(0, cmd.Id.LastIndexOf('_'));
                var spec = Catalog.Find(id);
                Assert.True(spec is not null, $"{id} ({cmd.Id}, task {task.Id}) is not in the E2E catalog");
                Assert.Equal(task.Id.ToString(), spec!.Surface.ToString());
            }
    }
}
