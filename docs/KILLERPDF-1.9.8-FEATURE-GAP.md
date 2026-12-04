# Feature gap: KillerPDF 1.9.8 (upstream) vs Scalpel (main, 2026-12-04)

Sources checked. Upstream: `docs/github-origin` README, CHANGELOG (every `Added` bullet 1.1.0 to 1.9.8),
`Services/ShortcutTable.cs` (the full command table), `Shell/DocumentTools.cs` (the Document tools list),
`Shell/ToolSearch.cs`, `Strings/en-US.xaml` (`Str_Ctx_*`, `Str_Menu_*`, `Str_Pages_*`, `Str_Lbl_*`), `Models/EditingTypes.cs`,
`Features/Cli/CliRunner*.cs` (all option names), plus the Shell/Controls/Services files named below.
Scalpel: `MainWindow.xaml` (every Click/Checked handler and named control), `MainWindow.ContextMenu.cs`,
`MainWindow.KeyboardShortcuts.cs`, `Models/EditingTypes.cs`, `PrintPreviewWindow.cs`, `MainWindow.FileToolbar.cs` (Merge, Split, Insert blank),
`MainWindow.Outline.cs`, `MainWindow.Search.cs`, `MainWindow.Forms.cs`, `MainWindow.Selection.cs`, `Services/*.cs`, `Services/Changelog.cs`, `Strings/en-US.xaml`.
Each Scalpel status was checked by grepping the code, not only the docs.

Legend. Effort: S = days, self-contained; M = one to two weeks or touches several partials; L = a new subsystem.
"Engine" = needs KillerPDF.Engine-level capability (content-stream rewriting, layout reconstruction, new codecs)
that Scalpel's PdfSharpCore + PDFium (Docnet) + PdfPig stack does not offer; "partly" = doable in a reduced form.

Note: `docs/UI-REFERENCE.md` is out of date (pre-ribbon toolbar, 6-item Tools menu, 6 languages). The code was used as the truth.

---

## 1. Gap table

### Viewing & navigation

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Two-page continuous view (facing rows that scroll) | `Str_View_TwoPageContinuous`, 1.9.3 | Missing - `ViewMode { Single, Continuous, TwoPage, Grid }` only | M - new layout branch in ViewMode/Zoom/continuous render queue | no |
| Book mode (cover page alone, then facing pairs) | `Str_View_BookMode`, 1.7.2 | Missing | S - offset of one in the two-page pairing | no |
| Split pane: two documents side by side in one window (F10) | `Shell/SplitPane.cs`, 1.7.0 | Missing | L - MainWindow assumes one viewer; every partial reads `_s` canvases | no |
| Night mode / invert document colors (Ctrl+I, per pane, optional "invert images too") | 1.6.5, `Str_DocInvertSetting` | Missing (grep "Invert" hits only a zoom comment) | S - invert the rendered bitmap in the render path | no |
| Jump history Back/Forward (Alt+Left/Right, mouse X buttons) for links, bookmarks, jumps | 1.6.4, `Str_KS_BackForward` | Missing | S - a per-session stack pushed on link/outline/Home/End/goto | no |
| Search options: Match case, Whole word | `Features/Search/SearchController.cs` | Missing - search is case-insensitive substring only | S - PdfPig word data already loaded | no |
| Side-by-side compare with synced scroll/zoom and changed regions outlined | `Shell/PdfComparison.cs`, `ComparisonBarDock.cs`, 1.8.0 | Partial - Tools > Compare gives a per-page percent report, no visual panes | M - needs a second viewer (or overlay diff image on the current page as a cheaper step) | no |
| Structural comparison (text, metadata, fonts, structure report) | `DocumentTools` key C, `--compare-structure` | Missing | M - PdfPig text diff + PdfSharpCore catalog diff | no |
| Read EPUB and DjVu books in tabs | 1.9.3 | Missing | L - new format readers | yes |
| Color-managed viewing on profiled monitors, printer soft proofing | 1.9.3, `Shell/ColorManagement.cs` | Missing | L - ICC transform of every render | yes |
| Two-column thumbnail sidebar | 1.9.3 | Missing | S | no |
| Optional title-bar Previous/Next page buttons | 1.9.0, Alt+Shift+N | Missing - page box, arrows, PgUp/PgDn only | S | no |

