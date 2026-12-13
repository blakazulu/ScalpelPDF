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
`SetTask(id)`: the rail marks it, and the task panel shows the task's wizard, its toolbox, its
command list, or "Open a PDF first" when no document is open.

| Task | AutomationId | Group caption | Panel shows |
|---|---|---|---|
| Home | `RailHomeBtn` | - | Home (section 6), no panel |
| Read and search | `RailReadBtn` | Work on this document | toolbox, icon strip (section 4.3), commands under "More" |
| Mark up | `RailMarkUpBtn` | Work on this document | toolbox, icon strip (section 4.4), commands under "More" |
| Fill and sign | `RailFillSignBtn` | Work on this document | wizard (section 4.1), commands under "More" |
| Organize pages | `RailOrganizeBtn` | Work on this document | toolbox, action list (section 4.5), commands under "More" |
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
`Cmd_<handler stem>`. Exception: in a toolbox task, a row whose old name moved onto a toolbox
button (the Mark up drawing tools, Crop) is `Cmd_<handler stem>` too (`Cmd_ToolHighlight`,
`Cmd_ToolCrop`...). The armed tool's row and the shown layout's row are highlighted. In a
command-list task the tool options (text size and color; highlight, draw and line swatches;
AutomationId `ToolOptionsCard`) appear at the top of the panel while such a tool is armed; in Mark up
they appear in the toolbox's options surface under the strip.

Read and search, Mark up and Organize pages show these rows under the closed "More" of their toolbox
(sections 4.3 to 4.5); Fill and sign and Make it smaller under the "More" of their wizard.

