# Task Home redesign - Stage 2 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace the fallback command lists of **Read and search**, **Mark up** and **Organize pages** with real task panels: an icon-strip toolbox for Read and Mark up, and a selection-driven action panel for Organize, so no Stage 2 feature opens a popup any more.

**Architecture:** The WPF-free wizard model (`Services/Wizards/`) gains a second panel shape next to steps: a **toolbox** (`TaskDefinition.Tools`, a per-session selected tool on `WizardState`). One new renderer partial (`MainWindow.Toolbox.cs`) draws any toolbox in either layout (icon strip or grouped action list) and hosts per-tool content registered by the area partials, the same way `RegisterStepContent` works for steps. Existing handlers are split into "do" methods; their modal dialogs (CommentsWindow, StraightenWindow, the Transform tool form, the Delete confirm) move into the panel or onto the canvas.

**Tech Stack:** WPF on .NET Framework 4.8 (C#, latest LangVersion, Nullable), xUnit, PdfSharpCore, PdfPig, Docnet/PDFium via `PdfiumGate`.

**Spec:** `docs/superpowers/specs/2026-12-04-task-home-redesign-design.md` (approved 2026-12-04), sections 8 (tasks 1, 2, 4) and 10 (stage 2). Stage 1 shipped as `ddb3304`; its rulings R1-R19 still hold. Visual reference: `mockups/redesign-r2/stage2-toolbox-panels.html`, **option B (icon strip)**, chosen by the owner on 2026-12-05; the Organize panel is the one shown in that mockup.

## Global Constraints

- Build/test with `~/.dotnet/dotnet.exe` (not on PATH): `~/.dotnet/dotnet.exe build`, `~/.dotnet/dotnet.exe test Scalpel.Tests`. `MSB3027/MSB3021` on `pdfium.dll` = a running `Scalpel.exe`; close it.
- **No git commits, branches or pushes unless the owner asks.** Each task ends with build + all unit tests green instead.
- Every new string key goes into **all 9** `Strings/*.xaml` (en-US, es, zh-TW, zh-CN, bn, tr-TR, he, ar, ru), translated; `LocaleParityTests` stays green. Hard-coded English in code you touch (e.g. `"Select pages to delete."`, `"Cleared annotations on this page"`) becomes a key.
- Colours only from theme tokens via `SetResourceReference`/`DynamicResource`; a new token goes into all 3 base theme files. Merged-dictionary order 0 theme / 1 strings / 2 `_Shared.xaml` unchanged. New styles go in `Themes/_Shared.xaml`; a new Tabler glyph means re-subsetting the icon font (ruling R7).
- No em dashes, en dashes or emojis in user-facing text.
- Per-document state on `DocumentSession` + forwarding shim, never a `MainWindow` field. Async work captures `var s = _s;` before the first await. Long operations take `_longOps.Begin()`; do-methods never take it themselves (R3). Every PDFium call through `PdfiumGate`; readers via `PinnedDocReader.Open`.
- **No new PDF features** (spec section 2). Therefore: Line stays a line (no arrow), Measure stays distance-only (no area/perimeter/scale), search has no match-case/whole-word options. Rotate view is display-only and never written to the file.
- Every existing command stays reachable (spec anti-goal). Each toolbox task keeps its "More" command list below the panel (R1).
- Organize and Mark up results keep today's behaviour exactly: page operations change the working copy (original untouched until Save); Extract writes a new file. Panel wording never promises undo for page operations: "Changes this document. Your original file is untouched until you save." Annotation clearing is on the undo stack only if it is today.
- RTL (he, ar) must mirror the strip, cards and chevrons; High Contrast must keep visible focus and selection.
- Icon-only strip buttons take their UI Automation name from the localized tool title. Strip buttons have AutomationId `Tool_<TaskId>_<toolId>` (e.g. `Tool_MarkUp_highlight`); legacy AutomationIds of rows that replaced ribbon buttons (`ToolTextBtn` etc.) move onto the matching strip button so E2E selectors survive.
- Running the E2E harness takes over the desktop: ask the owner before every run.

## Review Focus

1. **A tool armed by keyboard shortcut (H, T, D, L...) or by the pill while Mark up shows another tool card**: the strip selection and options card must follow the armed tool, and Esc must put the tool down and deselect it without leaving a stale card. Test in Task 1 (`SelectTool`/`ClearArmedTool` rules) and Task 2 (manual check list).
2. **Switching tabs while Read's search, the Comments list or the Organize selection is showing**: each tab keeps its own selected tool and search text; results, comments and selection are rebuilt from the incoming document, never shown from the outgoing one. Test in Task 1 (per-session independence) + Tasks 3, 4, 5 teardown checks.
3. **Organize actions with nothing or everything selected**: no selection disables Earlier/Later/Rotate/Delete/Extract with a hint; selecting all pages disables Delete ("A document needs at least one page"); Earlier on page 1 and Later on the last page are disabled. Test in Task 5 (`OrganizeAvailability`).
4. **Owner-restricted PDFs** (Modify or Annotate not allowed): Organize actions, Comments edits and Clear still go through `RequirePermission`; reading comments and searching stay free. Test in Task 5 and Task 3 (manual).
5. **Comment text with RTL, very long text, or many comments (100+)**: the in-panel list scrolls, wraps and keeps logical order; editing one comment does not lose another's pending edit. Test in Task 3 (`CommentEditSet`).

---

### Task 1: Toolbox model and catalog

**Files:**
- Modify: `Services/Wizards/WizardModel.cs` (add `ToolboxTool`, `PanelLayout`, `TaskDefinition.Tools`, `TaskDefinition.Layout`)
- Modify: `Services/Wizards/WizardState.cs` (selected tool)
- Modify: `Services/Wizards/TaskCatalog.cs` (Read, MarkUp, Organize tools)
- Modify: `Strings/*.xaml` (all 9: tool titles, hints, group captions, task explainers that changed)
- Test: `Scalpel.Tests/ToolboxModelTests.cs`, extend `Scalpel.Tests/TaskCatalogTests.cs`

**Interfaces:**
- Produces (namespace `Scalpel.Services.Wizards`):
  - `enum PanelLayout { Steps, IconStrip, ActionList }`
  - `sealed record ToolboxTool(string Id, string TitleKey, string HintKey, string Icon, string? ShortcutText = null, bool Danger = false, string? GroupKey = null, bool ArmsCanvasTool = false)`
  - `TaskDefinition.Tools : IReadOnlyList<ToolboxTool>` (default empty), `TaskDefinition.Layout : PanelLayout` (default `Steps`), `bool IsToolbox => Tools.Count > 0`
  - `WizardState.SelectedToolId : string?`, `bool SelectTool(string? id)` (false and no change for an id not in `Task.Tools`; null deselects), `void ClearArmedTool()` (deselects only when the selected tool has `ArmsCanvasTool`), `ToolboxTool? SelectedTool`
  - `TaskCatalog.ToolFor(TaskId task, string toolId) : ToolboxTool?`

Catalog content (ids are binding; keys follow `Str_Tool_<Task>_<Id>_Title/_Hint`; icons are existing `Ico_*` keys):
- Read (`IconStrip`): `search` (Ctrl+F), `outline`, `layout`, `rotate`. Default selection `search`.
- MarkUp (`IconStrip`): `highlight` (H, arms), `text` (T, arms), `draw` (D, arms), `line` (L, arms), `image` (I, arms), `comments`, `measure` (arms), `clear` (Danger). No default selection (Select tool).
- Organize (`ActionList`), groups `Str_Org_Group_Arrange` / `Str_Org_Group_AddTake` / `Str_Org_Group_Fix`: Arrange `earlier`, `later`, `rotateLeft`, `rotateRight`, `delete` (Danger); AddTake `insertBlank`, `merge`, `extract`; Fix `crop` (arms), `straighten`, `transform`.
- Check the shortcut letters against `MainWindow.KeyboardShortcuts.cs` and use the real ones; drop `ShortcutText` for a tool without a shortcut.

- [ ] **Step 1: Write failing tests** in `ToolboxModelTests`: `SelectTool_UnknownId_ReturnsFalseAndKeepsSelection`; `SelectTool_Null_Deselects`; `ClearArmedTool_DeselectsOnlyArmingTools` (comments stays selected, highlight is cleared); `SelectedTool_IsPerSession` (two `WizardSessionState` instances for the same task keep different `SelectedToolId`); `Reset_KeepsSelectedTool` (Reset is for steps; the tool survives). In `TaskCatalogTests`: `ToolboxTasks_HaveExpectedToolIdsInOrder` (the three lists above, exactly), `ToolboxTasks_HaveNoSteps`, `EveryToolKey_ExistsInEnUs` (titles, hints, group keys), `ToolIds_AreUniquePerTask`.
- [ ] **Step 2: Run** `~/.dotnet/dotnet.exe test Scalpel.Tests --filter "FullyQualifiedName~ToolboxModel|FullyQualifiedName~TaskCatalog"`. Expected: compile failure / FAIL.
- [ ] **Step 3: Implement** the types and catalog entries above; add the keys to all 9 locales.
- [ ] **Step 4: Run** the full unit suite. Expected: all pass (incl. `LocaleParityTests`). The app still builds and the three tasks still show their command lists (the renderer arrives in Task 2).

### Task 2: Toolbox renderer and Mark up drawing tools

**Files:**
- Create: `MainWindow.Toolbox.cs`
- Modify: `MainWindow.TaskRail.cs` (`RenderTaskPanel` dispatches toolbox tasks), `MainWindow.ToolSelection.cs` (`SetTool` keeps `SelectedToolId` in step), `MainWindow.DocumentSession.cs` (teardown on `DeactivateSession`, as for step content), `Themes/_Shared.xaml` (`ToolStripButton`, `ToolOptionsSurface`, `ActionRowButton`, `PanelGroupCaption` styles)

**Interfaces:**
- Consumes: Task 1 types; Stage 1 `BuildToolOptionsCard(EditTool)`, `RefreshToolOptions`, `BuildMoreSection`, `RestorePanelFocus`, `UpdateToolPill`.
- Produces:
  - `void RenderToolbox(WizardState state)` - header (task title, explainer), then for `IconStrip`: a 4-column `UniformGrid` of `ToolStripButton` toggles + one options surface for the selected tool; for `ActionList`: `PanelGroupCaption` + `ActionRowButton` per tool, with the selected tool's content expanding under its row. Footer tip line (`Str_Toolbox_<Task>_Tip`) and the More section (R1).
  - `void RegisterToolContent(TaskId task, string toolId, Func<WizardState, FrameworkElement> build, Action<WizardState, FrameworkElement>? teardown = null)` - same lifetime rules as `RegisterStepContent` (teardown before every re-render and from `DeactivateSession`).
  - `void RefreshToolbox(DocumentSession s)` - re-renders only if that session's toolbox is on screen.
  - `EditTool? CanvasToolFor(TaskId task, string toolId)` - mapping for `ArmsCanvasTool` tools (MarkUp: highlight/text/draw/line/image/measure; Organize: crop).

Rules: clicking an arming tool calls `SetTool(...)`; clicking it again, or Esc, returns to `EditTool.Select` and `ClearArmedTool()`. `SetTool` from anywhere (shortcut, pill, context menu) selects the matching tool in the session's MarkUp state and refreshes the panel. Clicking a non-arming tool (comments, clear) arms Select first. For the drawing tools the options surface is today's `BuildToolOptionsCard(kind)` content (swatches, size, opacity, the Text size box); the floating pill keeps working when the panel is collapsed. Image's surface says "Click on the page to place a picture" (it arms Image as today). Measure's surface shows the hint and, after a measurement, the last result (the values `MainWindow.Measure.cs` already computes). Keyboard: strip buttons are one tab stop with arrow-key movement (RTL-aware); Enter/Space selects; focus stays on the strip after a re-render. Read and the Organize rows render with placeholder content ("Coming in this stage") until Tasks 3-6 register theirs; Comments and Clear likewise until Task 3.

- [ ] **Step 1: Write failing tests** for the pure parts, moved into `Services/Wizards/ToolboxView.cs` (WPF-free, linked into tests): `ToolboxView.StripColumns(int toolCount)` returns 4 for 4-8 tools and 3 for 3; `ToolboxView.NextIndex(int current, int count, int delta, bool rtl)` wraps and mirrors for RTL; `ToolboxView.ToolForCanvasTool(TaskId, string editToolName)` maps `"Highlight"` to `highlight` and `"Select"` to null.
- [ ] **Step 2: Run** them. Expected: FAIL.
- [ ] **Step 3: Implement** `ToolboxView`, `MainWindow.Toolbox.cs`, the styles and the `RenderTaskPanel`/`SetTool`/`DeactivateSession` hooks.
- [ ] **Step 4: Run** the full unit suite and build. Expected: all pass, 0 errors.
- [ ] **Step 5: Manual check** (launch `bin\Debug\net48\Scalpel.exe`, one PDF, Light and Dark, English and Hebrew): pick each Mark up tool from the strip and draw with it; press H, T, D, L and see the strip follow; Esc deselects; collapse the panel and use the pill; switch tabs with Draw armed and back. Screenshots into the workspace `shots-task2/`.

### Task 3: Mark up comments, clear and measure in the panel

**Files:**
- Create: `Services/CommentEditSet.cs` (WPF-free pending-edit model), `MainWindow.Comments.cs` (panel content)
- Modify: `MainWindow.Tools.cs` (`ToolsComments_Click` selects the Comments tool instead of opening `CommentsWindow`; `ApplyCommentEdits` reused), `MainWindow.AnnotationManagement.cs` (`ClearAnnotations_Click` split into `int ClearPageMarks(int pageIndex)` + in-panel confirm), `Scalpel.csproj`/`Scalpel.Tests.csproj` links
- Delete: `CommentsWindow.cs` once nothing references it (R18 dead-code rule)
- Test: `Scalpel.Tests/CommentEditSetTests.cs`

**Interfaces:**
- Produces: `sealed class CommentEditSet(IReadOnlyList<PdfComment> comments)` with `SetText(int index, string text)`, `SetAuthor(int index, string author)`, `MarkDeleted(int index, bool deleted)`, `bool HasChanges`, `IReadOnlyList<PdfComment> Pending` (the shape `ApplyCommentEdits` takes today; match it exactly), `void Discard()`.
- Consumes: `PdfComments.Read(PdfDocument)`, `ApplyCommentEdits(...)`, `RequirePermission(PdfPermissionSet.Annotate | PdfPermissionSet.Modify)`.

Comments surface: one card per comment (author, page, date, text wrapped; text in its own `FlowDirection` by first strong character), a Go to page link, Edit (inline text box) and Delete toggles; an "Apply changes" primary appears only when `HasChanges`, with "Discard". No comments: the `Str_Comments_None` text in the card, not a dialog. Applying requires the permission check exactly as today. Rebuilt from the active document on every render and torn down on tab switch (pending edits of the outgoing tab are discarded with a status line, never applied to another tab).

Clear surface: "Remove the N marks on this page" (count from `_annotations[page]`; disabled at 0) -> in-panel confirm card (Keep / Remove) -> `ClearPageMarks`. It stays per page, as today.

- [ ] **Step 1: Write failing tests**: `SetText_ThenHasChanges`; `MarkDeletedTwice_Restores`; `EditingOne_KeepsOthersPendingEdit`; `Discard_ClearsAll`; `Pending_PreservesRtlTextVerbatim` (a Hebrew string round-trips unchanged); `Many_Comments_150_AllAddressable`.
- [ ] **Step 2: Run** them. Expected: FAIL.
- [ ] **Step 3: Implement** `CommentEditSet`, the Comments, Clear and Measure surfaces (Measure's from Task 2 kept), and remove `CommentsWindow`.
- [ ] **Step 4: Run** full unit suite + build. Expected: green.
- [ ] **Step 5: Manual check** with `docs/samples/` PDFs that carry notes (or add two notes with another reader): read, edit, delete, apply, save, reopen; a restricted PDF refuses the apply; Clear with confirm; Hebrew UI.

### Task 4: Read and search in the panel

**Files:**
- Create: `Services/SearchSnippet.cs`, `MainWindow.ReadPanel.cs`
- Modify: `Services/SearchService.cs` (add `SearchResult.Hits : List<SearchHit>`, additive only), `MainWindow.Search.cs` (the canvas-injected search bar is removed; its box, status, next/prev and highlight logic serve the panel), `MainWindow.KeyboardShortcuts.cs` (Ctrl+F: `SetTask(TaskId.Read)`, select `search`, focus the box; F3/Shift+F3 unchanged), `MainWindow.Outline.cs` (outline tree data reused in the panel; the sidebar Outlines tab stays), `MainWindow.ViewMode.cs` + `MainWindow.DocumentSession.cs` (view rotation)
- Test: `Scalpel.Tests/SearchSnippetTests.cs`, extend `Scalpel.Tests/SearchServiceTests.cs`

**Interfaces:**
- Produces: `sealed record SearchHit(int PageIndex, string Snippet, int MatchStart, int MatchLength)`; `static string SearchSnippet.Around(IReadOnlyList<string> words, int firstWord, int wordCount, int context, out int matchStart, out int matchLength)` (joins with single spaces, adds a leading/trailing "..." when cut, at most `context` words each side); `DocumentSession.ViewRotation : int` (0/90/180/270) + shim; `void SetViewRotation(int degrees)`.

Surfaces:
- **search**: text box (search as you type, debounced as today), "3 of 5" counter, previous/next buttons, a result list (page label + snippet with the match in bold on a highlight-token background); clicking a row goes to that hit and makes it current. Up to 500 rows, then "and N more".
- **outline**: the document outline as a tree (same items as the sidebar tab); clicking navigates; "This document has no outline" when empty.
- **layout**: four view choices (Single, Continuous, Two pages, Grid; current one checked, same handlers as `ViewSingle_Checked` etc.) and Fit (Width, Whole page, the existing `ViewFit_Click` behaviour; add "Whole page" only if it exists today).
- **rotate**: Left / Right buttons and "Only changes how you see it. To turn pages in the file, use Organize pages." Implemented as a `LayoutTransform` (`RotateTransform`) on the pages host, per session, reset to 0 on document reload; canvas tools keep working because positions are read relative to the canvas. Not persisted, not written to the PDF.

- [ ] **Step 1: Write failing tests**: `Around_MiddleOfText_AddsEllipsesBothSides`; `Around_AtStart_NoLeadingEllipsis`; `Around_MatchOffsets_PointAtMatch`; `Around_HebrewWords_KeepsGivenOrder`; `Search_ReturnsHitPerMatch_WithPageIndex` (against an existing test PDF in `Scalpel.Tests`); `Search_BlankQuery_NoHits`.
- [ ] **Step 2: Run** them. Expected: FAIL.
- [ ] **Step 3: Implement** the snippet helper, `Hits` in `SearchService`, the four surfaces, Ctrl+F remap and view rotation.
- [ ] **Step 4: Run** full unit suite + build. Expected: green.
- [ ] **Step 5: Manual check**: search a multi-page PDF, click results, F3; switch tabs mid-search (each tab keeps its own query, results recomputed); outline navigation; each layout; rotate view then highlight text and draw (marks land where drawn after rotating back); Arabic UI.

### Task 5: Organize pages panel

**Files:**
- Create: `Services/OrganizeAvailability.cs` (WPF-free), `MainWindow.OrganizePanel.cs`
- Modify: `MainWindow.FileToolbar.cs` (split `Delete_Click`, `MoveUp_Click`/`MoveDown_Click`, `RotatePages_Click`, `InsertBlankPage_Click` into do-methods taking page indices; the click handlers and the sidebar context menu call them unchanged), `MainWindow.Tools.cs` (`ToolsTransform_Click` split into `TransformOptions` + `DoTransform(TransformOptions)`), `MainWindow.TaskRail.cs` (entering Organize switches to Grid; leaving restores), `MainWindow.DocumentSession.cs` (`ViewModeBeforeOrganize`)
- Test: `Scalpel.Tests/OrganizeAvailabilityTests.cs`, `Scalpel.Tests/TransformOptionsTests.cs`

**Interfaces:**
- Produces: `readonly record struct OrganizeAvailability(bool Earlier, bool Later, bool Rotate, bool Delete, bool Extract, string? DeleteBlockedKey)` with `static OrganizeAvailability For(int pageCount, IReadOnlyList<int> selected)`; `sealed record TransformOptions(int QuarterTurns, int FineAngle, int ScalePercent, bool FlipH, bool FlipV, bool ResizePage, string Range)` with `static TransformOptions FromFields(...)` matching today's field parsing; `DocumentSession.ViewModeBeforeOrganize : ViewMode?` + shim.
- Consumes: Task 2 `RegisterToolContent`, Stage 1 `BuildFormField(WizardState, ToolField)`.

Panel (ActionList layout, mockup Organize view): a selection bar ("N pages selected", Select all / Clear); Arrange rows run immediately on the selection (Earlier, Later, Rotate left, Rotate right); Delete expands an in-panel confirm card ("Delete pages 2 and 3?", Keep / Delete N pages) instead of the `ScalpelDialog`; Insert blank page ("After page N"), Add pages from another file (today's merge picker), Save selected pages as a new file (today's `Split_Click` flow); Crop arms the crop tool (C) (today's behaviour) with its hint in the panel; Transform expands its fields in the panel (the seven `ToolField`s of today's form) with Apply; Straighten shows a placeholder until Task 6. Every row shows the where-it-goes line from the Global Constraints. Rows update on every selection change in the grid/sidebar. Entering Organize stores the session's view mode and switches to Grid; leaving to another task restores it if the user did not change the view meanwhile.

- [ ] **Step 1: Write failing tests**: `NoSelection_DisablesAllSelectionActions`; `AllPagesSelected_DisablesDeleteWithKey` (`Str_Org_DeleteAll_Blocked`); `FirstPageSelected_DisablesEarlier`; `LastPageSelected_DisablesLater`; `NonContiguous_EnablesBoth`; `TransformOptions_FromFields_ParsesTurnsAndClamps` (scale 0 and 1000 clamp the way today's handler does; read it and mirror it).
- [ ] **Step 2: Run** them. Expected: FAIL.
- [ ] **Step 3: Implement** the helpers, do-method splits, the panel and the Grid switch.
- [ ] **Step 4: Run** full unit suite + build. Expected: green.
- [ ] **Step 5: Manual check**: select pages in the grid, each action, delete confirm, undo where it exists today, merge, extract, crop, transform with a range; restricted PDF refuses; leave Organize and see the old view mode come back; Hebrew UI.

### Task 6: Straighten on the canvas

**Files:**
- Create: `CornerPicker.cs` (project root, next to the other code-built controls) (the four-corner picker extracted from `StraightenWindow`, a `FrameworkElement` with `Corners` and `CornersChanged`)
- Modify: `MainWindow.Straighten.cs` (split into `BitmapSource? RasterizeForStraighten(int page)` and `Task<bool> ApplyStraighten(int page, Point[] corners)`), `MainWindow.OrganizePanel.cs` (Straighten row content), `MainWindow.xaml` (an overlay host over the canvas)
- Delete: `StraightenWindow.cs` once unused
- Test: `Scalpel.Tests/CornerPickerMathTests.cs` (the pure corner math moved to `Services/CornerPickerMath.cs`)

**Interfaces:**
- Produces: `static class CornerPickerMath` with `Point[] DefaultCorners(double w, double h)` (today's default inset), `Point Clamp(Point p, double w, double h)`, `bool IsConvex(Point[] corners)`.
- Consumes: `PerspectiveWarp.Apply`, the `_longOps` rules (the renderer of the panel takes it around Apply, R3).

Flow: the Straighten row shows "Page N" (the first selected page), a Start button; Start rasterizes the page and shows it with a `CornerPicker` over the canvas (grid hidden), the panel shows "Drag the four corners to the edges of the paper", Apply (disabled while the corners are not convex) and Cancel; Apply replaces the page as today and returns to the grid. Tab switch or task switch cancels the pick (teardown). Esc cancels.

- [ ] **Step 1: Write failing tests**: `DefaultCorners_InsetMatchesStraightenWindow`; `Clamp_KeepsInsideImage`; `IsConvex_TrueForRectangle_FalseForBowTie`.
- [ ] **Step 2: Run** them. Expected: FAIL.
- [ ] **Step 3: Implement** the math, `CornerPicker`, the split and the panel flow; remove `StraightenWindow`.
- [ ] **Step 4: Run** full unit suite + build. Expected: green.
- [ ] **Step 5: Manual check** on a photographed page (`docs/samples/` or a phone photo turned into a PDF): straighten, save, reopen; Esc and tab switch cancel cleanly; RTL.

### Task 7: E2E, docs and release notes

**Files:**
- Modify: `Scalpel.E2E/Catalog/Catalog.cs` and the suites that click Stage 2 commands (selectors to `Tool_<Task>_<id>`; dialogs that are gone: Comments, Straighten, Transform, Delete confirm), `Scalpel.E2E/Suites/TaskHomeSuite.cs` (new flows: Mark up highlight via strip, Read search + result click, Organize delete with in-panel confirm, Ctrl+F opens Read), `Scalpel.Tests/E2E/CatalogTests.cs`
- Modify: `Services/Changelog.cs` (extend the unreleased Task Home release), `CHANGELOG.md` (Unreleased), `docs/system-design.md` (toolbox panels, `PanelLayout`, `RegisterToolContent`), `docs/UI-REFERENCE.md` (every new control and AutomationId), `docs/OVERVIEW.md`, `README.md` ("How it looks": all four work-on-document tasks have panels), `CLAUDE.md` (Task Home paragraph: toolbox engine, removed windows)

- [ ] **Step 1:** Update the catalog and suites; run `~/.dotnet/dotnet.exe test Scalpel.Tests --filter "FullyQualifiedName~E2E"`. Expected: green.
- [ ] **Step 2:** Build `Scalpel.E2E`. Expected: 0 errors. Do not run the harness; the controller asks the owner.
- [ ] **Step 3:** Write the docs and release notes (no em dashes, no emojis; What's New entries short and user-facing).
- [ ] **Step 4:** Full unit suite + build of all three projects. Expected: green.
