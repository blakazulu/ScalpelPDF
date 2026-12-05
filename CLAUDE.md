# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

Scalpel is a local-only, portable Windows PDF editor (view, annotate, merge/split, edit text, sign, fill forms, print, flatten), plus document operations in its task rail: page/Bates numbering, compression, OCR, password protection, and metadata removal. It ships as a single self-installing ~6 MB EXE with no runtime install and no telemetry. GPLv3.

## Build / run / test

> **📦 Releasing/publishing any channel (portable EXE, Inno installer, or Microsoft Store)? STOP and follow [`docs/RELEASING.md`](docs/RELEASING.md) — the canonical runbook.** It covers version bumping (the two sources of truth + pre-push auto-bump), the exact build commands, the GitHub-Release/Netlify/`version.json` distribution wiring, the publish order (website **last**), signing posture, Store-identity verification, and every gotcha. Do not improvise a release.

```powershell
dotnet build                      # debug build
dotnet publish -c Release         # single-file Costura EXE -> bin/Release/net48/publish/
dotnet test                       # run xUnit tests (Scalpel.Tests)
dotnet test --filter "FullyQualifiedName~SearchService"   # single test class
```

- Targets **.NET Framework 4.8** (`net48`) but **requires the .NET 8 SDK or later to build**. Output is x64. `dotnet` may not be on PATH; a user-local SDK at `~/.dotnet/dotnet.exe` works.
- Build gotcha: after a `dotnet publish` (which pins the `win-x64` RID), a later `dotnet build --no-restore` can fail `NETSDK1047` ("no target for net48/win7-x64"). Re-run **with** restore (drop `--no-restore`) to fix.
- Build gotcha: a `dotnet build` copy failure on `pdfium.dll` (`MSB3027`/`MSB3021`) usually just means a running `Scalpel.exe` is locking it — close the app and rebuild; it is not a code error.
- `dotnet publish` also runs `build/bundle-source.ps1` (the `BundleSource` MSBuild target) to produce a GPL3 `Scalpel-<version>-src.zip` alongside the EXE.
- `release.ps1` is the full release pipeline (build → Authenticode sign → `signtool verify /pa` gate → SHA256 → write `BuildInfo.cs` → summary). Don't run it for ordinary dev work; it expects signing certs/SimplySign.

### MSIX / Microsoft Store package

```powershell
pwsh -File packaging\build-msix.ps1 -SelfSign   # local sideload test package (self-signed)
pwsh -File packaging\build-msix.ps1 -Store      # Store submission (bakes in the real Partner Center identity, unsigned)
```

`packaging/build-msix.ps1` publishes the EXE, stages a layout, runs `makepri`/`makeappx`, and signs. Needs the Windows 10/11 SDK (`makeappx`, `signtool`). **For a real submission use `-Store` and follow [`docs/RELEASING.md`](docs/RELEASING.md) §5 — verify the Partner Center identity (the `PublisherDisplayName` changes if you rename your publisher) before every upload.** See also `docs/STORE-PUBLISHING.md`. The same `Scalpel.exe` goes inside the package; only the manifest (`packaging/AppxManifest.xml`, `{token}`-substituted) and assets are added.

## Release & distribution facts

- **Releasing anything → follow [`docs/RELEASING.md`](docs/RELEASING.md)** (the canonical runbook) or invoke the **`/release`** skill (`.claude/skills/release/SKILL.md`), which wraps it step by step.
- **Store listing:** <https://apps.microsoft.com/detail/9n9hn8xw4lf3> · **Website:** <https://scalpel-pdf.netlify.app>.
- The website **auto-deploys via Netlify on every push to GitHub `main`** (base directory `website/`). It hosts no binaries — `/download` and `/installer` redirect to the latest GitHub Release assets (`Scalpel.exe` / `Scalpel-Setup.exe`), and `website/public/version.json` is the in-app update-check signal, so deploy it (i.e. push) **last** in a release.
- **Publisher identity:** `Liraz Shaka Amir` (Partner Center `PublisherDisplayName`; verify against the Product identity page before every Store upload — a one-character mismatch rejects the package).
- **Never use the `msstore` CLI** — it crashes/hangs on this machine. Store uploads are manual in the Partner Center website.
- **Inno Setup is installed per-user, NOT in Program Files:** `C:\Users\Liraz\AppData\Local\Programs\Inno Setup 6\ISCC.exe` (`installer\build-installer.ps1` checks this path first).
- **Pre-push hook** (`build/hooks/pre-push`, wired via `core.hooksPath`): every push to `main` auto-bumps the 4th (revision) version component in `Scalpel.csproj`, commits it, and **aborts the first push by design** — just run `git push` again. Real releases set Major.Minor.Build by hand (see RELEASING.md §1).

