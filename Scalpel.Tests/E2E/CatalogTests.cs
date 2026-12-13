using System.Collections.Generic;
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

    /// <summary>The old ribbon AutomationIds a command row keeps (MainWindow.TaskRail.cs LegacyAutomationIds).</summary>
    private static readonly Dictionary<string, string> Legacy = new()
    {
        ["ToolSelect_Click"] = "ToolSelectBtn", ["ToolText_Click"] = "ToolTextBtn",
        ["ToolHighlight_Click"] = "ToolHighlightBtn", ["ToolDraw_Click"] = "ToolDrawBtn",
        ["ToolLine_Click"] = "ToolLineBtn", ["ToolImage_Click"] = "ToolImageBtn",
        ["ToolCrop_Click"] = "ToolCropBtn", ["ToolSignature_Click"] = "ToolSignatureBtn",
        ["ViewSingle_Checked"] = "ViewSingleBtn", ["ViewContinuous_Checked"] = "ViewContinuousBtn",
        ["ViewTwoPage_Checked"] = "ViewTwoPageBtn", ["ViewGrid_Checked"] = "ViewGridBtn",
        ["ViewFit_Click"] = "ViewFitBtn",
    };

    /// <summary>
    /// The toolbox tools that took over a row's old ribbon AutomationId (MainWindow.Toolbox.cs
    /// ToolLegacyHandlers): the strip button / action row carries the legacy id, and the matching
    /// "More" row falls back to Cmd_&lt;handler stem&gt;.
    /// </summary>
    private static readonly Dictionary<(TaskId Task, string Tool), string> MovedToToolbox = new()
    {
        [(TaskId.MarkUp, "highlight")] = "ToolHighlight_Click",
        [(TaskId.MarkUp, "text")] = "ToolText_Click",
        [(TaskId.MarkUp, "draw")] = "ToolDraw_Click",
        [(TaskId.MarkUp, "line")] = "ToolLine_Click",
        [(TaskId.MarkUp, "image")] = "ToolImage_Click",
        [(TaskId.Organize, "crop")] = "ToolCrop_Click",
    };

    private static string Stem(string handler) => "Cmd_" + handler.Substring(0, handler.LastIndexOf('_'));

    /// <summary>
    /// Every command row the app builds (MainWindow.TaskRail.cs BuildCommandRow: the old ribbon name
    /// for the rows that replaced ribbon buttons, else Cmd_&lt;handler stem&gt;; a toolbox's More row
    /// whose old name moved onto a tool is Cmd_&lt;handler stem&gt; too) is catalogued under its own
    /// task, so the singles scan clicks it and the coverage check cannot miss a new row.
    /// </summary>
    [Fact]
    public void EveryTaskCommandRow_IsCataloguedUnderItsTask()
    {
        foreach (var task in TaskCatalog.All)
        {
            var moved = MovedToToolbox.Where(kv => kv.Key.Task == task.Id).Select(kv => kv.Value).ToHashSet();
            foreach (var cmd in TaskCatalog.Commands(task.Id))
            {
                string id = !moved.Contains(cmd.Id) && Legacy.TryGetValue(cmd.Id, out var l) ? l : Stem(cmd.Id);
                var spec = Catalog.Find(id);
                Assert.True(spec is not null, $"{id} ({cmd.Id}, task {task.Id}) is not in the E2E catalog");
                Assert.Equal(task.Id.ToString(), spec!.Surface.ToString());
            }
        }
    }

    /// <summary>
    /// Every toolbox tool (Read, Mark up, Organize pages since Stage 2) is catalogued under its task
    /// by the AutomationId the app gives it: Tool_&lt;TaskId&gt;_&lt;toolId&gt;, or the legacy ribbon
    /// name for the tools that took one over (ToolTextBtn, ToolCropBtn...).
    /// </summary>
    [Fact]
    public void EveryToolboxTool_IsCataloguedUnderItsTask()
    {
        foreach (var task in TaskCatalog.All.Where(t => t.IsToolbox))
            foreach (var tool in task.Tools)
            {
                string id = MovedToToolbox.TryGetValue((task.Id, tool.Id), out var handler) ? Legacy[handler] : $"Tool_{task.Id}_{tool.Id}";
                var spec = Catalog.Find(id);
                Assert.True(spec is not null, $"{id} (tool {tool.Id}, task {task.Id}) is not in the E2E catalog");
                Assert.Equal(task.Id.ToString(), spec!.Surface.ToString());
                Assert.Null(spec.Tool);
            }
    }

    /// <summary>A control inside a tool's content names a catalogued strip button of its own task.</summary>
    [Fact]
    public void ToolPrerequisites_NameAStripButtonOfTheSameTask()
    {
        var withTool = Catalog.All.Where(c => c.Tool is not null).ToList();
        Assert.NotEmpty(withTool);
        foreach (var spec in withTool)
        {
            var tool = Catalog.Find(spec.Tool!);
            Assert.True(tool is not null, $"{spec.AutomationId} needs {spec.Tool}, which is not catalogued");
            Assert.Equal(spec.Surface, tool!.Surface);
            Assert.StartsWith($"Tool_{spec.Surface}_", spec.Tool);
            // The strip button comes first, so the singles scan shows the tool before its content.
            Assert.True(Catalog.All.ToList().IndexOf(tool) < Catalog.All.ToList().IndexOf(spec),
                $"{spec.Tool} must be catalogued before {spec.AutomationId}");
        }
    }

    /// <summary>The scan leaves Read on Find text, the tool a document opens with (the coverage check reads that panel).</summary>
    [Fact]
    public void ReadStrip_EndsOnFindText()
    {
        var readTools = Catalog.All.Where(c => c.AutomationId.StartsWith("Tool_Read_", System.StringComparison.Ordinal)).ToList();
        Assert.Equal("Tool_Read_search", readTools.Last().AutomationId);
        Assert.Equal("search", TaskCatalog.Get(TaskId.Read).DefaultToolId);
    }

    /// <summary>The pairwise suite's set stays the six tools with old ribbon names.</summary>
    [Fact]
    public void MarkUpTools_AreTheLegacyCanvasTools()
    {
        Assert.Equal(
            new[] { "ToolSelectBtn", "ToolTextBtn", "ToolHighlightBtn", "ToolDrawBtn", "ToolLineBtn", "ToolImageBtn" },
            Catalog.MarkUpTools.Select(c => c.AutomationId).ToArray());
    }
}
