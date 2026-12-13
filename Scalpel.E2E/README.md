# Scalpel.E2E - end-to-end UI test harness

Drives the **real** `Scalpel.exe` through Windows UI Automation (FlaUI), verifies
behaviour against the JSONL session logs (see [`docs/LOGGING.md`](../docs/LOGGING.md))
plus targeted UI-state assertions, and emits a Markdown + JSON report.

Design: [`docs/superpowers/specs/2026-06-21-e2e-test-harness-design.md`](../docs/superpowers/specs/2026-06-21-e2e-test-harness-design.md).
Plan: [`docs/superpowers/plans/2026-06-21-e2e-test-harness.md`](../docs/superpowers/plans/2026-06-21-e2e-test-harness.md).

## What it does

| Suite | What it covers |
|-------|----------------|
| `singles`  | Every catalogued control pressed once, in a valid context: each control's rail task is selected first (and a wizard's or toolbox's "More" list opened, and for a control inside a toolbox tool's content, such as Read's search buttons, that tool picked), see `Catalog/Catalog.cs`. Plus a live-tree **coverage cross-check** that flags any clickable button not in the catalog. |
| `journeys` | Scripted realistic workflows (Read layouts + zoom tour, including Read's Page layout cards and back to Find text, Mark up tool tour, Organize crop, Fill and sign's "More", settings round-trip, the rail footer's What's New / About / Shortcuts overlays open and closed). |
| `pairwise` | Every ordered pair of the Mark up tool rows (state-leak detection). |
| `monkey`   | A **seeded** random-action stress run incl. window resize. The seed makes any crash reproducible from the JSONL click-trail. |
| `fonts`    | Drives the new font/Hebrew features via the **canvas** (3 scenarios): **A** place a NEW Hebrew text annotation (Text tool → click → type Hebrew → commit by re-clicking the tool → Ctrl+S) and assert (PdfPig) a Hebrew-block char (U+0590–U+05FF) burned in; **B** edit EXISTING Hebrew (Select tool → double-click the text → append → commit → save) and assert Hebrew in output; **C** the font-missing **toast** — open a PDF whose text names an uninstalled font, double-click it, assert `ToastCopyBtn` becomes visible. Exercises `BidiReorder`, the Noto-Hebrew fallback, `DrawTextRun`, `FontResolver`, and the toast. |
| `tabs`     | Chrome-style document tabs (sequential only - not in the `--parallel` pool): switch keeps annotations/dirty, close prompts (Save / Don't save / Cancel), multi-open, the all-tabs chevron, Save As renames, Ctrl+1..9 / Ctrl+PageUp/Down, zoom presets on Ctrl+Shift+2/3 and Ctrl+0, per-tab zoom + page, already-open switch, the tab right-click menu (Copy path / Close tabs to the right / Close other tabs), per-tab temp cleanup, restore of open tabs at startup (no-argument relaunch), single-instance forwarding of a second launch (needs no other Scalpel running), opens queued behind a long operation, window close with dirty tabs. Manual only: drag-to-reorder and middle-click close. |
| `save`     | Place a text annotation, save in place (Ctrl+S), and read the marker back from the file on disk (sequential only). |
| `taskhome` | The Task Home frame (sequential only - not in the `--parallel` pool): rail task switching (each task's own panel, Home and back, rail collapse/expand and task panel hide/show with their settings, the Crop key showing Organize pages), Home (Choose files opens a file; with every tab closed, a recent card opens it again), Fill and sign (a test signature is swapped into `%LOCALAPPDATA%\Scalpel\signatures.json` and restored afterwards; pick it, place it, Next, Next, Save; the strokes are checked in the saved file with PdfPig), and Make it smaller (choose Balanced, review, run; an applied result is never bigger and Save writes it, a result that would grow leaves the file untouched). Stage 2 toolboxes: Mark up's strip arms Highlight, a drag draws one, Esc puts the tool down and a second Esc leaves the window open, Save writes the highlight; H from Read marks Highlight on the strip; Read's search lists exactly one row per match and a row click or Previous moves to that page; Ctrl+F from Mark up opens Read's Find text with the box focused; Organize's Delete asks in the panel (Keep changes nothing, Delete removes the page, checked in a Save As copy). |
| `fixes`    | The upstream 1.9.8 fix round, verified on disk (sequential only - not in the `--parallel` pool): unsaved annotations through a page delete and a merge (PdfPig per-page text of a Save As copy), an owner-restricted PDF (Save / Print raise the owner-password prompt, Cancel writes nothing, a wrong password stays locked, the right one unlocks Save As), mixed Hebrew + number + Latin text burned in visual order (the logical read-back is a warning: that visual line is ambiguous), Enter on the close prompt saves, single-instance forwarding of one file, and a restored tab whose file went missing (one toast, no dialog, tab removed). |

Verification per action: the app stays alive (no crash), the expected `UI/click`
event appears in the log, no `ERROR`/`crash.*`/`*.fail` line appears, and — for
high-value actions - a UI-state assertion holds (rail task selected, zoom changed,
settings overlay open, ...). Controls built in code (rail tasks, task panel rows, wizard
buttons, Home cards) log their AutomationId as the click `msg`, like the XAML controls log
their `x:Name`.

## Build

The harness builds with the **.NET 8 SDK** (targets `net48`, x64). `dotnet` may be
at `~/.dotnet/dotnet.exe`.

```powershell
dotnet publish ..\Scalpel.csproj -c Release       # produce the EXE under test
dotnet build Scalpel.E2E\Scalpel.E2E.csproj
```

The FlaUI-free pieces (`LogEntry`, `LogReader`, `Reporter`, `Corpus`, `Catalog`,
result models) are unit-tested via the main `Scalpel.Tests` project (`dotnet test`).

## Run

**Recommended - the full set in parallel:**

```powershell
pwsh -File Scalpel.E2E\run-all-suites.ps1
```

This runs `--suite all --parallel`: the suites are spread across a pool of isolated app
instances and run concurrently (see "Parallelism + foreground" below). `save`, `tabs`, `fixes`
and `taskhome` are sequential only and are skipped in the parallel pool; to run everything:

```powershell
dotnet run --project Scalpel.E2E -- --suite all --sequential --app bin\Debug\net48\Scalpel.exe
```

Single suite (sequential, one instance):

```powershell
dotnet run --project Scalpel.E2E -- --suite singles `
  --app bin\Release\net48\publish\Scalpel.exe --report-dir e2e-reports --stamp run1
```

Flags: `--suite singles|journeys|pairwise|monkey|fonts|save|tabs|fixes|taskhome|all`, `--parallel` (default for
`all`), `--sequential` (force the classic one-instance path), `--instances <K>` (cap
concurrency; default `min(jobCount, max(2, cores/2))`), `--app <Scalpel.exe>`,
`--report-dir <dir>`, `--seed <int>` (monkey), `--stamp <id>` (names the report files;
scripts can't use the wall clock). Exit code is non-zero on any failure or any
uncatalogued control. Drop real PDFs into `..\tests\fixtures\` to fold them in.

## Parallelism + foreground

The harness drives controls two ways. **Plain `Button`s** (every task panel row since Task
Home) use the UIA `Invoke` pattern, **`RadioButton`s** (rail tasks, wizard choice cards,
settings radios) `SelectionItem.Select`, and toggle-only controls (the wizard's "More", the
settings section headers) `Toggle`; all of these work on a **background** window and never touch
the cursor, so they are parallel-safe. Canvas mouse/keyboard input (placing an annotation or a
signature, picking a saved signature, which is not in the UIA tree, tool keys) needs
**physical** input, which lands on whatever window is foreground.

So the foreground + physical cursor/keyboard is modelled as a single machine-wide
1-permit gate (`AppDriver.ForegroundGate`). Physical actions acquire it (foreground →
act → release); Invoke clicks and all UIA/log/PdfPig verification never touch it. The
runner does this on **one machine, no VMs**: a pool of isolated app instances (each with
its own process, corpus copy, private log dir via `SCALPEL_LOG_DIR`, and result bucket)
runs the suites concurrently; only the genuine physical-input fraction serializes on the
gate, while everything else overlaps. Wall-clock approaches the total physical-input time
plus the slowest single suite, rather than the sum of all suites.

`--instances 1` (or `--sequential`) reproduces the classic serial behaviour for debugging.

## Known limitations / intentional exclusions

- **Not auto-exercised:** `LogEnabledCheck` and `ClearLogsBtn` (they toggle/delete the
  very logging the harness reads to verify results), `InstallBtn` (would self-install
  the portable app), `OpenMenuBtn` (an OS file picker), and window-chrome buttons. These
  are excluded from the coverage gap, not silently missed. The rail footer's
  `ModeWhatsNewTab` / `ModeAboutTab` / `RailShortcutsBtn` (in-window overlays) are covered by
  `journeys`; `RailCollapseBtn` / `PanelCollapseBtn` (they change the layout every later
  control is clicked in) by `taskhome`.
- **Window size:** the settings baseline opens every launch at 1440 px wide (less on a smaller
  monitor) so the canvas between the task rail, the page sidebar and the task panel is wide
  enough for the canvas clicks at 45% of an A4 page shown at 100%.
- **Settings the run touches** (theme, accent, language, layout, zoom, window, open tabs, recent
  files, `RailCollapsed`, `TaskPanelCollapsed`, `NoRecentFiles`) are snapshotted and restored by
  `AppSettingsGuard`; `taskhome` restores `signatures.json` itself.
- Monkey failures are mostly `control not found` — a random click on a control that
  isn't valid in the current mode. Expected noise; the signal is **crashes**, of which
  there have been none across the development runs.
