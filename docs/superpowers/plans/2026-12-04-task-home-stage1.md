# Task Home redesign - Stage 1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Replace Scalpel's ribbon with the Task Home frame (task rail, top tab strip, floating document bar, right-hand wizard panel, Home screen), driven by a data-driven wizard engine, and ship the first two real wizards: Fill and sign, and Make it smaller.

**Architecture:** A WPF-free wizard model in `Services/Wizards/` (unit-tested, linked into `Scalpel.Tests`) describes every task as data; one renderer partial (`MainWindow.Wizard.cs`) draws any step. Tool handlers are split into "ask" (replaced by wizard steps) and "do" (reused unchanged). Tasks without a wizard yet show a fallback list of their existing commands, so nothing is unreachable.

**Tech Stack:** WPF on .NET Framework 4.8 (C#, latest LangVersion, Nullable), xUnit, PdfSharpCore, Docnet/PDFium via `PdfiumGate`.

**Spec:** `docs/superpowers/specs/2026-12-04-task-home-redesign-design.md` (approved 2026-12-04). Visual reference: `mockups/redesign-r1/3-task-home.html`.

## Global Constraints

- Build/test with `~/.dotnet/dotnet.exe` (not on PATH). Build: `~/.dotnet/dotnet.exe build`; tests: `~/.dotnet/dotnet.exe test Scalpel.Tests`. An `MSB3027/MSB3021` copy failure on `pdfium.dll` means a running `Scalpel.exe`; close it.
- **No git commits, branches or pushes unless the owner asks** (owner rule overrides the usual per-task commit). Each task ends with build + tests green instead.
- Every new string key goes into **all 9** `Strings/*.xaml` (en-US, es, zh-TW, zh-CN, bn, tr-TR, he, ar, ru); `LocaleParityTests` must stay green. Translate; never leave English in another locale.
- Every new colour token goes into **all 3** base theme files (`Themes/Dark.xaml`, `Light.xaml`, `HighContrast.xaml`); accent overlays keep their identical 11-key set. Merged-dictionary order 0 theme / 1 strings / 2 `_Shared.xaml` is unchanged.
- No em dashes, en dashes or emojis in any user-facing text.
- Per-document state goes on `DocumentSession` plus a forwarding shim, never as a `MainWindow` field. Async work captures `var s = _s;` before the first await. Long operations take `_longOps.Begin()`.
- Every PDFium/Docnet call goes through `PdfiumGate`; open readers with `PinnedDocReader.Open`.
- New UI behaviour goes in partial files named by area; `MainWindow.xaml.cs` core does not grow.
- Review-step wording must state where results go and must not promise undo for document-level operations: "Changes this document. Your original file is untouched until you save." / "Saves a new file next to the original."
- Light tokens (from the mockup): background `#F5F2EC`, rail `#EDE8DF`, card `#FFFFFF`, canvas `#E6E1D8`, line `#E2DBCF`, ink `#22262A` / `#5E6468` / `#979A99`, accent green `#1F8A70`, hover `#176B57`, wash `#E3F2EC`.
- Fresh install defaults to Light + Green; existing users keep their saved theme and accent.
- Motion: panel/step transitions ~200ms ease-out; instant when `SystemParameters.ClientAreaAnimation` is false.
- Running the E2E harness takes over the desktop: ask the owner before every run.

## Review Focus

1. **A compression estimate larger than the current file** (text-only PDFs grow when rasterized): the level card must say the file may get larger, and the Review step must warn, never silently show a smaller-looking number. Test in Task 5.
2. **Run refused or failed** (owner-restricted PDF refused by `RequirePermission`, or the service throws): the wizard returns to the Review step with its values intact and shows the error in the panel. Test in Task 1 (`RunFailed`).
3. **Switching tab or task while the size estimate is computing**: the estimate is cancelled and never written into another session's wizard state. Test in Task 1 (per-session independence) + manual check in Task 11.
4. **Recent-files entries saved by older versions** (no timestamp) and entries whose file was deleted: parse without error, show no time, missing files filtered. Test in Task 3.
5. **No document open / zero-field document**: tasks that need a document show the "Open a PDF first" state; Fill and sign on a document with no form fields skips the fields step and says so. Tests in Tasks 2 and 10.

---

### Task 1: Wizard model

**Files:**
- Create: `Services/Wizards/WizardModel.cs` (enums, `WizardChoice`, `WizardStep`, `TaskDefinition`)
- Create: `Services/Wizards/WizardState.cs` (`WizardState`, `WizardSessionState`)
- Create: `Services/ToolField.cs` - move `ToolFieldKind` and `ToolField` verbatim out of `MainWindow.Tools.cs:1363-1376` (namespace `Scalpel`, make them `public`)
- Modify: `Scalpel.Tests/Scalpel.Tests.csproj` (link the three files)
- Test: `Scalpel.Tests/WizardStateTests.cs`

**Interfaces:**
- Produces (namespace `Scalpel.Services.Wizards`):
  - `enum TaskId { Home, Read, MarkUp, FillSign, Organize, Protect, Shrink, Ocr, Stamp, CheckExport }`
  - `enum RailGroup { None, WorkOnDocument, BeforeSend }`
  - `enum StepKind { Choose, Form, Tool, Pages, Review, Run, Done, Custom }`
  - `sealed record WizardChoice(string Id, string TitleKey, string HintKey, string Icon)`
  - `sealed class WizardStep { string Id; StepKind Kind; string TitleKey; string HintKey; IReadOnlyList<WizardChoice> Choices; IReadOnlyList<ToolField> Fields; Func<WizardState,bool>? CanContinue; Func<WizardState,bool>? Skip; string? PrimaryKey }` (init-only properties; `Choices`/`Fields` default empty)
  - `sealed class TaskDefinition { TaskId Id; RailGroup Group; string TitleKey; string ExplainerKey; string Icon; bool NeedsDocument; IReadOnlyList<WizardStep> Steps }` (empty `Steps` = no wizard yet, fallback list shown)
  - `sealed class WizardState(TaskDefinition task)` with `Task`, `StepIndex`, `Current`, `IDictionary<string,string> Values`, `bool CanGoBack`, `bool CanContinue`, `bool IsRunning`, `string? Error`, `bool Next()`, `bool Back()`, `void BeginRun()`, `void RunSucceeded()`, `void RunFailed(string error)`, `void Reset()`, `int VisibleStepNumber`, `int VisibleStepCount`
  - `sealed class WizardSessionState` with `TaskId? ActiveTask { get; set; }`, `WizardState For(TaskDefinition task)` (same instance per task), `void Clear()`

Rules the tests pin: `Next` moves to the next step whose `Skip` is null or false, and does nothing when `CanContinue` is false; `Back` skips skipped steps backward and is refused while `IsRunning` or on a `Done` step; `VisibleStepNumber/Count` count only steps that are not skipped and not `Run`/`Done`; `BeginRun` requires `Current.Kind == Run`; `RunSucceeded` moves to the following `Done` step; `RunFailed` clears `IsRunning`, sets `Error`, and moves back to the nearest preceding `Review` step with `Values` untouched; any `Next`/`Back` clears `Error`.

- [ ] **Step 1: Write the failing tests** in `WizardStateTests.cs`: `Next_SkipsStepsWhoseSkipIsTrue`, `Next_RefusedWhenCanContinueFalse`, `Back_ReturnsOverSkippedSteps`, `Back_RefusedWhileRunningAndOnDone`, `VisibleCounts_ExcludeSkippedRunAndDone` (4 steps Form/Review/Run/Done with Form skipped -> `VisibleStepCount == 1`), `RunFailed_ReturnsToReviewKeepingValues` (Values["level"]="High" survives, `Error == "boom"`), `RunSucceeded_LandsOnDone`, `SessionState_ReturnsSameStatePerTask_AndIsIndependentPerSession` (two `WizardSessionState`s, advancing one leaves the other at step 0).
- [ ] **Step 2: Run** `~/.dotnet/dotnet.exe test Scalpel.Tests --filter "FullyQualifiedName~WizardStateTests"` - expected: compile FAIL (types missing).
- [ ] **Step 3: Implement** the model and state per the Interfaces block; move `ToolField`/`ToolFieldKind` and delete them from `MainWindow.Tools.cs`.
- [ ] **Step 4: Run** the filter again - expected PASS; then `~/.dotnet/dotnet.exe build` - expected 0 errors.

### Task 2: Task catalog and command inventory

**Files:**
- Create: `Services/Wizards/TaskCatalog.cs`
- Create: `Services/Wizards/CommandEntry.cs`
- Modify: `Scalpel.Tests/Scalpel.Tests.csproj`
- Test: `Scalpel.Tests/TaskCatalogTests.cs`

**Interfaces:**
- Consumes: Task 1 types.
- Produces: `sealed record CommandEntry(string Id, string TitleKey, string HintKey, string Icon, bool Danger = false)`; `static class TaskCatalog { IReadOnlyList<TaskDefinition> All; TaskDefinition Get(TaskId id); IReadOnlyList<CommandEntry> Commands(TaskId id); TaskId ForLegacyMode(string mode); }`. `Commands` ids are the **existing click-handler names** (e.g. `"ToolsCompress_Click"`), which Task 8 maps to handlers. Tasks 10/11 replace `Steps` for `FillSign` and `Shrink`; until then those two also have `Commands`.

- [ ] **Step 1: Inventory.** Read `docs/UI-REFERENCE.md`, the ribbon/QAT/Tools-menu sections of `MainWindow.xaml` (lines ~445-715) and the Tools context menu, and list every command. Assign each to a task per spec section 8 (rail order: Home; WorkOnDocument: Read, MarkUp, FillSign, Organize; BeforeSend: Protect, Shrink, Ocr, Stamp, CheckExport). Commands that move to the document bar (Open, Save, Save as, Print, Undo, Redo, zoom) or rail footer (Settings, About, What's New, Shortcuts) are not task commands. Anything without a natural home goes into the nearest task's list; nothing is dropped. Write the full list into `TaskCatalog`.
- [ ] **Step 2: Write the failing tests:** `EveryTaskExceptHomeNeedsDocument`; `RailGroupsAndOrderMatchSpec` (exact order above); `EveryLegacyCommandHasAHome` - a hard-coded array in the test of every handler name from Step 1 (includes at least the 37 handlers in spec section 3's inventory: `ToolsComments_Click`, `ToolsCompare_Click`, `ToolsCompress_Click`, `ToolsDocumentInfo_Click`, `ToolsExportImages_Click`, `ToolsMeasure_Click`, `ToolsNumbering_Click`, `ToolsOcrExtractText_Click`, `ToolsOcrForm_Click`, `ToolsOcrLanguage_Click`, `ToolsOcrPageToClipboard_Click`, `ToolsOcrRegion_Click`, `ToolsOcr_Click`, `ToolsPreflight_Click`, `ToolsProtect_Click`, `ToolsRedact_Click`, `ToolsSanitize_Click`, `ToolsSign_Click`, `ToolsStraighten_Click`, `ToolsTransform_Click`, `ToolsWatermark_Click`, `RemovePassword_Click`, `SaveFlattened_Click`, `Split_Click`, `Merge_Click`, `InsertBlankPage_Click`, `Delete_Click`, `MoveUp_Click`, `MoveDown_Click`, `RotatePagesToolbar_Click`, `ToolCrop_Click`, `ToolSignature_Click`, `ToolImage_Click`, `ToolLine_Click`, `ToolText_Click`, `ToolHighlight_Click`, `ToolDraw_Click`, `ClearAnnotations_Click`, `ViewFit_Click`, `OpenSearch_Click`) each appears in exactly one task's `Commands` or in a task's wizard; `ForLegacyMode_MapsRibbonModes` (`View->Read`, `Edit->MarkUp`, `Pages->Organize`, `Sign->FillSign`).
- [ ] **Step 3: Run** `--filter "FullyQualifiedName~TaskCatalogTests"` - expected FAIL.
- [ ] **Step 4: Implement** `TaskCatalog`. String keys follow `Str_Task_<TaskId>_Title`, `Str_Task_<TaskId>_Explainer`, `Str_Cmd_<HandlerWithout_Click>_Title`, `Str_Cmd_<...>_Hint` (keys are added to locales in Task 7).
- [ ] **Step 5: Run** - expected PASS.

### Task 3: Recent files with timestamps

**Files:**
- Modify: `Services/RecentFiles.cs`
- Test: `Scalpel.Tests/RecentFilesTests.cs` (extend)

**Interfaces:**
- Produces: `sealed record RecentEntry(string Path, DateTime? OpenedUtc)`; `RecentFiles.ParseEntries(string? raw) -> List<RecentEntry>`, `RecentFiles.SerializeEntries(IEnumerable<RecentEntry>) -> string`, `RecentFiles.AddEntry(IReadOnlyList<RecentEntry>, string path, DateTime openedUtc, int max = DefaultMax) -> List<RecentEntry>`, `RecentFiles.RemoveEntry(IReadOnlyList<RecentEntry>, string path)`. Format: entries `|`-joined, each `path` or `path?<ticks>` (`?` is illegal in Windows paths). The existing `Parse/Serialize/Add/Remove` keep working on the same setting (they return paths only).

- [ ] **Step 1: Write the failing tests:** `ParseEntries_ReadsLegacyPathOnlyFormat` (`OpenedUtc == null`), `ParseEntries_ReadsTicks`, `SerializeEntries_RoundTrips`, `AddEntry_MovesToFrontDedupesCaseInsensitiveAndCaps`, `ParseEntries_IgnoresGarbageTicks` (`"C:\\a.pdf?xyz"` -> path kept, time null), `LegacyParse_StripsTimestamps` (`Parse("C:\\a.pdf?123")` -> `"C:\\a.pdf"`).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~RecentFilesTests"` - FAIL.
- [ ] **Step 3: Implement**, then switch `App.xaml.cs` recent read/write (lines ~954-980) and `MainWindow.Recent.cs` to the entry API, stamping `DateTime.UtcNow` on open. `RecentItemVm` gains `DateTime? OpenedUtc`.
- [ ] **Step 4: Run** tests - PASS; build - 0 errors.

### Task 4: Form field locator

**Files:**
- Create: `Services/FormFieldLocator.cs`
- Modify: `Scalpel.Tests/Scalpel.Tests.csproj`
- Test: `Scalpel.Tests/FormFieldLocatorTests.cs`

**Interfaces:**
- Produces: `sealed record FormFieldRef(int PageIndex, int ObjectNumber, string Name)`; `static class FormFieldLocator { IReadOnlyList<FormFieldRef> Locate(PdfDocument doc); }` - terminal fields from `/AcroForm /Fields` (walk `/Kids`; a kid without `/T` is a widget), excluding pushbuttons (`/FT /Btn` with `/Ff` bit 17) and fields with the read-only flag (bit 1); page found by matching the widget's `/P` or by scanning each page's `/Annots`; ordered by page then top-to-bottom. Defensive: malformed input returns what was found so far, never throws.

- [ ] **Step 1: Write the failing tests** building documents in memory with PdfSharpCore: `Locate_CountsTextAndCheckboxFields` (2 text + 1 checkbox on 2 pages -> 3, pages `[0,0,1]`), `Locate_SkipsPushButtonsAndReadOnly`, `Locate_WalksKids`, `Locate_NoAcroForm_ReturnsEmpty`, `Locate_MalformedFieldsArray_DoesNotThrow`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~FormFieldLocatorTests"` - FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** - PASS.

### Task 5: Compression size estimate

**Files:**
- Create: `Services/CompressionEstimate.cs`
- Modify: `Scalpel.Tests/Scalpel.Tests.csproj`
- Test: `Scalpel.Tests/CompressionEstimateTests.cs`

**Interfaces:**
- Produces: `static class CompressionEstimate { int[] PickSamplePages(int totalPages, int maxSamples = 3); long Extrapolate(long sampleOutputBytes, int sampledPages, int totalPages); bool WillGrow(long currentBytes, long estimatedBytes); }` plus `enum ShrinkLevel { Small, Balanced, LightTouch }` and `CompressionOptions ShrinkLevels.ToOptions(ShrinkLevel)` (`Small->High`, `Balanced->Medium`, `LightTouch->Low`).
- `PickSamplePages`: all pages when `totalPages <= maxSamples`, else first, middle, last (distinct, ascending). `Extrapolate`: `sampleOutputBytes * totalPages / sampledPages`, using `long` math, 0 pages -> 0. `WillGrow`: estimate > current.

- [ ] **Step 1: Write the failing tests:** `PickSamplePages_SmallDocTakesAll` (2 -> `[0,1]`), `PickSamplePages_SpreadsFirstMiddleLast` (10 -> `[0,5,9]`), `PickSamplePages_SinglePage`, `Extrapolate_ScalesLinearly` (300_000, 3, 12 -> 1_200_000), `Extrapolate_ZeroSampled_ReturnsZero`, `WillGrow_FlagsLargerEstimate`, `ShrinkLevels_MapToExistingOptions` (JpegQuality 30/50/75).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~CompressionEstimateTests"` - FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** - PASS.

### Task 6: Visual foundation (tokens, theme defaults, styles, icons)

**Files:**
- Modify: `Themes/Light.xaml`, `Themes/Dark.xaml`, `Themes/HighContrast.xaml`, `Themes/Accents/*.xaml` (Green retuned; Amber/Red/Cyan retuned for warm neutrals), `Themes/_Shared.xaml`, `Services/ThemeMigration.cs:27`, `Resources/Fonts/tabler-icons.ttf` (re-subset)
- Test: `Scalpel.Tests/ThemeMigrationTests.cs` (update), create `Scalpel.Tests/ThemeParityTests.cs`

**Interfaces:**
- Produces new tokens (in all 3 base files): `RailBg`, `RailItemHover`, `RailItemActiveBg`, `CardBg`, `CanvasBg`, `LineSoft`, `WizardBg`, `StepBg`, `StepActiveBg`, `StepActiveBorder`, `StepNumberBg`, `DocBarBg`, `TextInk`, `TextInk2`, `TextInk3`. Light values from Global Constraints; Dark is a warm charcoal counterpart (text contrast >= 4.5:1 against its background); High Contrast maps them onto its existing fixed palette. Existing tokens stay (other windows still use them) but Light's surface values are retuned to the warm palette.
- Produces styles in `_Shared.xaml`: `RailTaskButton` (RadioButton; icon tile + label; checked = card fill + soft shadow + accent-wash icon tile), `RailFooterButton`, `WizardChoiceCard`, `WizardStepRow`, `WizardPrimaryButton`, `WizardSecondaryButton`, `DocBarButton`, `HomeQuickCard`, `HomeRecentCard`; icon glyph keys `Ico_Home`, `Ico_Read`, `Ico_MarkUp`, `Ico_Sign`, `Ico_Organize`, `Ico_Lock`, `Ico_Compress`, `Ico_Ocr`, `Ico_Stamp`, `Ico_Check`, `Ico_ChevronLeft`, `Ico_Sidebar` (add only those the subset lacks; re-subset with `python -m fontTools.subset`).

- [ ] **Step 1: Write the failing tests:** `ThemeParityTests.AllBaseThemesShareKeySet` and `AllAccentOverlaysShareKeySet` (parse `x:Key`s like `LocaleParityTests` does), `BaseThemesDefineTaskHomeTokens` (the 15 names above); update `ThemeMigrationTests` so a fresh install resolves to `(Theme.Light, Accent.Green)` and every legacy value still resolves as before.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~Theme"` - FAIL.
- [ ] **Step 3: Implement** tokens, retuning, styles, glyphs; change `ThemeMigration` fallback to `(Theme.Light, Accent.Green)`.
- [ ] **Step 4: Run** tests - PASS; build - 0 errors.

### Task 7: Strings for the frame and both wizards

**Files:**
- Modify: all 9 `Strings/*.xaml`

**Interfaces:**
- Consumes: every key referenced by Tasks 2, 8-11 (`Str_Task_*`, `Str_Cmd_*`, plus `Str_Home_*`, `Str_Wiz_*`, `Str_Shrink_*`, `Str_Sign_*`, `Str_DocBar_*`, `Str_Rail_*`).
- English copy fixed by the spec/mockup (en-US): rail captions "Work on this document" / "Before you send it"; task titles "Home", "Read and search", "Mark up", "Fill and sign", "Organize pages", "Protect and black out", "Make it smaller", "Text from a scan (OCR)", "Stamp and number", "Check and export"; review lines "Changes this document. Your original file is untouched until you save." and "Saves a new file next to the original."; Home "Drop a PDF here", "or several, to open each in its own tab", "Choose files", "Quick tasks", "Recent"; Shrink levels "Small", "Balanced", "Light touch"; "Open a PDF first".

- [ ] **Step 1:** Add the keys to `en-US.xaml`, then translate into the other 8 locales.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~LocaleParityTests"` - PASS.

(Implementer note: Tasks 8-11 may add keys; each such task re-runs this test and adds the key to all 9 files.)

### Task 8: The frame - rail, tab strip, document bar, wizard host, ribbon removal

**Files:**
- Modify: `MainWindow.xaml` (rows 0-2 and status bar), `MainWindow.KeyboardShortcuts.cs:319,337,357`, `MainWindow.Tabs.cs:746`, `MainWindow.xaml.cs:278`, `ScreenshotHarness.cs:62`, `MainWindow.ToolSelection.cs`, `MainWindow.DrawBar.cs`, `MainWindow.TextBar.cs`, `MainWindow.DocumentSession.cs`
- Create: `MainWindow.TaskRail.cs` (rail, `SetTask`, command dispatch, fallback list)
- Delete: `MainWindow.AppMode.cs` and the `AppMode` enum (`MainWindow.xaml.cs:36-37`)

**Interfaces:**
- Consumes: `TaskCatalog`, `WizardSessionState`, Task 6 styles, Task 7 keys.
- Produces: `void SetTask(TaskId id)` (sets `_s.Wizards.ActiveTask`, checks the rail button, shows Home view / document view, shows the wizard panel for the task or its fallback list, or the "Open a PDF first" card when `NeedsDocument` and no document); `void ShowTaskPanel(bool visible)`; `bool RunCommand(string handlerId)` (dictionary from handler-name to the existing `RoutedEventHandler`, invoked with `(this, new RoutedEventArgs())`); `DocumentSession.Wizards` (`WizardSessionState`, created per session) with a forwarding shim; x:Names `TaskRail`, `WizardPanelHost`, `WizardPanelBorder`, `DocBar`, `HomeView`, `RailCollapseBtn`, `PanelCollapseBtn`.

Layout (spec section 5): window grid = rail column (236, collapsible to 64; persisted in setting `RailCollapsed`) + right area; right area rows = top strip (48: existing document tab strip + window controls, drag area) / content (page sidebar + canvas + wizard panel column 300, collapsible; persisted in `TaskPanelCollapsed`) / status bar (30). The document bar floats top-centre over the canvas with Undo, Redo, `ZoomOutBtn`, `ZoomBox`, `ZoomInBtn`, page X of N, Print, `SaveAsBtn` (keep these x:Names; dirty icon behaviour unchanged). Rail footer: Settings (`SettingsBtn_Click`), theme quick toggle (Light/Dark), What's New (`WhatsNewTab_Click`), About (`AboutTab_Click`), Shortcuts (`ShortcutHelp_Click`). RTL mirrors through the existing `FlowDirection`; the canvas keeps its pinned `LeftToRight`. Remove `TitleBarBorder` QAT content, `RibbonTabBorder`, the ribbon band and the Tools dropdown; controls that survive keep their names and handlers.

Behaviour: keyboard shortcuts replace `SetMode(AppMode.Edit)` with `SetTask(TaskId.MarkUp)`; F5-F8 unchanged; Esc unchanged apart from the same replacement. Floating DrawBar/TextBar: their option content is rebuilt inside the wizard panel for the active tool (`Tool`-step options area and the MarkUp fallback list's header); when `TaskPanelCollapsed` is true and a tool other than Select is armed, a floating pill over the canvas (`ToolPill`) shows the tool name, its swatches, and the current step's primary button. Tab switch (`BindSessionToUi`) re-shows the incoming session's `ActiveTask` and step.

- [ ] **Step 1:** Restructure `MainWindow.xaml` and add `MainWindow.TaskRail.cs`; delete AppMode; rewrite the callers listed above.
- [ ] **Step 2: Build** - expected 0 errors, no warnings about missing x:Name references.
- [ ] **Step 3: Run** `~/.dotnet/dotnet.exe test Scalpel.Tests` - all PASS.
- [ ] **Step 4: Manual check** (launch `bin/Debug/net48/Scalpel.exe`, owner's machine): every rail task opens; every fallback command runs its old behaviour; V/T/H/D, F5-F8, Ctrl+F, Ctrl+S, Ctrl+Z work; switching tabs restores each tab's task; Hebrew mirrors the frame; High Contrast is legible; rail and panel collapse states survive restart. Screenshot Light, Dark, High Contrast, Hebrew.

### Task 9: Wizard renderer and Home view

**Files:**
- Create: `MainWindow.Wizard.cs` (renders `WizardState` into `WizardPanelHost`)
- Create: `MainWindow.Home.cs`
- Modify: `MainWindow.Recent.cs`, `MainWindow.xaml` (`HomeView` content; old `DropZone` empty state becomes Home - keep `DropZone_Drop`/`DropZone_DragOver` handlers)

**Interfaces:**
- Consumes: Task 1 model, Task 3 `RecentEntry`, Task 6 styles.
- Produces: `void RenderWizard(WizardState state)`; step-content hooks `Func<WizardState, FrameworkElement>? CustomContent` registered per `(TaskId, stepId)` via `void RegisterStepContent(TaskId task, string stepId, Func<WizardState, FrameworkElement> build)`; `void RegisterRunAction(TaskId task, Func<WizardState, DocumentSession, Task<string?>> run)` (returns an error string or null; the renderer calls `BeginRun`, awaits under `_longOps`, then `RunSucceeded`/`RunFailed`); `void ShowHome()`.
- Renderer draws: header (step counter "Step N of M" from `VisibleStepNumber/Count`, task title, explainer), body by kind (`Choose` = `WizardChoiceCard`s writing `Values[step.Id]`; `Form` = fields built like `ShowToolForm` does today; `Review` = registered content + the where-it-goes line; `Run` = progress + Cancel; `Done` = registered content; `Custom`/`Tool` = registered content), `Error` banner, footer with Back (`WizardSecondaryButton`) and the primary (`WizardPrimaryButton`, label `PrimaryKey` or "Next", disabled when `!CanContinue`). Step change: 200ms slide/fade per Global Constraints.
- Home: drop zone (click = `Open_Click`, multi-file drop opens tabs as today), four quick cards (Sign a document -> open picker then `SetTask(FillSign)`; Combine files -> `Merge_Click` flow on a new picker selection; Shrink for email -> picker then `SetTask(Shrink)`; Add a password -> picker then `ToolsProtect_Click`), Recent grid (up to 10: first-page thumbnail rendered on demand through `PdfiumGate` at ~160px, memory-cached by path + last-write time; name; "Today, 14:02" / "Yesterday" / "Nov 28" from `OpenedUtc` in local time, blank when null). Respects the `NoRecentFiles` setting. Shown when Home is selected and automatically when no tab is open.

- [ ] **Step 1: Write the failing test** `Scalpel.Tests/RecentTimeLabelTests.cs` for a pure helper `Services/RecentTimeLabel.Format(DateTime? openedUtc, DateTime nowLocal, CultureInfo culture)`: today -> "Today, 14:02"-style using `Str_Home_Today` format, yesterday -> `Str_Home_Yesterday`, older same year -> short month/day, older year -> short date, null -> "". (Pass format strings in as parameters so the helper stays WPF-free.)
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~RecentTimeLabelTests"` - FAIL; implement; PASS.
- [ ] **Step 3: Implement** renderer and Home; build - 0 errors; full tests PASS.
- [ ] **Step 4: Manual check:** Home with 0, 3 and 10 recents (one deleted file filtered), a broken PDF in recents shows a blank thumbnail without an error; drag 3 PDFs onto Home opens 3 tabs; renderer shows the fallback list correctly for a task with no steps.

### Task 10: Fill and sign wizard

**Files:**
- Modify: `Services/Wizards/TaskCatalog.cs` (FillSign steps), `MainWindow.Signatures.cs` (extract the saved-signature list into a reusable builder), `MainWindow.Forms.cs` (field focus by object number), `MainWindow.Tools.cs` (split `ToolsSign_Click`)
- Create: `MainWindow.Wizard.FillSign.cs`
- Test: `Scalpel.Tests/TaskCatalogTests.cs` (extend)

**Interfaces:**
- Consumes: `FormFieldLocator.Locate`, `RegisterStepContent`, `RegisterRunAction`, `SetTask`.
- Produces: FillSign steps `fields` (Custom; `Skip` when `Values["fieldCount"] == "0"`), `signature` (Tool; `CanContinue` when `Values["signaturesPlaced"]` > 0), `date` (Tool; optional), `review` (Review; primary "Save" -> `Save_Click`, then Done), `done` (Done: Save as, back to Home). Advanced certificate path: a link on `review` switches to steps `cert-options` (Form: source PFX / Windows store, timestamp, visible position Off/BR/BL/TR/TL, reason, LTV), `cert-identity` (Form: certificate combo, or PFX file + password), `cert-run` (Run), `cert-done` (Done: Open the signed file). `Task<string?> SignWithCertificateAsync(CertSignOptions opts, DocumentSession s)` holds the "do" half of `ToolsSign_Click` (`ToolsSign_Click` keeps working by building `CertSignOptions` from its forms). `void UiPopulateSignatureList(Panel host, Action<SavedSignature> onPick)` replaces the inline list in `ShowSignaturePopup` (popup and wizard share it). `void FocusFormField(int pageIndex, int objectNumber)` navigates to the page and focuses the overlay control tagged with that object (extend the `FormOverlayTag` tagging to carry the object number).
- `fields` content: "N fields found", Previous/Next field (cycling through `Locate` results), "Fill from a photo or scan" (`ToolsOcrForm_Click`). `signature` content: the shared saved-signature list, "Create signature" (`OpenSignatureCreator`), "Import image" (`ImportImageSignature`); picking arms placement exactly as the popup does; each placement increments `signaturesPlaced`. `date` content: "Place today's date" arms the Text tool with today's date (current culture short date) prefilled. When `fieldCount == 0` the `signature` step shows "This document has no form fields to fill."

- [ ] **Step 1: Write the failing tests:** `FillSign_SkipsFieldsWhenNone` (state with `fieldCount=0` starts on `signature`, `VisibleStepCount == 3`), `FillSign_SignatureStepNeedsAPlacement`, `FillSign_CertificatePathEndsOnDone`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~TaskCatalogTests"` - FAIL; implement catalog steps; PASS.
- [ ] **Step 3: Implement** the step content, the `ToolsSign_Click` split and the shared signature list; build; full tests PASS.
- [ ] **Step 4: Manual check** with `Scalpel.Tests/Fixtures` form PDFs and a no-field PDF: field count right, Next field moves page and focuses, signature placed via wizard and via the old popup, date placed, Save writes everything, certificate path produces `-signed.pdf` (use a test PFX), owner-restricted PDF shows the permission refusal in the panel and keeps values.

### Task 11: Make it smaller wizard

**Files:**
- Modify: `Services/Wizards/TaskCatalog.cs` (Shrink steps), `MainWindow.Tools.cs` (split `ToolsCompress_Click`)
- Create: `MainWindow.Wizard.Shrink.cs`
- Test: `Scalpel.Tests/TaskCatalogTests.cs` (extend)

**Interfaces:**
- Consumes: `CompressionEstimate`, `ShrinkLevels`, `RegisterStepContent`, `RegisterRunAction`.
- Produces: Shrink steps `level` (Choose: Small / Balanced / Light touch; `CanContinue` when a level is chosen), `review` (Review), `run` (Run), `done` (Done: "1.4 MB -> 0.4 MB", Save, Save as). `Task<string?> CompressSessionAsync(DocumentSession s, CompressionOptions opts)` is the "do" half of `ToolsCompress_Click` (keeps its log/status/`AdoptTransformedFile` behaviour; returns the error message instead of showing a dialog when called from the wizard; `ToolsCompress_Click` keeps its old dialog path by calling it).
- `level` content: current size; per card "Estimating..." then "About 0.4 MB" from a background estimate: build a sample PDF of `PickSamplePages` pages from `BuildWorkingSourceFile`, compress it with each level's options via `DocnetPageRasterizer` (PdfiumGate rules), `Extrapolate`. Run once per session per document version, cancelled via a `CancellationTokenSource` on tab switch, task switch or document change, and written only into the session captured at start. When `WillGrow`, the card says "May get larger" and the Review step shows the spec's existing note ("Best for scanned or photo-heavy PDFs. Each page becomes an image, so a mostly-text document may not shrink - and can even get larger."). Review where-it-goes line: "Changes this document. Your original file is untouched until you save."

- [ ] **Step 1: Write the failing tests:** `Shrink_NeedsALevelToContinue`, `Shrink_FlowIsLevelReviewRunDone`, `Shrink_RunFailedReturnsToReview`.
- [ ] **Step 2: Run** - FAIL; implement catalog steps; PASS.
- [ ] **Step 3: Implement** the step content, estimate and split; build; full tests PASS.
- [ ] **Step 4: Manual check:** scanned PDF (estimates smaller, result matches roughly), text-only PDF (May get larger + warning), switch tabs mid-estimate (other tab unaffected, estimate restarts on return), cancel during Run, a compress failure shows in the panel and returns to Review.

### Task 12: Docs, changelogs, E2E selectors

**Files:**
- Modify: `docs/system-design.md` (rewrite for Task Home), `docs/UI-REFERENCE.md`, `CLAUDE.md` (Ribbon UI paragraph -> Task Home frame; `AppMode` mentions), `Services/Changelog.cs` (What's New entry), `CHANGELOG.md` (`## [Unreleased]`), `Scalpel.E2E` selectors and flows (`Driver/Assertions.cs` and any ribbon selectors)

- [ ] **Step 1:** Update the docs and both changelogs (user-facing wording, no dashes/emojis).
- [ ] **Step 2:** Update E2E selectors; add flows: Home open, Fill and sign (place signature + save), Make it smaller (choose level + run), rail task switching.
- [ ] **Step 3:** Build the E2E project - 0 errors. **Ask the owner** before running `--suite all --sequential`; report results.
- [ ] **Step 4:** `mockups/redesign-r1/` stays until the owner says otherwise.