## Architecture

WPF desktop app. There is no MVVM framework in play for the main window — it is a large code-behind class.

- **`MainWindow` is one `partial class` split across ~30 `MainWindow.<Area>.cs` files.** The ~9,700-line monolith was split (no behavior change) into focused partials named by responsibility: `Settings`, `WindowChrome`, `ContextMenu`, `FileOps`, `Links`, `Forms`, `ToolSelection`, `Outline`, `Crop`, `DrawBar`, `TextBar`, `Signatures`, `CanvasInteraction`, `Selection`, `Search`, `InlineTextEdit`, `TextBox`, `KeyboardShortcuts`, `AnnotationManagement`, `DirtyTracking`, `FileToolbar`, `SaveAnnotations`, `TempReload`, `Zoom`, `DragDrop`, `PageSelection`, `ViewMode`, `Dialogs`, `ExportImages`, `Compare`, `Measure`, `Straighten`, `FormOcr` (this last holds the standalone `ScalpelDialog` MessageBox replacement, not a `MainWindow` member), `Permissions` (`MainWindow.Permissions.cs`: owner-permission gates and the write-out owner unlock), `Tabs` (the document-tab strip and every open/switch/close code path - see the **Tabs** section below), `DocumentSession` (the per-tab state container), `TaskRail`, `Wizard`, `Wizard.FillSign`, `Wizard.Shrink` and `Home` (the Task Home frame, below), plus the pre-existing `Tools` and `Update`. The slim core **`MainWindow.xaml.cs`** (~360 lines) keeps only the field declarations, the constructor, and the window-init/maximize (`WM_GETMINMAXINFO`) plumbing. When adding UI behavior, find or add the matching area file rather than growing the core. `MainWindow.xaml` is the matching layout. Sections are still marked with `// ====` banner comments. (The upstream `docs/github-origin` KillerPDF dump is reference-only and excluded from compilation in `Scalpel.csproj`; it is untracked and currently holds the **v1.9.8** tree (own KillerPDF.Engine, refreshed 2026-12-04) - see `docs/KILLERPDF-UPSTREAM-1.9.8-ANALYSIS.md` for the triage and outcomes; the older `docs/KILLERPDF-UPSTREAM-1.8.1-ANALYSIS.md` covers the v1.6.0 to v1.8.1 history.)
  - **Task Home UI (see `docs/system-design.md` for the full spec, `docs/UI-REFERENCE.md` for every control):** there is no ribbon, mode enum or Tools menu any more. `RootGrid` is a **task rail** (column 0, all rows; `RailCol` 236 px or 64 collapsed) next to a **top strip** (document tabs, `PanelCollapseBtn`, window buttons) over the **content** (page sidebar | canvas | task panel `WizardPanelCol` 300) and the **status bar**. The rail's tasks are built in code from `TaskCatalog.All` (`Services/Wizards/TaskCatalog.cs`; the types `TaskId { Home, Read, MarkUp, FillSign, Organize, Protect, Shrink, Ocr, Stamp, CheckExport }`, `TaskDefinition`, `StepKind` and `RailGroup` are in `Services/Wizards/WizardModel.cs`) as `RailTaskButton` radios with AutomationId `Rail{TaskId}Btn`; the footer holds Settings, Light or dark, What's New, About and Shortcuts. The canvas carries a floating **document bar** (`DocBar`: Open, Undo/Redo, zoom, page label, Print, Save; `OpenMenuBtn`, `ZoomOutBtn`, `ZoomBox`, `ZoomInBtn` and `SaveAsBtn` keep their old `x:Name`, while `UndoBtn`, `RedoBtn`, `PrintBtn` and `DocBarPageLabel` are new) and a **tool pill** (`ToolPill`) shown when the panel is hidden. **Home** (`HomeView`, `MainWindow.Home.cs`) shows when no document is open or the Home task is picked: drop zone, quick tasks, recent files with thumbnails. `SetTask(TaskId)` switches tasks (the task and every wizard's state are per document, on `DocumentSession.Wizards`); the panel shows the task's **wizard** or its **command list**. A command row runs the existing click handler by name through `RunCommand(handlerId)` (refused while `_longOps.IsBusy`); each handler is in exactly one task's list, with AutomationId `Cmd_<stem>` (rows that replaced ribbon buttons keep the old name, e.g. `ToolTextBtn`, `ViewGridBtn`). Wizards (Fill and sign, Make it smaller) use the step model in `Services/Wizards/` (unit tested) and the renderer in `MainWindow.Wizard.cs`: `RenderWizard`, `RegisterStepContent` (with a teardown that runs before every re-render and when the wizard leaves the screen, from `DeactivateSession` on a tab switch), `RegisterRunAction` (the renderer holds `_longOps` around the run; the action must not take it) and `RegisterStepPrimary`. Tool options render into the task panel or the tool pill, not floating bars. Tool shortcuts arm the tool and show its task (Crop: Organize, Signature: Fill and sign, else Mark up).
- **Per-document state lives in `DocumentSession` (`MainWindow.DocumentSession.cs`).** `_doc`, `_currentFile`, `_originalFile`, `_annotations`, `_undoStack`, `_isDirty`, zoom/view mode and the rest are forwarding properties to the active session `_s`, not fields. A new per-document value goes on `DocumentSession` plus a shim line; never add it as a MainWindow field or it will leak across tabs. Async work that must finish in its own document captures `var s = _s;` before the first await.
- **Tabs (Chrome-style document tabs, `MainWindow.Tabs.cs`).** Every open PDF is its own live `DocumentSession` held in a `TabListModel<DocumentSession>` (`Services/TabListModel.cs`); `_s` is whichever session is on screen. Switching tabs never reopens the file - it is `DeactivateSession()` on the outgoing session, then `_s = target`, then `BindSessionToUi(target, newContent: false)` - so each tab keeps its own unsaved annotations, undo/redo, dirty flag, zoom, page and scroll position across a switch. The tab strip (option-C compact chips, in the top strip next to the task rail) is rebuilt from the session list by `RefreshTabStrip`; opening/closing/reordering all go through `OpenInTab`/`OpenManyInTabs`, `CloseSession`/`CloseMany`, and `_tabs.Move`. A `LongOperationGate` (`Services/LongOperationGate.cs`), held as `_longOps`, is taken for the duration of every long document operation (compress, OCR, redact, straighten, form OCR, flatten, print, export images, compare); while `_longOps.IsBusy`, tab switching, closing and the window close are all refused with the `Str_Tab_Busy` toast, so a result can never land in a document other than the one it started on. Each tab's own working/undo/redo/burn temp files are made with `App.MakeTempFile(tag, owner)` keyed by the session's `Id` and deleted immediately on close via `App.ReleaseTempFiles(owner)`, rather than waiting for the exit sweep. At startup, `TryRestoreOpenTabs()` reopens the tabs open when Scalpel last closed (the `OpenTabs` registry setting, written by `SaveOpenTabsSetting`): the tab that was active loads its document right away, and every other restored tab becomes a **deferred** tab (a chip with a real name but no loaded document) that loads through the normal open pipeline the first time it is activated.
- **`App.xaml.cs`** is the entry point and orchestrator. It handles crash dialogs (3 unhandled-exception sinks), delegates install/uninstall to `Services/Installer.cs` and `Services/InstallerUI.cs`, and manages the pdfium integrity check, settings, and temp-file lifecycle. It is also **single-instance** (`Services/SingleInstance.cs`): a per-user-session mutex picks the primary; any later launch forwards its command line over a named pipe and exits, and the primary opens each forwarded file as its own tab (live `DocumentSession`) via `MainWindow.HandleForwardedLaunch` (`MainWindow.SingleInstance.cs`) and comes to the front. If the primary does not answer within 2 s the new process just runs normally. `SCALPEL_MULTI_INSTANCE=1` opts out - the E2E harness sets it because it runs several instances in parallel.
  - **`Services/Installer.cs`** (WPF-free) is the canonical install/uninstall engine: owns `OwnedRegistryKeys`, `OwnedRegistryValues`, and `OwnedPaths` (the complete cleanup inventory), `WipeAllData()` (removes registry keys/values, shortcuts, `%TEMP%` scratch, fires `SHChangeNotify`), and `WriteDeferredDirWipeScript()` (a deferred `.bat` that removes BOTH `%LOCALAPPDATA%\Programs\Scalpel` and `%LOCALAPPDATA%\Scalpel` after the EXE exits — **zero-leftover uninstall**). Path constants for the install dir also live here. Publisher name in Add/Remove Programs is "Liraz Amir".
  - **`Services/InstallerUI.cs`** owns the branded install/uninstall dialogs (fixed dark+amber palette, Geist/Tabler fonts, custom chrome): `ShowInstallConfirm(...)` (with desktop-shortcut toggle) and `RunUninstallFlow(...)` (confirm → progress → farewell that auto-closes).
  - **Packaged-aware:** `App.IsPackaged()` (via `GetCurrentPackageFullName`) detects an MSIX/Store install. In packaged mode the self-installer is suppressed — portable badge hidden (`IsPortable()` returns false), `InstallAndRelaunch()` no-ops, `/uninstall` ignored — because the OS/package owns install, uninstall, and the `.pdf` association (declared in the manifest). Registry/AppData calls still work via MSIX virtualization. Keep new install-side behavior behind this gate.

### Three PDF libraries, three distinct roles

Do not assume one library does everything — they are deliberately split:

- **Docnet.Core** (bundles `pdfium.dll`) — **rendering** pages to bitmaps, plus encryption stripping and damaged-file repair via rasterization (`RepairViaDocnetRasterize`). PDFium also recovers files PdfSharpCore's parser rejects.
- **PdfSharpCore** — reading/writing PDF document **structure**: opening (`PdfReader.Open`), merge/split, page ops, and burning annotations on save. Note: it can *read* encrypted PDFs but cannot *re-save* them once modified, so the code decrypts to a temp copy first. **Gotcha:** never read `doc.Outlines` on a document unless `doc.Internals.Catalog.Elements.ContainsKey("/Outlines")` - on a bookmark-less PDF the read creates an empty outline object that PdfSharpCore then never serialises, and the saved file gets a dangling xref entry PdfSharpCore itself cannot reopen ("Unexpected token 'xref'"). `Services/PdfSaveGuard.PrepareForSave(doc)` strips such an entry before user-facing saves, and `Services/PdfReopen.OpenModify` recovers files that already have it via a PDFium re-save.
- **PdfPig** (`UglyToad.PdfPig`) — **text extraction** for full-text search (`Services/SearchService.cs`). Also referenced by the test project.

The open path in `MainWindow` has layered fallbacks (Modify → ReadOnly → Import-copy → PDFium rasterize-rebuild) because real-world PDFs are frequently malformed; preserve this fallback chain when touching file loading.

### Annotations are overlays burned in on save

`Models/EditingTypes.cs` defines the annotation model (`TextAnnotation`, `InkAnnotation`, `HighlightAnnotation`, `TextEditAnnotation`, `SignatureAnnotation`, `ImageAnnotation`, all `PageAnnotation` subtypes; `EditTool` enum). Annotations are live WPF overlays while editing and are rasterized/drawn into the PDF only on save (text edits white-out the original bounds and redraw). `PageThumbnailVm.cs` backs the sidebar page list.

### Document-operation tools (the task commands)

The task panels' command rows (handlers such as `ToolsNumbering/Compress/Ocr/Redact/Protect/Sanitize_Click`, listed per task in `TaskCatalog`) run document-level operations through standalone, mostly WPF-free services rather than the `MainWindow` monolith: `BatesNumberingService` (page/Bates numbers + corner headers/footers), `PdfCompressionService` (image downsampling, Low/Med/High), `RedactionService`, `PdfEncryptionService` (password + permissions), `MetadataSanitizer`, `PreflightService`, `PdfComments` (read **and edit** the notes reviewers left; `CommentsWindow` is the editor), `PdfPageDifference` (compare two files), `MeasurementCalculator` (measure), `PerspectiveWarp` (straighten a photographed page), `FormOcrPolicy` (fill fields by OCR), `PageQualityConverter` (export pages as images), and OCR (`OcrService` + `TesseractCliOcrEngine`, page rasterization via `PdfRasterTools` / `DocnetPageRasterizer`).

- **OCR engine + language data location is resolved by `Services/OcrAssets.cs`:** an **installed** build is expected to ship `tesseract.exe` + `tessdata` in an `ocr` folder next to the EXE (`AppOcrDir = <AppDir>\ocr`); a **portable** build ships nothing OCR-related and downloads `tessdata` once into `%LOCALAPPDATA%\Scalpel\ocr` on first use. The engine is *located* (bundled → per-user → Program Files → PATH), never auto-downloaded/executed. **Gotcha:** make sure the release/installer pipeline actually stages that `ocr` folder for installed builds.

### Themes and localization are hot-swappable ResourceDictionaries

- `Services/ThemeManager.cs` - themes are now a **two-axis model**: a base theme (`enum Theme { Dark, Light, HighContrast }`) plus an accent (`enum Accent { Amber, Red, Green, Cyan }`). Base theme files `Themes/Dark.xaml`, `Light.xaml`, `HighContrast.xaml` own all surface tokens and include Amber as the built-in default accent. Accent is applied as a thin overlay dictionary on top for Dark/Light + non-Amber accents only: `Themes/Accents/{Dark,Light}_{Red,Green,Cyan}.xaml` (6 files). Amber = no overlay; High Contrast = no overlay (HC keeps its own fixed amber/white accent and ignores the accent picker). **Index 0** of `Application.Current.Resources.MergedDictionaries` is still updated **in place per-key** on switch. The "every file must define the identical key set" rule now applies **per layer**: all 3 base files share the full key set; all 6 accent overlay files share the 11-key accent token set. **Task Home** added a block of tokens to each base file (`RailBg`, `RailItemHover`, `RailItemActiveBg`, `RailIconTileBg`, `CanvasBg`, `CardBg`, `DocBarBg`, `WizardBg`, `StepBg`, `StepActiveBg`, `StepActiveBorder`, `StepNumberBg`, `LineSoft`, `LineStrong`, `TextInk`/`TextInk2`/`TextInk3`, `TextOnAccent`, and the `ShadowColor` Color) and warmed the surfaces; the older Clinical chrome tokens (`ChromeBg`/`ChromeText`/`ChromeTextDim`/`ChromeHover`) stay for the status bar and the window caption buttons; the ribbon-only tokens (`RibbonBg`/`RibbonBand`/`RibbonGroupLabel`/`RibbonBtnHover`, `ZoomTrack`) were removed (ruling R18). The Light + Green overlay is the Task Home green (`#1C8069`, ruling R8). `ThemeManager` exposes `CurrentTheme`/`CurrentAccent` and `ApplyTheme(Theme)`/`ApplyAccent(Accent)`. `Initialize()` calls `Services/ThemeMigration.cs` to migrate legacy persisted values (Blood→Dark+Red, Greed→Dark+Green, Cyanotic→Dark+Cyan) - and a **fresh install now defaults to Light + Green** (the Task Home look). Persists `Theme` + a new `Accent` registry key (both under `HKCU\Software\Scalpel\Settings`). Also sets the DWM dark title bar via P/Invoke.
- `Services/LocaleManager.cs` — strings live in `Strings/*.xaml` (en-US, es, zh-TW, zh-CN, bn, tr-TR, he, ar, ru). **Index 1** of the merged dictionaries is the strings dict (replaced wholesale on switch — so **every** key must exist in **every** locale file, or a `DynamicResource` lookup blanks out in that language). Adding a language = `Strings/<locale>.xaml` + a `Locale` enum entry + a `pack://` URI case in `LocaleManager` + a Settings radio button in `MainWindow.xaml` with a `Lang…Radio_Checked` handler and a sync line in `SettingsBtn_Click` + a `Str_Lang_<name>` key in all locale files. See `Strings/TRANSLATING.md`. **RTL locales:** Hebrew and Arabic mirror the whole UI — `LocaleManager.IsRtlLocale` drives `MainWindow.FlowDirection` (set in `ApplyInternal` on switch and re-applied in the `MainWindow` ctor since `Initialize()` runs before the window exists).
- **RTL/multilingual text in PDFs:** typing Hebrew/Arabic/Russian into annotations is burned in correctly at save by `DrawTextRun` (MainWindow.xaml.cs). Pipeline for RTL: `Services/ArabicShaper.cs` (cursive joining → Arabic Presentation Forms-B + lam-alef ligatures; PdfSharpCore does no GSUB shaping) → `Services/BidiReorder.cs` (logical→visual reorder; `IsRtl` covers Hebrew + Arabic ranges) → `PickFace` chooses a script-covering bundled font. Bundled faces: `NotoSansHebrew`, `NotoSansArabic`, `NotoSans` (Latin+Cyrillic, used so Russian doesn't render as `.notdef`) — all SIL OFL, registered in `App.RegisterPdfFonts()`. Known limitation: PdfSharpCore's ToUnicode CMap for subsetted Noto faces collapses, so full-text *search* over text Scalpel itself burned in is unreliable for Cyrillic/Arabic (rendering is correct; search of real-world logical-order PDFs is fine). Tests: `ArabicShaperTests`, `BidiReorderTests`, `FontEmbeddingTests`, `MultilingualPdfTests` (incl. a positional proof that שלום renders right-to-left, not reversed; sample at `docs/samples/multilingual-sample.pdf`).
- **Index 2 = `Themes/_Shared.xaml`** (merged in `App.xaml`, after theme[0]/strings[1]): the non-color "Studio" design system - bundled `FontUI` (Geist) / `FontIcon` (Tabler, subset) `FontFamily` resources, the `Fs*` type-scale doubles, the `Ico_*` Tabler glyph-string map (referenced by name, e.g. `{StaticResource Ico_Save}` / `(string)FindResource("Ico_Save")`), and the reusable control styles (`StudioToolButton`, `StudioPrimaryButton`, `StudioDangerButton`, `StudioIconButton`, `StudioOverlayCard`, plus implicit `ScrollBar`/`ContextMenu`). **Task Home** added `RailTaskButton`, `RailFooterButton`, `WizardStepRow`, `WizardChoiceCard`, `WizardPrimaryButton`, `WizardSecondaryButton`, `WizardLinkButton`, `WizardMoreToggle`, `TaskCommandButton`, `DocBarSurface`, `DocBarButton`, `HomeQuickCard` and `HomeRecentCard`; the ribbon-era styles (`QatButton`, `RibbonTab`, `RibbonButton`, `RibbonToggle`, `StudioModeTab`, `StudioModeTabButton`, `StudioToolToggle`, `StudioPill`, `StudioSwatch`) and the `Grp_*` captions were removed (ruling R18). Icon-only buttons styled `DocBarButton`, `RailFooterButton` or `DocumentTabRoundButton` take their UI Automation name from their localized ToolTip. Keep the 0/1/2 index order intact. Fonts are in `Resources/Fonts/*.ttf` as `Resource` build items (the Tabler subset is ~20 KB / 74 glyphs - re-subset via `python -m fontTools.subset` if you add a glyph); colors always come from the theme tokens via `DynamicResource`.

Both managers persist the user's choice and restore it at startup (`Initialize()` is called from `App.OnStartup` before `MainWindow`).

### Persistence

- **Settings** → Windows registry under `HKCU\Software\Scalpel\Settings` (`App.GetSetting` / `SetSetting`). Install/handler state lives under `HKCU\Software\Scalpel` and the standard Uninstall key.
- **Saved signatures** → `%LOCALAPPDATA%\Scalpel\signatures.json` (`Services/SignatureStore.cs`, `System.Text.Json`).
- **Temp files** → `scalpel_p<pid>_<tag>_<guid>.pdf` under `%LOCALAPPDATA%\Scalpel\Temp`, registered per-session and swept on exit (`CleanupSessionTemps`). The startup sweep (`CleanupStaleTemps`) is **PID-aware** via `Services/TempSweep.cs`: it only deletes files whose owning Scalpel process is gone. Never revert it to a blind `scalpel_*.pdf` wipe - decrypted/repaired/network-copied documents live in that folder, and a second instance starting up used to delete the first window's working copy ("could not open file" mid-session).

### Brand assets (logo / icon)

The app icon is generated, not hand-edited. **`branding/` is the source of truth:** two vector
sources — `scalpel-icon.svg` (the full mark: a steel Fluent squircle + tilted document + a scalpel
with a surgical-red cutting edge) and `scalpel-glyph.svg` (a simplified glyph used ≤ 56px so it stays
legible in the taskbar). Pillow can't read SVG, so `*-master-1024.png` rasters are rendered from the
SVGs (headless Chrome) and committed. `branding/scalpel_logo.py --export` slices both masters into
every asset and **deploys** them: `Resources/scalpel.ico` (EXE `<ApplicationIcon>` + window `Icon=`;
small frames use the glyph), `packaging/Assets/*` (MSIX/Store tiles), and
`store-assets/StoreListingLogo_300x300.png`. Store screenshots (`store-assets/screenshots/*.png`,
1920×1080) are rendered from `design-mockups/store/shot.html`. **Full catalog + how to regenerate: `docs/system-design.md` §6.**

### PDFium is single-threaded - always go through `PdfiumGate`

`Services/PdfiumGate.cs` owns one dedicated thread and **every** PDFium/Docnet call runs on it
(`PdfiumGate.Run(...)`). PDFium keeps global state and Docnet stands up a form-fill environment per
document; using it from more than one thread produces an `AccessViolationException` inside
`FPDFDOC_ExitFormFillEnvironment`, which .NET Framework will not let the app catch (`App.xaml.cs`
deliberately omits `HandleProcessCorruptedStateExceptions`) - so it kills the process with no crash
dialog and nothing in the log. When adding a render path, marshal the **native calls only**, never a
whole loop: the streaming loops call `Dispatcher.Invoke` between pages, and running that on the
PDFium thread would block it on the UI while the UI waits on PDFium. Never abandon a reader either -
a reader left to the GC finalizer is torn down off-thread. **Open readers with
`Services/PinnedDocReader.Open(...)`, never `DocLib.Instance.GetDocReader(...)`:** Docnet 2.6.0 hands
PDFium a managed `FPDF_FORMFILLINFO` that PDFium keeps a pointer to and reads again at teardown; a GC
in between moves it and `FPDFDOC_ExitFormFillEnvironment` jumps through garbage (the same uncatchable
AV, even on the PDFium thread). `PinnedDocReader` pins that block for the reader's life. `Scalpel.Tests` disables xUnit
parallelization for the same reason (`AssemblyInfo.Tests.cs`); do not re-enable it.

### Canvas/PDF coordinates live in one place

`Services/PageSpaceMap.cs` converts rectangles between the rendered canvas (y-down, rotation already
applied) and PDF user space (y-up, unrotated). The crop box and the form-widget overlay both use it.
Do not hand-roll this again: the two call sites previously derived it separately and disagreed at
180 degrees, where the rotation's vertical flip and the y-up/y-down flip cancel out, so y passes
through unchanged. Crop applied the flip anyway and wrote a `/CropBox` for the mirrored half of the
page - and because its forward and inverse copies were wrong the same way, the round trip agreed
with itself and the overlay looked correct.

### pdfium integrity check

`BuildInfo.cs` holds the expected SHA256 of `pdfium.dll`. At startup `CheckPdfiumIntegrity()` decompresses the Costura-embedded pdfium resource and compares hashes; mismatch aborts the app. All-zeros (`PdfiumSha256Disabled`) disables the check for dev/`SkipSign` builds, and dev builds running loose from `bin/` (not Costura-bundled) skip it too. `release.ps1` writes the real hash.

## Conventions

- PDF owner permissions: per-document `Permissions` on `DocumentSession`; every write-out of a restricted, not-unlocked PDF goes through the shared owner-unlock helper.
- C# with `Nullable` enabled and `ImplicitUsings` enabled; `LangVersion=latest`. Collection expressions (`[]`), target-typed `new`, and `switch` expressions are used throughout — match that style.
- I/O and parsing are wrapped in defensive `try { } catch { }` that swallow and fall back (PDFs are untrusted/malformed); follow this pattern rather than letting exceptions reach the user mid-edit.
- Tests (`Scalpel.Tests`) are xUnit and **link the source files directly** (`<Compile Include="..\Services\...">`) rather than referencing the WinExe project. If you move a tested file, update the `.csproj` link paths.
- **User-facing changes (feature / feature-update / bug-fix) must add an entry to the in-app "What's New" popup** — prepend/extend a `Release` in `Services/Changelog.cs` (newest first; keep entries short and user-friendly).

## Further docs

- `docs/OVERVIEW.md` — full architecture/what-it-does reference.
- `docs/KILLERPDF-1.9.8-FEATURE-GAP.md` - every user-facing feature upstream KillerPDF 1.9.8 has that Scalpel lacks (missing / partial), by area, with effort and a ranked top 10.
- `docs/KILLERPDF-UPSTREAM-1.9.8-ANALYSIS.md` - triage of upstream KillerPDF 1.8.61 to 1.9.8 mapped to Scalpel, with the outcome of each item (section 5) and the open follow-ups.
- `docs/KILLERPDF-UPSTREAM-1.8.1-ANALYSIS.md` - inventory of every fix/feature upstream KillerPDF shipped between v1.6.0 (fork point) and v1.8.1, with issue numbers and a transferable / not-transferable split for the port program.
- `docs/UI-REFERENCE.md` — every button/control, mapped to its handler.
- `docs/system-design.md` - **the current Task Home design:** layout (rail, document bar, task panel, Home), the wizard engine and how to add a wizard, the added color tokens, component styles, the code-behind contract, and the brand-asset catalog. Start here for UI/theme/asset work.
- `docs/DESIGN-SYSTEM.md` — the underlying "Studio" design-system mechanics (fonts, icons, type scale, `_Shared.xaml`); still accurate for those primitives, but the toolbar layout it describes is superseded by `system-design.md`.
- **`docs/RELEASING.md` — the canonical release runbook for all three channels (portable / installer / Store). Always follow it when publishing.**
- `docs/STORE-PUBLISHING.md` — MSIX build + Store submission deep-dive (incl. the GPLv3-on-Store licensing note).
- `docs/LOGGING.md` — the local-only JSONL session logging system: per-user log location, format, categories, retention, and QA usage.
