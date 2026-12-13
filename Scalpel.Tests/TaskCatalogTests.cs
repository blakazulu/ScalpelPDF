using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

public class TaskCatalogTests
{
    // Every click/checked handler that a ribbon, QAT or Tools-menu command used before the Task Home redesign
    // and that is not a frame command (document bar / rail footer). Each must live in exactly one task.
    private static readonly string[] LegacyHandlers =
    [
        "ToolsComments_Click", "ToolsCompare_Click", "ToolsCompress_Click", "ToolsDocumentInfo_Click",
        "ToolsExportImages_Click", "ToolsMeasure_Click", "ToolsNumbering_Click", "ToolsOcrExtractText_Click",
        "ToolsOcrForm_Click", "ToolsOcrLanguage_Click", "ToolsOcrPageToClipboard_Click", "ToolsOcrRegion_Click",
        "ToolsOcr_Click", "ToolsPreflight_Click", "ToolsProtect_Click", "ToolsRedact_Click", "ToolsSanitize_Click",
        "ToolsSign_Click", "ToolsStraighten_Click", "ToolsTransform_Click", "ToolsWatermark_Click",
        "RemovePassword_Click", "SaveFlattened_Click", "Split_Click", "Merge_Click", "InsertBlankPage_Click",
        "Delete_Click", "MoveUp_Click", "MoveDown_Click", "RotatePagesToolbar_Click", "ToolCrop_Click",
        "ToolSignature_Click", "ToolImage_Click", "ToolLine_Click", "ToolText_Click", "ToolHighlight_Click",
        "ToolDraw_Click", "ClearAnnotations_Click", "ViewFit_Click", "OpenSearch_Click",
        // Beyond the 40 in the spec inventory: the remaining ribbon / sidebar commands.
        "ToolSelect_Click", "ViewSingle_Checked", "ViewContinuous_Checked", "ViewTwoPage_Checked",
        "ViewGrid_Checked", "SidebarPagesTab_Click", "SidebarOutlinesTab_Click",
    ];

    [Fact]
    public void EveryTaskExceptHomeNeedsDocument()
    {
        foreach (var t in TaskCatalog.All)
            Assert.Equal(t.Id != TaskId.Home, t.NeedsDocument);
    }

    [Fact]
    public void RailGroupsAndOrderMatchSpec()
    {
        TaskId[] order =
        [
            TaskId.Home, TaskId.Read, TaskId.MarkUp, TaskId.FillSign, TaskId.Organize,
            TaskId.Protect, TaskId.Shrink, TaskId.Ocr, TaskId.Stamp, TaskId.CheckExport,
        ];
        Assert.Equal(order, TaskCatalog.All.Select(t => t.Id).ToArray());

        Assert.Equal(RailGroup.None, TaskCatalog.Get(TaskId.Home).Group);
        foreach (var id in new[] { TaskId.Read, TaskId.MarkUp, TaskId.FillSign, TaskId.Organize })
            Assert.Equal(RailGroup.WorkOnDocument, TaskCatalog.Get(id).Group);
        foreach (var id in new[] { TaskId.Protect, TaskId.Shrink, TaskId.Ocr, TaskId.Stamp, TaskId.CheckExport })
            Assert.Equal(RailGroup.BeforeSend, TaskCatalog.Get(id).Group);
    }

    [Fact]
    public void EveryLegacyCommandHasAHome()
    {
        foreach (var handler in LegacyHandlers)
        {
            var owners = TaskCatalog.All
                .Where(t => TaskCatalog.Commands(t.Id).Any(c => c.Id == handler))
                .Select(t => t.Id)
                .ToList();
            Assert.True(owners.Count == 1, $"{handler} is in {owners.Count} tasks ({string.Join(",", owners)})");
        }
    }

