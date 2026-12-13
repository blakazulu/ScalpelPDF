# Scalpel: a local-only PDF editor for Windows

View, annotate, edit, merge, split, sign (drawn **or** cryptographic), fill forms, OCR, watermark, transform, redact, and protect PDFs, without an Adobe subscription, an account, or a single network call. One self-contained **~6 MB EXE**. Install it or run it portable. **No telemetry, no phone-home.** GPLv3.

> The PDF equivalent of Notepad.

[![Microsoft Store](https://img.shields.io/badge/Microsoft%20Store-Get%20it-2C3A4C?logo=microsoft)](https://apps.microsoft.com/detail/9n9hn8xw4lf3)
[![Website](https://img.shields.io/badge/website-scalpel--pdf.netlify.app-E11D38)](https://scalpel-pdf.netlify.app)
[![License: GPLv3](https://img.shields.io/badge/license-GPLv3-blue)](LICENSE)
![Windows 10/11 x64](https://img.shields.io/badge/Windows-10%20%2F%2011%20x64-0078D6?logo=windows)

**Website:** <https://scalpel-pdf.netlify.app> · **Microsoft Store:** <https://apps.microsoft.com/detail/9n9hn8xw4lf3>

## Why this exists

Acrobat is bloated, hijacks file associations, wants a subscription for basics, and phones home constantly. Most "free" alternatives are ad-riddled, cloud-based, or the same PDF engine rebranded three times over.

Scalpel is the opposite: **everything runs on your machine.** Files are opened, edited, and saved locally. Nothing is uploaded, there's no account, and there's no telemetry. Even OCR runs offline on your CPU.

## How it looks

Scalpel is organized by what you want to get done:

- **A task menu on the left:** Read and search, Mark up, Fill and sign, Organize pages, Protect and black out, Make it smaller, Text from a scan, Stamp and number, Check and export.
- **A panel on the right** that shows only what the chosen task needs. All four tasks that work on the open document have their own panel: Read and search and Mark up show a strip of tool buttons with the picked tool's options and results under it (search results, comments, measurements), Organize pages lists its actions for the pages you select, and Fill and sign (like Make it smaller) walks you through step by step. The panels ask and show results right there instead of opening windows, and every older command is still under "More".
- **A Home screen** for opening files: drop a PDF, pick a quick task, or reopen a recent file from its thumbnail.

The screenshots below still show the previous ribbon look and will be replaced.

| | |
|---|---|
| ![View, Light](store-assets/screenshots/01-view-light.png) | ![Edit, Dark](store-assets/screenshots/02-edit-dark.png) |
| **View** (Light) | **Edit** (Dark) |
| ![Pages, Light](store-assets/screenshots/03-pages-light.png) | ![Grid, Green accent](store-assets/screenshots/06-grid-green.png) |
| **Pages** organize | **Grid** view (Green accent) |

## What it does

**Edit and annotate**
- Inline text editing with font matching against the original document; right-to-left scripts (Hebrew/Arabic) shape and read correctly
- Text boxes, freehand ink, straight lines (Shift to snap), and highlight overlays with adjustable size and opacity
- A full **color picker with eyedropper** (RGB/hex, or sample any pixel on screen) for the Draw, Line, and Text tools
- Insert images as resizable annotations; crop pages with drag handles. All of it is burned cleanly into the PDF on save
- Read, edit, and delete reviewers' comments in the Mark up panel

**Pages**
- Merge multiple PDFs, split out selected pages, drag-and-drop reordering
- **Organize pages** panel: select pages in the grid (click, Ctrl+click, Shift+click), then move, rotate, insert, extract, or delete them; deleting asks right in the panel. The right-click sidebar menu does the same
- **Straighten** a photographed page right on the page: drag four corners to the paper's edges

**Sign and forms**
- Step-by-step **Fill and sign**: fill the fields, place a saved signature, add today's date, save
- Draw and save reusable signatures, or import a PNG/JPG/BMP and click to place
- Fill interactive PDF forms (text fields, checkboxes, radio buttons) and save back to the PDF; fields render correctly on cropped PDFs and in every view mode

**Document operations, run locally**
- **Make it smaller:** pick how small, see a size estimate first, then compress. A result that would be bigger is never applied
- **Page and Bates numbering** with corner headers/footers
- **Watermark and image stamp:** a semi-transparent text watermark (rotated, tiled, any opacity) and/or a logo image placed on every page
- **Transform pages:** rotate in 90° steps, fine-deskew, scale, and flip horizontal/vertical (lossless for plain rotation)
- **OCR:** make scans searchable with a bundled, offline Tesseract engine (portable builds fetch language data once, on demand); live per-page progress with cancel, a language picker, a high-quality mode, copy-page-text to clipboard, extract-all-text to `.txt`/`.md`, and **OCR a dragged region** straight to the clipboard
- **Digitally sign (PKI):** add a real cryptographic signature (PAdES / PKCS#7 detached) with your own `.pfx`/`.p12` certificate **or a certificate from the Windows certificate store** (smart cards, enterprise certs), appended via incremental update so the signed copy stays valid in PDF readers. Options: a trusted **RFC-3161 timestamp** (stays valid after the cert expires), a **visible signature** box in a page corner, and embedded **long-term validation (LTV)** info. This is separate from the drawn signatures above
- **Redaction:** permanently remove content (pixels gone, not just hidden)
- **Password protection:** encrypt with a password and set viewing/editing permissions
- **Metadata removal:** strip author, timestamps, and hidden data before sharing

**View and navigate**
- **Document tabs:** open several PDFs and switch between them from the tab strip (Ctrl+Tab to cycle)
- **Recent files:** reopen a recent PDF from the Home screen or the Open button's menu
- Single-page, continuous scroll, two-page, and grid view modes (persisted across sessions), plus full-screen (F11)
- High-quality PDFium rendering, with damaged-file recovery
- Outline/bookmark navigation, clickable links and cross-references, zoom presets with scroll-wheel sync, page-jump box, keyboard shortcuts (Ctrl+?)
- **Search** in the Read panel (Ctrl+F from anywhere): a result list with the words around each match, click one to jump there, highlights in every view mode
- **Rotate view** to read a sideways page without changing the file

**Output**
- Print with annotations flattened in
- Save a flattened (uneditable) copy
- Open password-protected PDFs (prompts instead of erroring)

**Themes and languages**
- Three base themes, **Light**, **Dark** and **High Contrast**, each with **Amber / Red / Green / Cyan** accents. The default is **Light + Green**. Switch live in Settings.
- **9 interface languages:** English, Spanish, Traditional and Simplified Chinese, Bengali, Turkish, Hebrew, Arabic, and Russian, with a fully mirrored **right-to-left** UI for Hebrew and Arabic. Contribute one via [`Strings/TRANSLATING.md`](Strings/TRANSLATING.md).

**Privacy and updates**
- 100% on-device. No account, no telemetry, no phone-home.
- Optional, opt-in update notifications (off until you enable them; checks a single static file, sends nothing about you).

## Download

- **Microsoft Store** (auto-updating, sandboxed): <https://apps.microsoft.com/detail/9n9hn8xw4lf3>
- **Website** (portable + installer): <https://scalpel-pdf.netlify.app>
- **Direct EXE** (latest release): <https://github.com/blakazulu/ScalpelPDF/releases/latest>

The portable EXE and the installer are the **same file**. Run it in place to stay portable, or click Install and it sets itself up per-user in `%LOCALAPPDATA%` (no UAC), registers as the `.pdf` handler, adds shortcuts, and uninstalls cleanly via Add/Remove Programs. Web-downloaded builds are unsigned, so Windows SmartScreen may warn on first run (More info, then Run anyway); the Store build is fully managed by Windows.

## Requirements

- Windows 10 or 11 (**x64**)
- No runtime install: everything is inside the EXE (targets **.NET Framework 4.8**, which ships with every supported Windows release)

## Build from source

```powershell
git clone https://github.com/blakazulu/ScalpelPDF.git
cd ScalpelPDF
dotnet publish -c Release
```

Output lands in `bin/Release/net48/publish/` as a single Costura-bundled `Scalpel.exe`, plus a versioned `Scalpel-<version>-src.zip` (GPLv3 corresponding source).

- Targets **.NET Framework 4.8** but **requires the .NET 8 SDK or later to build**. Output is x64.
- `dotnet test` runs the xUnit suite (`Scalpel.Tests`).
- `release.ps1` is the full signed-release pipeline (build, Authenticode sign, verify, hash). Ordinary dev builds don't need it.

### Microsoft Store / MSIX package

The same `Scalpel.exe` can be wrapped into an MSIX. When run from a package, the app detects MSIX and disables its self-installer; the OS/package owns install, uninstall, and the `.pdf` association. Build a local sideload test package with:

```powershell
pwsh -File packaging\build-msix.ps1 -SelfSign
```

See [`docs/STORE-PUBLISHING.md`](docs/STORE-PUBLISHING.md) for sideload testing and Store submission (including the GPLv3-on-the-Store licensing note).

## Documentation

- [`docs/OVERVIEW.md`](docs/OVERVIEW.md): full architecture and what-it-does reference
- [`docs/system-design.md`](docs/system-design.md): the Task Home design (layout, wizard engine, themes, components, brand assets)
- [`docs/UI-REFERENCE.md`](docs/UI-REFERENCE.md): every control mapped to its handler
- [`docs/STORE-PUBLISHING.md`](docs/STORE-PUBLISHING.md): MSIX build + Store submission

## Changelog

See [CHANGELOG.md](CHANGELOG.md), or the in-app **What's New** popup.

## License

GPLv3. See [LICENSE](LICENSE). If you fork, modify, or redistribute Scalpel, your version must also be released under GPLv3 with source available. No exceptions for commercial rebrands.