### Editing text

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Paragraph editing (resizable box, alignment, spacing, preview) | `Shell/ParagraphEditing.cs`, `Controls/ParagraphEditDialog.cs`, 1.9.0 | Partial - existing text is edited one line at a time (`InlineTextEdit`, `ContentTextRemover`) | L - multi-line run removal and reflow | partly |
| Find and Replace in the page's own text (Ctrl+H, Replace All) | `Services/TextReplacePlanner.cs`, `Str_Replace_*`, 1.9.0 | Missing | M-L - could drive the existing line TextEdit pipeline per match | partly |
| Edit recognized text on scans (matches scan color, size, closest font, tilt) | `Services/ScanLineEdit.cs`, 1.9.2 | Missing | L | partly |
| Font family choice for text boxes | `Shell/TextSettingsBar.cs` (`Str_Bar_Font`) | Missing - fixed Segoe UI/Noto stack | M - must also embed the chosen font through `PdfFontResolver` | no |
| Letter spacing for text boxes (align to preprinted boxes) | 1.8.0, `Str_Bar_LetterSpacing` | Missing | S-M - burn must match | no |
| Text box background fill / whiteout with opacity | 1.6.0, `Str_Bar_NoFill`, `Str_Bar_FillOpacity` | Missing - B/I/U and color only | S | no |
| Strikethrough style on text boxes | `TextSettingsBar` | Missing | S | no |
| "Enter commits text" toggle (Shift+Enter for new line) | 1.9.3 | Missing - Enter behavior fixed | S | no |
| Paste text or image from clipboard as a new mark (Ctrl+V) | 1.6.0, `Str_St_PastedImage` | Missing (no `Clipboard.GetImage` anywhere) | S - reuse ImageAnnotation/TextAnnotation | no |
| Select, move, resize, delete existing PDF pictures; Save Picture As; Replace; flip; color-correct | 1.9.3 to 1.9.5, `Shell/PictureCard.cs` | Missing | L - XObject placement rewriting | yes |
| Extract Image (lift part of a scan) and Rasterize Region | `Shell/ExtractImage.cs`, `Shell/RasterizeRegion.cs` | Missing | M - PDFium crop render + PdfSharpCore place | no |

### Annotations & markup

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Shapes: rectangle, ellipse, free-form polygon, optional fill | `Shell/Shapes.cs`, `EditTool.Shape`, 1.6.5 | Missing - EditTool has no Shape; Highlight is the only box | M - new annotation type, hit test, burn, rotate remap | no |
| Text markup from a text selection: strikethrough, underline | `EditTool.Strikethrough/Underline`, `Shell/ContextMenu.cs` | Missing | M - PdfPig word boxes already used by text selection | no |
| Highlight that follows the selected words (not a dragged box) | `AnnotateTextSelectionExt` | Partial - Highlight is a dragged rectangle | M | no |
| Copy / cut / paste marks (also across pages and tabs) | `Services/MarkupClipboard.cs` | Missing | S-M | no |
| Multi-select marks (Shift+click, marquee across pages) | 1.6.0 | Missing - `SelectAnnotation` holds one mark | M | no |
| Group/ungroup, align, distribute, same size (Arrange) | `Services/AnnotationArrange.cs`, 1.9.5 | Missing | M - needs multi-select first | no |
| Bring to front / send to back, Duplicate mark | 1.9.7 mark card | Missing | S | no |
| Arrow-key nudge of a selected mark | `Services/AnnotationNudge.cs` | Missing | S | no |
| Free rotate and scale of marks | `Services/AnnotationRotate.cs`, `AnnotationScale.cs` | Partial - corner resize on images/signatures only | M | no |
| Restyle an existing mark (color, fill, opacity, width) from its right-click card | `Shell/AnnotationCard.cs`, 1.9.7 | Partial - text boxes re-edit on double-click; ink/line/highlight cannot be restyled | S-M | no |
| Measure perimeter, area, angle; scale calibration; marks that stay on the page | `Shell/MeasureBar.cs`, `Controls/MeasureScaleDialog.cs` | Partial - temporary distance readout only (`MeasurementCalculator`) | M | no |
| Measurement report with CSV export | `Controls/MeasurementReportDialog.cs` | Missing | S after the above | no |
| Add new comments (sticky notes), replies, threads, Comments side panel | `Shell/Comments.cs`, `Str_Comments_Add/Reply`, 1.9.0 | Partial - Tools > Comments reads, edits text/author and deletes existing comments | M - write /Text annots and /IRT replies with PdfSharpCore | no |