    [Fact]
    public void NoCommandIsListedTwiceAnywhere()
    {
        var ids = TaskCatalog.All.SelectMany(t => TaskCatalog.Commands(t.Id)).Select(c => c.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void HomeHasNoCommands()
    {
        Assert.Empty(TaskCatalog.Commands(TaskId.Home));
    }

    [Fact]
    public void ForLegacyMode_MapsRibbonModes()
    {
        Assert.Equal(TaskId.Read, TaskCatalog.ForLegacyMode("View"));
        Assert.Equal(TaskId.MarkUp, TaskCatalog.ForLegacyMode("Edit"));
        Assert.Equal(TaskId.Organize, TaskCatalog.ForLegacyMode("Pages"));
        Assert.Equal(TaskId.FillSign, TaskCatalog.ForLegacyMode("Sign"));
    }

    [Fact]
    public void StringKeysFollowTheNamingConvention()
    {
        foreach (var t in TaskCatalog.All)
        {
            Assert.Equal($"Str_Task_{t.Id}_Title", t.TitleKey);
            Assert.Equal($"Str_Task_{t.Id}_Explainer", t.ExplainerKey);
            Assert.False(string.IsNullOrEmpty(t.Icon));
            foreach (var c in TaskCatalog.Commands(t.Id))
            {
                var stem = c.Id[..c.Id.LastIndexOf('_')];
                Assert.Equal($"Str_Cmd_{stem}_Title", c.TitleKey);
                Assert.Equal($"Str_Cmd_{stem}_Hint", c.HintKey);
                Assert.False(string.IsNullOrEmpty(c.Icon));
            }
        }
    }

    // ---- Fill and sign wizard (Task 10) ----

    private static WizardState FillSign(string fieldCount)
    {
        var state = new WizardState(TaskCatalog.Get(TaskId.FillSign));
        state.Values["fieldCount"] = fieldCount;
        state.SkipHiddenSteps();   // what SetTask does after writing the count (ruling R2)
        return state;
    }

    [Fact]
    public void FillSign_HasItsStepsAndKeepsItsCommands()
    {
        var steps = TaskCatalog.Get(TaskId.FillSign).Steps;
        Assert.Equal(
            ["fields", "signature", "date", "review", "done", "cert-options", "cert-identity", "cert-run", "cert-done"],
            steps.Select(s => s.Id).ToArray());
        Assert.Equal(StepKind.Custom, steps[0].Kind);
        Assert.Equal(StepKind.Tool, steps[1].Kind);
        Assert.Equal(StepKind.Tool, steps[2].Kind);
        Assert.Equal(StepKind.Review, steps[3].Kind);
        Assert.Equal(StepKind.Done, steps[4].Kind);
        Assert.Equal(StepKind.Form, steps[5].Kind);
        Assert.Equal(StepKind.Form, steps[6].Kind);
        Assert.Equal(StepKind.Run, steps[7].Kind);
        Assert.Equal(StepKind.Done, steps[8].Kind);
        Assert.Equal("Str_Wiz_Save", steps[3].PrimaryKey);
        // Save writes into the user's file, so the hint says so (not "untouched until you save").
        Assert.Equal("Str_Sign_SaveWritesInto", steps[3].HintKey);
        Assert.Null(steps[1].CanContinue);   // ruling R16: the signature is optional
        // The certificate source is step content: the Windows store option only appears where the
        // store is available, so it cannot be a fixed field.
        Assert.DoesNotContain(steps[5].Fields, f => f.Label == "Str_Sign_Source");
        Assert.Contains(steps[5].Fields, f => f.Label == "Str_Sign_Visible");
        // Ruling R1: the legacy commands stay as "More" under the wizard.
        Assert.Equal(3, TaskCatalog.Commands(TaskId.FillSign).Count);
    }

    [Fact]
    public void FillSign_SkipsFieldsWhenNone()
    {
        var state = FillSign("0");
        Assert.Equal("signature", state.Current!.Id);
        Assert.Equal(3, state.VisibleStepCount);   // signature, date, review
        Assert.Equal(1, state.VisibleStepNumber);
        Assert.False(state.CanGoBack);

        var withFields = FillSign("4");
        Assert.Equal("fields", withFields.Current!.Id);
        Assert.Equal(4, withFields.VisibleStepCount);
    }

    [Fact]
    public void FillSign_SignatureStepIsOptionalAndSaysSkipUntilSigned()
    {
        // Ruling R16: a form that needs no signature can go on without one.
        var state = FillSign("2");
        Assert.True(state.Next());
        Assert.Equal("signature", state.Current!.Id);
        Assert.True(state.CanContinue);
        Assert.Equal("Str_Wiz_Skip", WizardView.PrimaryKey(state));

        state.Values["signaturesPlaced"] = "1";
        Assert.True(state.CanContinue);
        Assert.Equal("Str_Wiz_Next", WizardView.PrimaryKey(state));
        state.Values["signaturesPlaced"] = "0";
        Assert.Equal("Str_Wiz_Skip", WizardView.PrimaryKey(state));

        Assert.True(state.Next());   // skipped with no signature
        Assert.Equal("date", state.Current!.Id);
        Assert.True(state.CanContinue);   // the date is optional
        Assert.Equal("Str_Wiz_Next", WizardView.PrimaryKey(state));
    }

    [Fact]
    public void FillSign_NormalPathEndsOnDone()
    {
        var state = FillSign("0");
        state.Values["signaturesPlaced"] = "1";
        Assert.True(state.Next());   // date
        Assert.True(state.Next());   // review
        Assert.Equal("review", state.Current!.Id);
        Assert.True(state.Next());
        Assert.Equal("done", state.Current!.Id);
        Assert.Equal(StepKind.Done, state.Current.Kind);
    }

    [Fact]
    public void FillSign_CertificatePathEndsOnDone()
    {
        var state = FillSign("0");
        state.Values["signaturesPlaced"] = "1";
        state.Next();   // date
        state.Next();   // review
        Assert.Equal(3, state.VisibleStepCount);   // the certificate steps are hidden until chosen

        state.Values["path"] = "cert";             // the "Advanced: sign with a digital certificate" link
        Assert.True(state.Next());
        Assert.Equal("cert-options", state.Current!.Id);
        Assert.Equal(5, state.VisibleStepCount);   // + options, identity
        Assert.True(state.CanContinue);

        Assert.True(state.Next());
        Assert.Equal("cert-identity", state.Current!.Id);
        Assert.False(state.CanContinue);           // no certificate chosen yet
        state.Values["certPfx"] = @"C:\certs\me.pfx";
        Assert.True(state.CanContinue);

        Assert.True(state.Next());
        Assert.Equal("cert-run", state.Current!.Id);
        Assert.Equal(StepKind.Run, state.Current.Kind);
        state.BeginRun();
        state.RunSucceeded();
        Assert.Equal("cert-done", state.Current!.Id);
        Assert.Equal(StepKind.Done, state.Current.Kind);
    }

    [Fact]
    public void FillSign_CertificateFromTheStoreNeedsACertificate()
    {
        var state = FillSign("0");
        state.Values["signaturesPlaced"] = "1";
        state.Next(); state.Next();
        state.Values["path"] = "cert";
        state.Next();
        state.Values["Str_Sign_Source"] = "Str_Sign_SourceStore";
        state.Next();
        Assert.Equal("cert-identity", state.Current!.Id);
        state.Values["certPfx"] = @"C:\certs\me.pfx";   // a file does not count for the store
        Assert.False(state.CanContinue);
        state.Values["certThumb"] = "ABCDEF";
        Assert.True(state.CanContinue);
    }

    [Fact]
    public void FillSign_FailedCertificateRunGoesBackToTheIdentityStep()
    {
        var state = FillSign("0");
        state.Values["signaturesPlaced"] = "1";
        state.Next(); state.Next();
        state.Values["path"] = "cert";
        state.Next(); state.Next();
        state.Values["certPfx"] = "me.pfx";
        state.Next();
        state.BeginRun();
        state.RunFailed("bad password");
        // Ruling R17: back where the certificate and password were given, not on Review (whose
        // Save would drop the certificate path).
        Assert.Equal("cert-identity", state.Current!.Id);
        Assert.Equal("bad password", state.Error);
        Assert.Equal("me.pfx", state.Values["certPfx"]);   // values are kept
        Assert.Equal("cert", state.Values["path"]);
        Assert.True(state.CanContinue);                    // retry straight away
    }

    // ---- Make it smaller wizard (Task 11) ----

    private static WizardState Shrink() => new(TaskCatalog.Get(TaskId.Shrink));

    [Fact]
    public void Shrink_NeedsALevelToContinue()
    {
        var state = Shrink();
        Assert.Equal("level", state.Current!.Id);
        Assert.Equal(StepKind.Choose, state.Current.Kind);
        Assert.Equal(["Small", "Balanced", "LightTouch"], state.Current.Choices.Select(c => c.Id).ToArray());
        Assert.False(state.CanContinue);
        Assert.False(state.Next());

        state.Values["level"] = "nonsense";
        Assert.False(state.CanContinue);
        foreach (var level in new[] { "Small", "Balanced", "LightTouch" })
        {
            state.Values["level"] = level;
            Assert.True(state.CanContinue);
        }
    }

    [Fact]
    public void Shrink_FlowIsLevelReviewRunDone()
    {
        var steps = TaskCatalog.Get(TaskId.Shrink).Steps;
        Assert.Equal(["level", "review", "run", "done"], steps.Select(s => s.Id).ToArray());
        Assert.Equal([StepKind.Choose, StepKind.Review, StepKind.Run, StepKind.Done], steps.Select(s => s.Kind).ToArray());
        Assert.Equal("Str_Wiz_ChangesThisDoc", steps[1].HintKey);   // compression changes this document
        Assert.Equal("Str_Shrink_Run", steps[1].PrimaryKey);
        // Ruling R1: the old command stays under "More".
        Assert.Equal(["ToolsCompress_Click"], TaskCatalog.Commands(TaskId.Shrink).Select(c => c.Id).ToArray());

        var state = Shrink();
        Assert.Equal(2, state.VisibleStepCount);   // level, review
        state.Values["level"] = "Small";
        Assert.True(state.Next());
        Assert.Equal("review", state.Current!.Id);
        Assert.True(state.Next());
        Assert.Equal("run", state.Current!.Id);
        state.BeginRun();
        state.RunSucceeded();
        Assert.Equal("done", state.Current!.Id);
        Assert.Equal("Small", state.Values["level"]);
    }

    [Fact]
    public void Shrink_RunFailedReturnsToReview()
    {
        var state = Shrink();
        state.Values["level"] = "Balanced";
        state.Next();
        state.Next();
        state.BeginRun();
        state.RunFailed("disk full");
        Assert.Equal("review", state.Current!.Id);
        Assert.Equal("disk full", state.Error);
        Assert.Equal("Balanced", state.Values["level"]);   // the choice is kept
        Assert.True(state.CanGoBack);
    }

    [Fact]
    public void DestructiveCommandsAreFlaggedDanger()
    {
        var all = TaskCatalog.All.SelectMany(t => TaskCatalog.Commands(t.Id)).ToDictionary(c => c.Id);
        Assert.True(all["Delete_Click"].Danger);
        Assert.True(all["ClearAnnotations_Click"].Danger);
        Assert.False(all["Merge_Click"].Danger);
    }

    // ---- Toolbox tasks (Stage 2, Task 1) ----

    private static string[] ToolIds(TaskId id) => TaskCatalog.Get(id).Tools.Select(t => t.Id).ToArray();

    [Fact]
    public void ToolboxTasks_HaveExpectedToolIdsInOrder()
    {
        Assert.Equal(["search", "outline", "layout", "rotate"], ToolIds(TaskId.Read));
        Assert.Equal(
            ["highlight", "text", "draw", "line", "image", "comments", "measure", "clear"],
            ToolIds(TaskId.MarkUp));
        Assert.Equal(
            ["earlier", "later", "rotateLeft", "rotateRight", "delete", "insertBlank", "merge", "extract",
             "crop", "straighten", "transform"],
            ToolIds(TaskId.Organize));
    }

    [Fact]
    public void ToolboxTasks_HaveNoSteps()
    {
        foreach (var id in new[] { TaskId.Read, TaskId.MarkUp, TaskId.Organize })
            Assert.Empty(TaskCatalog.Get(id).Steps);
    }

    [Fact]
    public void ToolIds_AreUniquePerTask()
    {
        foreach (var t in TaskCatalog.All)
            Assert.Equal(t.Tools.Count, t.Tools.Select(x => x.Id).Distinct().Count());
    }

    [Fact]
    public void ToolboxTools_FollowTheKeyConvention()
    {
        foreach (var t in TaskCatalog.All)
            foreach (var tool in t.Tools)
            {
                Assert.Equal($"Str_Tool_{t.Id}_{tool.Id}_Title", tool.TitleKey);
                Assert.Equal($"Str_Tool_{t.Id}_{tool.Id}_Hint", tool.HintKey);
                Assert.StartsWith("Ico_", tool.Icon);
            }
    }

    [Fact]
    public void ToolShortcuts_AreTheRealOnes()
    {
        // Checked against MainWindow.KeyboardShortcuts.cs: H, T, D, L, I, C and Ctrl+F; no shortcut for the rest.
        var shortcuts = TaskCatalog.All.SelectMany(t => t.Tools)
            .Where(t => t.ShortcutText is not null)
            .ToDictionary(t => t.Id, t => t.ShortcutText);
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["search"] = "Ctrl+F", ["highlight"] = "H", ["text"] = "T", ["draw"] = "D",
                ["line"] = "L", ["image"] = "I", ["crop"] = "C",
            },
            shortcuts);
    }

