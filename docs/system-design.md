# Scalpel - System Design (Task Home)

> Single source of truth for the current UI. Every layout, component and color change must be
> reflected here, then implemented against these values. The product spec behind it is
> `docs/superpowers/specs/2026-12-04-task-home-redesign-design.md`; the approved visual references are
> `mockups/redesign-r1/3-task-home.html` (stage 1) and `mockups/redesign-r2/stage2-toolbox-panels.html`
> option B (stage 2, the toolbox panels). `docs/DESIGN-SYSTEM.md` still documents the `_Shared.xaml`
> mechanics (fonts, icon map, type scale); its toolbar layout is superseded twice over.

Task Home replaces the Office-style ribbon (mode tabs View / Edit / Pages / Sign, the Quick Access
Toolbar and the Tools menu) with a **task rail**: the user picks what they want to do, and the panel
on the right shows only what that task needs. Two tasks (Fill and sign, Make it smaller) are
step-by-step **wizards**; three (Read and search, Mark up, Organize pages) are **toolboxes**, a set
of tools whose options and results show in the panel; the others show a **command list**. Wizards
and toolboxes keep their full command list under a closed "More". Every command the ribbon, QAT and
Tools menu offered is still reachable, through exactly one task (see `TaskCatalog`), and no stage 2
feature opens a window any more (comments, search, delete confirm, transform and straighten all work
in the panel or on the page). A fresh install opens
in warm **Light + Green**. All three base themes (Dark / Light / High Contrast) and all four accents
(Amber / Red / Green / Cyan) are kept.

---

## 1. Layout

```
+--------------+-----------------------------------------------------------------+
| [S] Scalpel <|  [doc A] [doc B] +                              [panel] _ [] X   |  Row 0  top strip (48 px)
|              +---------+------------------------------------------+------------+
| Home         | pages   |  ( Open | Undo Redo | - 100% + | Page 1 of 3 | Print Save )  | file.pdf   |
|              | sidebar |                document bar (56 px band)  | Step 1 of 3|
| WORK ON THIS |         |                                           | Fill and   |
|  Read        |         |              document canvas              | sign       |
|  Mark up     |         |                                           | (wizard,   |
|  Fill & sign |         |          [ tool pill, when the panel      |  toolbox or|
|  Organize    |         |            is hidden ]                    |  commands) |
| BEFORE SEND  |         |                                           |            |
|  Protect ... |         |                                           | Back  Next |
| (gear)(moon) +---------+-------------------------------------------+------------+
| (new)(i)(kb) | Ready - 3 pages            PORTABLE  Install...  v2.2.1            |  Row 2  status bar (30 px)
+--------------+-----------------------------------------------------------------+
  rail (236 px, 64 collapsed)   sidebar 180 | splitter 6 | canvas * | task panel 300
```

`RootGrid` has two columns (`RailCol` 236 px, or 64 px collapsed, then `*`) and three rows
(48 / `*` / 30). The default window size is 1280 x 800. Under Hebrew and Arabic the whole frame
mirrors through the window's `FlowDirection`: the rail is on the right, the task panel on the left,
and the chevron and panel glyphs flip to point the right way (`ApplyRailCollapsed`,
`ApplyPanelToggleGlyph`). The page canvas itself is pinned left-to-right.

### Task rail (column 0, all rows) - `TaskRail`

- **Brand row** (`RailBrandRow`, a drag area): `RailLogoTile`, `RailBrandText`, and
  `RailCollapseBtn` (collapses the rail to icons; remembered in the `RailCollapsed` setting).
- **Task list** (`RailTaskList`): one `RadioButton` per task (style `RailTaskButton`, group
  `RailTasks`, AutomationId `Rail{TaskId}Btn`), built in code from `TaskCatalog.All` by
  `BuildTaskRail`, under two captions: "Work on this document" (Read and search, Mark up,
  Fill and sign, Organize pages) and "Before you send it" (Protect and black out, Make it smaller,
  Text from a scan (OCR), Stamp and number, Check and export). Home sits above both captions.
- **Footer** (`RailFooterPanel`, style `RailFooterButton`): Settings, Light or dark, What's new,
  About, Keyboard shortcuts.

### Top strip (column 1, row 0) - `TopStripBorder`

The window drag area. Holds the document tab strip (`TabStripHost`: `TabMoreBtn`, `TabScroll` /
`TabStrip`, `TabAddBtn`), the task panel toggle `PanelCollapseBtn` (remembered in the
`TaskPanelCollapsed` setting) and the window buttons (minimize, maximize, close).

### Content (column 1, row 1) - `MainContentGrid`

Columns: page sidebar (`SidebarCol`, 180) | splitter (6) | canvas (`*`) | task panel
(`WizardPanelCol`, 300 or 0).

