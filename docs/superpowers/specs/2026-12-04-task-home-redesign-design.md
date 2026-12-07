# Task Home redesign - design

Date: 2026-12-04. Status: draft, awaiting approval.
Visual reference: `mockups/redesign-r1/3-task-home.html` (chosen from three round-1 mockups).

## 1. Intent

The owner finds the current "Clinical" ribbon UI **not easy, not modern, and cold**. Scalpel has no brand to protect, so the look can change completely. The goal is a main window that a non-technical person can use by starting from **what they want to do** ("sign this", "make it smaller", "black out my ID number"), with the app walking them through it, in a warm, calm, modern style.

Success looks like: someone who has never opened Scalpel can sign a lease, shrink a file for email, or password-protect a PDF without hunting through menus or reading help.

## 2. Goals, non-goals, anti-goals

**Goals**
- Replace the title bar + ribbon tab strip + ribbon band with: a **left task rail**, the existing **document tab strip** at the top, and a **right-hand wizard panel** for the selected task.
- Every task is a **real step-by-step wizard** (owner's choice, option 2), driven by **one data-driven wizard engine** (owner's choice, approach 1).
- A **Home** screen (replaces today's empty-state drop zone): drop zone, quick tasks, recent files.
- A **warm visual language**: warm stone/cream neutrals, Geist, soft radii, green accent by default.
- Every existing feature stays reachable.

**Non-goals**
- No change to PDF behaviour: services (`PdfCompressionService`, `RedactionService`, `PdfEncryptionService`, OCR, signing, etc.), the open fallback chain, save/burn pipeline, tabs/session model, PDFium threading.
- No change to the Settings, About, What's New, Shortcut overlays beyond restyling via tokens and moving their entry points to the rail footer.
- No new PDF features.

**Anti-goals (a failure even if it technically works)**
- Losing a feature, or burying one so deep it is effectively gone.
- Frequent users becoming slower: all keyboard shortcuts keep working, and the wizard panel can be collapsed.
- Breaking RTL (Hebrew/Arabic), High Contrast, or any of the 9 locales (a missing string key blanks text in that language).
- A wizard result landing in the wrong document tab (the `_longOps` gate rules still apply).
- A wizard that is just a popup in disguise.

## 3. Constraints (from the codebase)

- WPF, .NET Framework 4.8, code-behind `MainWindow` split into partials; no MVVM framework. New UI behaviour goes in new/matching partial files, not the core.
- Per-document state lives on `DocumentSession`; wizard state that belongs to a document (current task, current step, entered values) goes there, not on `MainWindow`.
- Themes: index 0 = base theme dict (Dark/Light/HighContrast, identical key sets), accent overlays (identical 11-key sets), index 1 = strings, index 2 = `_Shared.xaml`. New tokens must be added to every base file; new strings to every locale file.
- Tabler icon font is a ~39-glyph subset; new icons need re-subsetting (`python -m fontTools.subset`).
- `ShowToolForm` (Tools.cs:151) with `ToolField` (Text/Int/Password/Combo/Check) is today's shared input form; most tool handlers mix "ask" and "do" in one method.
- E2E harness (`Scalpel.E2E`) drives the UI; it must be updated for the new layout. Running E2E needs the owner's go-ahead each time.
- `SetMode`/`AppMode` callers: AppMode.cs:34, KeyboardShortcuts.cs:319/337/357, Tabs.cs:746, MainWindow.xaml.cs:278, ScreenshotHarness.cs:62. `ModePanel*` only in AppMode.cs + XAML.

## 4. Approaches considered

| Approach | Trade-off | Decision |
|---|---|---|
| **1. One wizard engine, tasks as data** | One renderer draws every task; tool handlers are split into "ask" (replaced by wizard steps) and "do" (reused). Consistent look, least code, cheap to add tasks. Less freedom for one-off layouts (mitigated by a "custom content" step type). | **Chosen by owner.** |
| 2. Hand-built XAML panel per task | Fully tailored per task, but ~9x layout code and visual drift over time. | Rejected. |
| 3. Panel launches today's popups | Cheapest, but not a wizard; contradicts the goal. | Rejected. |

Earlier choices by the owner: mockup direction 3 "Task Home" (over "Warm Studio" and "Floating Canvas"); real wizards for every task (over task-scoped command lists, or lists first and wizards later).

## 5. The layout

```
┌──────────────┬───────────────────────────────────────────────┬──────────────┐
│ ▣ Scalpel    │ [Lease 2027.pdf ●][Invoice.pdf][+]      - □ x │              │
│              ├───────────────────────────────────────────────┤ STEP 2 OF 3  │
│ ⌂ Home       │          ( ↶ ↷ | - 100% + | Page 2/6 | ⎙ ⤓ )  │ Fill & sign  │
│ WORK ON IT   │                                               │ ┌──────────┐ │
│  Read/search │                ┌───────────┐                  │ │✓ Fields  │ │
│  Mark up     │  page sidebar  │   page    │                  │ │2 Sign    │ │
│ >Fill & sign │  (collapsible) │           │                  │ │3 Date    │ │
│  Organize    │                └───────────┘                  │ └──────────┘ │
│ BEFORE SEND  │                                               │              │
│  Protect     │                                               │ [Back][Next] │
│  Smaller     │                                               │              │
│  OCR ...     │                                               │              │
│ ⚙ ☼ ✦ ?      │ status bar (kept, restyled)                   │              │
└──────────────┴───────────────────────────────────────────────┴──────────────┘
```

- **Task rail** (left, ~236px; collapsible to an icon-only ~64px strip): logo, Home, two captioned groups of tasks, footer icons (Settings, theme quick toggle, What's New, Shortcuts/About).
- **Top strip**: the existing document tab strip (logic unchanged) plus window controls; the strip is the drag area.
- **Floating document bar** over the canvas top: Undo, Redo, zoom out/level/in, page X of N, Print, Save (Save shows the dirty state). Replaces the old Quick Access Toolbar and status-bar zoom cluster.
- **Content**: existing page sidebar + canvas, unchanged in behaviour.
- **Wizard panel** (right, ~300px; collapsible): header (step counter, task title, one-line explainer), the current step's content, footer with Back / primary action.
- **Status bar**: kept for status text, portable badge, permissions notice; zoom moves to the document bar.
- **RTL**: the whole frame mirrors (rail on the right, wizard on the left), as it does today via `FlowDirection`.
- **No document open**: the canvas area shows Home; tasks that need a document show a short "Open a PDF first" state with an Open button.

## 6. Visual language

- Tokens from the mockup for **Light**: background `#F5F2EC`, rail `#EDE8DF`, card `#FFFFFF`, canvas `#E6E1D8`, line `#E2DBCF`, ink `#22262A` / `#5E6468` / `#979A99`, accent green `#1F8A70` (hover `#176B57`, wash `#E3F2EC`).
- **Dark**: a warm dark counterpart (warm charcoal, not blue-grey). **High Contrast**: keeps its fixed palette, gets the new layout.
- Accents: keep the accent picker; **Green becomes the default** and is retuned to the mockup green; Amber/Red/Cyan are retuned to sit on warm neutrals.
- Fresh install defaults to Light + Green. Existing users keep their saved theme and accent (no forced migration).
- Geist throughout; radii 10-14px; soft shadows; minimum text size stays 10, body 13-13.5.
- Motion: panel and step changes slide/fade in ~200ms ease-out; respects reduced-motion (SystemParameters client-area animation off -> instant).
- `docs/system-design.md` is rewritten to describe this design (it is the UI source of truth).

## 7. The wizard engine

A WPF-free model (unit-testable, linked into `Scalpel.Tests` like other services) plus one WPF renderer.

**Model** (`Services/Wizards/`): `TaskDefinition` (id, title, explainer, icon, rail group, `NeedsDocument`, steps) -> `WizardStep` (title, hint, kind, fields, `CanContinue` predicate, optional `Skip` predicate) -> step kinds:
- `Choose` - pick one of several cards (e.g. which protection, which compression level).
- `Form` - fields; reuses the `ToolField` kinds (Text, Int, Password, Combo, Check) so today's form definitions move over almost unchanged.
- `Tool` - arms an interactive canvas tool (highlight, draw, place signature, mark black-out areas, OCR region, crop corners) and shows that tool's options inline (replacing the floating DrawBar/TextBar for wizard use) plus live progress (e.g. "3 areas marked").
- `Pages` - pick a page range or use the page sidebar selection.
- `Review` - a plain summary of what will happen, including **where the result goes** ("changes this document - your original file is untouched until you save" vs "saves a new file next to the original"). Document-level operations are not on the undo stack today (`AdoptTransformedFile` resets session content); this redesign does not add that, so the wording must not promise undo.
- `Run` - runs the action with progress and Cancel inside the panel (takes `_longOps` when the action is long), then a `Done` state with next-step buttons (Save, Open the new file, Do another).
- `Custom` - an escape hatch for content that is not a form (Comments list, Compare result, Preflight report).

**Actions**: each tool handler is split into a pure "do" method that takes an options object (e.g. `CompressOptions`, `ProtectOptions`) and the existing click handler, which keeps working for shortcuts/context menus by building the same options. The wizard calls the "do" method. No service code changes.

**State**: wizard state (task id, step index, values) is stored on `DocumentSession`, so switching tabs keeps each document's half-finished wizard.

## 8. The tasks

Rail order. "Doc" = needs an open document.

**Home** - drop zone (open one or several files as tabs), quick task cards (Sign a document, Combine files, Shrink for email, Add a password - each opens the file picker then the task), Recent files (name, folder, **last-opened time**, first-page **thumbnail**). Recent storage gains a timestamp per entry; thumbnails are rendered on demand through `PdfiumGate` when Home is shown and cached in memory only.

*Work on this document*
1. **Read and search** (Doc) - toolbox-style: Search (find with result list), Outline, Page layout (Single/Continuous/Two-page/Grid), Rotate view, Fit. No Run step.
2. **Mark up** (Doc) - toolbox-style `Tool` steps: Highlight, Add text, Draw, Line/arrow, Image, Comments (the CommentsWindow content moves into a `Custom` step), Measure, Clear all marks. Each tool's options live in the panel.
3. **Fill and sign** (Doc) - Step 1 Fill fields ("N fields found", next/previous field, "Fill from a photo/scan" = form OCR; skipped with a note if the document has no fields). Step 2 Place signature (saved signatures, draw/type a new one). Step 3 Add the date (optional, places today's date as text next to the signature). Step 4 Review and save. An "Advanced: digital certificate signature" path runs today's certificate-signing flow (source, timestamp, visible position, reason, LTV) as `Form` steps and saves a `-signed.pdf`.
4. **Organize pages** (Doc) - switches to Grid view; actions on the selection: Reorder (move up/down/drag), Rotate, Delete (with confirm in-panel), Insert blank page, Merge another file, Extract selected pages to a new file, Crop, Straighten a photographed page (StraightenWindow content as a `Tool`/`Custom` step), Transform (rotate/scale/flip/resize, with page range).

*Before you send it*
5. **Protect and black out** (Doc) - `Choose`: Black out text (mark areas with the black-out tool, review the count, Run - removes for good), Remove hidden info (metadata sanitize), Add a password (password, confirm, allow printing, allow copying -> saves `-protected.pdf`), Remove password (if the file has one).
6. **Make it smaller** (Doc) - `Choose` Small / Balanced / Light touch (today's High/Medium/Low) showing the current size and an **estimated size per level** (from a background trial compression of a few sample pages, or the whole file if small); Run; Done shows before/after size.
7. **Text from a scan (OCR)** (Doc) - `Choose`: Make the whole document searchable, Copy text from pages to clipboard, Copy text from an area, Save the text as .txt/.md. Language + quality are a `Form` step (today's OCR language settings). Tessdata download prompt moves in-panel.
8. **Stamp and number** (Doc) - `Choose`: Page or Bates numbers (mode, text, position, start, digits), Watermark (text, position, opacity, size, rotation, optional image), Document info (title, author, subject, keywords, creator).
9. **Check and export** (Doc) - `Choose`: Preflight check (report as `Custom`), Compare with another file (pick file, Run, result as `Custom`), Flatten to a new file, Export pages as images (format, colour, DPI, folder), Print (opens today's print preview).

Keyboard shortcuts that today switch ribbon modes map to the nearest task (View -> Read and search, Edit -> Mark up, Pages -> Organize pages, Sign -> Fill and sign). Tool shortcuts (V/T/H/D...) keep working and open Mark up with that tool selected.

## 9. Testing

- Unit tests (xUnit, `Scalpel.Tests`) for the wizard model: step navigation, `CanContinue`/`Skip`, per-session state, Review text, and each task definition's structure.
- Unit tests for each split "do" method's options mapping.
- Theme key-set parity tests and locale key-parity tests (all 9 locales have every new key).
- E2E harness updated for the new layout (selectors), plus new flows: Home open, Fill and sign, Make it smaller, Protect with password. Run only with the owner's go-ahead.

## 10. Rollout

Staged, each stage shippable:
1. **Frame**: new tokens + themes, task rail, top tab strip, document bar, wizard panel shell, Home screen (with recent timestamps + thumbnails), shortcut remap; the ribbon removed. Engine + **Fill and sign** + **Make it smaller**.
2. **Mark up**, **Read and search**, **Organize pages**.
3. **Protect and black out**, **Text from a scan**, **Stamp and number**, **Check and export**.

Until a task's wizard lands, its rail entry shows a simple list of that task's existing commands (calling today's handlers), so nothing is unreachable between stages.

Every stage: What's New entry (`Services/Changelog.cs`), `CHANGELOG.md` under Unreleased, `docs/system-design.md` + `docs/UI-REFERENCE.md` updated, all 9 locales.

## 11. Calls made during design review (Claude's calls, owner to check)

1. **Home is a view, not a tab.** Selecting Home hides the active document and shows Home in the canvas area; the session underneath is untouched (scroll, zoom, wizard state kept) and comes back when a document tab or task is selected. `TabListModel`, `_s` and tab restore are not changed. With no tabs open, Home is shown automatically.
2. **Document-level results** keep today's behaviour exactly: compress, OCR, black out, sanitize, numbering, watermark, transform and page operations change the working copy (original untouched until Save, no undo); protect, certificate sign, extract pages, flatten and export write new files. The Review step states which.
3. **Tool options move into the panel; the floating DrawBar/TextBar are removed.** Tool shortcuts (V/T/H/D...) open Mark up with that tool selected. If the wizard panel is collapsed while a tool is armed, the tool stays armed and a small floating pill over the canvas shows the active tool, its colour swatches and the step's primary button (e.g. "3 areas marked - Next"), so collapsing never blocks the flow.
4. **Feature inventory comes first in Stage 1:** the plan starts by mapping every entry in `docs/UI-REFERENCE.md`, the Tools menu, context menus and the QAT to a task (or to the document bar / page context menu / rail footer). Anything without a natural home goes into the relevant task's list under "More"; nothing is dropped. Links, form-field tools and bookmark editing stay where they are today (canvas/sidebar context menus).
5. **x:Names**: controls that survive keep their names and handlers; the ribbon (`ModePanel*`, mode tab radios, QAT) is deleted, `SetMode`/`AppMode` is replaced by `SetTask(TaskId)` and its callers are rewritten; E2E selectors are updated to match.
6. **Save** after any wizard is the normal Save (same as today: overwrites the original, all pending annotations burned in). The Done state offers Save and Save as.
7. **Wizard state** is kept per task per session in memory (switching rail tasks or tabs keeps each half-finished wizard); it is not persisted across restart and is not added to `OpenTabs`.
8. **Plan scope**: the implementation plan covers Stage 1 in full detail; Stages 2 and 3 get their own plans when reached, with any detail they need (e.g. Straighten/Transform steps) settled then.

9. **Stage 2 toolbox layout (owner's pick, 2026-12-05):** Read and search and Mark up use an **icon strip** (all tools as a compact icon grid, the chosen tool's options in one card below; `mockups/redesign-r2/stage2-toolbox-panels.html`, option B). Organize pages uses a grouped action list that acts on the grid selection, with Delete confirmed inside the panel.

## 12. Left to the builder

Exact XAML structure and control templates; names of new partial files (suggested `MainWindow.TaskRail.cs`, `MainWindow.Wizard.cs`, `MainWindow.Home.cs`); option-object shapes; how the size estimate samples pages; the warm Dark palette values (must pass contrast for text); icon glyph choices and re-subsetting; whether the rail collapse state persists (suggest yes, registry setting); translations of new strings into the 8 non-English locales.
