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
        // View Mode
        // ============================================================

        /// <param name="userChoice">False for the Grid that Organize pages puts on while it is shown
        /// (and the layout it puts back): that switch is neither remembered as the user's layout
        /// nor counted as one. A real change (true) also cancels Organize's pending restore.</param>
        private void SetViewMode(ViewMode mode, bool userChoice = true)
        {
            if (_viewMode == mode) return;
            _viewMode = mode;
            if (userChoice)
            {
                _viewModeBeforeOrganize = null;   // the user picked this layout: leaving Organize keeps it
                _s.OrganizeCropView = false;      // and putting the crop tool down does not go back to Grid
                App.SetSetting("ViewMode", mode.ToString());
            }
            RefreshGridSelectionHighlight();   // the outlines show in Grid only

            bool isContinuous = mode == ViewMode.Continuous;
            _pageContentPanel.Visibility = isContinuous ? Visibility.Collapsed : Visibility.Visible;
            _continuousPanel.Visibility  = isContinuous ? Visibility.Visible   : Visibility.Collapsed;

            if (!isContinuous)
            {
                _continuousRenderCts?.Cancel();
                _continuousPanel.Children.Clear();
                _continuousTops.Clear();
                _continuousCanvases.Clear();
            }

            UpdateViewModeButtons();
            if (_doc is null) return;
            int idx = PageList.SelectedIndex;
            int gen = _sessionGeneration;
            if (mode == ViewMode.Continuous)
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                    () => { if (!IsStale(gen)) SetupContinuousView(idx); });
            }
            else
            {
                _secondaryRenderCts?.Cancel();
                ClearSecondaryPages();
                _pageContentPanel.Width = double.NaN;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
                {
                    if (IsStale(gen)) return;   // another document is shown now
                    RenderPage(mode == ViewMode.Grid ? 0 : idx);
                    // Grid: apply a clean column-fit zoom (continuous's zoom is far too large for a
                    // grid, and a non-column zoom leaves a gap). SetZoom -> ApplyZoom defers the
                    // single tile render, so return here instead of calling RefreshPageView again
                    // (a second render would duplicate tiles).
                    if (mode == ViewMode.Grid)
                    {
                        SetZoom(GridZoomForN(Math.Min(_doc!.PageCount, 3)));
                        return;
                    }
                    // Switching into Single or Two-Page fits the whole page so it isn't left at an
                    // awkward carried-over zoom from another mode.
                    if      (mode == ViewMode.Single || mode == ViewMode.TwoPage) FitToPage();
                    else if (_fitMode == FitMode.Width) FitToWidth();
                    else if (_fitMode == FitMode.Page)  FitToPage();
                    else                                ApplyZoom();
                    RefreshPageView(idx);
                });
            }
        }

        // ------------------------------------------------------------
        // Rotate view (Read's "Rotate view" tool, MainWindow.ReadPanel.cs)
        //
        // A display-only turn of everything the pages host shows: a RotateTransform as the
        // LayoutTransform of the Border around PageContentGrid (the zoom's ScaleTransform stays on
        // PageContentGrid itself). Per document (DocumentSession.ViewRotation), 0 again whenever the
        // pages are reloaded, never persisted and never written to the PDF. The canvas tools keep
        // working unchanged because every one of them reads the mouse with e.GetPosition(canvas),
        // which WPF maps through all the transforms above the canvas. What does depend on the screen
        // axes is adjusted here: fitting (a sideways page's width is its height), the page rows of
        // Two pages / Grid (they run down the screen when sideways), and Scroll's page tracking and
        // jumps (measured on screen rather than from the unrotated slot offsets).
        // ------------------------------------------------------------

        /// <summary>The element whose LayoutTransform turns the view: the Border inside PagePreviewPanel.</summary>
        private FrameworkElement? PagesRotationHost => _pageContentGrid.Parent as FrameworkElement;

        /// <summary>True when the view is turned a quarter (pages lie on their side on screen).</summary>
        private bool ViewSideways => _viewRotation is 90 or 270;

        /// <summary>The viewport's extent along the direction the pages host lays a row out (its own
        /// width, which is the screen's height when the view is sideways).</summary>
        private double ViewportAcross() => ViewSideways ? PagePreviewPanel.ActualHeight : PagePreviewPanel.ActualWidth;

        /// <summary>Puts the shown document's view rotation on the pages host.</summary>
        private void ApplyViewRotationTransform()
        {
            try
            {
                if (PagesRotationHost is not { } host) return;
                int deg = _doc is null ? 0 : _viewRotation;
                if (deg == 0) host.ClearValue(FrameworkElement.LayoutTransformProperty);
                else host.LayoutTransform = new RotateTransform(deg);
            }
            catch { }
        }

        /// <summary>
        /// Turns the shown document's view to <paramref name="degrees"/> (any multiple of 90; kept in
        /// 0..270), re-fits it and keeps the current page in view. Display only.
        /// </summary>
        private void SetViewRotation(int degrees)
        {
            int norm = ((int)Math.Round(degrees / 90.0) * 90 % 360 + 360) % 360;
            _viewRotation = norm;
            ApplyViewRotationTransform();
            if (_doc is null) return;
            int idx = Math.Max(0, PageList.SelectedIndex);
            int gen = _sessionGeneration;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsStale(gen) || _doc is null) return;
                // The fit and the page rows depend on which way the pages lie now.
                if (_viewMode == ViewMode.Grid) ReapplyGridOrFit();
                else if (_fitMode == FitMode.Width) FitToWidth();
                else if (_fitMode == FitMode.Page) FitToPage();
                else ApplyZoom();
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
                {
                    if (IsStale(gen) || _doc is null) return;
                    if (_viewMode == ViewMode.Continuous) ScrollContinuousToPage(idx);
                    else if (_pageContentPanel.Children.Count > 0 && _pageContentPanel.Children[0] is FrameworkElement primary)
                        ScrollPageElementToStart(primary);
                }));
            }));
            Logger.Info("View", "view.rotate", "View rotated (display only)", new { degrees = norm });
        }

        /// <summary>
        /// Scrolls the preview so <paramref name="element"/> (a page slot) starts at the top of the
        /// viewport and is centred across it (or starts at its left edge when wider), measured on
        /// screen, so it is right whichever way the view is turned.
        /// </summary>
        private void ScrollPageElementToStart(FrameworkElement element)
        {
            try
            {
                PagePreviewPanel.UpdateLayout();
                var b = element.TransformToAncestor(PagePreviewPanel).TransformBounds(new Rect(element.RenderSize));
                double vw = PagePreviewPanel.ViewportWidth;
                double h = b.Width <= vw
                    ? PagePreviewPanel.HorizontalOffset + b.Left - (vw - b.Width) / 2
                    : PagePreviewPanel.HorizontalOffset + b.Left - 12;
                double v = PagePreviewPanel.VerticalOffset + b.Top - 12;
                PagePreviewPanel.ScrollToHorizontalOffset(Math.Max(0, h));
                PagePreviewPanel.ScrollToVerticalOffset(Math.Max(0, v));
            }
            catch { /* not laid out yet or not in the tree: nothing to scroll to */ }
        }

        private void ScrollContinuousToPage(int pageIndex)
        {
            if (pageIndex < 0 || pageIndex >= _continuousTops.Count) return;
            if (_viewRotation != 0)
            {
                // Turned: the slot offsets are not screen offsets any more; measure on screen.
                if (pageIndex < _continuousPanel.Children.Count && _continuousPanel.Children[pageIndex] is FrameworkElement slot)
                    ScrollPageElementToStart(slot);
                return;
            }
            double target = _continuousTops[pageIndex] * _zoomLevel;
            PagePreviewPanel.ScrollToVerticalOffset(target);
        }

        /// <summary>Scroll view turned: the page whose slot centre is nearest the viewport centre, measured on screen.</summary>
        private int NearestContinuousPageOnScreen()
        {
            var centre = new Point(PagePreviewPanel.ViewportWidth / 2, PagePreviewPanel.ViewportHeight / 2);
            int nearest = 0;
            double minDist = double.MaxValue;
            for (int i = 0; i < _continuousPanel.Children.Count; i++)
            {
                try
                {
                    var slot = (FrameworkElement)_continuousPanel.Children[i];
                    var b = slot.TransformToAncestor(PagePreviewPanel).TransformBounds(new Rect(slot.RenderSize));
                    double dist = ViewSideways
                        ? Math.Abs(b.Left + b.Width / 2 - centre.X)
                        : Math.Abs(b.Top + b.Height / 2 - centre.Y);
                    if (dist < minDist) { minDist = dist; nearest = i; }
                }
                catch { }
            }
            return nearest;
        }

        private void PagePreviewPanel_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_viewMode != ViewMode.Continuous || _continuousTops.Count == 0) return;
            // Only the preview's own scrolling (not a nested scroller bubbling up), and never while
            // a tab is being bound: the rebuild's intermediate offsets would overwrite the page
            // the incoming tab is being restored to.
            if (!ReferenceEquals(e.OriginalSource, PagePreviewPanel)) return;
            if (_bindingSession) return;

            int nearest = 0;
            if (_viewRotation != 0)
            {
                nearest = NearestContinuousPageOnScreen();
            }
            else
            {
                double viewportCenter = (PagePreviewPanel.VerticalOffset + PagePreviewPanel.ViewportHeight * 0.5)
                                        / Math.Max(0.01, _zoomLevel);
                double minDist = double.MaxValue;
                for (int i = 0; i < _continuousTops.Count; i++)
                {
                    if (i >= _continuousPanel.Children.Count) break;
                    var slot = (FrameworkElement)_continuousPanel.Children[i];
                    double center = _continuousTops[i] + slot.Height * 0.5;
                    double dist   = Math.Abs(center - viewportCenter);
                    if (dist < minDist) { minDist = dist; nearest = i; }
                }
            }

            if (PageList.SelectedIndex != nearest)
            {
                _pageJumpBox.Text = (nearest + 1).ToString();
                // Update sidebar thumbnail without triggering a full page render
                PageList.SelectionChanged -= PageList_SelectionChanged;
                PageList.SelectedIndex = nearest;
                PageList.SelectionChanged += PageList_SelectionChanged;
            }
        }

        private void SetupContinuousView(int initialPage)
        {
            // A malformed PDF whose page tree parses to zero pages must not reach Pages[0].
            if (_doc is null || _doc.PageCount == 0) return;
            _continuousRenderCts?.Cancel();
            _continuousPanel.Children.Clear();
            _continuousTops.Clear();
            _continuousCanvases.Clear();

            // Use the PDF's natural page width in WPF DIPs (96 DIP/inch, 72 pt/inch).
            // This is zoom-independent, which is critical: FitToWidth computes
            //   zoom = viewportW / _continuousPageW
            // and if _continuousPageW were derived from the current zoom level the two
            // would cancel and FitToWidth would always return approximately the old zoom.
            var refPage = _doc.Pages[0];
            _continuousPageW = Math.Max(200.0, refPage.Width.Point * (96.0 / 72.0));

            double y = 0;
            for (int i = 0; i < _doc.PageCount; i++)
            {
                _continuousTops.Add(y);
                var pdfPage = _doc.Pages[i];
                double pw = pdfPage.Width.Point, ph = pdfPage.Height.Point;
                if (_pageRotations.TryGetValue(i, out int prot) && (prot == 90 || prot == 270))
                    (pw, ph) = (ph, pw);
                double ratio = Math.Max(0.1, ph / Math.Max(1, pw));
                double slotH = _continuousPageW * ratio;

                // Canonical render-dim space (matches single-page RenderPage: longest side -> 2048)
                // so annotation coordinates are identical in both view modes.
                double maxDim = Math.Max(pw, ph);
                int rdW = Math.Max(1, (int)Math.Round(2048.0 * pw / maxDim));
                int rdH = Math.Max(1, (int)Math.Round(2048.0 * ph / maxDim));
                _renderDims[i] = (rdW, rdH);

                // Per-page annotation overlay: sized in render-dim space, scaled to the slot.
                double slotScale = _continuousPageW / rdW;
                var overlay = new Canvas
                {
                    Width           = rdW,
                    Height          = rdH,
                    Background       = Brushes.Transparent,
                    ClipToBounds     = true,
                    Tag              = i,
                    LayoutTransform  = new System.Windows.Media.ScaleTransform(slotScale, slotScale)
                };
                overlay.PreviewMouseLeftButtonDown += Canvas_MouseLeftButtonDown;
                overlay.MouseMove                  += Canvas_MouseMove;
                overlay.PreviewMouseLeftButtonUp   += Canvas_MouseLeftButtonUp;
                _continuousCanvases[i] = overlay;

                var pageImg = new Image { Stretch = Stretch.None, Width = _continuousPageW, Height = slotH };
                RenderOptions.SetBitmapScalingMode(pageImg, BitmapScalingMode.HighQuality);

                var slotGrid = new Grid();
                slotGrid.Children.Add(pageImg);
                slotGrid.Children.Add(overlay);

                var placeholder = new Border
                {
                    Width      = _continuousPageW,
                    Height     = slotH,
                    Margin     = new Thickness(0, 0, 0, 12),
                    Background = Application.Current.TryFindResource("Background") as SolidColorBrush
                                 ?? new SolidColorBrush(Color.FromRgb(30, 30, 30)),
                    Tag = i,
                    Child = slotGrid
                };
                int capturedI = i;
                placeholder.PreviewMouseLeftButtonDown += (_, _) =>
                {
                    // Selecting the clicked page must not re-anchor the view: clicks in the
                    // document are for tools and selection, and the current page already follows
                    // the viewport as the user scrolls.
                    _suppressScrollToPage = true;
                    try { PageList.SelectedIndex = capturedI; }
                    finally { _suppressScrollToPage = false; }
                };
                _continuousPanel.Children.Add(placeholder);
                y += slotH + 12;
            }

            // Re-apply fit mode now that _continuousPageW is known; default to fit-page (one whole
            // page in view) unless the user explicitly chose fit-width.
            if (_fitMode == FitMode.Width) FitToWidth(); else FitToPage();

            _continuousScrollTarget = initialPage;
            int gen = _sessionGeneration;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                () => { if (!IsStale(gen)) ScrollContinuousToPage(initialPage); });

            _ = RenderContinuousPages();
        }

        private async System.Threading.Tasks.Task RenderContinuousPages()
        {
            if (_doc is null || _currentFile is null) return;
            _continuousRenderCts?.Cancel();
            _continuousRenderCts = new System.Threading.CancellationTokenSource();
            var cts = _continuousRenderCts;

            string currentFile = _currentFile;
            int pageCount      = _doc.PageCount;
            double targetW     = _continuousPageW;
            // Render at the device's real resolution rather than a flat 2x: on a 100% DPI
            // display the old factor cost twice the memory for no visible gain, and on a
            // high-DPI display it was not enough to stay sharp.
            var contDpi = VisualTreeHelper.GetDpi(this);
            int renderW = Math.Max(800, Math.Min(
                Scalpel.Services.ViewerRenderResolution.Primary(contDpi.DpiScaleX, contDpi.DpiScaleY, _zoomLevel),
                (int)(targetW * Math.Max(1.0, Math.Max(contDpi.DpiScaleX, contDpi.DpiScaleY)) * 1.5)));

            // Capture per-page rotations on the UI thread before going async
            var rotations = new Dictionary<int, int>(_pageRotations);

            await System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // PDFium is single-threaded: hold the gate for the reader's whole
                    // lifetime, including its Dispose, which is where the crash lands.
                    // Only the native calls go to the PDFium thread. The Dispatcher.Invoke below
                    // stays on this task's thread - running it on the PDFium thread would block
                    // that thread on the UI while the UI could be waiting for PDFium work of its
                    // own, which is a deadlock.
                    bool hasForms = _docHasFormFields;
                    var docReader = Scalpel.Services.PdfiumGate.Run(() => Scalpel.Services.PinnedDocReader.Open(
                        currentFile, new PageDimensions(renderW, renderW * 2)));
                    try
                    {
                    for (int i = 0; i < pageCount; i++)
                    {
                        if (cts.IsCancellationRequested) return;
                        int page = i;
                        var (raw, w, h) = Scalpel.Services.PdfiumGate.Run(() =>
                        {
                            using var pr = docReader.GetPageReader(page);
                            return (pr.GetImage(new Docnet.Core.Converters.NaiveTransparencyRemover(),
                                                Scalpel.Services.AnnotationRenderPolicy.ForViewer(hasForms)),
                                    pr.GetPageWidth(), pr.GetPageHeight());
                        });
                        if (w <= 0 || h <= 0 || raw is null) continue;
                        if (rotations.TryGetValue(i, out int rot) && rot != 0)
                            (raw, w, h) = RotateBitmap(raw, w, h, rot);

                        int fi = i, fw = w, fh = h;
                        byte[] bytes = raw;
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            if (cts.IsCancellationRequested || _viewMode != ViewMode.Continuous) return;
                            if (fi >= _continuousPanel.Children.Count) return;

                            var slot = (Border)_continuousPanel.Children[fi];
                            double dipW = slot.Width;
                            double dipH = dipW * fh / fw;
                            double dpiX = 96.0 * fw / dipW;
                            double dpiY = 96.0 * fh / dipH;

                            var bmp = new WriteableBitmap(fw, fh, dpiX, dpiY, PixelFormats.Bgra32, null);
                            bmp.WritePixels(new Int32Rect(0, 0, fw, fh), bytes, fw * 4, 0);
                            bmp.Freeze();

                            if (slot.Child is Grid slotGrid && slotGrid.Children.Count > 0
                                && slotGrid.Children[0] is Image pageImg)
                            {
                                pageImg.Source  = bmp;
                                pageImg.Width   = dipW;
                                pageImg.Height  = dipH;
                                slot.Background = Brushes.White;

                                // Size the slot and overlay from the ACTUAL rendered page so a
                                // cropped page (which renders shorter than its MediaBox estimate)
                                // fills its slot with no white bars. Mirrors single-page view.
                                slot.Height = dipH;
                                double maxF = Math.Max(fw, fh);
                                int rdW = Math.Max(1, (int)Math.Round(2048.0 * fw / maxF));
                                int rdH = Math.Max(1, (int)Math.Round(2048.0 * fh / maxF));
                                _renderDims[fi] = (rdW, rdH);
                                if (slotGrid.Children.Count > 1 && slotGrid.Children[1] is Canvas ov)
                                {
                                    ov.Width  = rdW;
                                    ov.Height = rdH;
                                    ov.LayoutTransform =
                                        new System.Windows.Media.ScaleTransform(dipW / rdW, dipW / rdW);
                                }

                                // Slot heights are now exact; recompute scroll offsets from them.
                                double yy = 0;
                                for (int k = 0; k < _continuousPanel.Children.Count && k < _continuousTops.Count; k++)
                                {
                                    _continuousTops[k] = yy;
                                    double hk = ((FrameworkElement)_continuousPanel.Children[k]).Height;
                                    if (double.IsNaN(hk)) hk = 0;
                                    yy += hk + 12;
                                }

                                // Pages render in order, so when the target page is reached every
                                // page above it has its final height; re-scroll so a crop lands you
                                // back on the same page instead of drifting to the next one.
                                if (_continuousScrollTarget >= 0 && fi >= _continuousScrollTarget)
                                {
                                    int tgt = _continuousScrollTarget;
                                    _continuousScrollTarget = -1;
                                    int scrollGen = _sessionGeneration;
                                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                                        (Action)(() => { if (!IsStale(scrollGen)) ScrollContinuousToPage(tgt); }));
                                }

                                RenderAllAnnotations(fi);
                            }
                        });
                    }
                    }
                    finally { Scalpel.Services.PdfiumGate.Run(() => docReader.Dispose()); }
                }
                catch { /* render cancelled or doc closed */ }
            }, cts.Token);
        }
    }
}
