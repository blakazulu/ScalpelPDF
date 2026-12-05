using System.Linq;

namespace Scalpel.E2E;

/// <summary>
/// Every control the singles scan clicks once, in order. Task Home (docs/UI-REFERENCE.md): the
/// task rail on the left, the floating document bar, the page sidebar, and one task panel that
/// shows only the chosen task's command rows. A row's AutomationId is <c>Cmd_&lt;handler stem&gt;</c>,
/// except the rows that replaced ribbon buttons, which keep the old name (ToolTextBtn, ViewGridBtn...).
/// <see cref="AppDriver.EnsureSurface"/> picks the row's task on the rail first (and opens a
/// wizard's "More" list, where Fill and sign's and Make it smaller's rows live).
/// </summary>
public static class Catalog
{
    public static IReadOnlyList<ControlSpec> All { get; } =
    [
        // Rail tasks (RadioButtons). Selecting one shows its panel; the assertion reads the
        // selection back. Read goes last so the scan continues from the default document task.
        // RailHomeBtn shows Home over the document; the document bar stays in the automation tree
        // under it, and every later control first selects its own task, so Home never hides it.
        new("RailHomeBtn",        Surface.AlwaysVisible, "task:Home"),
        new("RailMarkUpBtn",      Surface.AlwaysVisible, "task:MarkUp"),
        new("RailFillSignBtn",    Surface.AlwaysVisible, "task:FillSign"),
        new("RailOrganizeBtn",    Surface.AlwaysVisible, "task:Organize"),
        new("RailProtectBtn",     Surface.AlwaysVisible, "task:Protect"),
        new("RailShrinkBtn",      Surface.AlwaysVisible, "task:Shrink"),
        new("RailOcrBtn",         Surface.AlwaysVisible, "task:Ocr"),
        new("RailStampBtn",       Surface.AlwaysVisible, "task:Stamp"),
        new("RailCheckExportBtn", Surface.AlwaysVisible, "task:CheckExport"),
        new("RailReadBtn",        Surface.AlwaysVisible, "task:Read"),

        // Document bar (always shown while a document is open). NOTE: the Open button
        // (OpenMenuBtn) is NOT auto-clicked - it raises a modal OS file picker; it is listed in
        // SinglesSuite.ExcludedFromCoverage. The Save button (SaveAsBtn -> Save_Click -> SaveInPlace)
        // saves with no dialog and is safe. Print opens the Windows print dialog, which the runner
        // dismisses (cancelling the print).
        new("UndoBtn",       Surface.AlwaysVisible, null),
        new("RedoBtn",       Surface.AlwaysVisible, null),
        new("ZoomOutBtn",    Surface.AlwaysVisible, "zoomDecreased"),
        new("ZoomInBtn",     Surface.AlwaysVisible, "zoomIncreased"),
        new("PrintBtn",      Surface.AlwaysVisible, null),
        new("SaveAsBtn",     Surface.AlwaysVisible, null),
        // Page sidebar. The outlines tab is disabled on a document without bookmarks; the runner
        // skips a disabled control as a pass.
        new("SidebarPagesTab",    Surface.PageSidebar, null),
        new("SidebarOutlinesTab", Surface.PageSidebar, null),
        new("SidebarToggleBtn",   Surface.AlwaysVisible, null),
        // Document tab strip (top strip, MainWindow.Tabs.cs). The "+" button is always present and
        // safe to click (NewDocument() opens a blank tab). TabMoreBtn (the "all tabs" chevron) only
        // enters the UIA tree with 7+ tabs open, which the flat singles scan never reaches - it is
        // excluded in SinglesSuite.ExcludedFromCoverage and exercised directly in TabsSuite instead.
        new("TabAddBtn", Surface.AlwaysVisible, null),
        // Rail footer: the light/dark quick switch (the settings guard restores the theme).
        // SettingsBtn is placed just before the settings group below, so the overlay it opens
        // never covers the panel rows; What's New, About and Shortcuts open in-window overlays and
        // are exercised as open/close pairs in JourneysSuite and TaskHomeSuite.
        new("RailThemeBtn", Surface.AlwaysVisible, null),

        // Read and search. Layout rows end on One page, the baseline layout.
        new("Cmd_OpenSearch",         Surface.Read, null),
        new("Cmd_SidebarPagesTab",    Surface.Read, null),
        new("Cmd_SidebarOutlinesTab", Surface.Read, null),
        new("ViewContinuousBtn",      Surface.Read, null),
        new("ViewTwoPageBtn",         Surface.Read, null),
        new("ViewGridBtn",            Surface.Read, null),
        new("ViewSingleBtn",          Surface.Read, null),
        new("ViewFitBtn",             Surface.Read, null),

        // Mark up. The Tool* rows arm a canvas tool (PairwiseSuite runs every ordered pair of them).
        new("ToolSelectBtn",    Surface.MarkUp, null),
        new("ToolTextBtn",      Surface.MarkUp, null),
        new("ToolHighlightBtn", Surface.MarkUp, null),
        new("ToolDrawBtn",      Surface.MarkUp, null),
        new("ToolLineBtn",      Surface.MarkUp, null),
        new("ToolImageBtn",     Surface.MarkUp, null),
        // These open a window, a mode or a confirm that the runner dismisses (Clear asks first,
        // and dismissing the question keeps the markup).
        new("Cmd_ToolsComments",     Surface.MarkUp, null),
        new("Cmd_ToolsMeasure",      Surface.MarkUp, null),
        new("Cmd_ClearAnnotations",  Surface.MarkUp, null),

        // Fill and sign: a wizard; its command rows sit under "More" (EnsureSurface opens it).
        new("ToolSignatureBtn", Surface.FillSign, null),
        new("Cmd_ToolsOcrForm", Surface.FillSign, null),
        new("Cmd_ToolsSign",    Surface.FillSign, null),

        // Organize pages. Every one of these opens a modal (a tool form, a confirm, or an OS file
        // dialog) that ActionRunner's DismissModals closes straight after, which cancels it, or
        // works on the scan's own temp copy of the corpus document (rotate, blank page, crop).
        new("Cmd_MoveUp",             Surface.Organize, null),
        new("Cmd_MoveDown",           Surface.Organize, null),
        new("Cmd_RotatePagesToolbar", Surface.Organize, null),
        new("Cmd_InsertBlankPage",    Surface.Organize, null),
        new("Cmd_Delete",             Surface.Organize, null),
        new("Cmd_Merge",              Surface.Organize, null),
        new("Cmd_Split",              Surface.Organize, null),
        new("ToolCropBtn",            Surface.Organize, null),
        new("Cmd_ToolsStraighten",    Surface.Organize, null),
        new("Cmd_ToolsTransform",     Surface.Organize, null),

        // Protect and black out.
        new("Cmd_ToolsRedact",    Surface.Protect, null),
        new("Cmd_ToolsSanitize",  Surface.Protect, null),
        new("Cmd_ToolsProtect",   Surface.Protect, null),
        new("Cmd_RemovePassword", Surface.Protect, null),

        // Make it smaller: a wizard; the dialog version sits under "More".
        new("Cmd_ToolsCompress", Surface.Shrink, null),

        // Text from a scan (OCR). Each first calls EnsureOcrReady, which either reports the engine
        // is missing (a dialog the runner dismisses) or proceeds. Both paths are safe and neither
        // writes to the document without a further confirmation.
        new("Cmd_ToolsOcrLanguage",          Surface.Ocr, null),
        new("Cmd_ToolsOcrExtractText",       Surface.Ocr, null),
        new("Cmd_ToolsOcrPageToClipboard",   Surface.Ocr, null),
        new("Cmd_ToolsOcrRegion",            Surface.Ocr, null),
        new("Cmd_ToolsOcr",                  Surface.Ocr, null),

        // Stamp and number.
        new("Cmd_ToolsNumbering",    Surface.Stamp, null),
        new("Cmd_ToolsWatermark",    Surface.Stamp, null),
        new("Cmd_ToolsDocumentInfo", Surface.Stamp, null),

        // Check and export.
        new("Cmd_ToolsPreflight",     Surface.CheckExport, null),
        new("Cmd_ToolsCompare",       Surface.CheckExport, null),
        new("Cmd_SaveFlattened",      Surface.CheckExport, null),
        new("Cmd_ToolsExportImages",  Surface.CheckExport, null),

        // Settings overlay - SettingsBtn opens it and must be tested first so the
        // overlay is up for the controls that live inside it.
        new("SettingsBtn",        Surface.AlwaysVisible, "settingsOverlayOpen"),
        // Accent BEFORE Theme on purpose: selecting High Contrast (a theme) DISABLES the
        // accent picker (HC owns its own accent), so the accent radios must be exercised
        // while a non-HC theme is still active, or Select() hits a disabled control.
        new("AccentAmberRadio",   Surface.SettingsOverlay, null),
        new("AccentRedRadio",     Surface.SettingsOverlay, null),
        new("AccentGreenRadio",   Surface.SettingsOverlay, null),
        new("AccentCyanRadio",    Surface.SettingsOverlay, null),
        new("ThemeDarkRadio",     Surface.SettingsOverlay, null),
        new("ThemeLightRadio",    Surface.SettingsOverlay, null),
        new("ThemeHCRadio",       Surface.SettingsOverlay, null),
        new("LangEnRadio",        Surface.SettingsOverlay, null),
        new("LangEsRadio",        Surface.SettingsOverlay, null),
        new("LangZhTWRadio",      Surface.SettingsOverlay, null),
        new("LangZhCNRadio",      Surface.SettingsOverlay, null),
        new("LangBnRadio",        Surface.SettingsOverlay, null),
        new("LangTrRadio",        Surface.SettingsOverlay, null),
        new("LangHeRadio",        Surface.SettingsOverlay, null),
        new("LangArRadio",        Surface.SettingsOverlay, null),
        new("LangRuRadio",        Surface.SettingsOverlay, null),
        new("OpenLogsBtn",        Surface.SettingsOverlay, null),
        // NOTE: LogEnabledCheck and ClearLogsBtn are deliberately NOT auto-exercised.
        // LogEnabledCheck toggles the very logging the harness reads to verify results
        // (clicking it blinds the harness mid-run); ClearLogsBtn deletes session logs.
        // Exercising them would sabotage the harness's own observability. They are
        // listed in SinglesSuite.ExcludedFromCoverage so they don't read as gaps.
    ];

    public static ControlSpec? Find(string automationId) =>
        All.FirstOrDefault(c => c.AutomationId == automationId);

    public static IReadOnlyList<string> KnownIds { get; } =
        [.. All.Select(c => c.AutomationId)];

    /// <summary>The Mark up rows that arm a canvas tool (the pairwise suite's set).</summary>
    public static IReadOnlyList<ControlSpec> MarkUpTools { get; } =
        [.. All.Where(c => c.Surface == Surface.MarkUp && c.AutomationId.StartsWith("Tool", StringComparison.Ordinal))];
}
