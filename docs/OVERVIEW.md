# Scalpel — Complete Overview

A full reference to what Scalpel is, what it does, and how it is built. For the short, working-context version aimed at AI assistants, see [`CLAUDE.md`](../CLAUDE.md). For end-user release notes, see [`CHANGELOG.md`](../CHANGELOG.md).

---

## 1. What it's for

Scalpel is a **local-only, portable PDF editor for Windows**, written as a reaction to Adobe Acrobat: no subscription, no account, no telemetry, no cloud, no file-association hijacking. The author's stated goal is "the PDF equivalent of Notepad" — a tool field techs can drop on a machine and use immediately.

Design pillars:

- **Single EXE, ~6 MB zipped.** Everything (including the native PDFium engine) is bundled into one executable. No runtime install — it targets .NET Framework 4.8, which ships with every supported Windows version.
- **Portable or self-installing.** Run the EXE directly, or let it install per-user to `%LOCALAPPDATA%` with no UAC prompt.
- **Offline and private.** Nothing phones home. All state lives in the registry and `%LOCALAPPDATA%`.
- **GPLv3.** Forks/redistributions must stay GPLv3 with source available; `dotnet publish` automatically produces a corresponding-source zip.

**Target platform:** Windows 10/11 x64. Landing page: [scalpel-pdf.netlify.app](https://scalpel-pdf.netlify.app). Distributed via direct download (portable EXE), the Inno installer, and the Microsoft Store.

---

## 2. What it does (feature inventory)

### Task Home (how the app is organized)
- **Task rail:** instead of a ribbon, a rail on the left lists what you want to do: Home, Read and search, Mark up, Fill and sign, Organize pages, Protect and black out, Make it smaller, Text from a scan (OCR), Stamp and number, Check and export. The rail collapses to icons. Picking a task opens its panel on the right; every older command lives in exactly one task.
- **Home:** the start screen (shown whenever no document is open) with a drop zone, quick task cards and recent files with page thumbnails and times.
- **Document bar:** a floating bar over the page with Open, Undo/Redo, zoom, the page counter, Print and Save; the right-click menus keep New, Close file, Save As, Save Flattened and Remove password.
- **Wizards:** **Fill and sign** walks through the form fields (with Previous/Next field and fill from a scan), the signature (optional), today's date and a review, then saves; an "Advanced" link signs a copy with a digital certificate instead. **Make it smaller** shows an estimated size for each level before compressing and never keeps a result that came out larger. Each tab keeps its own half-finished wizard.
- **Toolbox panels:** **Read and search**, **Mark up** and **Organize pages** show their tools in the panel. Read and Mark up use a strip of icon buttons with the picked tool's options or results under it; Organize lists its actions in groups (Arrange; Add, extract or merge; Fix) and works on the pages you select. No panel action opens a window: search results, comments, the delete confirmation, the transform fields and the Straighten corners all live in the panel or on the page (Combine files and Extract pages still use the file picker). Each task keeps its full command list under "More", whose Delete and Rotate, scale, flip rows still use their dialogs, and each tab keeps its own picked tool.
- **Tool pill:** with the task panel collapsed, a small pill over the page names the armed tool, keeps its colors and sizes, and carries the wizard's next button.
- **Esc** leaves full screen, cancels a Straighten corner pick, or puts the armed tool down. It never closes the window.

### Viewing & navigation
- High-quality rendering via **PDFium**.
- **Four view modes** (persisted): Single Page, Continuous vertical scroll (progressive async render), Two-Page side-by-side, and Grid (whole-number columns; Ctrl+Scroll changes column count).
- Zoom: preset dropdown synced to scroll-wheel, Fit-to-Width and Fit-Page that re-apply on resize, zoom range 5%–max, Ctrl+= / Ctrl+− / Ctrl+0.
- Page-number jump box, arrow-key navigation, middle-mouse panning.
- **Outline/bookmark tree** (OUTLINES sidebar tab, and Read's Outline tool) and clickable internal links / cross-references / TOC back-links.
- **Rotate view** (Read): turns the pages on screen 90 degrees at a time, per tab; display only, never written to the file.
- Per-monitor DPI v2 aware.

### Document tabs
- **Chrome-style tabs:** every open PDF is its own tab with a fully live, independent document - its own unsaved annotations, undo/redo, dirty flag, zoom, page and scroll position. Switching tabs never reopens the file and never loses any of that. Opening another file (Open, drag-and-drop, Explorer, a second Scalpel launch) always opens into its own new tab rather than discarding unsaved work.
- **Open several at once:** the Open dialog, a multi-file drop, and a multi-file command line/Explorer launch each open every file as its own tab, landing on the first one once it is actually open.
- **Close/save rules:** closing a tab, or closing Scalpel with unsaved tabs, asks "Save changes to {name}?" (Yes/No/Cancel) once per unsaved tab; Cancel leaves everything untouched. A running long document operation (compress, OCR, certificate signing, etc.) refuses a tab switch/close with a toast instead of letting a result land in the wrong document.
- **Restores on launch:** unless a file was passed on the command line, Scalpel reopens the tabs open when it last closed - the previously-active tab loads immediately, the rest load on first click.
- Shortcuts: Ctrl+T (new tab), Ctrl+W / Ctrl+Shift+W (close / close others), Ctrl+Tab / Ctrl+Shift+Tab (or Ctrl+PgDn/PgUp) to cycle, Ctrl+1..8 to jump to a tab, Ctrl+9 for the last one.

### Editing & annotation
- **Inline text editing** of existing PDF text with font matching (whites out original bounds, redraws). Double-click placed text to re-edit.
- Free-standing **text boxes**, **freehand ink drawing**, and **highlight** overlays with adjustable color/size/opacity.
- **Signatures:** draw and save reusable signatures, or import PNG/JPG/BMP; click to place, drag a corner handle to scale.
- **Images:** place as resizable annotations, burned into the PDF on save.
- **Crop** tool with corner drag handles, editable CropBox coordinates, single-page or all-pages, rotation-aware.
- **Page operations** via the Organize pages panel or the right-click sidebar: insert blank, rotate left/right, move earlier/later, extract, delete (asked in the panel) - works on multi-page selections. In Organize the view switches to Grid, where click, Ctrl+click and Shift+click select pages (accent outline).
- **Merge** multiple PDFs; **split** out selected pages; drag-and-drop page reordering.
- **Straighten** a photographed page on the page itself: drag four corner handles to the paper's edges, then Straighten.
- **Comments:** read, edit and delete the notes reviewers left, in the Mark up panel (applied with one click, undoable).

### Forms, search, output
- **Form filling:** text inputs, checkboxes, radio buttons, and choice (`/Ch`) fields render as live WPF controls and are written back into the PDF (appearance streams regenerated).
- **Full-text search** in Read's panel (Ctrl+F from anywhere): search as you type, one result row per match with the words around it, previous/next, highlights on the page in every layout; plus drag-select-to-copy.
- **Print** with a custom themed dialog + working preview (printer, orientation, copies, page ranges like `1-3,5`); annotations are flattened into the printout.
- **Save Flattened PDF:** rasterizes every page at 150 DPI (multi-core PNG encoding) into an uneditable document.
- **Password-protected PDFs:** prompts for the password instead of erroring.

### Presentation & i18n
- **Themes + accents** (live switch): three base themes (Dark, Light, High Contrast) × four accents (Amber, Red, Green, Cyan); accent is independent of base theme for Dark/Light; High Contrast uses a fixed accent.
- **Localized UI:** English, Spanish, Traditional Chinese, Simplified Chinese, Bengali, Turkish, Hebrew, Arabic, Russian (Hebrew and Arabic mirror the whole window right-to-left). Contributor guide in `Strings/TRANSLATING.md`.
- Keyboard-shortcut overlay (Ctrl+?), About dialog (click the version label).

---

## 3. How it's written

### Stack & toolchain
- **Language/runtime:** C# on **WPF**, targeting **.NET Framework 4.8** (`net48`), x64.
- **Build SDK:** requires the **.NET 8 SDK or newer** to build, even though output is `net48`. `PolySharp` + `Microsoft.NETFramework.ReferenceAssemblies` backfill modern language features (collection expressions `[]`, target-typed `new`, switch expressions) onto net48.
- **Single-file packaging:** **Costura.Fody** (+ Fody) embeds all managed and native dependencies into one `Scalpel.exe`.
- **Nullable** reference types and **ImplicitUsings** are enabled; `LangVersion=latest`.
- **MVVM toolkit:** `CommunityToolkit.Mvvm` is referenced but the main window is deliberately code-behind, not a formal MVVM architecture.

### NuGet dependencies that matter
| Package | Role |
|---|---|
| `Docnet.Core` (bundles `pdfium.dll`) | Page **rendering** to bitmaps; encryption stripping; damaged-file repair via rasterization |
| `PdfSharpCore` | PDF **document structure** read/write (open, merge/split, page ops, burn annotations on save) |
| `PdfPig` (`UglyToad.PdfPig`) | **Text extraction** for search |
| `System.Text.Json` | Settings/signature serialization |
| `Costura.Fody` / `Fody` | Single-EXE bundling |
| `PolySharp` | Modern C# polyfills for net48 |

### Project layout
```
Scalpel.sln
├─ Scalpel.csproj           WinExe, the app
│  ├─ App.xaml(.cs)           Entry point + orchestrator — crash handling, install delegation, settings/temp lifecycle
│  ├─ MainWindow.xaml(.cs)    The monolith — almost all UI/editing logic (~9.2k LOC code-behind)
│  ├─ PrintPreviewWindow.cs   Custom print dialog with preview
│  ├─ PageThumbnailVm.cs      Sidebar page-list view model
│  ├─ CrashReporter.cs        Structured crash logs + status ring buffer
│  ├─ BuildInfo.cs            pdfium.dll expected hash (written by release.ps1)
│  ├─ Models/EditingTypes.cs  Annotation model + EditTool enum
│  ├─ Services/
│  │   ├─ Installer.cs        Install/uninstall engine — cleanup inventory, WipeAllData, deferred dir-wipe .bat
│  │   ├─ InstallerUI.cs      Branded install/uninstall dialogs (dark+amber, Geist/Tabler, custom chrome)
│  │   ├─ SearchService.cs    PdfPig full-text search
│  │   ├─ SignatureStore.cs   Saved signatures (JSON in AppData)
│  │   ├─ ThemeManager.cs     Theme/accent dictionaries + DWM title bar
│  │   ├─ ThemeMigration.cs   Legacy theme name migration (Blood/Greed/Cyanotic → two-axis)
│  │   └─ LocaleManager.cs    String dictionaries
│  ├─ Themes/*.xaml           3 base theme + Accents/ overlay ResourceDictionaries
│  └─ Strings/*.xaml          Per-locale string ResourceDictionaries
├─ Scalpel.Tests/           xUnit tests (link source files directly)
├─ build/bundle-source.ps1    GPL3 source-zip bundler (runs after Publish)
└─ release.ps1                Build → sign → verify → hash → release pipeline
```

### Key architectural decisions

**1. The MainWindow monolith.** `MainWindow.xaml.cs` (~9,200 lines, 440 KB) holds nearly the entire application: open/save with all fallbacks, every editing tool, rendering for all four view modes, search, form filling, signing, cropping, page operations, links, and outlines. Representative method families: `RenderPage`/`RenderContinuousPages`/`RenderAdditionalPages`, `Save_Click`/`SaveInPlace`/`SaveFlattened_Click`/`SaveTempAndReload`, `RenderFormFields`/`GetPageFormFields`/`GenerateTextFieldAppearance`, `Merge_Click`/`Split_Click`, `LoadOutlines`/`RenderPageLinks`/`RewriteNamedDestLinks`, `StartCropDraw`/`ApplyCrop`. Expect to work here for most behavior changes. `MainWindow` is actually a `partial class` split across ~30 `MainWindow.<Area>.cs` files by responsibility (`Tabs`, `DocumentSession`, `FileOps`, `KeyboardShortcuts`, ... - see `CLAUDE.md` for the full list); find or add the matching area file rather than growing the core.

**1a. Document tabs: one live `DocumentSession` per open file.** Everything that used to be a single set of `MainWindow` fields - `_doc`, the annotation dictionary, the undo/redo stacks, the dirty flag, zoom/view-mode/scroll - now lives on a `DocumentSession` (`MainWindow.DocumentSession.cs`); the old field names are forwarding properties onto the *active* session, `_s`. `MainWindow.Tabs.cs` owns the ordered tab list (`TabListModel<DocumentSession>`, `Services/TabListModel.cs`), the option-C chip strip, and every open/switch/close code path. A tab switch is `DeactivateSession()`, then `_s = target`, then `BindSessionToUi(target, newContent: false)`; the file is never reopened, so nothing about the tab is lost. A `LongOperationGate` (`Services/LongOperationGate.cs`, held as `_longOps`) is taken for the duration of every long document operation (including a wizard run) and refuses a tab switch/close while it is busy, so a result can never land in the wrong document; async code that must keep writing to the document it started on captures `var s = _s;` before its first `await` and writes through `s`, never through the shim. Each tab's temp files are made with `App.MakeTempFile(tag, session.Id)` and deleted immediately on close (`App.ReleaseTempFiles`). At startup, `TryRestoreOpenTabs()` reopens the tabs open at last exit (the `OpenTabs` registry setting) - the previously-active one loads now, the rest become **deferred** tabs that load on first click.

**2. Three PDF libraries, three jobs.** Rendering (Docnet/PDFium), structure (PdfSharpCore), and text (PdfPig) are intentionally separated. A critical constraint: **PdfSharpCore can read encrypted PDFs but cannot re-save them once modified**, so encrypted files are decrypted to a temp copy via PDFium (`FPDF_SaveWithVersion` with `FPDF_REMOVE_SECURITY`) before editing.

**3. Layered open-with-fallback chain.** Real-world PDFs are frequently malformed, so `Load` tries, in order: `PdfReader.Open` Modify → ReadOnly → Import-copy (lenient page copy into a fresh doc) → **PDFium rasterize-and-rebuild** (`RepairViaDocnetRasterize`, which renders each page to a bitmap and reconstructs a clean PdfSharpCore document). This is why files that fail in PdfSharpCore but open in browsers still work. Network/UNC files are copied to local temp first.

**4. Annotations are overlays, burned on save.** `Models/EditingTypes.cs` defines `PageAnnotation` subtypes (`TextAnnotation`, `InkAnnotation`, `HighlightAnnotation`, `TextEditAnnotation`, `SignatureAnnotation`, `ImageAnnotation`; the last two share `PlacedAnnotation` position/scale). While editing they are live WPF canvas elements; only on save are they drawn into the PDF (`DrawAnnotationsOnDocument`). `EditTool` enum drives tool state.

**5. Hot-swappable theme/locale via merged dictionaries.** `Application.Current.Resources.MergedDictionaries` is a fixed two-slot array: **index 0 = theme**, **index 1 = strings**. `ThemeManager` updates the theme dict **in place per key** (not structural add/remove) specifically to avoid a synchronous `ResourcesChanged` firing `FindResource` before the new dict is settled (`ResourceReferenceKeyNotFoundException`). It also sets the native dark title bar through `DwmSetWindowAttribute` P/Invoke, and force-refreshes icon colors. Adding a language = add `Strings/<locale>.xaml`, a `Locale` enum case, and a `pack://` URI case in `LocaleManager`.

**6. Install/uninstall is split across three files.** `App.xaml.cs` registers three unhandled-exception sinks (Dispatcher, AppDomain, unobserved Task — `AccessViolationException` is intentionally **not** caught on net48) and orchestrates install/uninstall, but the logic lives in dedicated services:
- **`Services/Installer.cs`** (WPF-free): the canonical cleanup inventory (`OwnedRegistryKeys`, `OwnedRegistryValues`, `OwnedPaths`), `WipeAllData()` (registry, shortcuts, `%TEMP%` scratch, `SHChangeNotify`), and `WriteDeferredDirWipeScript()` — a `.bat` that removes both `%LOCALAPPDATA%\Programs\Scalpel` and `%LOCALAPPDATA%\Scalpel` after the EXE exits, giving a **zero-leftover uninstall** (the old uninstaller left the data dir behind). Publisher in Add/Remove Programs is "Liraz Amir". Install path constants also live here.
- **`Services/InstallerUI.cs`**: self-contained branded dialogs — `ShowInstallConfirm(...)` (with desktop-shortcut toggle) and `RunUninstallFlow(...)` (confirm → progress → farewell auto-close).
- An xUnit test (`InstallerInventoryTests`) guards the inventory completeness.
- pdfium integrity is still verified at startup by `App.xaml.cs` (`CheckPdfiumIntegrity`).

**7. pdfium integrity gate.** `BuildInfo.PdfiumSha256` holds the expected hash. At startup `CheckPdfiumIntegrity()` decompresses the Costura-embedded pdfium resource and compares; a mismatch aborts the process (`Shutdown(2)`). All-zeros (`PdfiumSha256Disabled`) or a non-Costura dev build skips the check. `release.ps1` writes the real hash before each signed build.

**8. Defensive I/O everywhere.** Untrusted/malformed PDFs mean parsing and file I/O are wrapped in `try { } catch { }` that swallow and fall back rather than surfacing exceptions mid-edit. Follow this pattern when extending file handling.

### Persistence map
| Data | Location |
|---|---|
| Settings (theme, locale, view mode, window size, zoom, fit mode) | Registry `HKCU\Software\Scalpel\Settings` |
| Open tabs to restore at next launch (`OpenTabs`) | Registry `HKCU\Software\Scalpel\Settings` (`OpenTabsSetting`: `activeIndex|path|path|...`) |
| Install / file-handler state | Registry `HKCU\Software\Scalpel` + standard Uninstall key |
| Saved signatures | `%LOCALAPPDATA%\Scalpel\signatures.json` |
| Crash logs (rolling, 20 MB cap) | `%LOCALAPPDATA%\Scalpel\Logs\crash_*.log` |
| Session temp PDFs (per-tab; released on tab close, swept by PID on stale startup) | `scalpel_p<pid>_<tag>_<guid>.pdf` under `%LOCALAPPDATA%\Scalpel\Temp` |

---

## 4. Building, testing, releasing

```powershell
dotnet build                      # debug
dotnet publish -c Release         # single-file EXE -> bin/Release/net48/publish/ + GPL3 src zip
dotnet test                       # xUnit tests
dotnet test --filter "FullyQualifiedName~SearchService"   # a single test class
```

- **Publish** triggers the `BundleSource` MSBuild target (`build/bundle-source.ps1`) → `Scalpel-<version>-src.zip` for GPL3 corresponding source.
- **Tests** (`Scalpel.Tests`, xUnit) link the source files directly into the test project (`<Compile Include="..\Services\..">`) rather than referencing the WinExe. Moving a tested file means updating those link paths. Covered today: `SearchService`, `SignatureStore`.
- **`release.ps1`** is the production pipeline: locate/pre-hash `pdfium.dll` → write `BuildInfo.cs` → build (Release/net48/x64) → Authenticode sign (SimplySign/signtool) → **`signtool verify /pa` gate that aborts the release on failure** → SHA256 → summary. Not for everyday dev.
- **Distribution:** direct download + Inno installer via GitHub Releases (`installer/`), and the Microsoft Store (`packaging/build-msix.ps1`).

---

## 5. Conventions for contributors

- Match the existing modern-C# style (collection expressions, target-typed `new`, switch expressions) — the polyfills make them available on net48.
- Keep the open/save fallback chain intact when touching file loading; it's load-bearing for malformed-PDF tolerance.
- Preserve the in-place per-key theme dictionary update and the two-slot merged-dictionary ordering.
- Wrap untrusted I/O in swallowing try/catch with sane fallbacks, consistent with the rest of the code.
- New UI strings go through the localization dictionaries (`Loc(...)` lookups), not hard-coded literals.