    [Fact]
    public void ToolboxTools_ArmCanvasOnlyForAnnotationAndCrop()
    {
        var arming = TaskCatalog.All.SelectMany(t => t.Tools).Where(t => t.ArmsCanvasTool).Select(t => t.Id).ToArray();
        Assert.Equal(["highlight", "text", "draw", "line", "image", "measure", "crop"], arming);
        Assert.True(TaskCatalog.ToolFor(TaskId.MarkUp, "clear")!.Danger);
        Assert.True(TaskCatalog.ToolFor(TaskId.Organize, "delete")!.Danger);
    }

    [Fact]
    public void EveryToolKey_ExistsInEnUs()
    {
        var english = TaskStringTests.ReadEnglishKeys();
        var needed = new List<string>();
        foreach (var t in TaskCatalog.All)
            foreach (var tool in t.Tools)
            {
                needed.Add(tool.TitleKey);
                needed.Add(tool.HintKey);
                if (tool.GroupKey is not null) needed.Add(tool.GroupKey);
            }

        Assert.NotEmpty(needed);
        var missing = needed.Distinct().Where(k => !english.Contains(k)).OrderBy(k => k).ToArray();
        Assert.True(missing.Length == 0, "en-US.xaml is missing: " + string.Join(", ", missing));
    }
}