- **Canvas** (`CanvasBg`): the **document bar band** (`DocBarBand`, 56 px) holds `DocBar`, a
  floating rounded bar (style `DocBarSurface`, inside a `Viewbox StretchDirection="DownOnly"` so it
  shrinks on narrow windows): Open (with its menu), Undo, Redo, zoom out / zoom box / zoom in, the
  "Page X of N" label, Print, Save (with its menu). It is shown only while a document is open.
  Below it the page view (`PagePreviewPanel`), the **Straighten overlay** (`StraightenOverlay`,
  ZIndex 100, collapsed: during a corner pick it covers the page view with the page and the
  `CornerPicker` handles, pinned left-to-right) and the **tool pill** (`ToolPill`, ZIndex 101).
- **Tool pill**: shown when the task panel is hidden (collapsed, full screen) and a tool other than
  Select is armed or a wizard sits on a Tool step. It names the tool (or the step), carries the
  tool's compact options and, during a wizard, the step's primary button (`ToolPillPrimaryBtn`).
- **Task panel** (`WizardPanelBorder`, `WizardBg`): the file name (`FileNameLabel`) and
  `WizardPanelHost`, which shows the active task's wizard, its toolbox, its command list, or the
  "Open a PDF first" card when the task needs a document and none is open.

### Home (columns 0-2 of the content, ZIndex 50) - `HomeView`

Shown for the Home task and whenever no document is open. A greeting by time of day
(`HomeGreeting`), the drop zone (`DropZone`, click to choose, drop files to open each in its own
tab), "Choose files" (`HomeChooseBtn`), four quick tasks (`HomeQuickGrid`: Sign a document,
Combine files, Shrink for email, Add a password) and the recent files (`RecentGrid`, up to 10
cards with a first-page thumbnail and a "Today, 14:02" style time). Thumbnails are rendered at
200 px through `PdfiumGate` + `PinnedDocReader`, cached in memory, and only loaded while Home is
visible. Quick tasks open a file picker and then the matching task; Combine opens every picked
file merged into the first.

### Status bar (column 1, row 2) - `StatusBarBorder`

Status text (click: file size details), the PORTABLE badge and Install button (portable builds
only), the read-only permission badge, and the version label (click: About).

### Motion

Step changes slide the step part in by 14 px, and the task panel slides 24 px toward its outer edge
while it collapses or expands. Both run 200 ms with a `CubicEase` EaseOut, and both are instant when
Windows animations are off (`SystemParameters.ClientAreaAnimation`).

---

## 2. Typography (`_Shared.xaml`)

`FontUI` = **Geist** (then Segoe UI Variable, Segoe UI). `FontIcon` = **Tabler** subset
(`Resources/Fonts/tabler-icons.ttf`, re-subset for Task Home: the rail, command and wizard icons such
as `Ico_Home`, `Ico_Read`, `Ico_MarkUp`, `Ico_Organize`, `Ico_Lock`, `Ico_Compress`, `Ico_Ocr`,
`Ico_Stamp`, `Ico_CheckExport`, `Ico_Check`, `Ico_Sidebar`, `Ico_Theme`, `Ico_WhatsNew`).
Type scale used by the frame: task title 19, step and command titles 13.5, explainers and hints
12 to 13, rail captions 11 (semibold, `TextInk3`), step counter 11.5 (`AccentText`). The older `Fs*`
doubles are still defined for the dialogs and overlays.

---

## 3. Color tokens

Index 0 of `Application.Current.Resources.MergedDictionaries` is the base theme, updated in place
per key. Task Home **adds** the tokens below to every base theme (`Themes/Dark.xaml`, `Light.xaml`,
`HighContrast.xaml`; `ThemeParityTests` checks the three files share one key set). Accent overlays
still override only the 11 accent keys. The old ribbon tokens (`RibbonBg`, `RibbonBand`,
`RibbonGroupLabel`, `RibbonBtnHover`, `ZoomTrack`) were removed (ruling R18); `ChromeBg` /
`ChromeTextDim` still color the status bar and `ChromeText` / `ChromeHover` the window buttons.

### Added tokens

