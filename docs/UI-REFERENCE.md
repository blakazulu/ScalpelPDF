# Scalpel - Button and Control Reference

Every interactive control in the app, by screen region, with the handler it runs. Labels are the
English (en-US) text; the same controls relabel in other languages. The layout and the code contract
behind it are in `docs/system-design.md`. "AutomationId" is the UI Automation id the E2E harness
(`Scalpel.E2E`) finds a control by; controls built in code have only an AutomationId, no `x:Name`.

Layout: the **task rail** on the left (on the right under Hebrew and Arabic), and next to it the
**top strip** (document tabs + window buttons), the **content** (page sidebar, canvas with the
floating **document bar**, **task panel**) and the **status bar**. **Home** covers the content when
no document is open or the Home task is picked. Most actions do nothing until a PDF is open.

---

## 1. Task rail (`MainWindow.TaskRail.cs`)

### Brand row

| Control | x:Name | Tooltip | Handler / action |
|---|---|---|---|
| Collapse chevron | `RailCollapseBtn` | Collapse menu / Expand menu | `RailCollapseBtn_Click`: rail to icons only (64 px) and back; remembered (`RailCollapsed` setting). |
| Logo and name | `RailLogoTile`, `RailBrandText` | - | Drag area (`TitleBar_MouseLeftButtonDown`). |

### Tasks

One radio button per task, built from `TaskCatalog.All` (style `RailTaskButton`). Picking one runs
`SetTask(id)`: the rail marks it, and the task panel shows the task's wizard, its command list, or
"Open a PDF first" when no document is open.

| Task | AutomationId | Group caption | Panel shows |
|---|---|---|---|
| Home | `RailHomeBtn` | - | Home (section 6), no panel |
| Read and search | `RailReadBtn` | Work on this document | command list |
| Mark up | `RailMarkUpBtn` | Work on this document | command list |
| Fill and sign | `RailFillSignBtn` | Work on this document | wizard (section 4.1), commands under "More" |
| Organize pages | `RailOrganizeBtn` | Work on this document | command list |
| Protect and black out | `RailProtectBtn` | Before you send it | command list |
| Make it smaller | `RailShrinkBtn` | Before you send it | wizard (section 4.2), commands under "More" |
| Text from a scan (OCR) | `RailOcrBtn` | Before you send it | command list |
| Stamp and number | `RailStampBtn` | Before you send it | command list |
| Check and export | `RailCheckExportBtn` | Before you send it | command list |

### Footer

| Control | x:Name | Tooltip | Handler / action |
|---|---|---|---|
| Gear | `SettingsBtn` | Settings | `SettingsBtn_Click`: opens the Settings overlay (section 9). |
| Moon / sun | `RailThemeBtn` | Light or dark | `RailThemeToggle_Click`: Dark goes to Light; Light and High Contrast go to Dark. |
| Sparkles | `ModeWhatsNewTab` | What's new | `WhatsNewTab_Click`: the What's New overlay (`Services/Changelog.cs`). |
| Info | `ModeAboutTab` | About | `AboutTab_Click`: the About overlay (version, publisher, signature thumbprint, EXE SHA-256). |
| Keyboard | `RailShortcutsBtn` | Keyboard shortcuts | `ShortcutHelp_Click`: toggles the shortcut overlay (section 12). |

---

## 2. Top strip

The window drag area (`TopStripBorder`, `TitleBar_MouseLeftButtonDown`; double-click maximizes).

| Control | x:Name | Tooltip | Handler / action |
|---|---|---|---|
| Document tab chips | built by `RefreshTabStrip` (chip label AutomationId `TabChipLabel`) | full path | See section 2.1. |
| All tabs chevron | `TabMoreBtn` | All tabs | `TabMoreBtn_Click`: lists every tab (shown with 7+ tabs). |
| + | `TabAddBtn` | New tab (Ctrl+T) | `TabAddBtn_Click`: a new blank document in its own tab. |
| Panel toggle | `PanelCollapseBtn` | Hide panel / Show panel | `PanelCollapseBtn_Click`: hides or shows the task panel (slides, 200 ms); remembered (`TaskPanelCollapsed`). |
| Minimize / Maximize / Close | - | - | `MinimizeBtn_Click`, `MaximizeBtn_Click`, `CloseBtn_Click`. Close asks about every tab with unsaved changes, one at a time (Yes saves, No discards, Cancel aborts the whole close); it is refused with a toast while a long operation runs. |