### Pages

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Duplicate page | `Str_Ctx_DuplicatePage`, `--duplicate-page` | Missing | S | no |
| Reverse page order | `Str_Pages_Reverse`, `--reverse-pages` | Missing | S | no |
| Insert pages from another file or open tab, before/after a chosen page, with range | `Shell/InsertPages.cs`, `Controls/InsertPagesDialog.cs`, 1.9.7 | Partial - Merge always appends at the end | S-M - annotation remap already exists (`AnnotationPageRemap`) | no |
| Merge dialog: add files and folders, drag to order, thumbnail page arrange | `Controls/MergeFilesDialog.cs`, 1.9.5/1.9.6 | Partial - Merge uses a file picker, picker order | M | no |
| Drop PDFs/images at an exact spot in the Pages panel; drag pages between documents | 1.8.0 | Missing - drag reorders within one document only | M | no |
| Extract options: every page as its own PDF, every N pages, typed list like 1-3,7 | `Controls/SplitDialog.cs`, 1.9.3 | Partial - extracts the sidebar selection to one PDF | S | no |
| Delete pages by typed range | `Controls/DeletePagesDialog.cs` | Partial - deletes the sidebar selection | S | no |
| Blank page / New document size (current, Letter, A4, Legal, custom) | `Controls/BlankPageDialog.cs`, 1.8.5 | Missing - A4 hard-coded (`FileToolbar.cs:421`) | S | no |
| Fix orientation (detect sideways/upside-down scans and turn them) | `Str_Pages_FixOrientation`, `--fix-orientation` | Missing | M - Tesseract OSD (`--psm 0`) per page | no |
| Automatic deskew of crooked scans | `Str_Pages_Straighten` | Partial - manual fine angle (Transform) and manual 4-corner perspective (Straighten) | M | no |
| Divide scanned two-page spreads into single pages | `Shell/DivideSpreads.cs` | Missing | S-M - duplicate page + two CropBoxes | no |
| Resize pages to a paper size | 1.9.2 `--crop` resize | Partial - Transform scale only | S | no |
| Transform: grayscale, black-and-white threshold, levels, DPI resample, JPEG quality, page-by-page preview | 1.7.2, 1.8.0, `Controls/TransformWindow.cs` | Partial - Transform rotates/deskews/scales/flips; grayscale/BW exist only in Export images | M - `PageQualityConverter` can be reused | no |

### Forms

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Create form fields (text, check box, radio, list, dropdown, signature) | `EditTool.FormField`, `Shell/FormTools.cs` | Missing - fill only | L - AcroForm authoring, appearances, burn and undo | no |
| Recognize fields on a flat form automatically, with review | 1.9.0, `Controls/FormRecognitionReviewDialog.cs` | Missing | L - box/line detection (some heuristics exist in `TextEntryPlaceholder`) | no |
| Flatten forms only (keep vector page content) | `--flatten-forms`, `Controls/FlattenOptionsDialog.cs` | Partial - Save Flattened rasterizes every page | M - merge widget appearances into page content | no |
| Import/export form data and comments (FDF, XFDF, JSON) | `Shell/DataExchange.cs` | Missing | M | no |
| XFA to AcroForm conversion | 1.9.0, `--xfa-to-acroform` | Missing | L | yes |
| Field calculations (limited script subset) | 1.9.0 | Missing | L | no |
| Text field presets (save and reuse values) | `Controls/TextFieldPresetsDialog.cs` | Missing | S | no |
| Field border color, width, style | `Controls/FieldBorderDialog.cs`, 1.9.7 | Missing | S | no |
| Field card: copy name/value, clear value, Fill Unused Space (Z) | 1.9.7 | Missing | S | no |

