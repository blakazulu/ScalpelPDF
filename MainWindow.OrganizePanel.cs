using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Scalpel.Services;
using Scalpel.Services.Wizards;
using TransformForm = Scalpel.Services.Wizards.TransformOptions;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Organize pages, drawn in the task panel (plan docs/superpowers/plans/
        // 2026-12-05-task-home-stage2.md, Task 5; mockup mockups/redesign-r2/stage2-toolbox-panels.html,
        // Organize view). An action list that works on the pages selected in the page list or the grid:
        //   header      - "N pages selected", Select all / Clear, and where the result goes;
        //   Arrange     - Move earlier / later and Rotate left / right run at once on the selection
        //                 (RegisterToolAction); Delete opens an in-panel Keep / Delete card instead
        //                 of the old ScalpelDialog;
        //   Add or take - Insert blank page ("After page N"), Combine files (today's merge picker),
        //                 Extract pages (today's Split_Click: writes a new file);
        //   Fix         - Crop arms the crop tool (C), Straighten (Task 6), Transform's seven fields
        //                 with Apply (the old Transform dialog, parsed by TransformForm.FromFields).
        // The rows follow every selection change (QueueOrganizeRefresh, from PageList_SelectionChanged):
        // OrganizeAvailability decides which are on, and a row that is off says why. Every action goes
        // through RequirePermission(Modify) exactly as its click handler does, and the work itself is
        // the handlers' own do-methods (MainWindow.FileToolbar.cs, ContextMenu.cs, Tools.cs).
        // Page operations change the working copy; nothing here promises undo.
        //
        // Entering Organize switches the document to the Grid layout and leaving it puts the earlier
        // layout back, unless the user picked another one meanwhile (EnterOrganizeLayout /
        // LeaveOrganizeLayout, called from SetTask; the remembered layout is per document).
        // ============================================================

        /// <summary>True while a redraw for a selection change is queued (they are coalesced).</summary>
        private bool _organizeRefreshQueued;

        // The Transform form: the seven fields of the old dialog. Values live in the document's
        // Organize WizardState (keyed by label), so each tab keeps its own while it is half filled.
        // The fine angle is a text field so a negative angle can be typed, as in the dialog.
        private static readonly ToolField TfRotate = new("Str_Tf_Rotate", ToolFieldKind.Combo,
            value: TransformForm.RotationKeys[0], options: TransformForm.RotationKeys);
        private static readonly ToolField TfFine = new("Str_Tf_FineAngle", ToolFieldKind.Text, value: "0");
        private static readonly ToolField TfScale = new("Str_Tf_Scale", ToolFieldKind.Int, value: "100");
        private static readonly ToolField TfFlipH = new("Str_Tf_FlipH", ToolFieldKind.Check, isChecked: false);
        private static readonly ToolField TfFlipV = new("Str_Tf_FlipV", ToolFieldKind.Check, isChecked: false);
        private static readonly ToolField TfResize = new("Str_Tf_ResizePage", ToolFieldKind.Check, isChecked: true);
        private static readonly ToolField TfRange = new("Str_Tf_Range", ToolFieldKind.Text, value: "");
        private static readonly ToolField[] TransformFields = [TfRotate, TfFine, TfScale, TfFlipH, TfFlipV, TfResize, TfRange];

        /// <summary>Registers Organize's content, row states and one-click actions (called from InitToolbox).</summary>
        private void InitOrganizePanel()
        {
            RegisterToolContent(TaskId.Organize, ToolboxHeaderId, _ => BuildOrganizeSelectionBar());
            RegisterToolRowState(TaskId.Organize, OrganizeRowState);

            RegisterToolAction(TaskId.Organize, "earlier", () => OrganizeMove(-1));
            RegisterToolAction(TaskId.Organize, "later", () => OrganizeMove(+1));
            RegisterToolAction(TaskId.Organize, "rotateLeft", () => OrganizeRotate(-90));
            RegisterToolAction(TaskId.Organize, "rotateRight", () => OrganizeRotate(90));

            RegisterToolContent(TaskId.Organize, "delete", _ => BuildOrganizeDeleteContent());
            RegisterToolContent(TaskId.Organize, "insertBlank", _ => BuildOrganizeInsertContent());
            RegisterToolContent(TaskId.Organize, "merge", _ => BuildOrganizeMergeContent());
            RegisterToolContent(TaskId.Organize, "extract", _ => BuildOrganizeExtractContent());
            RegisterToolContent(TaskId.Organize, "crop", _ => BuildOrganizeCropContent());
            RegisterToolContent(TaskId.Organize, "transform", BuildOrganizeTransformContent);
            // Straighten: Page N and Start, then the corner pick over the canvas (MainWindow.Straighten.cs).
            // Leaving the row, the task or the tab cancels the pick; a plain redraw keeps it.
            RegisterToolContent(TaskId.Organize, "straighten", _ => BuildOrganizeStraightenContent(),
                (_, _) => CancelStraightenPickUnlessRedrawn());
        }

        // ------------------------------------------------------------
        // Layout: Grid while Organize is shown
        // ------------------------------------------------------------

        /// <summary>
        /// Session <paramref name="s"/> (the shown one) enters Organize: remember its layout, zoom and
        /// fit, and show the grid. With the crop tool already in hand (the C key arms it before it
        /// shows Organize) it shows Single page instead, for cropping, and goes to Grid when the tool
        /// is put down (SyncOrganizeCropView).
        /// </summary>
        private void EnterOrganizeLayout(DocumentSession s)
        {
            if (!ReferenceEquals(s, _s)) return;
            s.InOrganizeLayout = true;
            s.OrganizeCropView = false;
            bool cropping = _currentTool == EditTool.Crop;
            if (s.ViewMode == ViewMode.Grid)
            {
                s.ViewModeBeforeOrganize = null;
                if (cropping) { s.OrganizeCropView = true; SetViewMode(ViewMode.Single, userChoice: false); }
                return;
            }
            s.ViewModeBeforeOrganize = s.ViewMode;
            s.ZoomBeforeOrganize = s.ZoomLevel;
            s.FitModeBeforeOrganize = s.FitMode;
            s.OrganizeCropView = cropping;
            SetViewMode(cropping ? ViewMode.Single : ViewMode.Grid, userChoice: false);
        }

        /// <summary>
        /// Session <paramref name="s"/> leaves Organize: put its layout, zoom and fit back, unless the
        /// user picked another layout meanwhile (the crop tool's Single page does not count as one).
        /// </summary>
        private void LeaveOrganizeLayout(DocumentSession s)
        {
            if (!ReferenceEquals(s, _s)) return;
            s.InOrganizeLayout = false;
            s.OrganizeDeleteConfirm = null;
            bool cropSingle = s.OrganizeCropView && s.ViewMode == ViewMode.Single;
            bool organizesLayout = s.ViewMode == ViewMode.Grid || cropSingle;
            s.OrganizeCropView = false;
            if (s.ViewModeBeforeOrganize is not { } before)
            {
                // Nothing to put back means the document was already in Grid (or the user picked
                // Grid in Organize). The crop's Single page is only ever entered from Grid and is
                // not the user's choice, so leaving with the crop tool still in hand goes back to Grid.
                if (cropSingle) SetViewMode(ViewMode.Grid, userChoice: false);
                return;
            }
            s.ViewModeBeforeOrganize = null;
            if (!organizesLayout) return;

            double zoom = s.ZoomBeforeOrganize;
            var fit = s.FitModeBeforeOrganize;
            // The fit first: the layout switch reads it (Scroll fits width or page by it).
            _fitMode = fit;
            _zoomLevel = zoom;
            SetViewMode(before, userChoice: false);
            // Then, after the switch's own deferred fit, the exact zoom the document had.
            int gen = _sessionGeneration;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsStale(gen) || !ReferenceEquals(s, _s) || _doc is null || _viewMode != before) return;
                if (fit == FitMode.Width) FitToWidth();
                else if (fit == FitMode.Page) FitToPage();
                else { _fitMode = FitMode.None; _zoomLevel = zoom; ApplyZoom(); }
            }));
        }

        /// <summary>
        /// Crop works on one large page: arming the crop tool while Organize shows the grid switches
        /// to Single page, and putting it down (Esc, Select, or applying the crop) goes back to Grid
        /// while the document is still in Organize. Neither switch counts as the user's own layout
        /// choice. Called from SetTool and SetTask.
        /// </summary>
        private void SyncOrganizeCropView()
        {
            var s = _s;
            if (s.Doc is null || !s.InOrganizeLayout || CurrentTask != TaskId.Organize) return;
            if (_currentTool == EditTool.Crop)
            {
                if (s.OrganizeCropView || s.ViewMode != ViewMode.Grid) return;
                s.OrganizeCropView = true;
                SetViewMode(ViewMode.Single, userChoice: false);
                return;
            }
            if (!s.OrganizeCropView) return;
            s.OrganizeCropView = false;
            // After the crop's own reload (ApplyCrop puts the tool down, then reloads) has settled.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!ReferenceEquals(s, _s) || s.Doc is null || !s.InOrganizeLayout || CurrentTask != TaskId.Organize) return;
                if (s.ViewMode != ViewMode.Single) return;
                if (_currentTool == EditTool.Crop) { s.OrganizeCropView = true; return; }   // armed again meanwhile
                SetViewMode(ViewMode.Grid, userChoice: false);
            }));
        }

        // ------------------------------------------------------------
        // Selection
        // ------------------------------------------------------------

        /// <summary>The selected pages (0-based, in page order) of the shown document.</summary>
        private IReadOnlyList<int> OrganizeSelection() =>
            OrganizeAvailability.Normalize(_doc?.PageCount ?? 0, SelectedPageIndices());

        /// <summary>
        /// The page selection changed: redraw Organize (its counts, rows and open card) once the
        /// burst of changes is over. Nothing happens unless Organize is on screen.
        /// </summary>
        private void QueueOrganizeRefresh()
        {
            if (_organizeRefreshQueued || _shownToolbox?.Task.Id != TaskId.Organize) return;
            _organizeRefreshQueued = true;
            var s = _s;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _organizeRefreshQueued = false;
                if (!ReferenceEquals(s, _s)) return;
                // A delete card asks about the pages it was opened for; another selection closes it.
                if (s.OrganizeDeleteConfirm is { } asked && !asked.SequenceEqual(OrganizeSelection()))
                    s.OrganizeDeleteConfirm = null;
                RefreshToolbox(s);
            }));
        }

        /// <summary>Row states: a selection action that cannot run is off and says why; Insert says where the page goes.</summary>
        private ToolRowState OrganizeRowState(WizardState state, ToolboxTool tool)
        {
            if (_doc is null) return new ToolRowState(true);
            int pages = _doc.PageCount;
            var selected = OrganizeSelection();
            if (OrganizeAvailability.BlockedKey(tool.Id, pages, selected) is { } why)
                return new ToolRowState(false, Loc(why));
            if (tool.Id == "insertBlank")
                return new ToolRowState(true, string.Format(Loc("Str_Org_InsertAfter"), OrganizeAvailability.InsertAfter(pages, selected) + 1));
            return new ToolRowState(true);
        }

        /// <summary>The header card: "N pages selected", Select all / Clear, and where the results go.</summary>
        private FrameworkElement BuildOrganizeSelectionBar()
        {
            var s = _s;
            // The delete card belongs to the open Delete row: folding that row (or opening another)
            // drops it, so reopening Delete starts from "Delete N pages" again. The header is built
            // on every redraw of the panel.
            if (s.Wizards.For(TaskCatalog.Get(TaskId.Organize)).SelectedToolId != "delete")
                s.OrganizeDeleteConfirm = null;
            int count = OrganizeSelection().Count;
            int total = _doc?.PageCount ?? 0;

            var glyph = new TextBlock
            {
                Text = TryFindResource("Ico_Check") as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 15,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, count > 0 ? "AccentText" : "TextInk3");
            DockPanel.SetDock(glyph, Dock.Left);
            string label = count switch
            {
                0 => Loc("Str_Org_SelNone"),
                1 => Loc("Str_Org_SelOne"),
                _ => string.Format(Loc("Str_Org_SelMany"), count),
            };
            var countText = PanelText(label, 13, "TextInk", FontWeights.SemiBold);
            countText.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(countText, "Org_SelCount");
            var head = new DockPanel();
            head.Children.Add(glyph);
            head.Children.Add(countText);

            var selectAll = OrganizeLink(Loc("Str_Org_SelectAll"), "Org_SelectAll");
            selectAll.IsEnabled = total > 0 && count < total;
            selectAll.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s)) return;
                try { PageList.SelectAll(); } catch { }
            };
            var clear = OrganizeLink(Loc("Str_Org_Clear"), "Org_ClearSel");
            clear.IsEnabled = count > 0;
            clear.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s)) return;
                try { PageList.UnselectAll(); } catch { }
            };
            var links = new WrapPanel { Margin = new Thickness(-6, 4, 0, 0) };
            links.Children.Add(selectAll);
            links.Children.Add(clear);

            var hint = PanelKeyText(count == 0 ? "Str_Org_SelectHint" : "Str_Wiz_ChangesThisDoc", 12, "TextInk3");
            hint.Margin = new Thickness(0, 6, 0, 0);
            AutomationProperties.SetAutomationId(hint, "Org_SelHint");

            var stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(links);
            stack.Children.Add(hint);
            var card = new Border
            {
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 2), Child = stack,
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBg");
            card.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            AutomationProperties.SetAutomationId(card, "Org_SelectionBar");
            return card;
        }

        // ------------------------------------------------------------
        // Arrange
        // ------------------------------------------------------------

        /// <summary>Move earlier (-1) / later (+1) of the whole selection, as one click.</summary>
        private void OrganizeMove(int delta)
        {
            var s = _s;
            if (_doc is null) return;
            var selected = OrganizeSelection();
            var a = OrganizeAvailability.For(_doc.PageCount, selected);
            if (delta < 0 ? !a.Earlier : !a.Later) return;
            if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;
            DoMovePages(selected, delta);
        }

        /// <summary>Rotate left (-90) / right (+90) of the selection; the same pages stay selected.</summary>
        private void OrganizeRotate(int delta)
        {
            var s = _s;
            if (_doc is null) return;
            var selected = OrganizeSelection();
            if (selected.Count == 0) return;
            if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;
            if (DoRotatePages(selected, delta)) SelectPages(selected);
        }

        /// <summary>Delete: "Delete N pages", then the in-panel Keep / Delete card (the old confirmation dialog).</summary>
        private FrameworkElement BuildOrganizeDeleteContent()
        {
            var s = _s;
            var root = new StackPanel();
            var selected = OrganizeSelection();
            if (_doc is null || selected.Count == 0) return root;
            int count = selected.Count;
            string deleteLabel = count == 1 ? Loc("Str_Org_DeleteOne") : string.Format(Loc("Str_Org_DeleteMany"), count);

            bool confirming = s.OrganizeDeleteConfirm is { } asked && asked.SequenceEqual(selected);
            if (!confirming)
            {
                s.OrganizeDeleteConfirm = null;
                var start = ClearButton(deleteLabel, "Org_DeleteStart");
                start.HorizontalAlignment = HorizontalAlignment.Stretch;
                start.Click += (_, _) =>
                {
                    if (!ReferenceEquals(s, _s)) return;
                    if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                    // Asked before the confirmation, as Delete_Click does.
                    if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;
                    s.OrganizeDeleteConfirm = [.. OrganizeSelection()];
                    if (s.OrganizeDeleteConfirm.Length == 0) { s.OrganizeDeleteConfirm = null; return; }
                    RefreshToolbox(s);
                    FocusPanelControl(s, "Org_DeleteKeep");   // the safe choice takes the focus
                };
                root.Children.Add(start);
                root.Children.Add(OrganizeWhere("Str_Wiz_ChangesThisDoc", "Org_DeleteWhere"));
                return root;
            }

            var stack = new StackPanel();
            string question = count == 1
                ? string.Format(Loc("Str_Org_DeleteConfirmOne"), selected[0] + 1)
                : string.Format(Loc("Str_Org_DeleteConfirmMany"), OrganizeAvailability.PageListText(selected));
            var q = PanelText(question, 13, "TextInk", FontWeights.SemiBold);
            AutomationProperties.SetAutomationId(q, "Org_DeleteQuestion");
            stack.Children.Add(q);
            var where = PanelKeyText("Str_Wiz_ChangesThisDoc", 12, "TextInk2");
            where.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(where);

            var buttons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
            var keep = new Button
            {
                Style = (Style)FindResource("WizardSecondaryButton"), Content = Loc("Str_Clear_Keep"),
                Margin = new Thickness(0, 0, 4, 0),
            };
            AutomationProperties.SetAutomationId(keep, "Org_DeleteKeep");
            keep.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s)) return;
                s.OrganizeDeleteConfirm = null;
                RefreshToolbox(s);
                FocusPanelControl(s, "Org_DeleteStart");
            };
            var confirm = ClearButton(deleteLabel, "Org_DeleteConfirm");
            confirm.Margin = new Thickness(4, 0, 0, 0);
            confirm.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s)) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                var pages = s.OrganizeDeleteConfirm;
                s.OrganizeDeleteConfirm = null;
                // Only the pages the card named, and only while they are still the selection.
                if (pages is null || !pages.SequenceEqual(OrganizeSelection())) { RefreshToolbox(s); return; }
                if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;
                DoDeletePages(pages);
                RefreshToolbox(s);
            };
            buttons.Children.Add(keep);
            buttons.Children.Add(confirm);
            stack.Children.Add(buttons);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5),
                Padding = new Thickness(12, 10, 12, 12), Child = stack,
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBg");
            card.SetResourceReference(Border.BorderBrushProperty, "DangerRed");
            AutomationProperties.SetAutomationId(card, "Org_DeleteCard");
            root.Children.Add(card);
            return root;
        }

        // ------------------------------------------------------------
        // Add or take out
        // ------------------------------------------------------------

        private FrameworkElement BuildOrganizeInsertContent()
        {
            var s = _s;
            var root = new StackPanel();
            if (_doc is null) return root;
            int after = OrganizeAvailability.InsertAfter(_doc.PageCount, OrganizeSelection());
            var run = OrganizePrimary(string.Format(Loc("Str_Org_InsertRun"), after + 1), "Org_InsertRun");
            run.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s) || _doc is null) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;
                // Read again: the selection may have changed since the panel was drawn.
                DoInsertBlankPage(OrganizeAvailability.InsertAfter(_doc.PageCount, OrganizeSelection()));
            };
            root.Children.Add(run);
            root.Children.Add(OrganizeWhere("Str_Wiz_ChangesThisDoc", "Org_InsertWhere"));
            return root;
        }

        private FrameworkElement BuildOrganizeMergeContent()
        {
            var s = _s;
            var root = new StackPanel();
            var note = PanelKeyText("Str_Org_MergeNote", 12.5, "TextInk2");
            note.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(note);
            var pick = OrganizePrimary(Loc("Str_Org_MergePick"), "Org_MergePick");
            pick.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s)) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                Merge_Click(this, new RoutedEventArgs());   // permission, picker and merge, as the More row
            };
            root.Children.Add(pick);
            root.Children.Add(OrganizeWhere("Str_Wiz_ChangesThisDoc", "Org_MergeWhere"));
            return root;
        }

        private FrameworkElement BuildOrganizeExtractContent()
        {
            var s = _s;
            var root = new StackPanel();
            if (OrganizeSelection().Count == 0) return root;
            var save = OrganizePrimary(Loc("Str_Org_ExtractRun"), "Org_ExtractRun");
            save.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s)) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                Split_Click(this, new RoutedEventArgs());   // owner unlock, Save As and write-out, as the More row
            };
            root.Children.Add(save);
            // Extract writes a new file; this document is not changed.
            root.Children.Add(OrganizeWhere("Str_Org_ExtractWhere", "Org_ExtractWhere"));
            return root;
        }

        // ------------------------------------------------------------
        // Fix
        // ------------------------------------------------------------

        private FrameworkElement BuildOrganizeCropContent()
        {
            var root = new StackPanel();
            root.Children.Add(PanelKeyText("Str_Org_CropHow", 12.5, "TextInk2"));
            root.Children.Add(OrganizeWhere("Str_Wiz_ChangesThisDoc", "Org_CropWhere"));
            return root;
        }

        /// <summary>
        /// Straighten: "Page N" (the first selected page) and Start; while a pick is open, the
        /// instruction, Apply (off while the corners cross) and Cancel, with the picker over the canvas.
        /// </summary>
        private FrameworkElement BuildOrganizeStraightenContent()
        {
            var s = _s;
            var root = new StackPanel();
            if (_doc is null) return root;
            var pick = s.StraightenPick;
            if (pick is not null && pick.Page >= _doc.PageCount)
            {
                // The page is gone (cannot normally happen: a reload ends the pick).
                CancelStraightenPick(s, force: true, refresh: false);
                pick = null;
            }

            int page = pick?.Page ?? StraightenPageIndex();
            var pageText = PanelText(string.Format(Loc("Str_Org_StraightenPage"), page + 1), 13, "TextInk", FontWeights.SemiBold);
            AutomationProperties.SetAutomationId(pageText, "Org_StraightenPage");
            root.Children.Add(pageText);

            if (pick is null)
            {
                var start = OrganizePrimary(Loc("Str_Org_StraightenStart"), "Org_StraightenStart");
                start.Margin = new Thickness(0, 8, 0, 0);
                start.Click += (_, _) =>
                {
                    if (!ReferenceEquals(s, _s)) return;
                    StartStraightenPick(s);   // busy refusal and owner permission inside
                };
                root.Children.Add(start);
                root.Children.Add(OrganizeWhere("Str_Wiz_ChangesThisDoc", "Org_StraightenWhere"));
                return root;
            }

            var picker = ShowStraightenOverlay(s, pick);

            var drag = PanelKeyText("Str_Org_StraightenDrag", 12.5, "TextInk2");
            drag.Margin = new Thickness(0, 4, 0, 0);
            AutomationProperties.SetAutomationId(drag, "Org_StraightenDrag");
            root.Children.Add(drag);

            var crossed = PanelKeyText("Str_Org_StraightenCrossed", 12.5, "DangerRed", FontWeights.Medium);
            crossed.Margin = new Thickness(0, 8, 0, 0);
            AutomationProperties.SetAutomationId(crossed, "Org_StraightenCrossed");
            root.Children.Add(crossed);

            var buttons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
            var cancel = new Button
            {
                Style = (Style)FindResource("WizardSecondaryButton"), Content = Loc("Str_Wiz_Cancel"),
                Margin = new Thickness(0, 0, 4, 0),
            };
            AutomationProperties.SetAutomationId(cancel, "Org_StraightenCancel");
            AutomationProperties.SetName(cancel, Loc("Str_Wiz_Cancel"));
            var applyText = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            var apply = new Button
            {
                Style = (Style)FindResource("WizardPrimaryButton"), Content = applyText,
                Height = double.NaN, MinHeight = 40, Padding = new Thickness(14, 8, 14, 8),
                Margin = new Thickness(4, 0, 0, 0),
            };
            AutomationProperties.SetAutomationId(apply, "Org_StraightenApply");
            buttons.Children.Add(cancel);
            buttons.Children.Add(apply);
            root.Children.Add(buttons);

            var esc = PanelKeyText("Str_Org_StraightenEsc", 12, "TextInk3");
            esc.Margin = new Thickness(0, 8, 0, 0);
            root.Children.Add(esc);
            root.Children.Add(OrganizeWhere("Str_Wiz_ChangesThisDoc", "Org_StraightenWhere"));

            // Apply is on exactly while the corners outline a page (CornerPickerMath.IsConvex, the
            // test the warp makes) and nothing is running; the red line says why it is off.
            void Sync()
            {
                bool ok = CornerPickerMath.IsConvex(pick.Corners);
                crossed.Visibility = ok || pick.Applying ? Visibility.Collapsed : Visibility.Visible;
                apply.IsEnabled = ok && !pick.Applying;
                cancel.IsEnabled = !pick.Applying;
                string label = Loc(pick.Applying ? "Str_Org_StraightenWorking" : "Str_Straighten_Apply");
                applyText.Text = label;
                AutomationProperties.SetName(apply, label);
                if (!ok) AutomationProperties.SetHelpText(apply, Loc("Str_Org_StraightenCrossed"));
                else apply.ClearValue(AutomationProperties.HelpTextProperty);
            }
            Sync();
            picker.CornersChanged += (_, _) => Sync();

            cancel.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s)) return;
                CancelStraightenPick(s);
                FocusPanelControl(s, "Org_StraightenStart");
            };
            apply.Click += async (_, _) =>
            {
                if (!ReferenceEquals(s, _s) || !ReferenceEquals(s.StraightenPick, pick) || pick.Applying) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                if (!CornerPickerMath.IsConvex(pick.Corners)) { Sync(); return; }
                // Nothing was moved onto the page's own edges: nothing to correct (as the dialog).
                if (PerspectiveWarp.IsIdentity(pick.Corners)) { CancelStraightenPick(s); return; }
                // Asked again at Apply, as every Organize action asks before it changes the document.
                if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;

                pick.Applying = true;
                Sync();
                bool ok;
                try
                {
                    // R3: the panel holds the gate for the whole run; ApplyStraighten does not take it.
                    using (_longOps.Begin())
                        ok = await ApplyStraighten(pick.Page, [.. pick.Corners], pick.Image);
                }
                finally { pick.Applying = false; }

                // Success: the page reload already ended the pick (RefreshPageList); make sure of it.
                // Failure (reported): the pick stays open so the corners can be adjusted. A failure
                // after the reload (the change could not be kept and was rolled back) has ended the
                // pick through RefreshPageList; the page is as it was, so the same pick goes on.
                if (ok) CancelStraightenPick(s, force: true, refresh: false);
                else if (s.StraightenPick is null && ReferenceEquals(s, _s)
                         && s.Doc is not null && pick.Page < s.Doc.PageCount)
                    s.StraightenPick = pick;
                RefreshToolbox(s);
                if (ok) FocusPanelControl(s, "Org_StraightenStart");
            };
            return root;
        }

        /// <summary>Transform: the old dialog's seven fields, then Apply (owner permission first, as the dialog).</summary>
        private FrameworkElement BuildOrganizeTransformContent(WizardState state)
        {
            var s = _s;
            var root = new StackPanel();
            foreach (var field in TransformFields) root.Children.Add(BuildFormField(state, field));

            var note = PanelKeyText("Str_Org_TfNote", 12, "TextInk3");
            note.Margin = new Thickness(0, -2, 0, 8);
            root.Children.Add(note);

            var problem = PanelKeyText("Str_Tf_NothingToDo", 12.5, "DangerRed", FontWeights.Medium);
            problem.Margin = new Thickness(0, 0, 0, 8);
            problem.Visibility = Visibility.Collapsed;
            AutomationProperties.SetAutomationId(problem, "Org_TfNothing");

            var apply = OrganizePrimary(Loc("Str_Tf_Apply"), "Org_TfApply");
            apply.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s) || _doc is null) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                var form = TransformForm.FromFields(
                    WizardView.ReadText(state, TfRotate), WizardView.ReadText(state, TfFine), WizardView.ReadText(state, TfScale),
                    WizardView.ReadChecked(state, TfFlipH), WizardView.ReadChecked(state, TfFlipV),
                    WizardView.ReadChecked(state, TfResize), WizardView.ReadText(state, TfRange));
                if (form.IsNoOp)
                {
                    problem.Visibility = Visibility.Visible;
                    return;
                }
                problem.Visibility = Visibility.Collapsed;
                if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;
                DoTransform(form);
            };
            root.Children.Add(problem);
            root.Children.Add(apply);
            root.Children.Add(OrganizeWhere("Str_Wiz_ChangesThisDoc", "Org_TfWhere"));
            return root;
        }

        // ------------------------------------------------------------
        // Bits
        // ------------------------------------------------------------

        /// <summary>The "where the result goes" note under an action (its own AutomationId).</summary>
        private Border OrganizeWhere(string key, string automationId)
        {
            var note = BuildWhereItGoes(key);
            note.Margin = new Thickness(0, 10, 0, 0);
            AutomationProperties.SetAutomationId(note, automationId);
            return note;
        }

        private Button OrganizePrimary(string label, string automationId)
        {
            var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            var b = new Button
            {
                Style = (Style)FindResource("WizardPrimaryButton"), Content = text,
                Height = double.NaN, MinHeight = 40, Padding = new Thickness(14, 8, 14, 8),
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            AutomationProperties.SetAutomationId(b, automationId);
            AutomationProperties.SetName(b, label);
            return b;
        }

        private Button OrganizeLink(string label, string automationId)
        {
            var tb = PanelText(label, 12.5, "AccentText", FontWeights.Medium);
            tb.TextWrapping = TextWrapping.NoWrap;
            var b = new Button { Style = (Style)FindResource("WizardLinkButton"), Content = tb, Margin = new Thickness(0, 0, 4, 0) };
            AutomationProperties.SetAutomationId(b, automationId);
            AutomationProperties.SetName(b, label);
            return b;
        }

        /// <summary>After the redraw that is about to happen, focuses the panel control with this AutomationId (if it is still the same tab).</summary>
        private void FocusPanelControl(DocumentSession s, string automationId)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (!ReferenceEquals(s, _s) || WizardPanelHost.Content is not DependencyObject root) return;
                if (FindByAutomationId(root, automationId) is Control { IsEnabled: true } c) c.Focus();
            }));
        }
    }
}