### 2.1 Document tabs (`MainWindow.Tabs.cs`)

| Gesture | Action |
|---|---|
| Click a chip | Switches to that document (on release, so a press can start a drag). |
| Drag a chip sideways | Reorders the tabs. |
| Middle click | Closes the tab (asks Save / Don't save / Cancel when it has unsaved changes). |
| Right click | Tab menu: Close (Ctrl+W), Close other tabs (Ctrl+Shift+W), Close tabs to the right, Open containing folder, Copy path. |
| Close (x) on the chip | Closes the tab; shown on hover and on the active chip. A dot instead means unsaved changes. |

Each tab is a live, independent document: its own annotations, undo/redo, dirty flag, zoom, page,
scroll position, **active task and wizard progress**. While a long operation (compress, OCR, redact,
straighten, fill by OCR, flatten, print, export images, compare, a wizard run) is running, switching,
opening, closing a tab and closing the window are refused with the toast "Finish or cancel the
current operation before switching documents." At startup Scalpel reopens the tabs that were open
when it last closed; the inactive ones load the first time they are clicked.

---

## 3. Document bar (floating, over the canvas)

Shown while a document is open (`DocBar`, style `DocBarSurface`).

| Control | x:Name | Tooltip | Handler / action |
|---|---|---|---|
| Open | `OpenMenuBtn` | Open | `Open_Click`. Its menu (`OpenContextMenu`, `OpenContextMenu_Opened`): Open, New (`New_Click`), Close file (`CloseFileMenuItem`, `CloseFile_Click`) and the recent files. |
| Undo | `UndoBtn` | Undo | `Undo_Click` |
| Redo | `RedoBtn` | Redo | `Redo_Click` |
| Zoom out | `ZoomOutBtn` | Zoom out | `ZoomOut_Click` |
| Zoom box | `ZoomBox` | Zoom level | `ZoomBox_SelectionChanged`: presets, Fit width, Fit page, or a typed percentage. |
| Zoom in | `ZoomInBtn` | Zoom in | `ZoomIn_Click` |
| Page label | `DocBarPageLabel` | - | "Page X of N", follows the sidebar's page box. |
| Print | `PrintBtn` | Print | `Print_Click` |
| Save | `SaveAsBtn` | Save | `Save_Click` (in place, as Ctrl+S). Its menu (`SaveContextMenu_Opened`): Save as (`SaveAs_Click`), Save flattened (`SaveFlattened_Click`), Remove password (`RemovePasswordItem`, `RemovePassword_Click`, enabled only for a document opened with a password). |

### Tool pill

`ToolPill` floats over the canvas when the task panel is hidden (collapsed or full screen) and a
tool other than Select is armed, or a wizard sits on a Tool step. It shows the tool name
(`ToolPillGlyph`, `ToolPillName`), the tool's compact options (`ToolPillOptions`) and, during a
wizard, the step's primary button (`ToolPillPrimaryBtn`, `ToolPillPrimaryBtn_Click`, same as the
panel's primary).

---

## 4. Task panel

`WizardPanelBorder`: the file name (`FileNameLabel`) and `WizardPanelHost`. A task without a
document shows the "Open a PDF first" card (button AutomationId `OpenFirstBtn`, `Open_Click`).

### Command lists

A command row (style `TaskCommandButton`) shows an icon, a title and a hint, and runs its handler
through `RunCommand(handlerId)` (refused with a toast while a long operation runs). Rows that
replaced an old ribbon button keep its name as their AutomationId; every other row is
`Cmd_<handler stem>`. The armed tool's row and the shown layout's row are highlighted. The tool
options (text size and color; highlight, draw and line swatches; AutomationId `ToolOptionsCard`)
appear at the top of the panel while such a tool is armed.

| Task | Row (title) | AutomationId | Handler |
|---|---|---|---|
| Read and search | Find text | `Cmd_OpenSearch` | `OpenSearch_Click` (search bar, section 8) |
| | Page thumbnails | `Cmd_SidebarPagesTab` | `SidebarPagesTab_Click` |
| | Bookmarks | `Cmd_SidebarOutlinesTab` | `SidebarOutlinesTab_Click` |
| | One page | `ViewSingleBtn` | `ViewSingle_Checked` |
| | Scroll | `ViewContinuousBtn` | `ViewContinuous_Checked` |
| | Two pages | `ViewTwoPageBtn` | `ViewTwoPage_Checked` |
| | Grid | `ViewGridBtn` | `ViewGrid_Checked` |
| | Fit to window | `ViewFitBtn` | `ViewFit_Click` |
| Mark up | Select | `ToolSelectBtn` | `ToolSelect_Click` |
| | Highlight | `ToolHighlightBtn` | `ToolHighlight_Click` |
| | Add text | `ToolTextBtn` | `ToolText_Click` |
| | Draw | `ToolDrawBtn` | `ToolDraw_Click` |
| | Line | `ToolLineBtn` | `ToolLine_Click` |
| | Add image | `ToolImageBtn` | `ToolImage_Click` |
| | Comments | `Cmd_ToolsComments` | `ToolsComments_Click` |
| | Measure | `Cmd_ToolsMeasure` | `ToolsMeasure_Click` |
| | Clear markup (red) | `Cmd_ClearAnnotations` | `ClearAnnotations_Click` |
| Fill and sign (under "More") | Signature | `ToolSignatureBtn` | `ToolSignature_Click` (signature picker) |
| | Fill from a scan | `Cmd_ToolsOcrForm` | `ToolsOcrForm_Click` |
| | Digital certificate | `Cmd_ToolsSign` | `ToolsSign_Click` |
| Organize pages | Move page up | `Cmd_MoveUp` | `MoveUp_Click` |
| | Move page down | `Cmd_MoveDown` | `MoveDown_Click` |
| | Rotate pages | `Cmd_RotatePagesToolbar` | `RotatePagesToolbar_Click` |
| | Add blank page | `Cmd_InsertBlankPage` | `InsertBlankPage_Click` |
| | Delete pages (red) | `Cmd_Delete` | `Delete_Click` |
| | Combine files | `Cmd_Merge` | `Merge_Click` |
| | Extract pages | `Cmd_Split` | `Split_Click` |
| | Crop | `ToolCropBtn` | `ToolCrop_Click` |
| | Straighten | `Cmd_ToolsStraighten` | `ToolsStraighten_Click` |
| | Rotate, scale, flip | `Cmd_ToolsTransform` | `ToolsTransform_Click` |
| Protect and black out | Black out | `Cmd_ToolsRedact` | `ToolsRedact_Click` |
| | Remove hidden info | `Cmd_ToolsSanitize` | `ToolsSanitize_Click` |
| | Add a password | `Cmd_ToolsProtect` | `ToolsProtect_Click` |
| | Remove password | `Cmd_RemovePassword` | `RemovePassword_Click` |
| Make it smaller (under "More") | Make it smaller | `Cmd_ToolsCompress` | `ToolsCompress_Click` (the dialog version) |
| Text from a scan (OCR) | Make text searchable | `Cmd_ToolsOcr` | `ToolsOcr_Click` |
| | Copy page text | `Cmd_ToolsOcrPageToClipboard` | `ToolsOcrPageToClipboard_Click` |
| | Copy part of a page | `Cmd_ToolsOcrRegion` | `ToolsOcrRegion_Click` |
| | Save all text | `Cmd_ToolsOcrExtractText` | `ToolsOcrExtractText_Click` |
| | Scan language | `Cmd_ToolsOcrLanguage` | `ToolsOcrLanguage_Click` |
| Stamp and number | Page numbers | `Cmd_ToolsNumbering` | `ToolsNumbering_Click` |
| | Watermark | `Cmd_ToolsWatermark` | `ToolsWatermark_Click` |
| | Document details | `Cmd_ToolsDocumentInfo` | `ToolsDocumentInfo_Click` |
| Check and export | Check for problems | `Cmd_ToolsPreflight` | `ToolsPreflight_Click` |
| | Compare two files | `Cmd_ToolsCompare` | `ToolsCompare_Click` |
| | Save a flat copy | `Cmd_SaveFlattened` | `SaveFlattened_Click` |
| | Export as images | `Cmd_ToolsExportImages` | `ToolsExportImages_Click` |

The engines behind the document operations are standalone services (for example
`PdfCompressionService`, `OcrService`, `RedactionService`, `PdfEncryptionService`,
`MetadataSanitizer`, `BatesNumberingService`); see `CLAUDE.md`.

### Wizard frame (every wizard)

| Control | AutomationId | Action |
|---|---|---|
| Step counter | `WizStepCounter` | "Step 1 of 3". |
| Step rows | `WizStep_<stepId>` | One per listed step; a done step can be clicked to go back to it. |
| Choice cards | `WizChoice_<choiceId>` | Pick one option on a Choose step. |
| Form fields | `WizField_<label>` | Inputs on a Form step. |
| "Where it goes" note | `WizWhereItGoes` | Says whether the step changes this document or saves a new file. |
| Progress | `WizRunProgress` | Shown on a Run step. |
| Error banner | `WizError` | "That did not work", with the reason. |
| More | `WizMoreToggle` | Opens or closes the task's command list (closed by default). |
| Back | `WizBackBtn` | Previous step. |
| Cancel | `WizCancelBtn` | Cancels a cancellable run. |
| Primary | `WizPrimaryBtn` | Next, or the step's own action (Save, Make it smaller, Apply signature, Done). |

### 4.1 Fill and sign (`MainWindow.Wizard.FillSign.cs`)

Steps: **fields** (skipped when the document has none) > **signature** > **date** > **review** >
**done**. Optional certificate path: **cert-options** > **cert-identity** > **cert-run** >
**cert-done**.

| Step | Control | AutomationId | Action |
|---|---|---|---|
| fields | Field count, current field | `FillSignFieldCount`, `FillSignCurrentField` | "Field 2 of 5" and its name. |
| | Next / previous field | `FillSignNextField`, `FillSignPrevField` | Moves focus between the form fields on the page. |
| | Fill from a scan | `FillSignFromScan` | `ToolsOcrForm_Click`. |
| signature | No fields note | `FillSignNoFields` | Shown when the field step was skipped. |
| | Saved signatures | `FillSignSignatureList` (items `SavedSignature_<i>`, delete `SavedSignatureDelete_<i>`) | Click one to arm it, then click the page to place it. |
| | Create / Import | `FillSignCreate`, `FillSignImport` | Draw a new signature, or use a PNG/JPG/BMP. |
| | Placed count | `FillSignPlaced` | The primary is enabled once one is placed. |
| date | Add the date | `FillSignPlaceDate`, `FillSignDateAdded` | Arms the date text; optional. |
| review | Summary | `FillSignSummary` (`FillSignSummaryFields`, `...Signatures`, `...Date`) | Primary **Save** saves in place. |
| | Certificate link | `FillSignCertLink` | Switches to the certificate path. |
| done | Saved to, Save as, Back to Home | `FillSignSavedTo`, `FillSignSaveAs`, `FillSignBackHome` | |
| cert-options | Source, timestamp, visible box, reason, LTV | `WizField_*` | |
| cert-identity | Certificate, file, password, pick | `FillSignCertCombo`, `FillSignCertFile`, `FillSignCertPassword`, `FillSignPickCert`, `FillSignNoCerts` | Primary **Apply signature**. |
| cert-done | Signed to, Open the signed copy | `FillSignSignedTo`, `FillSignOpenSigned` | A new signed file next to the original; the button opens it in a tab. |

### 4.2 Make it smaller (`MainWindow.Wizard.Shrink.cs`)

Steps: **level** > **review** > **run** > **done**.

| Step | Control | AutomationId | Action |
|---|---|---|---|
| level | Current size | `ShrinkCurrentSize` | |
| | Small / Balanced / Light touch | `WizChoice_Small`, `WizChoice_Balanced`, `WizChoice_LightTouch`, estimates `ShrinkEstimate_<id>` | Each card shows the estimated new size, worked out in the background. |
| review | Summary | `ShrinkSummary`, `ShrinkGrowWarning` or `ShrinkImageNote` | Primary **Make it smaller** (needs the Modify permission; asks for the owner password when restricted). |
| run | Progress, Cancel | `WizRunProgress`, `WizCancelBtn` | Cancel leaves the document unchanged. |
| done | Result | `ShrinkResult`, `ShrinkSaved` | "2.4 MB to 900 KB", "62% smaller". |
| | Save / Save as | `ShrinkSave`, `ShrinkSaveAs` | `Save_Click` / `SaveAs_Click`. |
| | Not smaller | `ShrinkNotSmaller` | "It would have grown from X to Y, so nothing was changed"; no save buttons. |

---

## 5. Page sidebar

| Control | x:Name | Tooltip | Action |
|---|---|---|---|
| PAGES tab | `SidebarPagesTab` | - | `SidebarPagesTab_Click`: the page thumbnails. |
| OUTLINES tab | `SidebarOutlinesTab` | - | `SidebarOutlinesTab_Click`: the bookmark tree; click an entry to jump. |
| Page box | `PageJumpBox` | Go to page (Enter to navigate) | Type a number and press Enter. |
| Page total | `PageTotalLabel` | - | "of N". |
| Collapse | `SidebarToggleBtn` | Collapse sidebar | `SidebarToggle_Click`. |

Thumbnails (`PageList`): click to go to a page, drag to reorder, Ctrl/Shift-click to multi-select,
right-click for the page menu (section 7).

---

## 6. Home (`MainWindow.Home.cs`)

| Control | x:Name / AutomationId | Action |
|---|---|---|
| Greeting | `HomeGreeting` | Good morning / afternoon / evening. |
| Drop zone | `DropZone` (`HomeDropZone`) | Click (`DropZone_Click`) to choose files; drop PDFs (`DropZone_Drop`, `HomeView_PreviewDrop`) to open each in its own tab. The outline lights up while dragging (`HomeView_DragEnter`, `HomeView_PreviewDragOver`, `HomeView_DragLeave`). |
| Choose files | `HomeChooseBtn` | `Open_Click`. |
| Sign a document | `HomeQuickSign` | `HomeQuickSign_Click`: pick a file, open it in Fill and sign. |
| Combine files | `HomeQuickMerge` | `HomeQuickMerge_Click`: pick several files, open the first with the rest merged in. |
| Shrink for email | `HomeQuickShrink` | `HomeQuickShrink_Click`: pick a file, open it in Make it smaller. |
| Add a password | `HomeQuickProtect` | `HomeQuickProtect_Click`: pick a file, open it in Protect and black out. |
| Recent cards | `HomeRecent_<i>` (in `RecentGrid`) | Click to open. Right-click: Remove from recent, Clear recent. First-page thumbnails load while Home is shown. `HomeNoRecentText` shows when the list is empty. |

---

## 7. Context menus (right-click)

- **Page area:** Copy text, Print, quick tool switch (Select / Text / Highlight / Draw), Rotate page
  clockwise / counterclockwise, Delete selected (annotation), Undo last, Clear page annotations.
- **Page thumbnail:** Insert blank page after, Rotate clockwise / counterclockwise, Move page up /
  down, Extract page(s), Delete page(s). Acts on the multi-selection; Delete confirms first.
- **Document tab:** see section 2.1.
- **Open / Save buttons:** see section 3.

---

## 8. Search bar (Ctrl+F)

Opened by Find text (Read and search) or Ctrl+F; a floating bar over the page area. Typing searches
the whole document (case-insensitive) and highlights matches; Enter / Shift+Enter (or F3 /
Shift+F3) go to the next / previous match; Esc or the close button closes it.

---

## 9. Settings overlay

Opened by the rail's gear (`SettingsBtn_Click`); closed by its close button
(`SettingsOverlayClose_Click`) or a click on the backdrop. Changes apply at once and persist.

| Section | Controls | Handlers |
|---|---|---|
| THEME (`ThemeHeaderToggle`) | Dark, Light, High Contrast | `ThemeDarkRadio_Checked`, `ThemeLightRadio_Checked`, `ThemeHCRadio_Checked` |
| ACCENT (`AccentHeaderToggle`) | Amber, Red, Green, Cyan (disabled under High Contrast) | `AccentAmberRadio_Checked`, `AccentRedRadio_Checked`, `AccentGreenRadio_Checked`, `AccentCyanRadio_Checked` |
| LANGUAGE (`LangHeaderToggle`) | English, Espanol, Chinese (Traditional), Chinese (Simplified), Bangla, Turkish, Hebrew, Arabic, Russian | `LangEnRadio_Checked` ... `LangRuRadio_Checked` (Hebrew and Arabic mirror the whole window) |
| Check for updates | `UpdateCheckToggle` | `UpdateCheckToggle_Click` |
| Don't remember recently opened files | `NoRecentFilesToggle` | `NoRecentFilesToggle_Click` |
| Diagnostics | `LogEnabledCheck`, `OpenLogsBtn`, `ClearLogsBtn` | `LogEnabledCheck_Changed`, `OpenLogsBtn_Click`, `ClearLogsBtn_Click` |

---

## 10. Status bar and overlays

**Status bar:** status text (`StatusText`, click: file size details), the PORTABLE badge and
**Install Scalpel...** (`InstallBtn`, `Install_Click`; portable builds only, never in the Store
build), the read-only badge (`PermissionBadge`, click: what the document's owner allows), and the
version (`VersionLabel`, click: About).

**Overlays**, each with a close button and a backdrop click to close: Settings (section 9),
Keyboard shortcuts, About (`AboutOverlayCloseBtn`), What's New (`WhatsNewOverlayCloseBtn`), the OCR
progress (`OcrProgressCancelBtn` cancels), and the update prompt (Later / Get it). Toasts
(`ToastText`) can carry a Copy button (`ToastCopyBtn_Click`).

---

## 11. Signature drawing window

From Create (Fill and sign) or the signature picker: Clear erases the canvas, Save Signature saves
it for reuse (`%LOCALAPPDATA%\Scalpel\signatures.json`) and arms it, Close discards.

---

## 12. Keyboard shortcuts (F1 or Ctrl+? toggles the overlay)

| Area | Shortcut | Action |
|---|---|---|
| File | Ctrl+O / Ctrl+N / Ctrl+W | Open / New blank document / Close file |
| File | Ctrl+S / Ctrl+Shift+S | Save / Save As |
| File | Ctrl+P | Print |
| Tabs | Ctrl+T | New tab |
| Tabs | Ctrl+Shift+W | Close other tabs |
| Tabs | Ctrl+Tab / Ctrl+Shift+Tab, Ctrl+PgDn / Ctrl+PgUp | Next / previous tab |
| Tabs | Ctrl+1 .. Ctrl+8, Ctrl+9 | Go to tab 1 to 8, go to the last tab |
| Navigation | Arrow keys, PgUp / PgDn | Previous / next page |
| Navigation | Home / End | First / last page |
| Navigation | Ctrl+Scroll, Ctrl+= / Ctrl+- | Zoom in / out |
| Navigation | Ctrl+0 | Reset zoom to 100% |
| Navigation | Ctrl+Shift+2 / Ctrl+Shift+3 | Fit width / fit page |
| Navigation | Middle drag, Space + drag | Pan |
| View | F5 / F6 / F7 / F8 | One page / Scroll / Two pages / Grid |
| View | F11 | Full screen |
| Tools | V T H D L I | Select, Text, Highlight, Draw, Line, Image (shows Mark up) |
| Tools | C | Crop (shows Organize pages) |
| Tools | G | Signature (shows Fill and sign) |
| Tools | 1 2 3 5 6 7 8 | Text, Highlight, Line, Draw, Image, Signature, Crop |
| Editing | Ctrl+Z / Ctrl+Y or Ctrl+Shift+Z | Undo / Redo |
| Editing | Ctrl+B / I / U | Bold / italic / underline while typing |
| Editing | Delete | Delete the selected annotation |
| Editing | Enter / Esc | Confirm / cancel text or crop; Esc first returns to Select and keeps the current task |
| Search | Ctrl+F, Enter / Shift+Enter, F3 / Shift+F3 | Find, next / previous result |
| Search | Ctrl+A / Ctrl+C | Select all text on the page / copy the selection |
| Help | F1, Ctrl+? | This list |
| Help | F12 | About |
| Help | F4 or Ctrl+D / Shift+F4 | Document info / file size |
