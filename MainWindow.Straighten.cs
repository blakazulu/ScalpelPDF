using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Straighten a photographed page
        //
        // Undoes the perspective on a photographed page: the user marks the four corners of the
        // document in the photo and the page is replaced with an upright rectangle. Photographed
        // pages are the common case for anything not scanned - a receipt, a signed page snapped on
        // a phone - and they are skewed enough that OCR and printing both suffer. Only the one page
        // changes, so a mixed document keeps everything else.
        //
        // Task Home stage 2, Task 6: the corner picker is no longer a dialog. Organize's Straighten
        // row (MainWindow.OrganizePanel.cs) shows "Page N" and Start; Start renders the page
        // (RasterizeForStraighten) and opens a pick on this document (DocumentSession.StraightenPick):
        // the StraightenOverlay over the canvas shows the page with a CornerPicker (the page grid
        // stays underneath, hidden), and the row shows the instruction, Apply and Cancel. Apply runs
        // ApplyStraighten with the panel holding _longOps (R3); the page is replaced as before and
        // the grid shows again. The pick ends with Apply, Cancel, Esc (KeyboardShortcuts), leaving
        // the row, the task or the tab (the row's teardown, CancelStraightenPickUnlessRedrawn), and
        // whenever the document's pages are reloaded (RefreshPageList: undo, a page operation), since
        // the rendered page would no longer be the page in the document.
        // ============================================================

        /// <summary>An open corner pick on one document: the page, its rendering and the corners so far.</summary>
        private sealed class StraightenPick(int page, BitmapSource image, Point[] corners)
        {
            /// <summary>The page being straightened (0-based).</summary>
            public int Page { get; } = page;
            /// <summary>The page as rendered when the pick started (frozen).</summary>
            public BitmapSource Image { get; } = image;
            /// <summary>The four corners as fractions of <see cref="Image"/> (top-left, top-right,
            /// bottom-right, bottom-left), updated in place by the CornerPicker.</summary>
            public Point[] Corners { get; } = corners;
            /// <summary>True while Apply runs: Cancel, Esc and leaving the row do not end the pick then.</summary>
            public bool Applying;
        }

        /// <summary>The document whose pick the StraightenOverlay shows now (null: the overlay is hidden).
        /// Window UI state, not per document: there is one overlay.</summary>
        private DocumentSession? _straightenOverlayOwner;

        /// <summary>
        /// The "Straighten" More row (and any older entry point): shows Organize with its Straighten
        /// row open and starts the pick on the first selected page, as the old command opened the picker.
        /// </summary>
        private void ToolsStraighten_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            ShowStraightenRow(start: true);
        }

        /// <summary>Shows Organize with its Straighten row open (and the panel, leaving full screen);
        /// with <paramref name="start"/>, starts a pick unless one is open already.</summary>
        private void ShowStraightenRow(bool start)
        {
            if (_longOps.IsBusy)
            {
                ShowToast(Loc("Str_Op_Busy"));
                return;
            }
            if (_fullScreen) ApplyFullScreen(false);   // Apply and Cancel live in the task panel
            var s = _s;
            var state = s.Wizards.For(TaskCatalog.Get(TaskId.Organize));
            _toolboxRefreshSuppressed++;
            try
            {
                // Picking the row puts a canvas tool down, as clicking it does (ActivateTool).
                if (_currentTool != EditTool.Select) SetTool(EditTool.Select);
                state.SelectTool("straighten");
            }
            finally { _toolboxRefreshSuppressed--; }

            if (CurrentTask != TaskId.Organize) SetTask(TaskId.Organize);
            else RefreshToolbox(s);
            if (_taskPanelCollapsed) ShowTaskPanel(true);
            if (start && s.StraightenPick is null) StartStraightenPick(s);
        }

        /// <summary>The page Straighten works on: the first selected page, else the current one, else page 1.</summary>
        private int StraightenPageIndex()
        {
            int count = _doc?.PageCount ?? 0;
            if (count == 0) return 0;
            var selected = OrganizeSelection();
            if (selected.Count > 0) return selected[0];
            int current = PageList.SelectedIndex;
            return current >= 0 && current < count ? current : 0;
        }

        /// <summary>
        /// Start (the row's button, or the More row): owner permission first, as the old command, then
        /// renders the page and opens the pick on <paramref name="s"/> (which must be the shown document).
        /// </summary>
        private void StartStraightenPick(DocumentSession s)
        {
            if (!ReferenceEquals(s, _s) || s.Doc is null || s.StraightenPick is not null) return;
            if (_longOps.IsBusy)
            {
                ShowToast(Loc("Str_Op_Busy"));
                return;
            }
            if (!RequirePermission(PdfPermissionSet.Modify) || !ReferenceEquals(s, _s)) return;

            int page = StraightenPageIndex();
            BitmapSource? image;
            // No await while rendering, so nothing can interleave; the gate is taken anyway, as every
            // long document operation takes it.
            using (_longOps.Begin()) image = RasterizeForStraighten(page);
            if (image is null || !ReferenceEquals(s, _s) || s.Doc is null) return;

            s.StraightenPick = new StraightenPick(page, image, CornerPickerMath.DefaultCorners(1, 1));
            Logger.Info("Tools", "straighten.pick.start", "Straighten corner pick opened", new { page = page + 1 });
            RefreshToolbox(s);
            FocusPanelControl(s, "Org_StraightenApply");
        }

        /// <summary>
        /// Renders page <paramref name="page"/> (0-based) of the shown document for the corner picker,
        /// pending annotations and form values included, at a generous size (the warp resamples, so
        /// starting sharp keeps the result sharp). Null when it fails (the failure is reported).
        /// PDFium is reached through DocnetPageRasterizer, which runs every call on PdfiumGate.
        /// </summary>
        private BitmapSource? RasterizeForStraighten(int page)
        {
            if (_doc is null || page < 0 || page >= _doc.PageCount) return null;
            try
            {
                string source = BuildWorkingSourceFile();
                using var rast = new DocnetPageRasterizer(source, 2400);
                if (page >= rast.PageCount) return null;
                var raster = rast.RenderPage(page);
                return DecodePng(raster.ImageBytes);   // frozen
            }
            catch (Exception ex)
            {
                Logger.Error("Tools", "straighten.render.fail", ex.Message, ex);
                string message = string.Format(Loc("Str_Straighten_Failed"), ex.Message);
                ShowToast(message, message);
                return null;
            }
        }

        /// <summary>
        /// Straightens page <paramref name="page"/> (0-based) of the shown document with the four
        /// <paramref name="corners"/> (fractions of the page image, top-left, top-right, bottom-right,
        /// bottom-left) and replaces the page with the result, as the old dialog did.
        /// <paramref name="pageImage"/> is the rendering the corners were picked on; null renders the
        /// page again. True when the page was replaced; a failure is reported and changes nothing.
        /// Does not take _longOps: the caller holds it for the whole run (R3).
        /// </summary>
        private async Task<bool> ApplyStraighten(int page, Point[] corners, BitmapSource? pageImage = null)
        {
            var s = _s;
            if (s.Doc is null || page < 0 || page >= s.Doc.PageCount || corners is not { Length: 4 }) return false;
            var image = pageImage ?? RasterizeForStraighten(page);
            if (image is null) return false;
            Point[] quad = [.. corners];
            try
            {
                // The warp is pixel work on a frozen bitmap: off the UI thread, so the window keeps
                // painting. PerspectiveWarp itself is unchanged.
                var straightened = image.IsFrozen
                    ? await Task.Run(() => PerspectiveWarp.Apply(image, quad))
                    : PerspectiveWarp.Apply(image, quad);
                if (!ReferenceEquals(s, _s) || s.Doc is null || page >= s.Doc.PageCount) return false;
                ApplyStraightenedPage(page, straightened);
                SetStatus(string.Format(Loc("Str_Straighten_Done"), page + 1));
                return true;
            }
            catch (Exception ex)
            {
                // Includes corners dragged into a shape with no valid warp.
                Logger.Error("Tools", "straighten.apply.fail", ex.Message, ex);
                string message = string.Format(Loc("Str_Straighten_Failed"), ex.Message);
                ShowToast(message, message);
                return false;
            }
        }

        /// <summary>
        /// Replaces one page's content with the straightened bitmap, keeping the page's own size
        /// so the rest of the document still prints on the same paper.
        /// <para>A page operation, reloaded like Crop and the other page operations (undoable, the
        /// unsaved marks kept), not a tool output: <c>_doc</c> here is the clean working copy (the
        /// pick's RasterizeForStraighten went through BuildWorkingSourceFile), so only this page's
        /// marks are in the result, burned into the picture before the warp. Adopting it as a new
        /// document (AdoptTransformedFile) cleared every other page's unsaved marks and the undo
        /// history with them. The remap drops just this page's overlays.</para>
        /// <para>If the change cannot be kept (the reload threw, or PdfSharpCore could not write the
        /// document and the reload fell back to the previous working file, which does not have the
        /// straightened page), everything is put back as it was before Apply - the document, every
        /// page's marks, the undo history and the dirty flag - and this throws, so ApplyStraighten
        /// reports the failure and the pick stays open.</para>
        /// </summary>
        private void ApplyStraightenedPage(int pageIdx, BitmapSource straightened)
        {
            // Built before the page changes, as every page operation does.
            var newToOld = AnnotationPageRemap.ForReplacePage(_doc!.PageCount, pageIdx);

            // Everything the remap and the reload change, to put back if the change is not kept.
            var marks = PageStateSnapshot.CopyLists(_annotations);
            var dims = PageStateSnapshot.CopyValues(_renderDims);
            var undo = PageStateSnapshot.CopyStack(_undoStack);
            var redo = PageStateSnapshot.CopyStack(_redoStack);
            bool wasDirty = _isDirty;

            PushDocUndo();
            // The document as it was, from the undo entry just pushed (the newest is always kept).
            byte[]? before = _undoStack.Count > 0 ? _undoStack.Peek().DocBytes : null;

            // Encoded in memory, as the other image burns do: no temp file to clean up.
            byte[] png;
            using (var ms = new MemoryStream())
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(straightened));
                encoder.Save(ms);
                png = ms.ToArray();
            }

            bool kept;
            try
            {
                var page = _doc!.Pages[pageIdx];
                double w = page.Width.Point, h = page.Height.Point;

                // Drop the old content entirely: what was photographed is being replaced, not
                // annotated, so leaving the skewed original underneath would show through.
                page.Contents.Elements.Clear();

                using (var gfx = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Replace))
                using (var img = XImage.FromStream(() => new MemoryStream(png)))
                {
                    // Fit the straightened image inside the page, centred, preserving its aspect.
                    double scale = Math.Min(w / img.PixelWidth, h / img.PixelHeight);
                    double dw = img.PixelWidth * scale, dh = img.PixelHeight * scale;
                    gfx.DrawImage(img, (w - dw) / 2, (h - dh) / 2, dw, dh);
                }

                kept = SaveTempAndReloadRemapped(newToOld);
            }
            catch
            {
                // The in-memory document may be half changed or closed: reopen it as it was.
                RollBackStraighten(before, marks, dims, undo, redo, wasDirty);
                throw;
            }
            if (!kept)
            {
                // The reload already reopened the previous working copy (the document as it was).
                RollBackStraighten(null, marks, dims, undo, redo, wasDirty);
                Logger.Warn("Tools", "straighten.apply.not_kept", "The straightened page could not be written; the document is unchanged",
                    new { page = pageIdx + 1 });
                throw new InvalidOperationException(Loc("Str_Straighten_NotKept"));
            }
        }

        /// <summary>
        /// Puts the shown document back as it was before a straighten that could not be kept:
        /// reopens it from <paramref name="documentBytes"/> when given (else leaves the reloaded
        /// document alone), then restores every page's marks, the render dims, both undo stacks and
        /// the dirty flag, and redraws the view.
        /// </summary>
        private void RollBackStraighten(byte[]? documentBytes,
            Dictionary<int, List<PageAnnotation>> marks, Dictionary<int, (int w, int h)> dims,
            UndoEntry[] undo, UndoEntry[] redo, bool wasDirty)
        {
            if (documentBytes is not null)
            {
                try
                {
                    // As Undo reopens a document snapshot (MainWindow.AnnotationManagement.cs).
                    var tempPath = App.MakeTempFile("straightundo", _s.Id);
                    File.WriteAllBytes(tempPath, documentBytes);
                    try { _doc?.Close(); } catch { }
                    try
                    {
                        _doc = PdfReader.Open(tempPath, PdfDocumentOpenMode.Modify);
                    }
                    catch (Exception openEx) when (IsXRefException(openEx))
                    {
                        var fixedPath = App.MakeTempFile("straightundofixed", _s.Id);
                        if (!TryImportRepairToPath(tempPath, fixedPath)
                            && !TryPdfiumSaveWithZeroRotations(tempPath, fixedPath))
                            throw;
                        tempPath = fixedPath;
                        _doc = PdfReader.Open(tempPath, PdfDocumentOpenMode.Modify);
                    }
                    _currentFile = tempPath;
                    RefreshPageList();
                }
                catch (Exception ex)
                {
                    Logger.Error("Tools", "straighten.rollback.fail", ex.Message, ex);
                }
            }

            PageStateSnapshot.RestoreLists(_annotations, marks);
            PageStateSnapshot.RestoreValues(_renderDims, dims);
            PageStateSnapshot.RestoreStack(_undoStack, undo);
            PageStateSnapshot.RestoreStack(_redoStack, redo);
            ClearSelection();
            MarkDirty(wasDirty);

            // Redraw the shown page(s) with the marks back, as Undo does after a snapshot.
            if (_doc is null || PageList.Items.Count == 0) return;
            int idx = Math.Max(0, PageList.SelectedIndex);
            int gen = _sessionGeneration;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsStale(gen)) return;
                if (_viewMode == ViewMode.Continuous) SetupContinuousView(idx);
                else
                {
                    RenderPage(_viewMode == ViewMode.Grid ? 0 : idx);
                    ReapplyGridOrFit();
                }
            }));
        }

        // ------------------------------------------------------------
        // The pick's lifetime
        // ------------------------------------------------------------

        /// <summary>Shows <paramref name="pick"/> of <paramref name="s"/> over the canvas and returns its picker.</summary>
        private CornerPicker ShowStraightenOverlay(DocumentSession s, StraightenPick pick)
        {
            var picker = new CornerPicker(pick.Image, pick.Corners);
            AutomationProperties.SetName(picker, Loc("Str_Org_StraightenPicker"));
            AutomationProperties.SetHelpText(picker, Loc("Str_Org_StraightenDrag"));
            StraightenPickerHost.Content = picker;
            StraightenOverlay.Visibility = Visibility.Visible;
            _straightenOverlayOwner = s;
            return picker;
        }

        /// <summary>Hides the overlay (the pick itself, if any, is kept).</summary>
        private void HideStraightenOverlay()
        {
            try
            {
                StraightenPickerHost.Content = null;
                StraightenOverlay.Visibility = Visibility.Collapsed;
            }
            catch { }
            _straightenOverlayOwner = null;
        }

        /// <summary>
        /// Ends the pick of <paramref name="s"/> without changing the document (Cancel, Esc, leaving
        /// the row). Refused while Apply runs unless <paramref name="force"/>. With
        /// <paramref name="refresh"/>, a shown Organize panel is redrawn (Page N and Start again).
        /// True when a pick was ended.
        /// </summary>
        private bool CancelStraightenPick(DocumentSession s, bool force = false, bool refresh = true)
        {
            if (s.StraightenPick is not { } pick) return false;
            if (pick.Applying && !force) return false;
            s.StraightenPick = null;
            if (ReferenceEquals(_straightenOverlayOwner, s)) HideStraightenOverlay();
            Logger.Info("Tools", "straighten.pick.end", "Straighten corner pick closed", new { page = pick.Page + 1, applying = pick.Applying });
            if (refresh) RefreshToolbox(s);   // a no-op unless s shows Organize
            return true;
        }

        /// <summary>
        /// The Straighten row's teardown (before every redraw of the panel, and from DeactivateSession
        /// while _s is still the outgoing tab): hides the overlay at once, so no other tab or task ever
        /// shows it. If the row is drawn again straight away (a redraw), the pick goes on; if not (another
        /// row, another task, another tab, the panel cleared), it is cancelled.
        /// </summary>
        private void CancelStraightenPickUnlessRedrawn()
        {
            var s = _s;
            HideStraightenOverlay();
            if (s.StraightenPick is null) return;
            // A redraw builds the row again in the same synchronous call, so by the time this runs
            // (after that call, ahead of the next input) the overlay is back if the row is.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (ReferenceEquals(_straightenOverlayOwner, s)) return;   // drawn again
                CancelStraightenPick(s);
            }));
        }

        /// <summary>
        /// The shown document's pages are being reloaded (RefreshPageList: undo or redo, a page
        /// operation, a tool's output, Apply itself): the rendered page no longer is the page in the
        /// document, so an open pick ends. Forced, since Apply's own reload ends its pick too.
        /// </summary>
        private void EndStraightenPickOnReload()
        {
            var s = _s;
            if (s.StraightenPick is null) return;
            CancelStraightenPick(s, force: true, refresh: false);
            // Redrawn after the reload has settled, never in the middle of it.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => RefreshToolbox(s)));
        }
    }
}