| Token | Role | Dark | Light | High Contrast |
|-------|------|------|-------|---------------|
| `RailBg` | Task rail background | `#211F1B` | `#EDE8DF` | `#000000` |
| `RailItemHover` | Rail, doc bar and footer button hover | `#2D2A25` | `#E5DFD4` | `#1F1F1F` |
| `RailItemActiveBg` | Selected rail task plate | `#302D28` | `#FFFFFF` | `#2A1D00` |
| `RailIconTileBg` | Icon tile behind rail and command glyphs | `#14FFFFFF` | `#8CFFFFFF` | `#1F1F1F` |
| `CanvasBg` | Canvas behind the pages | `#121110` | `#E6E1D8` | `#000000` |
| `CardBg` | Home cards, thumbnails | `#282622` | `#FFFFFF` | `#0A0A0A` |
| `DocBarBg` | Document bar surface | `#2A2824` | `#FFFFFF` | `#0A0A0A` |
| `WizardBg` | Task panel background | `#23211D` | `#FFFFFF` | `#000000` |
| `StepBg` | Step rows, command rows, cards in the panel | `#282622` | `#FFFFFF` | `#0A0A0A` |
| `StepActiveBg` | Current step row, row hover | `#2D2A25` | `#FAF8F4` | `#1F1F1F` |
| `StepActiveBorder` | Current step and options card border (kept for HC) | `#4F4A42` | `#CFC6B8` | `#FFFFFF` |
| `StepNumberBg` | Step number badge | `#36322C` | `#EDE8DF` | `#1F1F1F` |
| `LineSoft` | Hairlines, card borders | `#36322C` | `#E2DBCF` | `#FFFFFF` |
| `LineStrong` | Stronger dividers, drop zone outline | `#4F4A42` | `#CFC6B8` | `#FFFFFF` |
| `TextInk` | Primary text | `#EDE8DF` | `#22262A` | `#FFFFFF` |
| `TextInk2` | Secondary text | `#B8B2A7` | `#5E6468` | `#E0E0E0` |
| `TextInk3` | Captions and hints (4.5:1 on its backgrounds) | `#A49D92` | `#656868` | `#BFBFBF` |
| `TextOnAccent` | Text on an `Accent` fill | `#1A1815` | `#FFFFFF` | `#000000` |
| `ShadowColor` (Color) | Drop shadows of cards and the doc bar | `#000000` | `#322814` | transparent |

The existing surface tokens were retuned to the warm palette (Light: `BgDark #F5F2EC`,
`BgPanel #FDFCF9`, `BgCanvas #E6E1D8`, `BgSidebar #EDE8DF`, `ChromeBg #EDE8DF`).

### Accents

Amber is built into each base theme (no overlay); the other accents are overlays in
`Themes/Accents/`. High Contrast ignores the accent picker (fixed `#FFB000`).

| `Accent` | Amber | Red | Green | Cyan |
|----------|-------|-----|-------|------|
| Dark | `#E3A33B` | `#EF7A68` | `#4CC79F` | `#4FB8C9` |
| Light | `#9C6410` | `#B53A2A` | `#1C8069` | `#1C7A8C` |

Light + Green is the Task Home green (ruling R8: `Accent #1C8069`, darkened from the mockup's
`#1F8A70` so white text reaches 4.84:1; `AccentText #176B57`, which is also the primary button
hover; `AccentDim #E3F2EC`). On the dark accents, text on `Accent` uses `TextOnAccent` (dark).

**Fresh install: Light + Green** (`ThemeMigration.Resolve` fallback). Existing users keep their
persisted Theme / Accent; legacy values (Blood, Greed, Cyanotic) still migrate as before. The rail's
Light or dark button switches Dark to Light, and Light or High Contrast to Dark.

---

## 4. Component styles (`_Shared.xaml`)