### Signatures & certificates

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Signature validation panel (signers, chain, signing time, timestamps, changes after signing) | `Shell/Signing.cs`, `Str_DocumentTools_Signatures`, 1.9.0 | Missing - signs only, never verifies | M - `SignedCms` + ByteRange check work on net48 | no |
| App certificate catalog (import, inspect, trust, remove) | `Controls/CertificateCatalogDialog.cs` | Partial - Windows store picker and .pfx file | M | no |
| Signature editor: ink threshold, pen width, feathering, ink color, paper-background removal on imported images | 1.9.0, 1.9.5, `Services/SignatureInk.cs` | Partial - draw or import as-is | M | no |
| SVG vector signatures | `Services/SvgSignatureImporter.cs` | Missing | M | no |
| Ghost preview at the pointer and wheel-resize before placing | 1.9.2 | Missing | S | no |
| Visible digital signature layout: templates, live preview, any position and size, into an existing signature field | 1.8.0, `Controls/SignDocumentDialog.cs` | Partial - visible box in a chosen corner of page 1 | M | no |
| Shared image library for images, watermarks and signatures | `Services/ImageAssetStore.cs` | Missing | S | no |

### Security & redaction

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Redact by text search (mark every match) | `Controls/RedactionFindDialog.cs`, `Str_Redact_MarkSearch` | Missing - only Highlight marks become redaction areas | M - PdfPig match boxes into the existing `RedactionService` | no |
| Redact by sensitive-data pattern (emails, phones, IDs, regex) | 1.9.0, `--pattern`, `--regex` | Missing | M | no |
| Redaction that keeps the rest of the page as live text | 1.9.0 | Partial - affected pages become images | L - true content removal | partly |
| Dedicated Redact tool with its own marks, clear, and verify step | `EditTool.Redact`, `Controls/RedactionFinishDialog.cs` | Partial - reuses Highlight marks; no verification report | S | no |
| AES-256 encryption | 1.9.0 | Missing - 128-bit (`PdfDocumentSecurityLevel.Encrypted128Bit`) | L - PdfSharpCore has no AES writer | partly |
| Certificate (public-key) recipient encryption, opening certificate-encrypted PDFs | 1.9.0 | Missing | L | yes |
| Sanitize hidden data (JavaScript, attachments, hidden layers, form actions, comments) | `--sanitize`, `Shell/DocumentRepairs.cs` | Partial - `MetadataSanitizer` clears Info + XMP only | M | no |

### OCR & scanning

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Scan from a scanner straight to PDF (TWAIN) | `Services/TwainScan.cs`, `Shell/ScanToPdf.cs` | Missing | M - WIA is the easier route on net48 | no |
| Convert Scan to Text (replace scanned words with real text, review uncertain words) | 1.9.0, `Controls/ScanTextReviewDialog.cs` | Missing - OCR adds an invisible layer only | L | partly |
| Review recognized words before writing the searchable copy | `Controls/ScanTextReviewDialog.cs` | Missing | M | no |
| Guided "clean scan" task (deskew, orientation, black-and-white, compress) | `Shell/GuidedTasks.cs` | Missing | M | no |
| OCR languages Ukrainian, Norwegian, Slovenian, Swedish, Vietnamese | `Services/OcrLanguages.cs` | Partial - 21 languages in `OcrAssets`, these five absent | S | no |

### Conversion & export

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Export to Word (DOCX) | `Services/DocxConverter.cs` | Missing | L - layout reconstruction | yes |
| Export tables to Excel/CSV with table review | `Shell/TableExport.cs`, `Controls/TableExportDialog.cs` | Missing | L | partly |
| Export to PowerPoint, HTML, Markdown, plain text, JSON | `Controls/ExportDocumentDialog.cs` | Partial - OCR "Extract All Text" to .txt/.md | S for PdfPig text/markdown/JSON, L for the rest | partly |
| Export / Save as EPUB | 1.9.5, 1.9.6 | Missing | L | yes |
| DOCX/XLSX to PDF; DOC/XLS through installed Office | `Services/OfficeConversion.cs` | Missing | L (Office interop route M) | partly |
| Images to PDF (open JPG/PNG/TIFF as a PDF; Explorer "Save as PDF" verb) | `Services/ImagesToPdfCommand.cs`, 1.9.3 | Missing - open filter is PDF only | S | no |
| Drop a folder or .zip to merge it or open each PDF | 1.6.0, `Services/DropImport.cs` | Missing - non-PDF drops are ignored | S | no |
| Compress to ZIP | `Str_Menu_CompressZip` | Missing | S | no |
| Reduce File Size without rasterizing (image recompression, unused-resource cleanup) | `Shell/ReduceSize.cs` | Partial - Compress rasterizes every page to JPEG | M | no |

