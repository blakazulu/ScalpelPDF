using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Search (Ctrl+F, F3): the logic behind Read's search tool.
        //
        // The search box, counter, previous / next and the result list live in the task panel
        // (MainWindow.ReadPanel.cs, Task 4 of the Stage 2 plan); the old search bar injected over the
        // canvas is gone. What the user typed is the session's SearchQuery (kept per tab); the
        // results (SearchRects / SearchHits) are kept per tab too and shown only while SearchIsFresh
        // (same document object and query); a reload drops them (ForgetSearchResults) and the
        // search runs again from the new pages. The current
        // match is SearchCursor, an index into SearchHits; previous / next walk the matches.
        // Highlights are drawn while the search tool is on screen (_searchBox != null), on every
        // page surface that shows a page with matches, and redrawn whenever a page's annotations
        // are (RenderAllAnnotations calls DrawSearchHighlights).
        // ============================================================

        /// <summary>Shorter queries do not search (as before the panel).</summary>
        private const int SearchMinLength = 2;
        private const string SearchHighlightTag = "SearchHighlight";

        private readonly SearchService _searchService = new();
        /// <summary>The current match's highlight on the canvas (scrolled into view on a jump).</summary>
        private Rectangle? _searchCurrentRect;

        /// <summary>
        /// Converts a collection of PdfPig words into text in reading order.
        /// <para>Ordering is delegated to <see cref="Scalpel.Services.TextRunService"/>, which
        /// groups words into lines by vertical overlap, then detects columns and emits one whole
        /// column at a time. Sorting purely top-to-bottom then left-to-right - the obvious
        /// approach - interleaves the two columns of a journal or contract line by line, so the
        /// copied text is unusable. Each line also picks its own direction, so Hebrew and Arabic
        /// come out in logical order rather than reversed.</para>
        /// </summary>
        private static string WordsToText(IEnumerable<UglyToad.PdfPig.Content.Word> source)
            => string.Join("\n", Scalpel.Services.TextRunService.OrderBands(source)
                   .Select(band => string.Join(" ", band.Words.Select(w => w.Text))));

        /// <summary>The Read "Find text" More row: shows Read with its search tool and focuses the box.</summary>
        private void OpenSearch_Click(object sender, RoutedEventArgs e) => ShowReadSearch();

        private static string NormalizedQuery(string? query) => (query ?? "").Trim();

        /// <summary>Drops the results <paramref name="s"/> holds (its query stays).</summary>
        private static void ForgetSearchResults(DocumentSession s)
        {
            s.SearchRects.Clear();
            s.SearchPages.Clear();
            s.SearchHits.Clear();
            s.SearchPageSizes.Clear();
            s.SearchCursor = -1;
            s.SearchDoc = null;
            s.SearchRanFor = null;
            s.SearchFailed = false;
        }

        /// <summary>True when <paramref name="s"/> holds results for its own document and query.</summary>
        private static bool SearchIsFresh(DocumentSession s) =>
            s.Doc is not null && ReferenceEquals(s.SearchDoc, s.Doc)
            && s.SearchRanFor == NormalizedQuery(s.SearchQuery);

        /// <summary>
        /// Searches the shown document <paramref name="s"/> for <paramref name="query"/> and shows the
        /// results. The current match becomes the first one on or after the shown page; with
        /// <paramref name="navigate"/> the view goes to it, otherwise (results found again after a
        /// tab switch) the view stays where it is.
        /// </summary>
        private void RunSearch(DocumentSession s, string? query, bool navigate)
        {
            if (!ReferenceEquals(s, _s)) return;
            StopSearchDebounce();
            ClearSearchHighlights();
            ForgetSearchResults(s);
            string q = NormalizedQuery(query);
            if (q.Length < SearchMinLength || s.Doc is null || s.WorkingPath is null)
            {
                UpdateSearchUi(rebuildRows: true);
                return;
            }

            try
            {
                var sr = _searchService.Search(s.WorkingPath, q);
                foreach (var kvp in sr.PageRects) s.SearchRects[kvp.Key] = kvp.Value;
                s.SearchPages.AddRange(sr.ResultPages);
                s.SearchHits.AddRange(sr.Hits);
                // The page sizes the rectangles are measured against, read in the same pass.
                foreach (var kvp in sr.PageSizes) s.SearchPageSizes[kvp.Key] = (kvp.Value.Width, kvp.Value.Height);
            }
            catch (Exception ex)
            {
                ForgetSearchResults(s);
                s.SearchFailed = true;
                Logger.Warn("Search", "search.fail", ex.Message);
            }
            s.SearchDoc = s.Doc;
            s.SearchRanFor = q;

            if (s.SearchHits.Count > 0)
            {
                int start = Math.Max(0, PageList.SelectedIndex);
                int first = s.SearchHits.FindIndex(h => h.PageIndex >= start);
                s.SearchCursor = first < 0 ? 0 : first;
            }
            UpdateSearchUi(rebuildRows: true);
            if (navigate && s.SearchHits.Count > 0) GoToSearchHit(s, s.SearchCursor);
            else DrawAllSearchHighlights();
        }

        /// <summary>
        /// Called when the shown document's pages are (re)loaded (RefreshPageList): while the search
        /// tool is on screen and its results were found in the pages being replaced, the old
        /// counter, rows and highlights go at once and the search runs again from the new pages
        /// once they are up. The view stays where it is. A no-op when the results are still fresh.
        /// </summary>
        private void QueueSearchAfterReload()
        {
            var s = _s;
            if (_searchBox is null || SearchIsFresh(s)) return;
            ClearSearchHighlights();
            UpdateSearchUi(rebuildRows: true);
            if (NormalizedQuery(s.SearchQuery).Length < SearchMinLength) return;
            var box = _searchBox;
            int gen = _sessionGeneration;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() =>
            {
                if (IsStale(gen) || !ReferenceEquals(s, _s) || !ReferenceEquals(_searchBox, box) || SearchIsFresh(s)) return;
                RunSearch(s, s.SearchQuery, navigate: false);
            }));
        }

        /// <summary>Makes match <paramref name="index"/> (wrapping) current and shows it: its page, its highlight, its row.</summary>
        private void GoToSearchHit(DocumentSession s, int index)
        {
            if (!ReferenceEquals(s, _s) || _doc is null) return;
            // The pages were reloaded since these results were found (a page operation, a
            // document-level undo): find them again from the new pages rather than jump to old ones.
            if (!SearchIsFresh(s))
            {
                if (NormalizedQuery(s.SearchQuery).Length >= SearchMinLength) RunSearch(s, s.SearchQuery, navigate: true);
                return;
            }
            if (s.SearchHits.Count == 0) return;
            int n = s.SearchHits.Count;
            index = ((index % n) + n) % n;
            s.SearchCursor = index;
            int page = s.SearchHits[index].PageIndex;
            if (page >= 0 && page < _doc.PageCount)
            {
                if (PageList.SelectedIndex != page) PageList.SelectedIndex = page;
                else if (_viewMode == ViewMode.Continuous) ScrollContinuousToPage(page);
            }
            DrawAllSearchHighlights();
            UpdateSearchUi(rebuildRows: false, scrollToCurrent: true);

            // Once the page is laid out, bring the match itself into view (it can be low on a long page).
            int gen = _sessionGeneration;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                if (IsStale(gen) || !ReferenceEquals(s, _s) || s.SearchCursor != index) return;
                try
                {
                    if (_searchCurrentRect is { IsVisible: true } r)
                        r.BringIntoView(new Rect(-60, -60, r.Width + 120, r.Height + 120));
                }
                catch { }
            }));
        }

        /// <summary>F3 / Enter / the next button.</summary>
        private void SearchNextResult() => StepSearch(+1);

        /// <summary>Shift+F3 / Shift+Enter / the previous button.</summary>
        private void SearchPrevResult() => StepSearch(-1);

        private void StepSearch(int delta)
        {
            var s = _s;
            if (s.Doc is null) return;
            // Results not found yet for this document and query (typed just now, or a tab switch).
            if (!SearchIsFresh(s))
            {
                if (NormalizedQuery(s.SearchQuery).Length >= SearchMinLength) RunSearch(s, s.SearchQuery, navigate: true);
                return;
            }
            if (s.SearchHits.Count == 0) return;
            GoToSearchHit(s, s.SearchCursor < 0 ? 0 : s.SearchCursor + delta);
        }

        // ------------------------------------------------------------
        // Highlights on the page surfaces
        // ------------------------------------------------------------

        /// <summary>The surface that shows page <paramref name="page"/> now, or null when it is not on screen.</summary>
        private Canvas? SearchCanvasFor(int page)
        {
            if (_continuousCanvases.TryGetValue(page, out var c)) return c;
            if (_viewMode != ViewMode.Continuous && _annotationCanvas.Tag is int shown && shown == page) return _annotationCanvas;
            return null;
        }

        /// <summary>Redraws the match highlights of every page on screen (the current match stands out).</summary>
        private void DrawAllSearchHighlights()
        {
            ClearSearchHighlights();
            if (_searchBox is null || !SearchIsFresh(_s)) return;
            foreach (int page in _allSearchRects.Keys.ToList())
                if (SearchCanvasFor(page) is { } canvas) DrawSearchHighlights(page, canvas);
        }

        /// <summary>
        /// Draws page <paramref name="page"/>'s match highlights on <paramref name="canvas"/> (after
        /// RenderAllAnnotations cleared it, or for a jump). Only while the search tool is on screen.
        /// </summary>
        private void DrawSearchHighlights(int page, Canvas canvas)
        {
            // Results found for pages that have since been reloaded are not drawn (RefreshPageList
            // queues the search again).
            if (_searchBox is null || !SearchIsFresh(_s) || !_allSearchRects.TryGetValue(page, out var rects)) return;
            if (!_renderDims.TryGetValue(page, out var dims) || !_s.SearchPageSizes.TryGetValue(page, out var size)) return;
            if (size.w <= 0 || size.h <= 0) return;
            RemoveSearchHighlights(canvas);

            // Which of this page's rectangles is the current match (hits and rects share their order).
            int current = -1;
            var hits = _s.SearchHits;
            int cursor = _s.SearchCursor;
            if (cursor >= 0 && cursor < hits.Count && hits[cursor].PageIndex == page)
            {
                current = 0;
                for (int i = 0; i < cursor; i++) if (hits[i].PageIndex == page) current++;
            }

            double sx = dims.w / size.w, sy = dims.h / size.h;
            for (int i = 0; i < rects.Count; i++)
            {
                var (left, bottom, right, top) = rects[i];
                var rect = AddSearchHighlight(canvas, left, bottom, right, top, sx, sy, dims.h, i == current);
                if (i == current) _searchCurrentRect = rect;
            }
        }

        private static Rectangle AddSearchHighlight(Canvas canvas, double left, double bottom, double right, double top,
            double sx, double sy, double renderH, bool current)
        {
            double cx = left  * sx;
            double cy = renderH - (top * sy);
            double cw = (right - left) * sx;
            double ch = (top - bottom) * sy;
            var rect = new Rectangle
            {
                Fill = new SolidColorBrush(Color.FromArgb(current ? (byte)120 : (byte)80, 255, 165, 0)),
                Stroke = new SolidColorBrush(Color.FromArgb(current ? (byte)230 : (byte)160, 255, 165, 0)),
                StrokeThickness = current ? 2.5 : 1,
                Width = Math.Max(cw, 4),
                Height = Math.Max(ch, 4),
                IsHitTestVisible = false,
                Tag = SearchHighlightTag
            };
            Canvas.SetLeft(rect, cx);
            Canvas.SetTop(rect, cy);
            canvas.Children.Add(rect);
            return rect;
        }

        private static void RemoveSearchHighlights(Canvas canvas)
        {
            var toRemove = canvas.Children.OfType<Rectangle>()
                .Where(r => r.Tag is string t && t == SearchHighlightTag).ToList();
            foreach (var r in toRemove) canvas.Children.Remove(r);
        }

        /// <summary>Removes the match highlights from every page surface.</summary>
        private void ClearSearchHighlights()
        {
            _searchCurrentRect = null;
            RemoveSearchHighlights(_annotationCanvas);
            foreach (var c in _continuousCanvases.Values) RemoveSearchHighlights(c);
        }
    }
}