| Style | Target | Notes |
|-------|--------|-------|
| `RailTaskButton` | RadioButton | 40 px rail row: 28 px icon tile (glyph from `Tag`) + label. Checked: `RailItemActiveBg` plate with a soft shadow, tile `AccentDim`. Hover `RailItemHover`; keyboard focus ring `Accent`. |
| `RailFooterButton` | Button | 34 x 34 icon button (rail footer, rail collapse, panel toggle). Hover `RailItemHover`. |
| `WizardStepRow` | ToggleButton | A step in the step list: number badge (24 px circle, `StepNumberBg`), title. Current step `StepActiveBg` with an `Accent` badge; done steps show a check. Clicking a done row goes back to it. |
| `WizardChoiceCard` | RadioButton | Choice card on a Choose step: icon tile, title, hint. Checked `AccentDim` + `Accent` border. |
| `WizardPrimaryButton` | Button | 40 px `Accent` fill, `TextOnAccent` text, hover `AccentText`, focus ring. |
| `WizardSecondaryButton` | Button | 40 px outlined (`LineSoft`): Back, Cancel, Save as. |
| `WizardMoreToggle` | ToggleButton | The "More" header above a wizard's or toolbox's command list (collapsed by default). |
| `ToolStripButton` | ToggleButton | One tool of a toolbox icon strip (Read, Mark up): glyph over a short label. Checked: `Accent` border 1.5, `AccentDim` fill, `AccentText`. `Tag="Danger"` keeps `DangerRed` text, also when checked. Keyboard focus is a separate outer `Accent` ring, so focus and selection both show in High Contrast. |
| `ToolOptionsSurface` | Border | The one card under a strip with the selected tool's title, hint and content (`StepBg`, `StepActiveBorder`). |
| `ActionRowButton` | ToggleButton | One row of a grouped action list (Organize): icon tile, title, hint line. Checked (open) `AccentDim` + `Accent` border; disabled rows dim; focus ring. |
| `PanelGroupCaption` | TextBlock | The small caption over a group of action rows ("Arrange", "Fix"). |
| `TaskCommandButton` | Button | Command row: icon tile, title, hint (danger rows in `DangerRed`). The armed tool's or shown layout's row is marked `AccentDim` + `Accent`. |
| `DocBarSurface` | Border | The floating document bar: `DocBarBg`, `LineSoft` border, shadow. |
| `DocBarButton` | Button | 32 x 32 icon button on the document bar. |
| `WizardLinkButton` | Button | A wrapping text link in the wizard panel (Fill and sign's certificate link): `AccentDim` wash on hover, `Accent` ring on keyboard focus. |
| `HomeQuickCard` | Button | Home quick task card: `AccentDim` icon tile, title, subtitle; shadow on hover. |
| `HomeRecentCard` | Button | Home recent card: 150 px page thumbnail on `CardBg`, file name, time. |
| `DocumentTab`, `DocumentTabClose`, `DocumentTabRoundButton` | Border / Button | Document tab chips in the top strip (unchanged behavior). |

Still used: `ChromeButton` / `ChromeCloseButton` (window buttons), `DarkComboBox` (zoom box, form
fields), `SettingsSectionToggle`, `ScrollingContextMenu`, the `Studio*` dialog styles, and the
implicit `ScrollBar` / `ContextMenu` / `MenuItem` / `Separator` styles. The ribbon-era styles
(`QatButton`, `RibbonTab`, `RibbonButton`, `RibbonToggle`, `StudioModeTab`, `StudioModeTabButton`,
`StudioToolToggle`, `StudioPill`, `StudioSwatch`) and the `Grp_*` captions were removed (ruling R18).
`DocBarButton`, `RailFooterButton` and `DocumentTabRoundButton` use their ToolTip as their UI
Automation name, so a screen reader says the command, not the icon glyph.

---

## 5. Code-behind contract

The frame lives in `MainWindow.TaskRail.cs` (rail, panel, document bar, tool pill),
`MainWindow.Wizard.cs` (the wizard renderer), `MainWindow.Toolbox.cs` (the toolbox renderer),
`MainWindow.Home.cs`, one file per wizard (`MainWindow.Wizard.FillSign.cs`,
`MainWindow.Wizard.Shrink.cs`) and one per toolbox's content (`MainWindow.ReadPanel.cs`,
`MainWindow.Comments.cs` for Mark up's Comments and Clear markup, `MainWindow.OrganizePanel.cs`;
Mark up's drawing options, Add image and Measure are registered in `MainWindow.Toolbox.cs`). The
model is WPF-free and unit tested, in `Services/Wizards/`.

### Tasks and commands

- **`TaskCatalog`** (`Services/Wizards/TaskCatalog.cs`): `TaskCatalog.All` is the rail, in order.
  The types (`TaskId`, `TaskDefinition`, `StepKind`, `RailGroup`) are in `Services/Wizards/WizardModel.cs`.
  Each `TaskDefinition` has an `Id` (`TaskId`), a rail `Group`, `TitleKey` `Str_Task_{Id}_Title`,
  `ExplainerKey`, `Icon`, `NeedsDocument`, `Steps` (empty unless a wizard), and for a toolbox
  `Tools`, `Layout` and `DefaultToolId` (see "The toolbox engine").
  `TaskCatalog.Commands(id)` is the task's command list; a `CommandEntry.Id` is the **name of the
  existing click handler** (for example `ToolsCompress_Click`), and its strings are
  `Str_Cmd_{stem}_Title` / `_Hint`. Every handler appears in exactly one task. `ForLegacyMode`
  maps old ribbon mode names to tasks.
- **`SetTask(TaskId)`**: makes the task active for the shown document (`DocumentSession.Wizards.
  ActiveTask`, and `LastDocumentTask` for non-Home tasks), checks its rail button and re-renders the
  frame (`RefreshTaskView`). Entering Fill and sign re-counts the form fields (ruling R2).
  `ShowHome()` is `SetTask(TaskId.Home)`. `ShowTaskPanel(bool)` shows or hides the panel.
- **`RunCommand(string handlerId)`**: runs the handler a command row (or a frame button) names,
  exactly as its old button did. It is refused with the "busy" toast while `_longOps.IsBusy`, and
  returns false for an unknown id. A new command = a handler + a `RunCommand` entry + a `Cmd(...)`
  line in the task's list + its `Str_Cmd_*` strings in every locale.
- **Command row automation ids**: `Cmd_{stem}` (for example `Cmd_ToolsCompress`), except rows that
  replace an old ribbon button, which keep its name as their AutomationId (`ToolSelectBtn`,
  `ToolTextBtn`, `ToolHighlightBtn`, `ToolDrawBtn`, `ToolLineBtn`, `ToolImageBtn`, `ToolCropBtn`,
  `ToolSignatureBtn`, `ViewSingleBtn`, `ViewContinuousBtn`, `ViewTwoPageBtn`, `ViewGridBtn`,
  `ViewFitBtn`; `LegacyAutomationIds`). In a toolbox, the legacy name of a tool that has a toolbox
  button (the Mark up drawing tools, Crop; `ToolLegacyHandlers`) moves onto that button, and its
  More row becomes `Cmd_{stem}` (`Cmd_ToolText`, `Cmd_ToolCrop`), so no id appears twice. Rows also
  carry their localized title as UIA Name.
- **Per-document state**: the task and every wizard's state live on the session
  (`DocumentSession.Wizards`, a `WizardSessionState`), so each tab keeps its own task and wizard
  progress across tab switches.
- **Tool shortcuts** (ruling R10): a tool key arms the tool and shows the task that lists it
  (`TaskForTool`: Signature is under Fill and sign, Crop under Organize, the rest under Mark up),
  and the toolbox strip marks it. Ctrl+F shows Read with Find text and focuses its box
  (`ShowReadSearch`).
- **Esc** (owner ruling, stage 2): leaves full screen; else cancels an open Straighten corner pick;
  else puts an armed tool down (Select) and keeps the current task; else does nothing and leaves the
  key to the focused control. **Esc never closes the window.**

### The wizard engine

Model (`Services/Wizards/`):

- `WizardStep`: `Id`, `Kind` (`StepKind`: `Choose`, `Form`, `Tool`, `Pages`, `Review`, `Run`,
  `Done`, `Custom`), `TitleKey`, `HintKey`, `Choices` (`WizardChoice`), `Fields` (`ToolField`),
  `CanContinue`, `Skip`, `PrimaryKey` (the primary button's label on this step).
- `WizardState`: the task, `StepIndex`, `Values` (a string dictionary every input writes into),
  `IsRunning`, `Error`; `Next`, `Back`, `SkipHiddenSteps`, `BeginRun`, `RunSucceeded` (on to the next
  Done step), `RunFailed` (back to the Review step, with the error), `Reset`.
- `WizardView`: every decision the renderer makes (listed steps, counter, footer buttons, primary
  label and enabled state, what the primary does: `PrimaryOutcome` None / Moved / StartRun /
  Restart). Unit tested.

Renderer (`MainWindow.Wizard.cs`): **`RenderWizard(WizardState)`** rebuilds the panel from the
state every time: step counter ("Step 1 of 3"), task title and explainer, the step list with the
current step's body opened under its row, the armed tool's options, the error banner, the task's
command list under a collapsed "More" toggle (ruling R1), and the footer (Back or Cancel, and the
primary). It only draws the shown document's wizard for the shown task. Tasks plug in through
three hooks, all keyed by `TaskId`:

- **`RegisterStepContent(task, stepId, build, teardown = null)`**: what a Custom, Tool, Pages,
  Review, Run or Done step shows (and, on a Choose or Form step, content above its cards or fields;
  a Choose step with content shows it instead of the default cards). `build` runs on every render.
  **Teardown contract**: before every re-render, and whenever the panel stops showing the wizard
  (another task, Home, a tab switch, the document closing), the renderer calls `teardown(state,
  content)` and then disposes the content if it is `IDisposable`. On a tab switch it runs from
  `DeactivateSession`, before `_s` changes. It runs on the UI thread, exactly once per built
  content; exceptions are logged (`wizard.content.teardown_fail`) and swallowed. Step content must
  unsubscribe every long-lived handler there.
- **`RegisterRunAction(task, run)`**: the work of the task's Run step, returning null on success or
  the error text. **The renderer owns `_longOps`** (ruling R3): it calls `BeginRun`, holds the long
  operation gate while it awaits `run` with the session the run started in, then calls
  `RunSucceeded` / `RunFailed` on that session's state. The run action must not take `_longOps`
  itself. The overload with a `CancellationToken` adds a Cancel button; a cancelled run goes back
  with no error.
- **`RegisterStepPrimary(task, stepId, action)`**: work the primary button does on a step before the
  wizard moves on (Save on Fill and sign's review, the permission check on Make it smaller's
  review). Return false to stay on the step.
- **`OnWizardValuesChanged(state)`**: call after code outside the panel changed the state's values
  (a signature placed, an estimate arrived); it re-checks the primary button and the tool pill.
  Call `RenderWizard` instead when the step's content must change.

**Adding a wizard**: give the task `Steps` in `TaskCatalog` with `WithSteps(...)`; add its strings
(`Str_Task_*`, step titles and hints) to every locale; write a `MainWindow.Wizard.<Name>.cs` partial
with a `Register<Name>Wizard()` that calls the hooks above; call it from `InitTaskFrame`; and give
any new step content AutomationIds. Keep the decisions in the model or in `WizardView` so they can
be unit tested.

### The two wizards

- **Fill and sign** (`MainWindow.Wizard.FillSign.cs`): fields (skipped when the document has none)
  > signature (needs one placed) > date > review (primary Save) > done. The "Advanced: sign with a
  digital certificate" link switches to the certificate path: options > identity > run
  (`SignWithCertificateAsync`) > done, which saves a new signed file.
- **Make it smaller** (`MainWindow.Wizard.Shrink.cs`): level (Small, Balanced, Light touch, each
  with a background size estimate) > review > run (cancellable, `CompressSessionAsync`) > done.
  Ruling R15: a result that is not smaller is thrown away and the document is left as it was; the
  done step says so and offers no save.

### The toolbox engine

A toolbox is the second panel shape next to steps (stage 2): a set of tools, one of which can be
selected, with the selected tool's options or results shown in the panel.

Model (`Services/Wizards/`, WPF-free, unit tested in `ToolboxModelTests` and `ToolboxViewTests`):

- `PanelLayout { Steps, IconStrip, ActionList }` on `TaskDefinition.Layout`. `IconStrip`: a grid of
  icon buttons (four per row) with one options surface under it (Read, Mark up). `ActionList`:
  grouped rows, the open row's content right under it (Organize pages).
- `ToolboxTool(Id, TitleKey, HintKey, Icon, ShortcutText, Danger, GroupKey, ArmsCanvasTool)`; the
  task's list is `TaskDefinition.Tools` (`IsToolbox` when non-empty), set with `WithTools(...)` in
  `TaskCatalog`. Strings: `Str_Tool_{Task}_{toolId}_Title` / `_Hint`, group captions `Str_Org_Group_*`,
  footer tip `Str_Toolbox_{Task}_Tip`. `TaskCatalog.ToolFor(task, id)` looks one up.
- `WizardState.SelectedToolId` / `SelectedTool`, starting at `TaskDefinition.DefaultToolId` (Read:
  `search`; Mark up and Organize: none). `SelectTool(id)` (null deselects, an unknown id changes
  nothing) and `ClearArmedTool()` (deselects only a tool with `ArmsCanvasTool`). The state is per
  session, so each tab keeps its own selected tool.
- `ToolboxView`: every decision the renderer makes: `StripColumns`, `NextIndex` (arrow keys, mirrored
  for right-to-left), `ToolForCanvasTool` / `CanvasToolName` (which tool arms which `EditTool`),
  `Activate` (`Arm`, `PutDown`, `Select`, `Deselect`, `Keep`), `PutsDownCanvasToolFirst`,
  `SyncToCanvasTool` and `PutsDownCanvasToolOnSwitch` (tab switches, below), `TipKey`.

Renderer (`MainWindow.Toolbox.cs`): **`RenderToolbox(WizardState)`** rebuilds the panel from the
state every time: title and explainer, the strip or the grouped rows, the selected tool's content,
the footer tip and the command list under "More" (ruling R1). `RenderTaskPanel` calls it for a
toolbox task with a document; `RefreshToolbox(session)` redraws only when that session's toolbox is
on screen. Strip buttons and rows are toggles (`ToolStripButton`, `ActionRowButton`) whose peer also
answers Invoke; AutomationId `Tool_{TaskId}_{toolId}` (or the legacy name, see above), UIA Name =
the localized title, HelpText = the hint. Tasks plug in through these hooks, all keyed by `TaskId`
and registered from `InitToolbox` (called by `InitTaskFrame`):

- **`RegisterToolContent(task, toolId, build, teardown = null)`**: what a tool shows, built on every
  render (in the options surface, or under its row). The id `ToolboxHeaderId` (`"@header"`) is content
  drawn above an action list (Organize's selection bar). **Lifetime**: the same contract as
  `RegisterStepContent`: before every re-render and whenever the panel stops showing the toolbox
  (another task, Home, a tab switch from `DeactivateSession` while `_s` is still the content's own
  session), `teardown(state, content)` runs exactly once and an `IDisposable` content is disposed;
  exceptions are logged (`toolbox.content.teardown_fail`). Content must drop its references to
  on-screen controls there (Read's search box, the outline tree, the Measure readout) and must never
  show another document's data: closures capture `var s = _s` and check `ReferenceEquals(s, _s)`.
- **`RegisterToolAction(task, toolId, action)`**: a one-click tool. A click, Enter or Space runs the
  action at once (refused with the busy toast while `_longOps.IsBusy`, the canvas tool put down first
  where `PutsDownCanvasToolFirst`) and the tool is never selected (Organize's Move earlier / later,
  Rotate left / right).
- **`RegisterToolRowState(task, state)`**: for an action list, asked for every row on every render:
  `ToolRowState(Enabled, Hint)`. A disabled row shows folded and its hint says why (Organize uses
  `OrganizeAvailability`: nothing selected, the first or last page, every page selected).
- A tool with no registered content shows the drawing options for Highlight, Add text, Draw and Line
  (`_toolOptionsSlot`, filled by `RefreshToolOptions` without its card), nothing for another arming
  tool (Crop), and the `ToolPlaceholder` text otherwise.

Tools and the canvas: a tool with `ArmsCanvasTool` is selected exactly while its canvas tool is in
hand. `ActivateTool` maps a click through `ToolboxView.Activate` to `SetTool(kind)` (via
`CanvasToolFor`) or `SetTool(Select)`, and `SetTool` ends with `SyncToolboxToTool`, so a tool armed
any other way (shortcut, tool pill, More row, context menu, Esc) marks or unmarks the strip too.
On a tab switch the armed canvas tool is window-wide: `BindSessionToUi` asks
`PutsDownCanvasToolOnSwitch`, which puts it down when the incoming tab has a panel tool of the
owning task picked (Comments, Clear markup, an Organize row) and otherwise marks it on the incoming
strip. Tool clicks are refused while a long operation runs. Every handler is still a
`RunCommand` entry: the panels call the same "do" methods the More rows' handlers call, and the
handlers keep their old behaviour (the More rows' Delete and Transform still use their dialogs).

**Adding a toolbox tool**: add a `ToolboxTool` to the task's list in `TaskCatalog` and its
`Str_Tool_*` strings to every locale; register its content, action or row state from the task's
`Init...` method; give its controls AutomationIds; add the strip button (and any always-shown panel
control) to `Scalpel.E2E/Catalog/Catalog.cs`, which `CatalogTests` checks. Keep the decisions in the
model or in `ToolboxView` so they can be unit tested.

### The three toolboxes

- **Read and search** (`MainWindow.ReadPanel.cs`, icon strip): Find text (search as you type with a
  short pause, previous / next, a counter, and a result list with one row per match and the words
  around it, Hebrew and Arabic in reading order; highlights on the page in every layout), Outline
  (the bookmark tree), Page layout (the four layout cards plus Fit width / Whole page) and Rotate
  view (`DocumentSession.ViewRotation`, a `LayoutTransform` on the page area: display only, never
  saved, reset on every reload). Search state is per session (`SearchQuery`, results kept fresh per
  document and query); `SearchService` returns one `SearchHit` per match (`SearchResult.Hits`,
  snippets from `SearchSnippet`).
- **Mark up** (`MainWindow.Toolbox.cs`, `MainWindow.Comments.cs`, icon strip): Highlight, Add text,
  Draw, Line, Add image, Comments, Measure, Clear markup. Comments edits the notes reviewers left in
  the panel (pending edits in a `CommentEditSet` on `DocumentSession.CommentEdits`, applied through
  the unchanged `ApplyCommentEdits`, dropped with a message on a tab switch); Clear markup asks in
  the panel before `ClearPageMarks` (the page context menu's Clear opens it too); Measure keeps the
  last reading per session (`DocumentSession.LastMeasurement`).
- **Organize pages** (`MainWindow.OrganizePanel.cs`, action list): a selection bar, then Arrange
  (Move earlier / later and Rotate on the whole selection, Delete with an in-panel Keep / Delete card
  bound to the exact selection, `DocumentSession.OrganizeDeleteConfirm`), Add, extract or merge
  (Insert blank page, Combine files, Extract pages) and Fix (Crop, Straighten, Rotate, scale, flip
  with its fields in the panel, `TransformOptions`). Entering Organize switches the view to Grid and
  leaving restores the layout, zoom and fit from before (`ViewModeBeforeOrganize`,
  `ZoomBeforeOrganize`, `FitModeBeforeOrganize`), unless the user picked a layout meanwhile; arming
  Crop shows the single page and putting it down goes back to Grid. Grid tiles select pages with
  click, Ctrl and Shift (`PageSelectionModel`, anchor `GridSelectionAnchor`) and get an `Accent`
  outline. **Straighten** happens on the page: Start renders the page into `StraightenOverlay` with a
  `CornerPicker` (four handles, `CornerPickerMath` for defaults, clamping and the convexity check);
  Apply runs the unchanged `PerspectiveWarp` under `_longOps`; Esc, Cancel, another row, task or tab,
  or a page reload ends the pick (`DocumentSession.StraightenPick`).

The Comments window (`CommentsWindow`) and the Straighten window (`StraightenWindow`) were removed.

### Other contracts kept from before

- Zoom: `ZoomBox` (looked up by `FindName("ZoomBox")`), `ZoomOutBtn`, `ZoomInBtn`,
  `ZoomBox_SelectionChanged`, `SyncZoomBox`.
- `SetTool` and `SetViewMode` still drive the tools and layouts; the command rows show the active
  one (`HighlightActiveCommands`).
- The tool options (text size and color, highlight and draw swatches) render into the task panel's
  options slot (`ToolOptionsCard`; in Mark up's toolbox without the card, inside the options
  surface) or into the tool pill, never as floating bars.

---

## 6. Brand and assets - what lives where

### Logo / icon

The app icon matches the Clinical language it was designed with: a **steel Fluent squircle**
holding a tilted white document, with a **scalpel whose cutting edge glows surgical red**
(steel `#2C3A4C` + red `#E11D38` + paper). A **simplified glyph** (steel tile + page + one bold
diagonal, steel handle into a red edge) is substituted at small sizes (56 px and below) so the mark
stays legible in the taskbar and alt-tab. Task Home did not change the icon.

**Pipeline (`branding/` is the source of truth):**

| File | Purpose |
|------|---------|
| `branding/scalpel-icon.svg` | Vector source: the full mark (used above 56 px) |
| `branding/scalpel-glyph.svg` | Vector source: the simplified small-size glyph (56 px and below) |
| `branding/scalpel-master-1024.png` | 1024 raster of the full mark (Pillow cannot read SVG, so this is rendered from the SVG and committed) |
| `branding/scalpel-glyph-master-1024.png` | 1024 raster of the glyph |
| `branding/scalpel_logo.py` | Generator: slices both masters into every asset and (with `--export`) deploys them |
| `branding/scalpel.ico`, `scalpel-1024.png`, `tiles/`, `preview_*.png` | Generated outputs and QA previews |

**Regenerate:** edit a `.svg`, re-render its `*-master-1024.png` with headless Chrome
(`--default-background-color=00000000 --window-size=1024,1024 --screenshot=...`, pointing at a
1024 wrapper such as `design-mockups/logo/master.html` / `glyphmaster.html`), then run
`python branding/scalpel_logo.py --export` from the repo root.

**Deployed destinations (written by `--export`):**

| Location | Asset(s) | Used by |
|----------|----------|---------|
| `Resources/scalpel.ico` | multi-res `.ico` (16/24/32/48 = glyph, 64/128/256 = full) | EXE icon (`<ApplicationIcon>` in `Scalpel.csproj`) + WPF window icon (`MainWindow.xaml` `Icon=`) |
| `packaging/Assets/Square44x44Logo.png` ... `Square310x310Logo.png`, `StoreLogo.png`, `Wide310x150Logo.png`, `SplashScreen.png` | MSIX tiles (44 / 50 use the glyph; 71+ use the full mark) | the MSIX/Store package (`packaging/AppxManifest.xml`) |
| `store-assets/StoreListingLogo_300x300.png` | 300 x 300 Store listing logo | Microsoft Store listing |

### Screenshots

`store-assets/screenshots/*.png`: six **1920 x 1080** PNGs of the ribbon design across themes
(`01-view-light`, `02-edit-dark`, `03-pages-light`, `04-sign-dark`, `05-highcontrast`,
`06-grid-green`), rendered with headless Chrome from the theme-parametrised
`design-mockups/store/shot.html`; content kept in the top two-thirds, no marketing text (per
`docs/MS-STORE-REQUIREMENTS.md`). They still show the ribbon and need re-shooting for Task Home.

### Design references

Non-shipping HTML references (kept for comparison, not built into the app):
- `mockups/redesign-r1/` - the Task Home round (`3-task-home.html` is the approved direction).
- `mockups/redesign-r2/stage2-toolbox-panels.html` - the stage 2 toolbox panels (option B, the icon
  strip, chosen 2026-12-05; its Organize panel is the one built).
- `design-mockups/5-ribbon-clinical.html` - the previous ribbon UI reference.
- `design-mockups/store/shot.html` - theme-parametrised screen used to render the store screenshots.
- `design-mockups/logo/` - `concepts.html` (the 3 logo directions), `chosen.html`, `master.html`,
  `glyph.html`, `glyphmaster.html`, `icon300.html` (icon render wrappers).
