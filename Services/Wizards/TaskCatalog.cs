namespace Scalpel.Services.Wizards
{
    /// <summary>
    /// The rail tasks (in rail order) and the legacy command inventory.
    /// <para>
    /// The <see cref="CommandEntry.Id"/> values returned by <see cref="Commands"/> are the names of the existing
    /// click/checked handlers in <c>MainWindow</c> (for example "ToolsCompress_Click"); the task panel's fallback
    /// list (and the "More" list under a wizard) maps each id back to its handler, so every command the ribbon,
    /// QAT and Tools menu offered stays reachable. Commands that live on the document bar (open, save, print,
    /// undo, redo, zoom) or the rail footer (settings, about, what's new, shortcuts) are frame commands and are
    /// deliberately not listed here. Each handler appears in exactly one task.
    /// </para>
    /// </summary>
    public static class TaskCatalog
    {
        private static TaskDefinition Task(TaskId id, RailGroup group, string icon, bool needsDocument = true) => new()
        {
            Id = id,
            Group = group,
            TitleKey = $"Str_Task_{id}_Title",
            ExplainerKey = $"Str_Task_{id}_Explainer",
            Icon = icon,
            NeedsDocument = needsDocument,
        };

        private static TaskDefinition WithSteps(TaskDefinition t, IReadOnlyList<WizardStep> steps) => new()
        {
            Id = t.Id, Group = t.Group, TitleKey = t.TitleKey, ExplainerKey = t.ExplainerKey,
            Icon = t.Icon, NeedsDocument = t.NeedsDocument, Steps = steps,
        };

        private static TaskDefinition WithTools(TaskDefinition t, PanelLayout layout, IReadOnlyList<ToolboxTool> tools,
            string? defaultToolId = null) => new()
        {
            Id = t.Id, Group = t.Group, TitleKey = t.TitleKey, ExplainerKey = t.ExplainerKey,
            Icon = t.Icon, NeedsDocument = t.NeedsDocument, Layout = layout, Tools = tools, DefaultToolId = defaultToolId,
        };

        // ---- Toolbox tasks (Stage 2, Task 1). Ids are binding; keys are Str_Tool_<Task>_<Id>_Title/_Hint. ----
        // Shortcut letters are the ones MainWindow.KeyboardShortcuts.cs binds (Ctrl+F search, H/T/D/L/I/C).

        private static readonly IReadOnlyList<ToolboxTool> ReadTools =
        [
            new ToolboxTool("search", "Str_Tool_Read_search_Title", "Str_Tool_Read_search_Hint", "Ico_Search", ShortcutText: "Ctrl+F"),
            new ToolboxTool("outline", "Str_Tool_Read_outline_Title", "Str_Tool_Read_outline_Hint", "Ico_Outline"),
            new ToolboxTool("layout", "Str_Tool_Read_layout_Title", "Str_Tool_Read_layout_Hint", "Ico_Grid"),
            new ToolboxTool("rotate", "Str_Tool_Read_rotate_Title", "Str_Tool_Read_rotate_Hint", "Ico_Rotate"),
        ];

        private static readonly IReadOnlyList<ToolboxTool> MarkUpTools =
        [
            new ToolboxTool("highlight", "Str_Tool_MarkUp_highlight_Title", "Str_Tool_MarkUp_highlight_Hint", "Ico_Highlight",
                ShortcutText: "H", ArmsCanvasTool: true),
            new ToolboxTool("text", "Str_Tool_MarkUp_text_Title", "Str_Tool_MarkUp_text_Hint", "Ico_Text",
                ShortcutText: "T", ArmsCanvasTool: true),
            new ToolboxTool("draw", "Str_Tool_MarkUp_draw_Title", "Str_Tool_MarkUp_draw_Hint", "Ico_Draw",
                ShortcutText: "D", ArmsCanvasTool: true),
            new ToolboxTool("line", "Str_Tool_MarkUp_line_Title", "Str_Tool_MarkUp_line_Hint", "Ico_Line",
                ShortcutText: "L", ArmsCanvasTool: true),
            new ToolboxTool("image", "Str_Tool_MarkUp_image_Title", "Str_Tool_MarkUp_image_Hint", "Ico_Image",
                ShortcutText: "I", ArmsCanvasTool: true),
            new ToolboxTool("comments", "Str_Tool_MarkUp_comments_Title", "Str_Tool_MarkUp_comments_Hint", "Ico_Comment"),
            new ToolboxTool("measure", "Str_Tool_MarkUp_measure_Title", "Str_Tool_MarkUp_measure_Hint", "Ico_Measure",
                ArmsCanvasTool: true),
            new ToolboxTool("clear", "Str_Tool_MarkUp_clear_Title", "Str_Tool_MarkUp_clear_Hint", "Ico_Clear", Danger: true),
        ];

        private const string OrgArrange = "Str_Org_Group_Arrange";
        private const string OrgAddTake = "Str_Org_Group_AddTake";
        private const string OrgFix = "Str_Org_Group_Fix";

        private static readonly IReadOnlyList<ToolboxTool> OrganizeTools =
        [
            new ToolboxTool("earlier", "Str_Tool_Organize_earlier_Title", "Str_Tool_Organize_earlier_Hint", "Ico_MoveUp", GroupKey: OrgArrange),
            new ToolboxTool("later", "Str_Tool_Organize_later_Title", "Str_Tool_Organize_later_Hint", "Ico_MoveDown", GroupKey: OrgArrange),
            new ToolboxTool("rotateLeft", "Str_Tool_Organize_rotateLeft_Title", "Str_Tool_Organize_rotateLeft_Hint", "Ico_Rotate", GroupKey: OrgArrange),
            new ToolboxTool("rotateRight", "Str_Tool_Organize_rotateRight_Title", "Str_Tool_Organize_rotateRight_Hint", "Ico_Rotate", GroupKey: OrgArrange),
            new ToolboxTool("delete", "Str_Tool_Organize_delete_Title", "Str_Tool_Organize_delete_Hint", "Ico_Delete", Danger: true, GroupKey: OrgArrange),
            new ToolboxTool("insertBlank", "Str_Tool_Organize_insertBlank_Title", "Str_Tool_Organize_insertBlank_Hint", "Ico_InsertPage", GroupKey: OrgAddTake),
            new ToolboxTool("merge", "Str_Tool_Organize_merge_Title", "Str_Tool_Organize_merge_Hint", "Ico_Merge", GroupKey: OrgAddTake),
            new ToolboxTool("extract", "Str_Tool_Organize_extract_Title", "Str_Tool_Organize_extract_Hint", "Ico_Extract", GroupKey: OrgAddTake),
            new ToolboxTool("crop", "Str_Tool_Organize_crop_Title", "Str_Tool_Organize_crop_Hint", "Ico_Crop",
                ShortcutText: "C", ArmsCanvasTool: true, GroupKey: OrgFix),
            new ToolboxTool("straighten", "Str_Tool_Organize_straighten_Title", "Str_Tool_Organize_straighten_Hint", "Ico_Straighten", GroupKey: OrgFix),
            new ToolboxTool("transform", "Str_Tool_Organize_transform_Title", "Str_Tool_Organize_transform_Hint", "Ico_Transform", GroupKey: OrgFix),
        ];

        /// <summary>Builds a command from its handler name: "ToolsCompress_Click" gives Str_Cmd_ToolsCompress_Title / _Hint.</summary>
        private static CommandEntry Cmd(string handler, string icon, bool danger = false)
        {
            var stem = handler[..handler.LastIndexOf('_')];
            return new CommandEntry(handler, $"Str_Cmd_{stem}_Title", $"Str_Cmd_{stem}_Hint", icon, danger);
        }

        // ---- Fill and sign (Task 10) ----
        // Values the steps read: "fieldCount" (written by SetTask on entry, ruling R2),
        // "signaturesPlaced" (counted by the signature placement path), "dateAdded" ("1"),
        // "path" ("cert" while the advanced certificate path is chosen), the certificate Form
        // fields under their label keys, and "certPfx" / "certThumb" / "certPassword" for the identity.

        /// <summary>Set while the "Advanced: sign with a digital certificate" path is chosen.</summary>
        public const string FillSignPathKey = "path";
        public const string FillSignCertPath = "cert";

        private static bool CertPath(WizardState s) =>
            s.Values.TryGetValue(FillSignPathKey, out var p) && p == FillSignCertPath;

        private static int IntValue(WizardState s, string key) =>
            s.Values.TryGetValue(key, out var v) && int.TryParse(v, out int n) ? n : 0;

        private static bool HasValue(WizardState s, string key) =>
            s.Values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v);

        /// <summary>The certificate source on the cert-options step: a PFX file (default) or the Windows store.</summary>
        public static bool CertFromStore(WizardState s) =>
            s.Values.TryGetValue("Str_Sign_Source", out var v) && v == "Str_Sign_SourceStore";

        private static IReadOnlyList<WizardStep> FillSignSteps() =>
        [
            new WizardStep
            {
                Id = "fields", Kind = StepKind.Custom, TitleKey = "Str_Sign_FieldsTitle",
                // No fields to fill: the step is stepped over (the signature step says so).
                Skip = s => s.Values.TryGetValue("fieldCount", out var n) && n == "0",
            },
            new WizardStep
            {
                Id = "signature", Kind = StepKind.Tool, TitleKey = "Str_Sign_SignatureTitle",
                HintKey = "Str_Sign_SignatureHint",
                // Ruling R16: optional (a form may need no signature); the primary says "Skip"
                // until one is placed. Review shows how many were placed.
                PrimaryKeyFor = s => IntValue(s, "signaturesPlaced") > 0 ? null : "Str_Wiz_Skip",
            },
            new WizardStep
            {
                Id = "date", Kind = StepKind.Tool, TitleKey = "Str_Sign_DateTitle", HintKey = "Str_Sign_DateHint",
            },
            new WizardStep
            {
                Id = "review", Kind = StepKind.Review, TitleKey = "Str_Sign_ReviewTitle",
                // Save writes into the user's file: the hint names it ({0} = the file name, filled
                // in by the renderer).
                HintKey = "Str_Sign_SaveWritesInto", PrimaryKey = "Str_Wiz_Save",
            },
            new WizardStep
            {
                Id = "done", Kind = StepKind.Done, TitleKey = "Str_Sign_SavedTitle",
                Skip = CertPath,
            },
            new WizardStep
            {
                Id = "cert-options", Kind = StepKind.Form, TitleKey = "Str_Sign_CertOptionsTitle",
                HintKey = "Str_Sign_Note",
                Skip = s => !CertPath(s),
                // The certificate source (a file, or the Windows store when it is available) is step
                // content (MainWindow.Wizard.FillSign.cs), stored under "Str_Sign_Source" like a field.
                Fields =
                [
                    new ToolField("Str_Sign_Timestamp", ToolFieldKind.Check),
                    new ToolField("Str_Sign_Visible", ToolFieldKind.Combo, value: "Str_Sign_VisOff",
                        options: ["Str_Sign_VisOff", "Str_Sign_VisBR", "Str_Sign_VisBL", "Str_Sign_VisTR", "Str_Sign_VisTL"]),
                    new ToolField("Str_Sign_Reason", ToolFieldKind.Text),
                    new ToolField("Str_Sign_Ltv", ToolFieldKind.Check),
                ],
            },
            new WizardStep
            {
                Id = "cert-identity", Kind = StepKind.Form, TitleKey = "Str_Sign_CertIdentityTitle",
                PrimaryKey = "Str_Sign_Apply",
                Skip = s => !CertPath(s),
                // The fields depend on the source (a store certificate, or a PFX file + password), so
                // they are step content (MainWindow.Wizard.FillSign.cs), not static Fields.
                CanContinue = s => CertFromStore(s) ? HasValue(s, "certThumb") : HasValue(s, "certPfx"),
            },
            new WizardStep
            {
                Id = "cert-run", Kind = StepKind.Run, TitleKey = "Str_Sign_Working",
                Skip = s => !CertPath(s),
            },
            new WizardStep
            {
                Id = "cert-done", Kind = StepKind.Done, TitleKey = "Str_Sign_CertDoneTitle",
                HintKey = "Str_Wiz_SavesNewFile",
                Skip = s => !CertPath(s),
            },
        ];

        // ---- Make it smaller (Task 11) ----
        // Values: "level" (the chosen ShrinkLevel name), plus the background estimate written by
        // MainWindow.Wizard.Shrink.cs and the before/after sizes of the run.

        /// <summary>The level picked on the "level" step, or null when none (or an unknown one) is picked.</summary>
        public static ShrinkLevel? ChosenShrinkLevel(WizardState s) =>
            // Names only: a number would parse too.
            s.Values.TryGetValue("level", out var v) && Enum.TryParse<ShrinkLevel>(v, out var level) && v == level.ToString()
                ? level : null;

        private static IReadOnlyList<WizardStep> ShrinkSteps() =>
        [
            new WizardStep
            {
                Id = "level", Kind = StepKind.Choose, TitleKey = "Str_Shrink_LevelTitle",
                // The cards are step content (MainWindow.Wizard.Shrink.cs) so each can carry its estimate.
                Choices =
                [
                    new WizardChoice(nameof(ShrinkLevel.Small), "Str_Shrink_Small", "Str_Shrink_SmallHint", ""),
                    new WizardChoice(nameof(ShrinkLevel.Balanced), "Str_Shrink_Balanced", "Str_Shrink_BalancedHint", ""),
                    new WizardChoice(nameof(ShrinkLevel.LightTouch), "Str_Shrink_LightTouch", "Str_Shrink_LightTouchHint", ""),
                ],
                CanContinue = s => ChosenShrinkLevel(s) is not null,
            },
            new WizardStep
            {
                Id = "review", Kind = StepKind.Review, TitleKey = "Str_Shrink_ReviewTitle",
                // Spec 11.2: compression changes the working copy (no undo).
                HintKey = "Str_Wiz_ChangesThisDoc", PrimaryKey = "Str_Shrink_Run",
            },
            new WizardStep { Id = "run", Kind = StepKind.Run, TitleKey = "Str_Shrink_Run" },
            new WizardStep { Id = "done", Kind = StepKind.Done, TitleKey = "Str_Shrink_DoneTitle" },
        ];

        public static IReadOnlyList<TaskDefinition> All { get; } =
        [
            Task(TaskId.Home, RailGroup.None, "Ico_Home", needsDocument: false),
            WithTools(Task(TaskId.Read, RailGroup.WorkOnDocument, "Ico_Read"), PanelLayout.IconStrip, ReadTools, "search"),
            WithTools(Task(TaskId.MarkUp, RailGroup.WorkOnDocument, "Ico_MarkUp"), PanelLayout.IconStrip, MarkUpTools),
            WithSteps(Task(TaskId.FillSign, RailGroup.WorkOnDocument, "Ico_Signature"), FillSignSteps()),
            WithTools(Task(TaskId.Organize, RailGroup.WorkOnDocument, "Ico_Organize"), PanelLayout.ActionList, OrganizeTools),
            Task(TaskId.Protect, RailGroup.BeforeSend, "Ico_Lock"),
            WithSteps(Task(TaskId.Shrink, RailGroup.BeforeSend, "Ico_Compress"), ShrinkSteps()),
            Task(TaskId.Ocr, RailGroup.BeforeSend, "Ico_Ocr"),
            Task(TaskId.Stamp, RailGroup.BeforeSend, "Ico_Stamp"),
            Task(TaskId.CheckExport, RailGroup.BeforeSend, "Ico_CheckExport"),
        ];

        private static readonly Dictionary<TaskId, IReadOnlyList<CommandEntry>> CommandMap = new()
        {
            [TaskId.Home] = [],

            // Read and search: find, outline/pages sidebar, page layout, fit.
            [TaskId.Read] =
            [
                Cmd("OpenSearch_Click", "Ico_Search"),
                Cmd("SidebarPagesTab_Click", "Ico_Pages"),
                Cmd("SidebarOutlinesTab_Click", "Ico_Outline"),
                Cmd("ViewSingle_Checked", "Ico_Single"),
                Cmd("ViewContinuous_Checked", "Ico_Continuous"),
                Cmd("ViewTwoPage_Checked", "Ico_TwoPage"),
                Cmd("ViewGrid_Checked", "Ico_Grid"),
                Cmd("ViewFit_Click", "Ico_Fit"),
            ],

            // Mark up: canvas annotation tools, comments, measure, clear.
            [TaskId.MarkUp] =
            [
                Cmd("ToolSelect_Click", "Ico_Select"),
                Cmd("ToolHighlight_Click", "Ico_Highlight"),
                Cmd("ToolText_Click", "Ico_Text"),
                Cmd("ToolDraw_Click", "Ico_Draw"),
                Cmd("ToolLine_Click", "Ico_Line"),
                Cmd("ToolImage_Click", "Ico_Image"),
                Cmd("ToolsComments_Click", "Ico_Comment"),
                Cmd("ToolsMeasure_Click", "Ico_Measure"),
                Cmd("ClearAnnotations_Click", "Ico_Clear", danger: true),
            ],

            // Fill and sign: signature tool, fill by OCR, certificate signing. Kept after the wizard lands (ruling R1).
            [TaskId.FillSign] =
            [
                Cmd("ToolSignature_Click", "Ico_Signature"),
                Cmd("ToolsOcrForm_Click", "Ico_FillForm"),
                Cmd("ToolsSign_Click", "Ico_Certificate"),
            ],

            // Organize pages: arrange, insert, delete, merge, extract, crop, straighten, transform.
            [TaskId.Organize] =
            [
                Cmd("MoveUp_Click", "Ico_MoveUp"),
                Cmd("MoveDown_Click", "Ico_MoveDown"),
                Cmd("RotatePagesToolbar_Click", "Ico_Rotate"),
                Cmd("InsertBlankPage_Click", "Ico_InsertPage"),
                Cmd("Delete_Click", "Ico_Delete", danger: true),
                Cmd("Merge_Click", "Ico_Merge"),
                Cmd("Split_Click", "Ico_Extract"),
                Cmd("ToolCrop_Click", "Ico_Crop"),
                Cmd("ToolsStraighten_Click", "Ico_Straighten"),
                Cmd("ToolsTransform_Click", "Ico_Transform"),
            ],

            // Protect and black out: redact, strip hidden info, password on/off.
            [TaskId.Protect] =
            [
                Cmd("ToolsRedact_Click", "Ico_Redact"),
                Cmd("ToolsSanitize_Click", "Ico_Sanitize"),
                Cmd("ToolsProtect_Click", "Ico_Lock"),
                Cmd("RemovePassword_Click", "Ico_Unlock"),
            ],

            // Make it smaller. Kept after the wizard lands (ruling R1).
            [TaskId.Shrink] =
            [
                Cmd("ToolsCompress_Click", "Ico_Compress"),
            ],

            // Text from a scan (OCR).
            [TaskId.Ocr] =
            [
                Cmd("ToolsOcr_Click", "Ico_Ocr"),
                Cmd("ToolsOcrPageToClipboard_Click", "Ico_Clipboard"),
                Cmd("ToolsOcrRegion_Click", "Ico_OcrRegion"),
                Cmd("ToolsOcrExtractText_Click", "Ico_ExtractText"),
                Cmd("ToolsOcrLanguage_Click", "Ico_Language"),
            ],

            // Stamp and number.
            [TaskId.Stamp] =
            [
                Cmd("ToolsNumbering_Click", "Ico_Numbering"),
                Cmd("ToolsWatermark_Click", "Ico_Watermark"),
                Cmd("ToolsDocumentInfo_Click", "Ico_Info"),
            ],

            // Check and export. Print is a document-bar frame command, not listed here.
            [TaskId.CheckExport] =
            [
                Cmd("ToolsPreflight_Click", "Ico_Preflight"),
                Cmd("ToolsCompare_Click", "Ico_Compare"),
                Cmd("SaveFlattened_Click", "Ico_Flatten"),
                Cmd("ToolsExportImages_Click", "Ico_ExportImages"),
            ],
        };

        public static TaskDefinition Get(TaskId id) => All.First(t => t.Id == id);

        /// <summary>The tool with this id on the given task, or null when that task has no such tool.</summary>
        public static ToolboxTool? ToolFor(TaskId task, string toolId) =>
            Get(task).Tools.FirstOrDefault(t => t.Id == toolId);

        public static IReadOnlyList<CommandEntry> Commands(TaskId id) =>
            CommandMap.TryGetValue(id, out var list) ? list : [];

        /// <summary>Maps the old ribbon mode names (AppMode) to the task that replaces them; unknown names map to Read.</summary>
        public static TaskId ForLegacyMode(string mode) => mode switch
        {
            "View" => TaskId.Read,
            "Edit" => TaskId.MarkUp,
            "Pages" => TaskId.Organize,
            "Sign" => TaskId.FillSign,
            _ => TaskId.Read,
        };
    }
}
