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
        // Zoom
        // ============================================================

        // ── Touch pinch zoom ────────────────────────────────────────────────
        //
        // Touchscreens and precision touchpads raise manipulation events rather than wheel
        // events, so pinching used to do nothing at all. The maths (clamp the zoom first, then
        // offset by the scale actually applied, so hitting a zoom limit never makes the page
        // jump) lives in Services/PinchZoomMath.cs.

        private void PagePreview_ManipulationStarting(object sender, ManipulationStartingEventArgs e)
        {
            // Report deltas against the viewport, which is the frame the scroll offsets use.
            e.ManipulationContainer = PagePreviewPanel;
            e.Mode = ManipulationModes.Scale | ManipulationModes.Translate;
            e.Handled = true;
        }

        private void PagePreview_ManipulationDelta(object sender, ManipulationDeltaEventArgs e)
        {
            try
            {
                double scale = e.DeltaManipulation.Scale.X;
                if (scale <= 0 || Math.Abs(scale - 1.0) < 0.0001)
                {
                    // A pure drag: pan the page instead of fighting the ScrollViewer for it.
                    var t = e.DeltaManipulation.Translation;
                    if (Math.Abs(t.X) > 0.01 || Math.Abs(t.Y) > 0.01)
                    {
                        PagePreviewPanel.ScrollToHorizontalOffset(
                            Math.Max(0, PagePreviewPanel.HorizontalOffset - t.X));
                        PagePreviewPanel.ScrollToVerticalOffset(
                            Math.Max(0, PagePreviewPanel.VerticalOffset - t.Y));
                        e.Handled = true;
                    }
                    return;
                }

                e.Handled = true;
                if (_viewMode == ViewMode.Grid) { GridZoomStep(scale < 1); return; }

                Point origin = e.ManipulationOrigin;
                var result = Scalpel.Services.PinchZoomMath.Apply(
                    _zoomLevel, scale, ZoomMin, ZoomMax,
                    PagePreviewPanel.HorizontalOffset, PagePreviewPanel.VerticalOffset,
                    origin.X, origin.Y);

                SetZoom(result.Zoom);
                int restore = _zoomRestoreGate.Begin();
                int gen = _sessionGeneration;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)(() =>
                {
                    if (IsStale(gen)) return;   // another document is shown now
                    // A newer pinch step supersedes this one; applying a stale offset would
                    // snap the page back mid-gesture.
                    if (!_zoomRestoreGate.IsCurrent(restore)) return;
                    PagePreviewPanel.ScrollToHorizontalOffset(result.HorizontalOffset);
                    PagePreviewPanel.ScrollToVerticalOffset(result.VerticalOffset);
                }));
            }
            catch { }   // a gesture must never take the window down
        }

        private void PagePreview_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                if (_viewMode == ViewMode.Grid) { GridZoomStep(e.Delta < 0); return; }

                // Capture cursor position and scroll offsets BEFORE zoom changes so we can
                // compute the new offsets that keep the point under the cursor stationary.
                Point cursorInViewport = e.GetPosition(PagePreviewPanel);
                double oldZoom = _zoomLevel;
                double oldHOff = PagePreviewPanel.HorizontalOffset;
                double oldVOff = PagePreviewPanel.VerticalOffset;

                // One geared notch (120) is a constant 10% ratio, so zooming in then out returns
                // to the original level. Precision touchpads send small deltas: those accumulate
                // so the view glides proportionally instead of jumping a whole notch each event.
                _zoomWheelRemainder += e.Delta / 120.0;
                double notches = _zoomWheelRemainder;
                if (Math.Abs(notches) < 0.01) return;
                _zoomWheelRemainder = 0;
                SetZoom(_zoomLevel * Math.Pow(1.10, notches));

                // After layout settles, reposition the scroll so the cursor point stays fixed.
                // Formula: newOffset = (oldOffset + cursorPos) * (newZoom / oldZoom) - cursorPos
                double ratio   = _zoomLevel / oldZoom;
                double newHOff = (oldHOff + cursorInViewport.X) * ratio - cursorInViewport.X;
                double newVOff = (oldVOff + cursorInViewport.Y) * ratio - cursorInViewport.Y;
                int restoreGen = _zoomRestoreGate.Begin();
                int gen = _sessionGeneration;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)(() =>
                {
                    if (IsStale(gen)) return;   // another document is shown now
                    // Spinning the wheel fast queues several of these; only the last is right.
                    if (!_zoomRestoreGate.IsCurrent(restoreGen)) return;
                    PagePreviewPanel.ScrollToHorizontalOffset(Math.Max(0, newHOff));
                    PagePreviewPanel.ScrollToVerticalOffset(Math.Max(0, newVOff));
                }));
                return;
            }

            if (Keyboard.Modifiers == ModifierKeys.Shift)
            {
                // Shift+wheel scrolls a wide (zoomed) page sideways, the same gesture every
                // browser and viewer uses.
                e.Handled = true;
                double step = -e.Delta / 120.0 * WheelScrollAmount();
                PagePreviewPanel.ScrollToHorizontalOffset(
                    Math.Max(0, PagePreviewPanel.HorizontalOffset + step));
                return;
            }

            // Rotate view turned sideways: Scroll and Grid now run across the screen, so the wheel
            // moves along them (wheel down goes on to the next pages: leftwards at 90 degrees, where
            // the first page is on the right, rightwards at 270).
            if (ViewSideways && _viewMode is ViewMode.Continuous or ViewMode.Grid)
            {
                e.Handled = true;
                double step = e.Delta / 120.0 * WheelScrollAmount();
                double h = PagePreviewPanel.HorizontalOffset + (_viewRotation == 90 ? step : -step);
                PagePreviewPanel.ScrollToHorizontalOffset(Math.Max(0, h));
                return;
            }

            // Regular scroll. Continuous view is one long scroll and never flips. In the other
            // views the wheel scrolls within a page taller than the viewport, and once it is at
            // the bottom (or top), one more deliberate notch moves to the next (or previous)
            // page. The gate ignores momentum from the scroll that just reached the edge, so a
            // fast spin stops at the edge instead of running on through several pages.
            if (Scalpel.Services.WheelEdgeNavigation.IsAtEdge(_viewMode == ViewMode.Continuous,
                    PagePreviewPanel.VerticalOffset, PagePreviewPanel.ScrollableHeight, e.Delta))
            {
                e.Handled = true;
                if (_wheelFlipGate.TryConfirm(e.Delta, DateTime.UtcNow))
                    NavigatePageByWheel(e.Delta);
            }
            else
            {
                // Real content scrolling: start the quiet period the gate honours.
                _wheelFlipGate.NoteContentScroll(DateTime.UtcNow);
            }
            // Otherwise let the ScrollViewer scroll naturally.
        }

        private void NavigatePageByWheel(int delta)
        {
            if (_doc is null) return;
            int cur = PageList.SelectedIndex;
            if (delta > 0 && cur > 0)
            {
                PageList.SelectedIndex = cur - 1;
                // Scrolling up into the previous page lands on its bottom, where the reader
                // left off, not its top. Selecting a page scrolls to the top, so wait for the
                // new page's layout first.
                int gen = _sessionGeneration;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    (Action)(() => { if (!IsStale(gen)) PagePreviewPanel.ScrollToBottom(); }));
            }
            else if (delta < 0 && cur < _doc.PageCount - 1)
                PageList.SelectedIndex = cur + 1;
        }

        private void ApplyZoom()
        {
            if (_pageContentGrid.LayoutTransform is ScaleTransform st)
            {
                st.ScaleX = _zoomLevel;
                st.ScaleY = _zoomLevel;
            }
            SyncZoomBox();   // keep the toolbar box in step (FitToWidth/FitToPage don't call SetZoom)
            if (_viewMode == ViewMode.Grid) RefreshGridSelectionHighlight();   // outline width follows the zoom
            // Recalculate how many pages fit after zoom changes.
            // Use RefreshPageView so link overlays are re-added after RenderAdditionalPages
            // calls ClearSecondaryPages (which wipes them).
            int applyIdx = PageList.SelectedIndex;
            if (applyIdx >= 0)
            {
                int gen = _sessionGeneration;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    () => { if (!IsStale(gen)) RefreshPageView(applyIdx); });
            }

            // If the user has zoomed in far enough that the current bitmap would be
            // upscaled by more than 20%, queue a deferred re-render at higher resolution.
            // The timer debounces rapid Ctrl+scroll so we re-render only once per gesture.
            if (applyIdx >= 0 && _zoomLevel > _lastRenderZoom * 1.20 && _doc is not null)
            {
                if (_rerenderTimer is null)
                {
                    _rerenderTimer = new System.Windows.Threading.DispatcherTimer
                        { Interval = TimeSpan.FromMilliseconds(400) };
                    _rerenderTimer.Tick += (_, _) =>
                    {
                        _rerenderTimer!.Stop();
                        if (_doc is not null && PageList.SelectedIndex >= 0)
                            RenderPage(PageList.SelectedIndex);
                    };
                }
                _rerenderTimer.Stop();
                _rerenderTimer.Start();
            }
        }

        private void ResetZoom() => SetZoom(1.0);

        // Grid zoom snaps to "fit N pages across the viewport", so zooming steps through clean
        // columns (1, 2, 3, ... per row) instead of arbitrary percentages. N rises as you zoom out
        // and keeps going for larger documents until the page size hits the zoom floor.
        private double GridZoomForN(int n)
        {
            if (n < 1) n = 1;
            double rdW = _annotationCanvas.Width > 0 ? _annotationCanvas.Width : 1583;
            double vw  = ViewportAcross();   // SAME width + slot the layout uses (screen height when the view is sideways)
            if (vw <= 0 || rdW <= 0) return _zoomLevel;
            // RenderAdditionalPages lays out pages in slots of (rdW + 12) within (ActualWidth - 24);
            // invert that so "fit n" produces exactly n columns with no gap.
            return (vw - 24.0) / (n * (rdW + 12.0));
        }

        private void GridZoomStep(bool zoomOut)
        {
            double rdW = _annotationCanvas.Width > 0 ? _annotationCanvas.Width : 1583;
            double vw  = ViewportAcross();
            if (vw <= 0 || rdW <= 0) { SetZoom(zoomOut ? _zoomLevel - ZoomStep : _zoomLevel + ZoomStep); return; }
            // Current columns, computed the SAME way RenderAdditionalPages computes pagesPerRow.
            int curN = Math.Max(1, (int)Math.Floor((vw - 24.0) / (_zoomLevel * (rdW + 12.0))));
            int newN = Math.Max(1, zoomOut ? curN + 1 : curN - 1);
            // If the column count is already at the limit the clamped zoom is unchanged, so
            // skip the re-render entirely - otherwise every Ctrl+Scroll reloads all tiles
            // without changing anything.
            double target = Math.Max(ZoomMin, Math.Min(ZoomMax, GridZoomForN(newN)));
            if (Math.Abs(target - _zoomLevel) < 1e-4) return;
            SetZoom(target);   // already clamped to [ZoomMin, ZoomMax]
        }

        /// <summary>
        /// Central zoom-change entry point for buttons, keyboard shortcuts, and the dropdown.
        /// Clamps to [ZoomMin, ZoomMax], applies the scale, syncs the combo box, and updates
        /// the status bar. Does NOT apply a fit mode — call FitToWidth / FitToPage for that.
        /// </summary>
        // The internal _zoomLevel scales each page's layout box. In Continuous mode that box is
        // the page's natural DIP width, so _zoomLevel already reads as true zoom (1.0 = 100%).
        // In Single/Two-Page/Grid the box is the render-dimension bitmap (~2x natural width), so
        // the raw _zoomLevel reads about half the real size. DisplayZoomFactor converts to true
        // zoom for everything shown to (or typed by) the user; the internal value is unchanged.
        private double DisplayZoomFactor()
        {
            if (_viewMode == ViewMode.Continuous || _doc is null) return 1.0;
            int idx = _viewMode == ViewMode.Grid ? 0 : Math.Max(0, PageList.SelectedIndex);
            if (idx < 0 || idx >= _doc.PageCount) return 1.0;
            if (!_renderDims.TryGetValue(idx, out var d) || d.w <= 0) return 1.0;
            double wpt = _doc.Pages[idx].Width.Point, hpt = _doc.Pages[idx].Height.Point;
            int r = RotationOf(idx);
            if (r is 90 or 270) wpt = hpt;
            double naturalW = wpt * 96.0 / 72.0;
            if (naturalW <= 0) return 1.0;
            return d.w / naturalW;
        }
        private double DisplayZoomPct() => _zoomLevel * DisplayZoomFactor() * 100.0;

        private void SetZoom(double level)
        {
            _fitMode   = FitMode.None;
            _zoomLevel = Math.Max(ZoomMin, Math.Min(ZoomMax, level));
            ApplyZoom();
            SyncZoomBox();
            if (_doc != null && PageList.SelectedIndex >= 0)
                SetStatus($"Page {PageList.SelectedIndex + 1} of {_doc.PageCount} - {DisplayZoomPct():F0}%");
        }

        /// <summary>
        /// Sets a true 100% (Ctrl+0). The internal zoom scales the layout box, which
        /// outside Continuous view is the render bitmap rather than the page's natural width, so
        /// asking for 1.0 directly lands near 200%. Converting through DisplayZoomFactor makes
        /// 100% mean 100% in Single, Two-Page and Grid as well.
        /// </summary>
        private void ZoomToActualSize()
        {
            if (_viewMode == ViewMode.Grid) { SetZoom(GridZoomForN(1)); return; }
            double f = DisplayZoomFactor();
            SetZoom(f > 0 ? 1.0 / f : 1.0);
        }

        private void ZoomIn_Click(object sender, RoutedEventArgs e)  { if (_viewMode == ViewMode.Grid) GridZoomStep(false); else SetZoom(_zoomLevel + ZoomStep); }
        private void ZoomOut_Click(object sender, RoutedEventArgs e) { if (_viewMode == ViewMode.Grid) GridZoomStep(true);  else SetZoom(_zoomLevel - ZoomStep); }

        private void SyncZoomBox()
        {
            if (_zoomBox is null) return;
            _zoomBox.SelectionChanged -= ZoomBox_SelectionChanged;

            // When a fit mode is active, show the "Fit Width"/"Fit Page" entry rather than a raw
            // percentage so the box matches the status bar.
            string? fitTag = _fitMode == FitMode.Width ? "fitwidth"
                           : _fitMode == FitMode.Page  ? "fitpage"
                           : null;
            if (fitTag != null)
            {
                foreach (ComboBoxItem item in _zoomBox.Items)
                {
                    if (item.Tag?.ToString() == fitTag)
                    {
                        _zoomBox.SelectedItem = item;
                        _zoomBox.SelectionChanged += ZoomBox_SelectionChanged;
                        return;
                    }
                }
            }

            string target = $"{DisplayZoomPct():F0}%";
            foreach (ComboBoxItem item in _zoomBox.Items)
            {
                if (item.Content?.ToString() == target)
                {
                    _zoomBox.SelectedItem = item;
                    _zoomBox.SelectionChanged += ZoomBox_SelectionChanged;
                    return;
                }
            }
            // No preset match - clear dropdown selection and show free-form percentage
            _zoomBox.SelectedItem = null;
            _zoomBox.Text = target;
            _zoomBox.SelectionChanged += ZoomBox_SelectionChanged;
        }

        private void ZoomBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_zoomBox?.SelectedItem is not ComboBoxItem item) return;
            string? tag = item.Tag?.ToString();
            if (tag is null) return;

            if (tag == "fitwidth") { FitToWidth(); return; }
            if (tag == "fitpage")  { FitToPage();  return; }

            if (double.TryParse(tag, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double z))
            {
                _fitMode = FitMode.None;
                // Preset tags are true zoom (1.0 = 100%); convert to the internal render-dim scale.
                double zf = DisplayZoomFactor(); if (zf <= 0) zf = 1.0;
                _zoomLevel = Math.Max(ZoomMin, Math.Min(ZoomMax, z / zf));
                ApplyZoom();
                if (PageList.SelectedIndex >= 0 && _doc != null)
                    SetStatus($"Page {PageList.SelectedIndex + 1} of {_doc.PageCount} - {DisplayZoomPct():F0}%");
            }
        }

        private void FitToWidth()
        {
            double viewW = PagePreviewPanel.ActualWidth - 40;
            if (viewW <= 0) return;

            // Continuous mode: pages are laid out at _continuousPageW (natural DIPs width)
            // and scaled by the ScaleTransform on PageContentGrid. PageImage is hidden, so
            // we cannot use its Source as a guard; use _continuousPageW directly instead.
            if (_viewMode == ViewMode.Continuous)
            {
                if (_continuousPageW <= 0) return;
                // Turned sideways (Rotate view), a page's on-screen width is its height.
                double acrossW = ViewSideways ? ContinuousPageDipHeight(PageList.SelectedIndex) : _continuousPageW;
                if (acrossW <= 0) return;
                _fitMode   = FitMode.Width;
                _zoomLevel = Math.Max(ZoomMin, Math.Min(ZoomMax, viewW / acrossW));
                ApplyZoom();
                int ci = PageList.SelectedIndex;
                if (ci >= 0 && _doc != null)
                    SetStatus(string.Format(Loc("Str_FitWidth"), ci + 1, _doc.PageCount, $"{DisplayZoomPct():F0}"));
                return;
            }

            if (PageImage.Source is null) return;
            // Use _renderDims rather than PageImage.ActualWidth - the latter can be stale
            // (reporting the previous page's layout size) if WPF layout hasn't fully settled.
            // _renderDims is set synchronously inside RenderPage so it always matches the
            // current page. dipW is zoom-stable: scaledMax scales with zoom while RenderPage
            // divides by zoomFactor, so the two cancel out. Use dipW directly.
            int idx = PageList.SelectedIndex;
            double dipW = (idx >= 0 && _renderDims.TryGetValue(idx, out var dimsW))
                ? (ViewSideways ? dimsW.h : dimsW.w)   // turned sideways, the page's height lies across
                : (PageImage.ActualWidth > 0 ? PageImage.ActualWidth : 1);
            if (dipW <= 0) return;
            // Two Page mode shows two pages side by side — each page gets roughly half
            // the viewport width (minus a small gap between pages). Turned sideways they are
            // one above the other, so each gets the whole width.
            double slotW = _viewMode == ViewMode.TwoPage && !ViewSideways ? (viewW - 12) / 2 : viewW;
            _fitMode = FitMode.Width;
            _zoomLevel = Math.Max(ZoomMin, Math.Min(ZoomMax, slotW / dipW));
            ApplyZoom();
            if (idx >= 0 && _doc != null)
                SetStatus(string.Format(Loc("Str_FitWidth"), idx + 1, _doc.PageCount, $"{DisplayZoomPct():F0}"));
        }

        /// <summary>Scroll view: page <paramref name="index"/>'s height in the layout's DIPs (its slot height before zoom).</summary>
        private double ContinuousPageDipHeight(int index)
        {
            if (_doc is null || _doc.PageCount == 0) return 0;
            index = Math.Max(0, Math.Min(index, _doc.PageCount - 1));
            if (index < _continuousPanel.Children.Count && _continuousPanel.Children[index] is FrameworkElement slot
                && slot.Height > 0 && !double.IsNaN(slot.Height))
                return slot.Height;
            var pdfPage = _doc.Pages[index];
            double pw = pdfPage.Width.Point, ph = pdfPage.Height.Point;
            if (_pageRotations.TryGetValue(index, out int r) && r is 90 or 270) (pw, ph) = (ph, pw);
            return _continuousPageW * Math.Max(0.1, ph / Math.Max(1, pw));
        }

        private void FitToPage()
        {
            double viewW = PagePreviewPanel.ActualWidth  - 40;
            double viewH = PagePreviewPanel.ActualHeight - 40;
            if (viewW <= 0 || viewH <= 0) return;

            // Continuous mode: derive the current page's natural height from its PDF aspect
            // ratio and _continuousPageW, then fit both axes.
            if (_viewMode == ViewMode.Continuous)
            {
                if (_continuousPageW <= 0 || _doc is null) return;
                int ci = PageList.SelectedIndex;
                if (ci < 0) return;
                var pdfPage = _doc.Pages[ci];
                double ratio = Math.Max(0.1, pdfPage.Height.Point / Math.Max(1.0, pdfPage.Width.Point));
                double dipH  = _continuousPageW * ratio;
                // Turned sideways (Rotate view), the page's width and height swap on screen.
                double onScreenW = ViewSideways ? dipH : _continuousPageW;
                double onScreenH = ViewSideways ? _continuousPageW : dipH;
                _fitMode   = FitMode.Page;
                _zoomLevel = Math.Max(ZoomMin, Math.Min(ZoomMax,
                    Math.Min(viewW / onScreenW, viewH / onScreenH)));
                ApplyZoom();
                SetStatus(string.Format(Loc("Str_FitPage"), ci + 1, _doc.PageCount, $"{DisplayZoomPct():F0}"));
                return;
            }

            if (PageImage.Source is null) return;
            int idx = PageList.SelectedIndex;
            // dipW/dipH are zoom-stable (see FitToWidth comment). Use them directly.
            double dipW = (idx >= 0 && _renderDims.TryGetValue(idx, out var dimsP))
                ? dimsP.w
                : (PageImage.ActualWidth > 0 ? PageImage.ActualWidth : 1);
            double dipH2 = (idx >= 0 && _renderDims.TryGetValue(idx, out var dimsP2))
                ? dimsP2.h
                : (PageImage.ActualHeight > 0 ? PageImage.ActualHeight : 1);
            if (dipW <= 0 || dipH2 <= 0) return;
            if (ViewSideways) (dipW, dipH2) = (dipH2, dipW);   // Rotate view: the page lies on its side
            double slotW2 = _viewMode == ViewMode.TwoPage && !ViewSideways ? (viewW - 12) / 2 : viewW;
            double slotH2 = _viewMode == ViewMode.TwoPage && ViewSideways ? (viewH - 12) / 2 : viewH;
            _fitMode = FitMode.Page;
            _zoomLevel = Math.Max(ZoomMin, Math.Min(ZoomMax,
                Math.Min(slotW2 / dipW, slotH2 / dipH2)));
            ApplyZoom();
            SetStatus(string.Format(Loc("Str_FitPage"), idx + 1, _doc!.PageCount, $"{DisplayZoomPct():F0}"));
        }

        // Re-fit the main view after a reload. Grid keeps its column-fit (FitToWidth alone would
        // yank it out into a single-page Fit Width view); other modes honor the fit mode.
        private void ReapplyGridOrFit()
        {
            if (_viewMode == ViewMode.Grid)
            {
                double rdW = _annotationCanvas.Width > 0 ? _annotationCanvas.Width : 1583;
                double vw  = ViewportAcross();
                if (vw > 0 && rdW > 0)
                {
                    int curN = Math.Max(1, (int)Math.Round((vw - 24.0) / (Math.Max(0.01, _zoomLevel) * (rdW + 12.0))));
                    SetZoom(GridZoomForN(curN));
                }
                else ApplyZoom();
                return;
            }
            if (_fitMode == FitMode.Page) FitToPage();
            else FitToWidth();
        }

        private void PagePreviewPanel_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (_cropPreviewRect is not null || _cropConfirmBar is not null) return;
            // Grid keeps its zoom on resize. Re-zooming here rebuilds the tiles, which can toggle a
            // scrollbar, change the viewport size again, and feed back into this handler - an
            // infinite layout loop that freezes the app. The grid already fits on open and on
            // mode switch, so do nothing here for grid.
            if (_viewMode == ViewMode.Grid) return;
            if (_fitMode == FitMode.Width) FitToWidth();
            else if (_fitMode == FitMode.Page) FitToPage();
        }

        private void PagePreviewPanel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            bool spaceDown = Keyboard.IsKeyDown(Key.Space);
            if (e.ChangedButton == MouseButton.Middle ||
                (e.ChangedButton == MouseButton.Left && spaceDown))
            {
                _isPanning  = true;
                _panStart   = e.GetPosition(PagePreviewPanel);
                _panScrollH = PagePreviewPanel.HorizontalOffset;
                _panScrollV = PagePreviewPanel.VerticalOffset;
                PagePreviewPanel.CaptureMouse();
                PagePreviewPanel.Cursor = Cursors.SizeAll;
                e.Handled = true;
            }
            // Crop: allow starting the selection OUTSIDE the page. On-page clicks are handled by
            // the page overlay; here we catch clicks in the margins, route them to the nearest page
            // overlay, and clamp the start point to the page edge so the rect stays on the page.
            else if (e.ChangedButton == MouseButton.Left && !spaceDown
                     && _currentTool == EditTool.Crop && _doc is not null)
            {
                // Resolve the page surface for an off-page crop start in any view mode. On-page
                // clicks are left to the page canvas/overlay; we only handle margin clicks here.
                Canvas? target = null;
                if (_viewMode == ViewMode.Continuous)
                {
                    if (!(e.OriginalSource is DependencyObject osc && IsWithinPageOverlay(osc)))
                    {
                        int pg = NearestContinuousPage(e.GetPosition(_continuousPanel).Y);
                        if (pg >= 0) _continuousCanvases.TryGetValue(pg, out target);
                    }
                }
                else
                {
                    // Single / Two-Page / Grid. An on-page click is handled by that page's own
                    // surface: the primary page uses _annotationCanvas, secondary/grid tiles use
                    // their per-page overlay. Only a genuine margin click (on neither) is routed
                    // here, and we fall back to the primary page for it.
                    bool onPrimary = e.OriginalSource is DependencyObject oss && IsDescendantOf(oss, _annotationCanvas);
                    bool onTile    = e.OriginalSource is DependencyObject ost && IsWithinPageOverlay(ost);
                    if (!onPrimary && !onTile)
                        target = _annotationCanvas;
                }
                if (target is not null && target.Width > 0 && target.Height > 0)
                {
                    _activeCanvas = target;
                    var p = e.GetPosition(target);
                    p.X = Math.Max(0, Math.Min(target.Width, p.X));
                    p.Y = Math.Max(0, Math.Min(target.Height, p.Y));
                    StartCropDraw(p);
                    e.Handled = true;
                }
            }
        }

        // Begin a crop selection on the active overlay at pos (render-dim coords).
        private void StartCropDraw(Point pos)
        {
            _cropPageIndex = _activeCanvas.Tag is int cpi ? cpi : (_viewMode == ViewMode.Grid ? 0 : PageList.SelectedIndex);
            ClearSelection();
            HideCropConfirmBar();
            _isDrawing = true;
            _drawStart = pos;
            _cropPreviewRect = new Rectangle
            {
                Stroke          = Brushes.White,
                StrokeThickness = 1.5,
                StrokeDashArray = [5, 3],
                Fill            = AccentBrush(55),
                Width = 0, Height = 0,
                IsHitTestVisible = false,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                    { Color = Colors.Black, ShadowDepth = 0, BlurRadius = 3, Opacity = 0.7 },
            };
            Canvas.SetLeft(_cropPreviewRect, pos.X);
            Canvas.SetTop(_cropPreviewRect, pos.Y);
            Panel.SetZIndex(_cropPreviewRect, 1);
            _activeCanvas.Children.Add(_cropPreviewRect);
            _activePreview = _cropPreviewRect;
            _activeCanvas.CaptureMouse();
        }

        private bool IsWithinPageOverlay(DependencyObject node)
        {
            var cur = node;
            while (cur != null)
            {
                if (cur is Canvas c && _continuousCanvases.ContainsValue(c)) return true;
                cur = VisualTreeHelper.GetParent(cur);
            }
            return false;
        }

        private int NearestContinuousPage(double yInPanel)
        {
            int best = -1; double bestDist = double.MaxValue;
            for (int i = 0; i < _continuousTops.Count && i < _continuousPanel.Children.Count; i++)
            {
                double top = _continuousTops[i];
                double h = ((FrameworkElement)_continuousPanel.Children[i]).Height;
                if (double.IsNaN(h)) h = 0;
                double bottom = top + h;
                double dist = yInPanel < top ? top - yInPanel : (yInPanel > bottom ? yInPanel - bottom : 0);
                if (dist < bestDist) { bestDist = dist; best = i; }
            }
            return best;
        }

        private void PagePreviewPanel_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isPanning) return;
            var pos = e.GetPosition(PagePreviewPanel);
            PagePreviewPanel.ScrollToHorizontalOffset(_panScrollH - (pos.X - _panStart.X));
            PagePreviewPanel.ScrollToVerticalOffset  (_panScrollV - (pos.Y - _panStart.Y));
            e.Handled = true;
        }

        private void PagePreviewPanel_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isPanning) return;
            if (e.ChangedButton != MouseButton.Middle && e.ChangedButton != MouseButton.Left) return;
            _isPanning = false;
            PagePreviewPanel.ReleaseMouseCapture();
            PagePreviewPanel.Cursor = _spaceHeld ? Cursors.Hand : Cursors.Arrow;
            e.Handled = true;
        }

    }
}
