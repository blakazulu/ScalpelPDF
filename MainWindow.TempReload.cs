using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Docnet.Core;
using Docnet.Core.Models;
using Microsoft.Win32;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using Scalpel.Services;
using PdfPigDoc = UglyToad.PdfPig.PdfDocument;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Bitmap rotation helper
        // ============================================================

        /// <summary>
        /// Rotates a raw BGRA (4 bytes/pixel) bitmap clockwise by degrees.
        /// Used because Docnet's FPDF_RenderPageBitmapWithMatrix uses a pure-scaling
        /// matrix, so PDFium renders the page in its MediaBox orientation (no rotation).
        /// We strip /Rotate from the temp file so content is never clipped, then rotate
        /// the pixel buffer here to match the intended visual orientation.
        /// </summary>
        internal static (byte[] bytes, int w, int h) RotateBitmapStatic(byte[] src, int w, int h, int degrees)
            => RotateBitmap(src, w, h, degrees);

        private static (byte[] bytes, int w, int h) RotateBitmap(byte[] src, int w, int h, int degrees)
        {
            degrees = ((degrees % 360) + 360) % 360;
            if (degrees == 0) return (src, w, h);
            int newW = (degrees == 90 || degrees == 270) ? h : w;
            int newH = (degrees == 90 || degrees == 270) ? w : h;
            byte[] dst = new byte[newW * newH * 4];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int srcIdx = (y * w + x) * 4;
                    int dstX, dstY;
                    switch (degrees)
                    {
                        case 90:  dstX = h - 1 - y; dstY = x;         break; // CW
                        case 180: dstX = w - 1 - x; dstY = h - 1 - y; break;
                        default:  dstX = y;          dstY = w - 1 - x; break; // 270 CW
                    }
                    int dstIdx = (dstY * newW + dstX) * 4;
                    dst[dstIdx]     = src[srcIdx];
                    dst[dstIdx + 1] = src[srcIdx + 1];
                    dst[dstIdx + 2] = src[srcIdx + 2];
                    dst[dstIdx + 3] = src[srcIdx + 3];
                }
            }
            return (dst, newW, newH);
        }

        // ============================================================
        // Temp save/reload
        // ============================================================

        /// <summary>
        /// Reload after a page operation that changes page identity (delete, move, insert). The
        /// unsaved annotations are re-keyed to their pages' new indexes first (annotations of deleted
        /// pages go with them), then the document is saved and reopened without clearing them.
        /// <paramref name="newToOld"/> comes from <see cref="AnnotationPageRemap"/> and must be built
        /// before the operation changes the page count.
        /// <para>Returns what <see cref="SaveTempAndReload"/> returns: false when the in-memory
        /// change could not be kept (the annotations are remapped either way).</para>
        /// </summary>
        private bool SaveTempAndReloadRemapped(IReadOnlyList<int> newToOld)
        {
            var remapped = AnnotationPageRemap.Apply(_annotations, newToOld);
            _annotations.Clear();
            foreach (var kv in remapped)
            {
                _annotations[kv.Key] = kv.Value;
                // Each annotation also records its own page (used when it is selected, dragged,
                // re-edited or undone), so that has to follow the page too.
                foreach (var annot in kv.Value) annot.PageIndex = kv.Key;
            }
            RemapUndoPages(_undoStack, newToOld);
            RemapUndoPages(_redoStack, newToOld);
            // The render dims are the frame each page's annotation coordinates were drawn against;
            // they follow the page as well (page sizes do not change in a delete/move/insert).
            return SaveTempAndReload(keepAnnotations: true,
                                     keptDims: AnnotationPageRemap.RemapValues(_renderDims, newToOld));
        }

        /// <summary>
        /// Points the annotation-level undo/redo entries at their pages' new indexes (they would
        /// otherwise undo an annotation on whichever page now sits at the old index) and drops the
        /// ones whose page was deleted. Document snapshots are left alone: they restore a whole
        /// earlier document, annotations included.
        /// </summary>
        private static void RemapUndoPages(Stack<UndoEntry> stack, IReadOnlyList<int> newToOld)
        {
            if (stack.Count == 0) return;
            var oldToNew = AnnotationPageRemap.OldToNew(newToOld);
            var kept = new List<UndoEntry>();
            foreach (var entry in stack.Reverse())   // bottom of the stack first
            {
                if (entry.Kind == UndoKind.Document || entry.PageIdx < 0) { kept.Add(entry); continue; }
                if (!oldToNew.TryGetValue(entry.PageIdx, out int newIdx)) continue;
                // A redo entry carries the removed annotation itself; keep its own page in step.
                if (entry.Annotation is not null) entry.Annotation.PageIndex = newIdx;
                if (entry.Replacement is not null) entry.Replacement.PageIndex = newIdx;
                kept.Add(entry with { PageIdx = newIdx });
            }
            stack.Clear();
            foreach (var entry in kept) stack.Push(entry);
        }

        /// <summary>
        /// Deletes working copies a temp reload or a save has just replaced. Only the ACTIVE session's own
        /// files are ever considered. Undo/redo entries hold document BYTES (<c>UndoEntry.DocBytes</c>),
        /// not paths, so they never pin a file; what can still point at a file is the session's
        /// current and original paths, its permission source, its thumbnail source and (for a
        /// deferred tab) the path it will load - all passed to <see cref="TempReleasePolicy"/>.
        /// <see cref="App.ReleaseTempFile"/> only deletes registered temp paths, so the user's real
        /// document is never touched even if it was the previous working file.
        /// </summary>
        private void ReleaseSupersededTemps(params string?[] candidates)
        {
            var referenced = new List<string>();
            foreach (var r in new[] { _s.PermissionSource, _s.ThumbsForPath, _s.DeferredPath })
                if (!string.IsNullOrEmpty(r)) referenced.Add(r!);
            foreach (var c in candidates)
            {
                if (string.IsNullOrEmpty(c)) continue;
                if (TempReleasePolicy.CanDelete(c!, _currentFile, _originalFile, referenced))
                    App.ReleaseTempFile(c);
            }
        }

        /// <param name="keptDims">With <paramref name="keepAnnotations"/>: the render dims to keep,
        /// keyed by the pages' indexes AFTER the operation. Defaults to the current dims unchanged
        /// (an operation that does not move pages). They are the canvas frame the kept annotations'
        /// coordinates are measured against; dropping them made the save skip every page the user
        /// had not viewed again since the reload, silently losing its annotations.</param>
        /// <returns>True when the in-memory document, with the caller's change, is the new working
        /// copy. False when nothing was reloaded (no document) or when PdfSharpCore could not write
        /// the document and the fallback re-saved the PREVIOUS working file from disk instead: the
        /// document is then reloaded without the change. Callers that cannot tell the user
        /// otherwise (Straighten) check this; the others keep their old behaviour.</returns>
        private bool SaveTempAndReload(bool keepAnnotations = false,
                                       IReadOnlyDictionary<int, (int w, int h)>? keptDims = null)
        {
            if (_doc is null || _currentFile is null) return false;
            bool keptChange = true;
            // Overlay annotations are unsaved, still-editable user work. Callers that don't change
            // page identity (crop) pass keepAnnotations:true so annotations on other pages survive
            // the reload and stay selectable/movable; they are re-rendered after the doc reopens.
            if (!keepAnnotations) _annotations.Clear();
            // Snapshot first: the default source is _renderDims itself, cleared just below.
            var carriedDims = keepAnnotations ? (keptDims ?? _renderDims).ToList() : null;
            _renderDims.Clear();
            // Pages the reload re-renders get fresh dims; the rest keep the frame their annotations
            // were drawn against.
            if (carriedDims is not null)
                foreach (var kv in carriedDims)
                    if (kv.Key >= 0 && kv.Key < _doc.PageCount && kv.Value.w > 0 && kv.Value.h > 0)
                        _renderDims[kv.Key] = kv.Value;
            InvalidateBlankCache();
            InvalidateFormFields(_s);
            ClearSelection();
            MarkDirty();
            var doc = _doc;
            int selectedIdx = PageList.SelectedIndex;

            // Capture page rotations, then strip them from the document before saving.
            // Docnet uses FPDF_GetPageWidth/Height (MediaBox, no rotation) to size the bitmap,
            // then renders with PDFium's page CTM which *does* include /Rotate.  For 90°/270°
            // the rendered landscape content overflows the portrait-sized bitmap and gets clipped.
            // Stripping /Rotate to 0 before saving means Docnet renders clean unrotated content
            // that fits the bitmap; RotateBitmap is applied in each render path instead.
            _pageRotations.Clear();
            for (int i = 0; i < doc.PageCount; i++)
            {
                int rot = ((doc.Pages[i].Rotate % 360) + 360) % 360;
                _pageRotations[i] = rot;
                Scalpel.Services.PageRotation.Set(doc.Pages[i], 0);
            }

            // The working file this reload supersedes; released once the new one is in place.
            string? previousFile = _currentFile;
            string? intermediateFile = null;   // a "temp" file replaced by its PDFium-fixed copy
            var tempPath = App.MakeTempFile("temp", _s.Id);
            try
            {
                Scalpel.Services.PdfSaveGuard.Save(doc, tempPath);
                doc.Close();
            }
            catch (Exception saveEx) when (IsXRefException(saveEx))
            {
                // PdfSharpCore fails to re-save encrypted PDFs (e.g. owner-restricted RC4 files)
                // because it encounters cross-reference tokens while serialising dirty objects.
                // Primary fallback: use PDFium (already initialised for the page preview) to
                // load the source, strip all /Rotate values, remove encryption, and save.
                // Secondary fallback: PdfSharpCore Import mode (works on some non-encrypted xref
                // issues but fails on encrypted files; kept as a last resort).
                doc.Close();
                _doc = null;
                if (!TryPdfiumSaveWithZeroRotations(_currentFile!, tempPath) &&
                    !TryImportRepairToPath(_currentFile!, tempPath, stripRotations: true))
                    throw; // re-throw original if both fallbacks fail
                // Both fallbacks read the previous working file from disk, not the edited doc.
                keptChange = false;
            }
            // PdfSharpCore sometimes saves a file where one object's xref offset points at the
            // xref table itself (object N offset = xref table position). When PdfSharp then tries
            // to re-open that file in Modify mode it seeks to the xref table, reads the keyword
            // "xref" as a token in an object context, and throws "Unexpected token 'xref'".
            // Fix: catch the reopen failure, pipe the saved file through PDFium (which has
            // robust error recovery and will rewrite a correct xref), then retry the open.
            try
            {
                _doc = PdfReader.Open(tempPath, PdfDocumentOpenMode.Modify);
            }
            catch (Exception openEx) when (IsXRefException(openEx))
            {
                var fixedPath = App.MakeTempFile("fixed", _s.Id);
                if (!TryPdfiumSaveWithZeroRotations(tempPath, fixedPath))
                    throw; // PDFium also failed — re-throw original reopen error
                intermediateFile = tempPath;
                tempPath = fixedPath;
                _doc = PdfReader.Open(tempPath, PdfDocumentOpenMode.Modify);
            }
            _currentFile = tempPath;
            // After a Save the thumbnails can still be reading an older working copy than
            // previousFile (Save swaps the working file but keeps the thumbnails). RefreshPageList
            // below moves them to the new file, so that copy can go too.
            string? previousThumbsFile = _s.ThumbsForPath;

            // Restore rotations in the reopened in-memory doc so saves, form fields,
            // and all other operations see the correct rotation values.
            foreach (var kv in _pageRotations)
                Scalpel.Services.PageRotation.Set(_doc.Pages[kv.Key], kv.Value);

            RefreshPageList();
            if (selectedIdx >= 0 && selectedIdx < PageList.Items.Count)
                PageList.SelectedIndex = selectedIdx;
            else if (PageList.Items.Count > 0)
                PageList.SelectedIndex = 0;

            // The reload worked: the previous working copy (and the unfixed intermediate) are dead
            // weight now. RefreshPageList above already cancelled the old thumbnail loader.
            ReleaseSupersededTemps(previousFile, intermediateFile, previousThumbsFile);

            // In Continuous view the strip caches one rendered slot per page. After a
            // page-modifying reload (e.g. crop) it must be rebuilt so the main view reflects the
            // new pages; the slot-sizing in RenderContinuousPages makes cropped pages fit cleanly.
            if (_viewMode == ViewMode.Continuous)
            {
                int contIdx = PageList.SelectedIndex;
                int contGen = _sessionGeneration;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    (Action)(() => { if (!IsStale(contGen)) SetupContinuousView(contIdx); }));
                return keptChange;
            }

            // Refit synchronously so the first rendered frame uses the correct zoom.
            PagePreviewPanel.ScrollToHorizontalOffset(0);
            ReapplyGridOrFit();

            // Deferred refit after layout settles for accurate ActualWidth.
            int gen = _sessionGeneration;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)(() =>
            {
                if (IsStale(gen)) return;   // another document is shown now
                PagePreviewPanel.ScrollToHorizontalOffset(0);
                ReapplyGridOrFit();
            }));
            return keptChange;
        }

    }
}
