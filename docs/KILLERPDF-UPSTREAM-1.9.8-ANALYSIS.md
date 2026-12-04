# KillerPDF upstream analysis: 1.8.61 to 1.9.8

Continues `docs/KILLERPDF-UPSTREAM-1.8.1-ANALYSIS.md` and `docs/KILLERPDF-UPSTREAM-1.8.61-ANALYSIS.md`.
The reference dump under `docs/github-origin/` is now **v1.9.8** (tag `v1.9.8`, commit `d9ae085`,
2026-11-28) from <https://github.com/SteveTheKiller/KillerPDF>. It was replaced from that tag; the
old v1.8.1 copy is gone.

Checked 2026-12-04. Sources: `git log v1.8.61..v1.9.8` (5,405 commits, 3,380 files, +696,787 / -25,042),
the upstream `CHANGELOG.md` sections for 1.8.70 through 1.9.8, the GitHub release notes, and a grep
of the Scalpel tree for the areas each change touches.

This is a **release-level** triage. It is not a per-commit verdict list like the 1.8.61 doc. Most
of the 5,405 commits are UI polish for the new shared design system or are tied to the new engine,
so they are classified by area below. Individual commits can be pulled from the upstream history
when a port is started.

---

## 1. Executive summary

| Release | Date | Upstream headline |
|---|---|---|
| 1.8.70 | 2026-09-24 | Four-digit version numbers; hardened native loading and release verification; page delete keeps annotations; Form XObject merges |
| 1.8.71 | 2026-09-26 | CLI for rotate, delete, reorder, blank pages, duplicate, details, search; print orientation from the PDF; installer retry |
| 1.8.80 | 2026-10-05 | Ukrainian, Norwegian Bokmal, Brazilian Portuguese; detachable tabs; Hebrew save order (#435); large-PDF page-link cost |
| 1.8.90 / 1.8.91 | 2026-10-14 | Saving, form printing, color picker; packaged theme-picker crash fix; crypto dependency update |
| 1.9.0 "Overkill" | 2026-10-29 | **Own PDF engine (KillerPDF.Engine) replaces PDFium, Docnet and PdfPig**; permanent redaction; AES-256 protection; signatures and RFC 3161 timestamps; Office export; OCR scan-to-text; forms; automation |
| 1.9.1 | 2026-10-31 | Redaction hardening; protected-file handling; edits kept through saves and exports; paragraph editing; damaged-PDF recovery |
| 1.9.2 | 2026-11-02 | Follows the owner's limits when saving, printing and exporting; editing recognized text on scans; reverse and binding-edge printing |
| 1.9.3 | 2026-11-15 | Native EPUB and DjVu reading; picture extraction; faster large PDFs; one-step page delete |
| 1.9.4 | 2026-11-15 | Rasterize Region removes the text inside the box; printing a turned page no longer crashes |
| 1.9.5 | 2026-11-20 | Trash Polka theme; merge dialog; moving tabs between windows; session restore; EPUB export; PDF/UA validation; security round |
| 1.9.6 | 2026-11-24 | Swedish, Korean; interface refinements |
| 1.9.7 | 2026-11-27 | Redesigned document tabs; context cards for marks, comments and form fields; Explorer open handler fixes (#513); temp cleanup |
| 1.9.8 | 2026-11-28 | "Quick bugfix" release: App Settings window; OCR threshold fixes for gray scans; tab and temp-copy cleanup (#495); Clear all Data |

### Structural notes

- **The engine changed completely.** Scalpel renders with PDFium (Docnet) and extracts text with
  PdfPig. Upstream dropped all three for `KillerPDF.Engine`. Most engine-level fixes (font
  handling, JBIG2, JPEG 2000, transparency, CMYK, cross-reference repair) therefore have no code
  to port. Only the **behaviour** can be copied, and only where Scalpel's own pipeline has the
  same bug. Each one is checked against the Scalpel tree in section 3.
- Upstream targets **.NET 10**. Scalpel targets **.NET Framework 4.8**. Anything that depends on
  the engine or on newer framework APIs is not portable as code.
- Upstream's document tabs were redesigned twice in this range (1.9.7 and 1.9.8). Scalpel's tabs
  are their own live-session design (`MainWindow.Tabs.cs`, `DocumentSession`), so upstream's tab
  visuals are not a port target. Its tab lifecycle fixes (#495 temp copies, closing inactive tabs,
  session restore) are.
- Upstream's UI is now a **shared "Killer Tools" design family** (Killer Sans, shared palette,
  shared menus and dialogs). Scalpel has its own "Clinical" ribbon design. Do not port the family
  styling. Only the behaviours behind it (dialog defaults, Esc/Enter handling, focus) are candidates.
- Upstream's **Office, EPUB, DjVu, TWAIN and Explorer/Outlook preview** features rely on the new
  engine and on Windows components. They are listed as not transferable unless a separate feature
  decision is made.

---

## 2. Verdict legend

| Verdict | Meaning |
|---|---|
| **Port** | The same bug or gap exists in Scalpel's tree, and the fix is independent of the engine. |
| **Verify** | Scalpel has the code path, but it is unknown whether it has the same defect. Check before porting. |
| **Idea** | A new feature that fits Scalpel's scope. Needs a product decision. |
| **Skip** | Engine-only, .NET 10-only, shared-family styling, or outside Scalpel's scope. |

---

## 3. Items mapped to Scalpel

### 3.1 Redaction (1.9.0, 1.9.1, 1.9.4)

Scalpel has `Services/RedactionService.cs` and `Services/ContentTextRemover.cs`, and the Tools menu
has a Redact entry.

| Upstream change | Verdict | Note |
|---|---|---|
| 1.9.1: redaction removes covered vector content and sensitive descriptions; refuses output when form values or descriptions cannot be safely removed | **Not affected** (checked, Task 2) | Check whether Scalpel's redaction leaves text in form field values, annotation contents, and XMP or document-info descriptions. |
| 1.9.1: marks survive page edits and Undo | **Fixed (Task 1)** | Scalpel keeps redaction marks as overlays until save. Check what happens after a page move or delete. |
| 1.9.4: Rasterize Region removes the text inside the box | **Not affected** (no such feature) | Scalpel has a `Rasterize` path in `PdfCompressionService` and page rasterization in `DocnetPageRasterizer`. Check whether a region rasterize leaves the underlying text extractable. |

### 3.2 Protected files and owner permissions (1.9.1, 1.9.2)

Scalpel's open path reads encrypted files through PdfSharpCore and decrypts to a temp copy.

| Upstream change | Verdict | Note |
|---|---|---|
| 1.9.2: follows the owner's limits when saving, printing and exporting (a user-password-only open applies the permissions; the owner password lifts them) | **Fixed (Task 3)** | Scalpel's `PdfEncryptionService` and `PdfSaveGuard` are involved. Check that a permissions-restricted file cannot be saved, printed or exported by Scalpel without the owner password. |
| 1.9.1: protected-file handling; protected PDFs request their password and decrypt readable content | **Not changed** (fallback chain preserved) | Compare with Scalpel's Modify, ReadOnly, Import-copy and PDFium fallback chain. |
| 1.8.91 and 1.9.5: security round (crypto dependency update, forwarded-open restrictions, installer folder checks) | **Fixed (Task 4)** | Scalpel's single-instance pipe (`SingleInstance.cs`) forwards command lines. Check that it is limited to the same Windows account. |

### 3.3 Saving, edits and undo (1.8.70, 1.8.80, 1.9.1, 1.9.2)

| Upstream change | Verdict | Note |
|---|---|---|
| 1.8.70: page delete keeps annotations on retained pages | **Fixed (Task 1)** | Scalpel's `PageSelection` and `SaveAnnotations` flow. Check annotations on pages after a deleted page. |
| 1.8.80: Hebrew letter order preserved when saving text placed on a PDF (#435) | **Port - done (Task 8)** | Tests showed `BidiReorder.ToVisual` was affected: "shalom 123 abc" saved as "123 abc shalom" (the number and the English word swapped places), and brackets around Hebrew were not mirrored. Rewritten to follow the UAX #9 rules (W4, W5, W7, N1, N2, L2, L4). Covered by `BidiReorderTests` and `MultilingualPdfTests`. |
| 1.9.2: lets the user edit recognized text on scans | **Idea** | Scalpel OCR writes an invisible text layer. Editing it would be a new feature. |
| 1.9.1: edits kept through saves and exports | **Fixed (Task 6)** | Check Scalpel's "unsaved annotations survive export" behaviour across Save As and Extract Pages. |

### 3.4 OCR (1.9.0, 1.9.8)

Scalpel has `OcrService`, `TesseractCliOcrEngine` and `OcrAssets`.

| Upstream change | Verdict | Note |
|---|---|---|
| 1.9.8: OCR sets its thresholds locally so a gray scan on a white page reads | **Not fixed** (local thresholding hurt light text in testing) | Tried in Task 10 (`-c thresholding_method=2`, Sauvola) and removed after the final review: on Tesseract 5.4.0 it took light-gray text (gray 180-210 on white, or on a light-gray page) from 100% to 0% of words read, and gained at most 2 points elsewhere. Scalpel keeps Tesseract's default thresholding. Revisit only with a real gray scan the default fails on. |
| 1.9.8: a sharp scan keeps its detail when a low-resolution background is the page's largest image | **Not checked** | Relevant if Scalpel picks the largest image on a page for rasterization. |
| 1.9.8: OCR near the source resolution so pasted spreadsheets read whole columns | **Not checked** | Check `RecognizeRegionText` (OCR Region). Its render resolution may be too low for dense columns. |
| 1.9.0: OCR checks installed languages and keeps the Tesseract fallback for invalid models | **Fixed (Task 10)** | Check `OcrAssets` language checks. Relevant to the OCR installer bundle TODO in memory. |

### 3.5 Tabs and temp files (1.8.80, 1.9.1, 1.9.7, 1.9.8)

Scalpel already deletes per-tab temp files on close (`App.ReleaseTempFiles(owner)`).

| Upstream change | Verdict | Note |
|---|---|---|
| 1.9.8 (#495): closing a window releases its tabs' temp copies; a saved tab keeps at most two; a finished save deletes its temp copies at once | **Fixed (Task 7 and final review)** for page operations, Save and Save As: each deletes the working copy it replaces (Save keeps the one the sidebar thumbnails still read until the next page operation, so a saved tab keeps at most two). Undo, redo and the Tools-menu paths still keep theirs until the tab closes. | Scalpel's per-session release already covers close. |
| 1.8.80: closing inactive tabs keeps the active document and sidebar | **Not affected** (`CloseSession` leaves the active session untouched) | Check `CloseMany` for the active-tab selection. |
| 1.9.5: session restore | **Fixed (Task 11)** (a moved file closes with one message; startup restore already dropped missing files) | Scalpel already has `TryRestoreOpenTabs()` and deferred tabs. Compare behaviour for a restored tab whose file has moved. |
| 1.9.5: moving tabs between windows | **Idea** | Scalpel is single-window. Not a port. |
| 1.9.1 and 1.9.8: a tab that has not loaded opens its document when dragged | **Open** (not in this round) | Scalpel has deferred tabs. Check drag-out of a deferred tab. |

### 3.6 Explorer, command line and installer (1.8.71, 1.9.7, 1.9.8)

| Upstream change | Verdict | Note |
|---|---|---|
| 1.9.7 (#513): Explorer hands the whole selection and its Shift state through a DelegateExecute handler | **Open** (not in this round) | Scalpel is registered as a `.pdf` handler through the manifest or installer. Check how it receives multi-selection. |
| 1.9.7: clears week-old Explorer zip copies from temp at startup | **Open** (not in this round) | Scalpel's `CleanupStaleTemps` is PID-aware. Check that no equivalent file is missed. |
| 1.8.71: CLI commands for rotate, delete, reorder, blank pages, duplicate, details, search | **Idea** | Scalpel has no CLI. A CLI would be a new feature. |
| 1.9.0: batch and CLI workflows report bad usage with exit code 2 | **Skip** | Only relevant if a CLI is added. |
| 1.8.71: installer retries when Windows keeps the old files open | **Open** (not in this round) | Scalpel's uninstall and deferred directory wipe (`Installer.cs`) is the equivalent. Check the update path. |
| 1.9.5 and 1.9.1: update helpers run only from Windows' own module folder; an update installs only a verified signed release | **Not affected** (update is notify-only; links restricted to trusted hosts, Task 5) | Scalpel's `Update.cs` checks the download. Compare with upstream's checksum and signature rules in the 1.9.5 release notes (CHANGELOG `Security`). |

### 3.7 Theme, UI and dialog behaviour (1.8.90, 1.8.91, 1.9.4 to 1.9.8)

Scalpel has its own "Clinical" ribbon and themes. Visual changes are **Skip**. Behaviour fixes
are candidates.

| Upstream change | Verdict | Note |
|---|---|---|
| 1.8.91: crash when opening the theme picker in the packaged app | **Not affected** (pack URIs, try/catch-wrapped registry access) | Check Scalpel's `ThemeManager` in the MSIX build. |
| 1.9.8: safe-default prompts put the accent on the safe answer and paint the destructive one red | **Fixed (Task 9)** | Scalpel's `ScalpelDialog`. Small, but a design decision, so present it first. |
| 1.9.8: Esc and Enter in choice prompts | **Fixed (Task 9)** | Check `ScalpelDialog` key handling. |
| 1.9.7: Insert Pages keeps its Before or After choice; pages name pictures the source left out | **Skip** | Scalpel has no Insert Pages from another file in this form. |
| 1.9.4: the tool menu floats over the page | **Skip** | Scalpel uses the ribbon. |
| 1.9.5: session restore, status bar and Trash Polka theme | **Skip** | Theme is a design decision. |

### 3.8 Engine-only work (not transferable)

These depend on `KillerPDF.Engine` and have no Scalpel equivalent to fix:

- Rendering and font fixes: truncated rendering, JPEG 2000 (CoreJ2K), JBIG2, CCITT, Type 3, CFF,
  CJK fonts, transparency groups, CMYK and spot inks, XFA form conversion.
- Cross-reference repair and incremental-save rebuild (1.9.0 to 1.9.2). Scalpel's equivalent is
  `PdfSaveGuard` and `PdfReopen`. Check those for the same symptoms, but the code does not port.
- Engine-level PDF/UA validation, accessibility review, Office and EPUB/DjVu reading and export.
- Upstream's HDR and Advanced Color presenter (1.9.7).

### 3.9 Ideas that need a product decision

- Editing recognized text on scans (1.9.2).
- Paragraph editing with a resizable box (1.9.1). Scalpel has text-edit overlays; check for overlap.
- Find and Replace (1.9.0).
- Reading EPUB and DjVu, and EPUB export (1.9.3, 1.9.5). Not in Scalpel's scope today.
- A CLI (1.8.71). Would also need a headless build path.

---

## 4. Next steps

The Port and Verify items are resolved; see section 5 for outcomes. Still open:

1. The items marked **Open** in section 3 (Explorer multi-select, zip temp cleanup, installer retry, drag of a deferred tab) and the follow-ups at the end of section 5.
2. Rows marked **Not checked** (3.4, low-resolution background and near-source-resolution OCR) need a reproduction before they count as bugs. Ask before running the E2E suite (see memory).
3. Ideas in section 3.9 go to the user for a decision; none should be started without one.

---

## 5. Outcome of the 2026-12 fix round

Verdicts in section 3 are now updated in place. Summary of what was checked and fixed (task numbers refer to the fix program):

| Item | Outcome |
|---|---|
| 3.1 redaction on rotated pages, redacted pages drop annotations, widgets and Info metadata | **Not affected** (task 2). Already correct; now covered by `RedactionGeometry` and redaction tests. |
| 3.1 Rasterize Region | **Not affected.** Scalpel has no such feature; Flatten and Compress output image-only pages. |
| 3.1 marks survive page edits | **Fixed** (task 1): redaction marks are highlight annotations, so the page delete, move and insert fix covers them. |
| 3.2 protected-file fallback chain | **Not changed** (preserved). |
| 3.2 owner permissions, owner-password unlock, security round | **Fixed** (task 3): print, modify, extract, annotate and fill-forms limits are enforced; the owner password unlocks per tab; every write-out of a restricted PDF needs it; merge checks restricted inputs; unreadable security fails closed. Final review: a file whose `/Encrypt` is an inline dictionary (MuPDF / PyMuPDF output) is opened by PdfSharpCore with any password, so the unlock check now also tries a random password and refuses every password when that one opens too: such files stay restricted (cannot be unlocked yet). Dragging to select text on a no-copy PDF shows a toast instead of the password prompt; the prompt itself now has translated buttons, Enter, Esc and focus. Single-instance pipe restricted to the current user: **Fixed** (task 4). |
| 3.3 page delete keeps annotations | **Fixed** (task 1, final review): delete, move, insert, drag-reorder, merge and link removal keep unsaved annotations. |
| 3.3 edits kept through saves and exports | **Fixed** (task 6): Extract Pages includes unsaved annotations; Save As was already fine. |
| 3.3 Hebrew order | **Fixed** (task 8): real bug in `BidiReorder`, rewritten per UAX #9; read-back for editing fixed. |
| 3.4 local thresholding | **Not fixed** (local thresholding hurt light text in testing): added in task 10, removed after the final review measured light-gray text going from 100% to 0% of words on Tesseract 5.4.0. |
| 3.4 language-pack check | **Fixed** (task 10): each language of a multi-language OCR run is checked against the tessdata folder actually used, and a missing pack gets one clear message. Low-resolution-background and near-source-resolution rows: **Not checked**. |
| 3.5 temp copies (#495) | **Fixed** (task 7, final review): page operations, Save and Save As delete the working copy they replace during the session. Undo, redo and the Tools-menu paths still keep theirs until the tab closes. |
| 3.5 closing inactive tabs | **Not affected.** `CloseSession` leaves the active session untouched. |
| 3.5 restored tab whose file moved | **Fixed** (task 11): closes with one message. |
| 3.6 update links | **Fixed** (task 5): only trusted https hosts are opened. |
| 3.6 update signature or checksum rules | **Not affected**: Scalpel's update is notify-only and opens a trusted link (task 5). |
| 3.7 Esc and Enter, safe-default prompts | **Fixed** (task 9): Enter on a save prompt saves, destructive prompts default to No, dialog buttons are localized. |
| 3.7 MSIX theme crash | **Not affected.** Pack URIs and try/catch-wrapped registry access. |
| Explorer multi-select (#513), zip temp cleanup, installer retry, drag of a deferred tab | **Open (not in this round).** |

Open follow-ups:

- PDFs with an inline `/Encrypt` dictionary (MuPDF / PyMuPDF) cannot be unlocked with the owner password: PdfSharpCore does not check passwords for them, so Scalpel refuses every password. Next step: check owner rights through PDFium (`FPDF_LoadDocument` with the password, then `FPDF_GetDocPermissions`) on `PdfiumGate`.
- Undo, redo and the Tools-menu paths still keep superseded temp working copies until the tab closes.
- Restricted fillable forms cannot be saved without the owner password until a protection-preserving save exists. A file with separate user and owner passwords cannot be opened with only the user password (pre-existing bug, not fixed).