### Print & production

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Print scale: fit, shrink oversized, custom percent; position and margins | 1.6.0, 1.9.2, `Controls/PrintPreviewWindow.cs` | Missing - printer, orientation, copies, range, odd/even, grayscale, duplex only | S-M | no |
| Pages per sheet (N-up printing) | 1.6.0 | Missing | M | no |
| Paper size and paper source | 1.7.2 | Missing | S | no |
| Reverse order and long/short-edge binding | 1.9.2 | Partial - duplex on/off | S | no |
| Remember last printer and print settings | 1.6.1 | Missing - `PrintPreviewWindow` reads/writes no settings | S | no |
| Print with a printer ICC profile, rendering intent, black-point compensation | 1.9.6 | Missing | L | yes |
| Windows shell Print verb / print to a named printer | 1.9.3 | Missing | M | no |
| Imposition: N-up, booklet, poster/tile, step-and-repeat, cut-stack | `Controls/ProductionLayoutDialog.cs` | Missing | M-L | no |
| Bates numbering across a batch of files | `Controls/BatesBatchDialog.cs` | Partial - single document | S | no |
| Separations preview (process and spot plates) | `Controls/SeparationPreviewDialog.cs` | Missing | L | yes |
| Preflight fixes, custom profiles, print-production report | 1.9.0, 1.9.2 | Partial - Preflight report only, no fixes or profiles | M | partly |

### Organization (bookmarks / layers / attachments / comments)

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Bookmark editing: add, child, rename (F2), drag reorder, retarget, delete, delete all | 1.6.4, `Services/BookmarkTreeEdit.cs`, `Shell/OutlineDrag.cs` | Partial - read-only outline tree | M - mind the `/Outlines` PdfSaveGuard gotcha | no |
| Expand/collapse all bookmarks | 1.8.1 | Missing | S | no |
| Auto bookmarks from headings | `Controls/BookmarkDetectionDialog.cs` | Missing | M - font-size heuristics on PdfPig words | no |
| Insert a table-of-contents page from bookmarks | `Controls/TableOfContentsDialog.cs` | Missing | M | no |
| Bookmark import/export (JSON) | `--set-bookmarks`, `BookmarkData` tool | Missing | S | no |
| Navigation audit and repair (broken links and bookmarks) | `Controls/NavigationRepairDialog.cs` | Missing | M | no |
| Attachments: list, open, save, add, edit, delete | `Controls/AttachmentEditorDialog.cs` | Missing (no `/EmbeddedFiles` code) | M | no |
| Portfolios (PDF collections) view and edit | `Controls/PortfolioEditorDialog.cs` | Missing | L | partly |
| Layers (optional content) panel: show/hide, edit | `Controls/LayerEditorDialog.cs` | Missing (no `/OCProperties` code) | L - Docnet does not expose OCG visibility for rendering | partly |
| Page labels (i, ii, 1, 2...) editor | `Controls/PageLabelsDialog.cs` | Missing | S-M | no |
| Initial view settings (layout, zoom, hide toolbar on open) | `Controls/InitialViewDialog.cs` | Missing | S | no |

### Accessibility

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Accessibility review and repairs (alt text, language, reading order, table headers) | `Shell/AccessibilityReview.cs`, `AccessibilityRepairs.cs` | Missing | L - needs the structure tree | partly |
| PDF/UA-1 and PDF/UA-2 checks | 1.9.5, `--pdfua` | Missing | L | yes |
| Screen-reader support for the app and the document text | `Controls/AccessibleControls.cs`, 1.9.0 | Partial - `AutomationProperties` used only in the tab strip; none in `MainWindow.xaml` | M - names for every ribbon control; document text peer is L | no |
| Whole-app UI scale (70 to 250%) | `Shell/AppScale.cs`, 1.6.5 | Missing | S-M - root LayoutTransform + persisted setting | no |
| Visual keyboard map in the shortcuts overlay | `Shell/KeyboardMapOverlay.cs` | Partial - list overlay only | S | no |