| Task | Row (title) | AutomationId | Handler |
|---|---|---|---|
| Read and search | Find text | `Cmd_OpenSearch` | `OpenSearch_Click` (shows Read with Find text selected and the box focused, section 4.3) |
| | Page thumbnails | `Cmd_SidebarPagesTab` | `SidebarPagesTab_Click` |
| | Bookmarks | `Cmd_SidebarOutlinesTab` | `SidebarOutlinesTab_Click` |
| | One page | `ViewSingleBtn` | `ViewSingle_Checked` |
| | Scroll | `ViewContinuousBtn` | `ViewContinuous_Checked` |
| | Two pages | `ViewTwoPageBtn` | `ViewTwoPage_Checked` |
| | Grid | `ViewGridBtn` | `ViewGrid_Checked` |
| | Fit to window | `ViewFitBtn` | `ViewFit_Click` |
| Mark up | Select | `ToolSelectBtn` | `ToolSelect_Click` |
| | Highlight | `Cmd_ToolHighlight` | `ToolHighlight_Click` |
| | Add text | `Cmd_ToolText` | `ToolText_Click` |
| | Draw | `Cmd_ToolDraw` | `ToolDraw_Click` |
| | Line | `Cmd_ToolLine` | `ToolLine_Click` |
| | Add image | `Cmd_ToolImage` | `ToolImage_Click` |
| | Comments | `Cmd_ToolsComments` | `ToolsComments_Click` (selects the Comments tool, section 4.4) |
| | Measure | `Cmd_ToolsMeasure` | `ToolsMeasure_Click` |
| | Clear markup (red) | `Cmd_ClearAnnotations` | `ClearAnnotations_Click` (selects the Clear markup tool; nothing is removed until its confirm) |
| Fill and sign (under "More") | Signature | `ToolSignatureBtn` | `ToolSignature_Click` (signature picker) |
| | Fill from a scan | `Cmd_ToolsOcrForm` | `ToolsOcrForm_Click` |
| | Digital certificate | `Cmd_ToolsSign` | `ToolsSign_Click` |
| Organize pages | Move page up | `Cmd_MoveUp` | `MoveUp_Click` |
| | Move page down | `Cmd_MoveDown` | `MoveDown_Click` |
| | Rotate pages | `Cmd_RotatePagesToolbar` | `RotatePagesToolbar_Click` |
| | Add blank page | `Cmd_InsertBlankPage` | `InsertBlankPage_Click` |
| | Delete pages (red) | `Cmd_Delete` | `Delete_Click` (asks in a dialog, as before; the panel's Delete row asks in the panel) |
| | Combine files | `Cmd_Merge` | `Merge_Click` |
| | Extract pages | `Cmd_Split` | `Split_Click` |
| | Crop | `Cmd_ToolCrop` | `ToolCrop_Click` |
| | Straighten | `Cmd_ToolsStraighten` | `ToolsStraighten_Click` (opens Organize's Straighten row and starts the corner pick on the canvas, section 4.5) |
| | Rotate, scale, flip | `Cmd_ToolsTransform` | `ToolsTransform_Click` (the dialog version; the panel's row has the fields in the panel) |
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

### Toolbox frame (Read and search, Mark up, Organize pages)

`RenderToolbox` (`MainWindow.Toolbox.cs`) draws the task title and explainer, the tools, a footer tip
and the task's command list under "More" (`WizMoreToggle`, closed by default). Each tool is a toggle
button that also answers Invoke; its UI Automation name is the localized tool title, its help text
the tool's hint, and its AutomationId `Tool_<TaskId>_<toolId>`, except the tools that took over an
old ribbon name (`ToolHighlightBtn`, `ToolTextBtn`, `ToolDrawBtn`, `ToolLineBtn`, `ToolImageBtn` in
Mark up, `ToolCropBtn` in Organize pages).

| Control | AutomationId | Action |
|---|---|---|
| Icon strip (Read, Mark up) | `ToolStrip_<TaskId>` | Four buttons per row; one tab stop, arrow keys move (mirrored in Hebrew and Arabic), Enter or Space picks. |
| Options surface | `ToolOptionsSurface` | Under the strip: the selected tool's title, hint (with its key, e.g. "(H)") and content. |
| Action rows (Organize) | `Tool_Organize_<toolId>`, `ToolCropBtn` | Grouped under captions; a row opens its content under it, or acts at once; a disabled row says why. |
| Placeholder | `ToolPlaceholder` | Fallback for a tool with no content (none in this release). |
| Footer tip | `ToolboxTip` | One line per task (for example "Ctrl+F searches from anywhere."). |

Picking a drawing tool arms it on the page; picking it again puts it down. A panel tool (Find text,
Comments, Clear markup, an Organize row) stays picked until another one is picked. A tool armed by a
shortcut, the tool pill or a More row is marked on the strip too, and Esc puts it down. Each
document tab keeps its own picked panel tool.

### 4.3 Read and search (`MainWindow.ReadPanel.cs`)

Tools: **Find text** (`Tool_Read_search`, picked when a document opens), **Outline**
(`Tool_Read_outline`), **Page layout** (`Tool_Read_layout`), **Rotate view** (`Tool_Read_rotate`).

| Tool | Control | AutomationId | Action |
|---|---|---|---|
| Find text | Search box | `Search_Box` | Searches the whole document as you type (2 letters or more, after a short pause), case-insensitive. Enter / Shift+Enter: next / previous; Esc clears the box, then leaves it. |
| | Previous / Next | `Search_Prev`, `Search_Next` | Previous / next match (Shift+F3 / F3); disabled until something is found. |
| | Counter, summary | `Search_Counter`, `Search_Summary` | "2 of 5"; "5 matches on 3 pages", "No matches". |
| | Results | `Search_Results`, rows `Search_Hit_<n>`, `Search_More` | One row per match: "Page N" and the words around it with the match in bold (Hebrew and Arabic in reading order). Click a row to go to that match. Up to 500 rows, then "and N more". |
| Outline | Outline tree | `Read_OutlineTree`, `Read_OutlineNone` | The document's bookmarks; click or Enter goes to the page. "This document has no outline" when there are none. |
| Page layout | Layout cards | `Read_Layout_Single`, `Read_Layout_Continuous`, `Read_Layout_TwoPage`, `Read_Layout_Grid` | One page, Scroll, Two pages, Grid (same handlers as the More rows). |
| | Fit | `Read_FitWidth`, `Read_FitPage` | Fit width (`ViewFit_Click`), fit the whole page (`FitToPage`). |
| Rotate view | Left / Right | `Read_RotateLeft`, `Read_RotateRight` | Turns the view 90 degrees (`SetViewRotation`, per tab). Display only: never saved into the file. |
| | Note | `Read_RotateNote` | "Only changes how you see it. To turn pages in the file, use Organize pages." |

Matches are highlighted on the page in every layout, Scroll included, while Find text is shown.
Ctrl+F (from any task, also in full screen or with the panel hidden) shows Read with Find text and
puts the cursor in the box. There is no search bar over the page any more.

### 4.4 Mark up (`MainWindow.Toolbox.cs`, `MainWindow.Comments.cs`)

Strip: **Highlight** (`ToolHighlightBtn`, H), **Add text** (`ToolTextBtn`, T), **Draw**
(`ToolDrawBtn`, D), **Line** (`ToolLineBtn`, L), **Add image** (`ToolImageBtn`, I), **Comments**
(`Tool_MarkUp_comments`), **Measure** (`Tool_MarkUp_measure`), **Clear markup**
(`Tool_MarkUp_clear`, red).

| Tool | Control | AutomationId | Action |
|---|---|---|---|
| Highlight, Add text, Draw, Line | Options | `TextSizeBox` and the swatch / size / opacity controls | The tool's options, as in the tool pill. |
| Add image | Hint | - | "Click on the page to place a picture." |
| Measure | Last reading | `MeasureReadout` | Follows the drag; the last reading stays (per tab). |
| Comments | Summary, none | `Cmt_Summary`, `Cmt_None` | The notes reviewers left in the PDF (reading is always allowed). |
| | Comment card | `Cmt_Card_<i>`, text `Cmt_Text_<i>` | Author, "Page N - date", the full text in its own direction. |
| | Go to page / Edit / Delete | `Cmt_GoTo_<i>`, `Cmt_Edit_<i>`, `Cmt_Delete_<i>` | Edit opens From and Comment boxes in place (`Cmt_AuthorBox_<i>`, `Cmt_TextBox_<i>`); Delete marks the comment (click again to keep it). |
| | Apply changes / Discard | `Cmt_Apply`, `Cmt_Discard` | Shown while there are pending edits. Apply writes them (asks for the owner password on a restricted PDF; Ctrl+Z undoes); switching tabs discards them with a message. |
| Clear markup | Remove | `Clear_Remove` (host `Clear_Surface`) | "Remove the 3 marks on this page" (disabled with none), then asks in the panel. |
| | Confirm card | `Clear_Confirm`, `Clear_Keep`, `Clear_ConfirmRemove` | "Remove the marks you added on page N? Undo cannot bring them back." Keep has the focus. |

### 4.5 Organize pages (`MainWindow.OrganizePanel.cs`)

Opening Organize pages switches the page view to Grid; leaving it brings back the layout and zoom
from before (unless you picked another layout meanwhile). In Grid, click a page to select it,
Ctrl+click to add or remove one, Shift+click to select a run; selected pages get an accent
outline, and the page list follows.

| Area | Control | AutomationId | Action |
|---|---|---|---|
| Header | Selection bar | `Org_SelectionBar`, `Org_SelCount`, `Org_SelHint` | "2 pages selected" and where the change goes, or how to pick pages. |
| | Select all / Clear | `Org_SelectAll`, `Org_ClearSel` | |
| Arrange | Move earlier / later | `Tool_Organize_earlier`, `Tool_Organize_later` | Moves the selected pages one place at once. Disabled with no selection, on the first / last page. |
| | Rotate left / right | `Tool_Organize_rotateLeft`, `Tool_Organize_rotateRight` | Turns the selected pages 90 degrees in the file. |
| | Delete pages (red) | `Tool_Organize_delete`, `Org_DeleteStart`, `Org_DeleteWhere` | "Delete 2 pages", then asks in the panel. Disabled with every page selected ("A document needs at least one page."). |
| | Delete confirm | `Org_DeleteCard`, `Org_DeleteQuestion`, `Org_DeleteKeep`, `Org_DeleteConfirm` | "Delete pages 2, 3?"; Keep has the focus; any selection change closes the card. |
| Add, extract or merge | Insert blank page | `Tool_Organize_insertBlank`, `Org_InsertRun`, `Org_InsertWhere` | "Insert after page N". |
| | Combine files | `Tool_Organize_merge`, `Org_MergePick`, `Org_MergeWhere` | "Choose a PDF..." (`Merge_Click`). |
| | Extract pages | `Tool_Organize_extract`, `Org_ExtractRun`, `Org_ExtractWhere` | "Save as a new file..." (`Split_Click`); the pages stay in this document too. |
| Fix | Crop | `ToolCropBtn`, `Org_CropWhere` | Arms the crop tool (C); the view shows the single page while cropping and goes back to Grid after. |
| | Straighten | `Tool_Organize_straighten`, `Org_StraightenPage`, `Org_StraightenStart` | Start covers the page view with the page and four corner handles (`StraightenOverlay`, `StraightenPicker`). |
| | Straighten pick | `Org_StraightenDrag`, `Org_StraightenCrossed`, `Org_StraightenCancel`, `Org_StraightenApply`, `Org_StraightenWhere` | Drag the corners to the paper's edges; crossed corners disable Straighten; Esc or Cancel ends the pick. |
| | Rotate, scale, flip | `Tool_Organize_transform`, `WizField_*`, `Org_TfApply`, `Org_TfNothing`, `Org_TfWhere` | The transform fields in the panel; Apply with nothing to do says so in the panel. |

Every Organize action changes the working copy; the original file is untouched until you save.
Restricted PDFs ask for the owner password first, as before.

**Removed windows:** the Comments window (`CommentsWindow`) and the Straighten window
(`StraightenWindow`) are gone; their work happens in the Mark up panel and on the page.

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
right-click for the page menu (section 7). The selection is shared with the Grid tiles and the
Organize pages panel (section 4.5).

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
  clockwise / counterclockwise, Delete selected (annotation), Undo last, Clear page annotations
  (opens Mark up's Clear markup tool, which asks before removing anything).
- **Page thumbnail:** Insert blank page after, Rotate clockwise / counterclockwise, Move page up /
  down, Extract page(s), Delete page(s). Acts on the multi-selection; Delete confirms first.
- **Document tab:** see section 2.1.
- **Open / Save buttons:** see section 3.

---

## 8. Search (Ctrl+F)

Search lives in the task panel since Stage 2: Ctrl+F, F3 with no search shown, and the Find text
More row show Read and search with its Find text tool (section 4.3). The floating search bar over the
page is gone.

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
| Editing | Enter / Esc | Confirm / cancel text or crop; Esc leaves full screen, else cancels an open Straighten corner pick, else returns to Select and keeps the current task. Esc never closes the window |
| Search | Ctrl+F, Enter / Shift+Enter, F3 / Shift+F3 | Find (shows Read and search with the box focused), next / previous result |
| Search | Ctrl+A / Ctrl+C | Select all text on the page / copy the selection |
| Help | F1, Ctrl+? | This list |
| Help | F12 | About |
| Help | F4 or Ctrl+D / Shift+F4 | Document info / file size |