### Automation & CLI

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Headless CLI: merge, split, extract, rotate, delete, reorder, blank, duplicate, flatten, decrypt, protect, to-image, OCR, print, bates, metadata, bookmarks, crop, search | `Features/Cli/CliRunner*.cs` (about 190 options) | Missing - command line takes file paths and `--lang-file` only | M for the core page/tools ops (services are already WPF-free), L for parity | no (export/convert verbs: yes) |
| Batch resave / batch render over a folder tree with a report | `--batch-resave`, `Features/Cli/BatchRunner.cs` | Missing | S once a CLI exists | no |
| Macros (saved step sequences run on files) | `Shell/Macros.cs`, `Controls/MacroDialog.cs` | Missing | L | no |
| Guided tasks (prepare email copy, clean scan, redact, create fillable form) | `Shell/GuidedTasks.cs` | Missing | M | no |
| Watched folders (process files dropped into a folder) | `App.WatchedFolders.cs`, `Services/WatchedFolderService.cs` | Missing | M | no |
| Data merge (CSV/JSON/XLSX into a template) | `Shell/MacroDataMerge.cs` | Missing | L | no |
| `killerpdf://` link handler to open a web PDF | `Services/ProtocolRegistrar.cs` | Missing (and at odds with Scalpel's local-only stance) | S-M | no |

### Tabs & windows

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Reopen closed tab (Ctrl+Shift+T) | `Services/ClosedTabs.cs`, 1.9.5 | Missing | S - keep a stack of closed paths | no |
| Tear a tab out into a new window; move tabs between windows | `Shell/TabTearOut.cs`, 1.9.5 | Missing - single window by design | L | no |
| Tabs at the top or the bottom | `Shell/TabPlacement.cs` | Missing | S | no |
| Close all tabs | `Str_Ctx_CloseAllTabs` | Partial - Close, Close others, Close to the right | S | no |
| Close to the system tray | `Shell/CloseToTray.cs` | Missing | S | no |
| Snap Layouts flyout on the custom maximize button; Alt+drag move/resize | `Controls/SnapLayouts.cs`, `Controls/AltDrag.cs` | Missing | S-M | no |
| Ask on quit whether to reopen tabs (with remember choice) | 1.6.1 | Partial - always restores | S | no |

### Settings & UI

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| Command search (Ctrl+K) over every command, fuzzy, in any language | `Shell/ToolSearch.cs`, `Services/CommandSearch.cs` | Missing | M - needs a command catalog | no |
| Customizable keyboard shortcuts | `Shell/ShortcutCustomize.cs`, `Services/ShortcutRemap.cs` | Missing | M | no |
| Keyboard shortcuts on/off toggle (Ctrl+Shift+K) | 1.8.5 | Missing | S | no |
| Customize toolbar (reorder/hide) and toolbar style (icons, text beside/under) | `Controls/CustomizeToolbarDialog.cs`, `Shell/ToolbarStyle.cs` | Missing | M (ribbon makes this harder) | no |
| Customizable right-click cards | 1.9.5, `Shell/ContextMenu.cs` | Missing - plain hard-coded English context menus | M | no |
| Sidebar on any side (left/right/top/bottom) | `Shell/SidebarSide.cs` | Missing - left only | M | no |
| More themes (14) and a film-grain switch | `Controls/ThemePicker.cs`, 1.7.2, 1.9.5 | Partial - Dark/Light/High Contrast x 4 accents | M - design decision | no |
| Clear all Data and "re-enable don't-ask-again prompts" in Settings | 1.6.0, 1.9.8 `Shell/AppSettings.cs` | Missing - data wipe exists only in uninstall (`Installer.WipeAllData`) | S | no |
| Confirm before opening links | 1.7.0 | Missing - links restricted to web/email, no confirm option | S | no |
| Own themed Open/Save dialogs (pinned folders, recent places, views) | `Controls/FileDialog.xaml` | Missing - Win32 dialogs | L - questionable value | no |
| Hide toolbar (Alt+M) / collapse ribbon | 1.7.4 | Missing | S | no |

### Languages

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| German, French, Italian, Japanese, Korean UI | `Strings/de-DE.xaml` etc. | Missing | M each - 448 keys; upstream text is GPLv3 and reusable but keys differ | no |
| Polish, Czech, Hungarian, Kazakh, Vietnamese UI | `Strings/*.xaml` | Missing | M each | no |
| Ukrainian, Norwegian Bokmal, Brazilian Portuguese, Slovenian, Swedish UI | `Strings/*.xaml`, 1.8.80, 1.9.0, 1.9.6 | Missing | M each | no |

(Scalpel: 9 languages; upstream: 22. 7 overlap: en, es, zh-TW, zh-CN, bn, tr, ru.)

### Install & updates

| Feature | Upstream (where) | Scalpel status | Effort and why | Engine? |
|---|---|---|---|---|
| One-click in-app update that installs a verified signed release | `Services/TrustedUpdate.cs`, `Services/UpdateService.cs` | Partial - opt-in, notify-only, opens website/Store | M - download + Authenticode check + swap | no |
| Install for all users (admin) | 1.7.0 | Missing - per-user self-install, Inno, MSIX | M | no |
| File Explorer and classic Outlook preview pane | `PreviewHandler/` | Missing | L - separate COM preview handler DLL with its own PDFium host | no |
| Chocolatey and WinGet packages | `choco/`, `build/New-WinGetManifest.ps1` | Missing | S | no |
| Portable mode keeps data in a folder beside the EXE | 1.8.3 | Missing - registry + %LOCALAPPDATA% | M | no |
| Explorer multi-select handed over as one launch (DelegateExecute) | 1.9.7 (#513) | Partial - single-instance pipe forwards each launch (open item in the 1.9.8 analysis) | M | no |

### Upstream features confirmed present in Scalpel (not gaps)

Tabs with per-tab state and session restore, single instance, recent files with privacy toggle, full screen, Document Info,
fit width/page/actual size, pinch zoom, column-aware text selection, Home/End/PgUp/PgDn, text/highlight/draw/line/image tools,
B/I/U with Ctrl+B/I/U, color picker with eyedropper, crop with range, page rotate/move/delete/insert blank/extract,
merge (append), page numbers/Bates/header-footer, watermark, Transform (rotate/deskew/scale/flip), perspective straighten,
compare report, measure distance, form filling incl. comb fields and OCR fill, OCR (searchable, region, page/clipboard,
extract text, language picker, progress/cancel), redact (rasterizing), password protect/remove, owner permissions,
metadata removal, digital signing with .pfx or Windows store, RFC 3161 timestamp, visible signature, preflight report,
comments read/edit/delete, export page images, print preview with odd/even, grayscale, duplex, What's New after update.

---

## 2. Things Scalpel has that upstream does not

- Hebrew and Arabic interface with full right-to-left mirroring (upstream ships neither language).
- Arabic cursive shaping (`ArabicShaper`) plus a UAX #9 bidi reorder for typed Hebrew/Arabic burned into PDFs (upstream has bidi line handling but no Arabic shaper was found).
- Long-term validation (LTV) embedding when signing: certificate chain and revocation data (`RevocationCollector`); upstream only inspects /DSS.
- Local JSONL diagnostic session logs with 90-day retention, opened and cleared from Settings (`Logger`, `docs/LOGGING.md`).
- Office-style ribbon with a Quick Access Toolbar.
- Update check that is opt-in and never downloads or runs code (privacy stance).
- A ~6 MB single EXE on .NET Framework 4.8, which ships with Windows, so no runtime install (upstream needs .NET 10).

---

## 3. Top 10 recommendations (user value vs effort)

1. Page quick wins (S): duplicate page, reverse order, blank/new page size, extract every page or every N, delete by typed range.
2. Viewer quick wins (S): reopen closed tab (Ctrl+Shift+T), night-mode invert, Back/Forward jump history, search Match case / Whole word.
3. Print dialog upgrades (S-M): fit/shrink/custom scale, paper size, pages per sheet, reverse order, remember last settings.
4. Images to PDF plus folder/zip/image drop and Insert Pages at a chosen position instead of append-only Merge (S).
5. Shapes (rectangle, ellipse, arrow/polygon) and text-selection markup (strikethrough, underline, word highlight) (M).
6. Add sticky-note comments and replies, building on the existing `PdfComments`/`CommentsWindow` (M).
7. Redact by text search and by patterns (emails, phones, IDs), feeding the existing `RedactionService` (M).
8. Bookmark editing in the Outline panel (add, rename, reorder, delete, expand/collapse all) (M).
9. Headless CLI for the core operations, reusing the WPF-free services (merge, split, rotate, flatten, protect, to-image, OCR, Bates) (M).
10. Create form fields (text, check box, dropdown, signature) so users can make fillable forms, not only fill them (L).
