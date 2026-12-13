using UglyToad.PdfPig;

namespace Scalpel.Services
{
    internal sealed class SearchResult
    {
        public Dictionary<int, List<(double Left, double Bottom, double Right, double Top)>> PageRects { get; } = [];
        public List<int> ResultPages { get; } = [];
        public int TotalHits { get; set; }
        /// <summary>One entry per match, in page order and, on a page, in the order of
        /// <see cref="PageRects"/> (the k-th hit of a page is that page's k-th rectangle).</summary>
        public List<SearchHit> Hits { get; } = [];
        /// <summary>The page size (points, as PdfPig reads it) of every page in <see cref="ResultPages"/>:
        /// what the rectangles are measured against, so the caller need not open the file again.</summary>
        public Dictionary<int, (double Width, double Height)> PageSizes { get; } = [];
    }

    /// <summary>
    /// One match, for the Read panel's result list: its page and a snippet of the text around it
    /// (<see cref="SearchSnippet"/>), with the matched letters at <paramref name="MatchStart"/>.
    /// </summary>
    internal sealed record SearchHit(int PageIndex, string Snippet, int MatchStart, int MatchLength);

    internal sealed class SearchService
    {
        /// <summary>Words of context on each side of a match in a <see cref="SearchHit"/> snippet.</summary>
        public const int SnippetContextWords = 6;

        /// <summary>
        /// Scans every page of <paramref name="filePath"/> for <paramref name="query"/> (case-insensitive).
        /// Returns an empty result when query is blank or the file cannot be opened.
        /// <para>The query is typed in logical (reading) order, but PdfPig sorts a line's letters by
        /// x, so a Hebrew or Arabic word comes back with its letters, and a line with its words, in
        /// visual (left-to-right) order, whatever order the file stores them in. So each line with
        /// RTL text is put back in logical order first (<see cref="LogicalOrder"/>, the same order
        /// the snippet shows) and the query is matched against that. A page that draws Hebrew left
        /// to right (it displays reversed, and PdfPig reads it in logical order) is recognised by
        /// <see cref="IsHebrewDrawnLeftToRight"/> and read as PdfPig gives it. Arabic presentation
        /// forms are matched as their base letters (<see cref="NormalizeWord"/>).</para>
        /// </summary>
        public SearchResult Search(string filePath, string query)
        {
            var result = new SearchResult();
            if (string.IsNullOrWhiteSpace(query) || string.IsNullOrWhiteSpace(filePath))
                return result;

            string lowerQuery = NormalizeWord(query, visualOrder: false).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(lowerQuery)) return result;

            try
            {
                using var doc = PdfDocument.Open(filePath);
                for (int pi = 0; pi < doc.NumberOfPages; pi++)
                {
                    var page = doc.GetPage(pi + 1);
                    var words = ReadWords(page);
                    double w = 0, h = 0;
                    try { w = page.Width; h = page.Height; } catch { }
                    AddPageMatches(result, pi, w, h, words, lowerQuery, reorderRtl: !IsHebrewDrawnLeftToRight(words));
                }
            }
            catch { /* return whatever was collected so far */ }

            return result;
        }

        /// <summary>
        /// True when a page's Hebrew reads in logical order in PdfPig's text, i.e. the file draws it
        /// left to right (so it displays reversed). The sign is the final letter forms (kaf, mem,
        /// nun, pe, tsadi sofit), which only end a word: in a correctly drawn page PdfPig gives a
        /// word's letters in visual order, so they come first; in a page drawn left to right they
        /// come last. The page is read as drawn left to right only when more words end with one
        /// than start with one. Arabic has no such cheap sign, so it is always reordered.
        /// </summary>
        private static bool IsHebrewDrawnLeftToRight(List<PageWord> words)
        {
            int atStart = 0, atEnd = 0;
            foreach (var w in words)
            {
                string t = w.Text;
                int a = 0, z = t.Length - 1;
                while (a <= z && !char.IsLetter(t[a])) a++;
                while (z >= a && !char.IsLetter(t[z])) z--;
                if (z - a < 1) continue;
                if (IsHebrewFinal(t[a])) atStart++;
                if (IsHebrewFinal(t[z])) atEnd++;
            }
            return atEnd > atStart;
        }

        // Final kaf, mem, nun, pe, tsadi (U+05DA, U+05DD, U+05DF, U+05E3, U+05E5).
        private static bool IsHebrewFinal(char c)
            => c is (char)0x05DA or (char)0x05DD or (char)0x05DF or (char)0x05E3 or (char)0x05E5;

        /// <summary>One word of a page as search sees it: its text with Arabic presentation forms
        /// put back to base letters (<see cref="NormalizeWord"/>), and its box.</summary>
        private readonly struct PageWord
        {
            public PageWord(string text, double left, double bottom, double right, double top)
            { Text = text; Left = left; Bottom = bottom; Right = right; Top = top; }
            public string Text { get; }
            public double Left { get; }
            public double Bottom { get; }
            public double Right { get; }
            public double Top { get; }
        }

        /// <summary>A page's words, normalized; words left empty by that (glyphs with no text) are dropped.</summary>
        private static List<PageWord> ReadWords(UglyToad.PdfPig.Content.Page page)
        {
            var list = new List<PageWord>();
            foreach (var w in page.GetWords())
            {
                string text = NormalizeWord(w.Text, visualOrder: true);
                if (string.IsNullOrWhiteSpace(text)) continue;
                var bb = w.BoundingBox;
                list.Add(new PageWord(text, bb.Left, bb.Bottom, bb.Right, bb.Top));
            }
            return list;
        }

        private static void AddPageMatches(SearchResult result, int pi, double width, double height,
            List<PageWord> words, string lowerQuery, bool reorderRtl)
        {
            var matches = FindMatches(words, lowerQuery, reorderRtl);
            if (matches.Count == 0) return;
            result.PageRects[pi] = matches.ConvertAll(m => m.Rect);
            result.ResultPages.Add(pi);
            result.TotalHits += matches.Count;
            if (width > 0 && height > 0) result.PageSizes[pi] = (width, height);
            var snippetWords = words.ConvertAll(x => (x.Text, x.Left, x.Bottom, x.Top));
            foreach (var m in matches)
                result.Hits.Add(MakeHit(pi, snippetWords, m.FirstWord, m.WordCount, lowerQuery, reorderRtl));
        }

        /// <summary>
        /// Text as search compares it: U+0000 (what a PDF's ToUnicode map gives a glyph with no
        /// text) is dropped, and each Arabic presentation form (U+FB50-FDFF, U+FE70-FEFF: the
        /// shaped letters many PDFs map their glyphs to) is folded to its base letters, so a query
        /// typed with ordinary letters matches. Only letters are kept from the fold: the harakat
        /// forms (U+FE70-FE7F) and the marks inside ligatures go, and the word ligatures
        /// (U+FDF0-FDFF, such as the Allah or salla sign) stay as they are. A letter ligature such
        /// as lam-alef becomes two letters; in a word PdfPig gives in visual order
        /// (<paramref name="visualOrder"/>) they go in reversed, so the word still reads correctly
        /// once reversed. Never throws.
        /// </summary>
        internal static string NormalizeWord(string? s, bool visualOrder)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try
            {
                System.Text.StringBuilder? sb = null;
                for (int i = 0; i < s!.Length; i++)
                {
                    char c = s[i];
                    bool drop = c == (char)0;
                    bool form = (c >= (char)0xFB50 && c <= (char)0xFDEF) || (c >= (char)0xFE70 && c <= (char)0xFEFC);
                    if (!drop && !form) { sb?.Append(c); continue; }
                    if (sb is null) { sb = new System.Text.StringBuilder(s.Length + 4); sb.Append(s, 0, i); }
                    if (drop) continue;
                    string d = c.ToString().Normalize(System.Text.NormalizationForm.FormKC);
                    var letters = new System.Text.StringBuilder(d.Length);
                    foreach (char x in d)
                        if (char.IsLetter(x) && x != (char)0x0640) letters.Append(x);   // no tatweel, marks or spaces
                    if (letters.Length == 0)
                    {
                        // A harakat form is only a mark: drop it. Anything else (an ornate
                        // parenthesis, say) is kept as it is.
                        if (c < (char)0xFE70 || c > (char)0xFE7F) sb.Append(c);
                        continue;
                    }
                    if (visualOrder) for (int k = letters.Length - 1; k >= 0; k--) sb.Append(letters[k]);
                    else sb.Append(letters);
                }
                return sb?.ToString() ?? s;
            }
            catch { return s ?? ""; }
        }

        /// <summary>The snippet for one match; the marked part is narrowed to the query's own
        /// letters when they can be found inside the matched words (a match can be part of a word).
        /// <para><paramref name="words"/> are a page's words as PdfPig gives them (with their positions):
        /// a Hebrew or Arabic line comes left to right with each word's letters in visual order, so
        /// each such line is put back in logical (reading) order first, the way
        /// <see cref="BidiReorder.JoinWordsLogical"/> does, and the mark follows the matched words to
        /// their new place. Lines without RTL text keep PdfPig's order, and so does every line when
        /// <paramref name="reorderRtl"/> is false (a page that draws Hebrew left to right, which
        /// PdfPig already reads in logical order).</para></summary>
        internal static SearchHit MakeHit(int pageIndex, IReadOnlyList<(string Text, double Left, double Bottom, double Top)> words,
            int firstWord, int wordCount, string lowerQuery, bool reorderRtl = true)
        {
            int n = words?.Count ?? 0;
            if (n == 0) return new SearchHit(pageIndex, "", 0, 0);
            firstWord = Math.Max(0, Math.Min(firstWord, n - 1));
            int lastWord = Math.Max(firstWord, Math.Min(firstWord + Math.Max(1, wordCount) - 1, n - 1));

            // The words the snippet can show, in logical order, each with its index in `words`:
            // whole lines around the context window, so an RTL line is reordered as a whole and
            // SearchSnippet.Around itself sees (and marks with "...") the words it leaves out.
            int lo = LineStart(words!, Math.Max(0, firstWord - SnippetContextWords));
            int hi = LineEnd(words!, Math.Min(n - 1, lastWord + SnippetContextWords));
            var logical = LogicalOrder(words!, lo, hi, reorderRtl);

            int minPos = int.MaxValue, maxPos = -1;
            for (int p = 0; p < logical.Count; p++)
            {
                if (logical[p].Index < firstWord || logical[p].Index > lastWord) continue;
                minPos = Math.Min(minPos, p);
                maxPos = Math.Max(maxPos, p);
            }
            if (maxPos < 0) { minPos = 0; maxPos = 0; }

            // Text before / after these lines on the page is cut away too.
            string snippet = SearchSnippet.Around(logical.ConvertAll(w => w.Text), minPos, maxPos - minPos + 1,
                SnippetContextWords, out int start, out int length, cutBefore: lo > 0, cutAfter: hi < n - 1);
            try
            {
                string matched = snippet.Substring(start, length).ToLowerInvariant();
                int at = matched.IndexOf(lowerQuery, StringComparison.Ordinal);
                if (at >= 0)
                {
                    start += at;
                    length = lowerQuery.Length;
                }
            }
            catch { /* keep the whole matched words */ }
            return new SearchHit(pageIndex, snippet, start, length);
        }

        /// <summary>Words <paramref name="lo"/>..<paramref name="hi"/> in logical order, one line at a
        /// time (lines keep their order; a line with RTL text is reordered by
        /// <see cref="BidiReorder.OrderWordsLogical(IReadOnlyList{ValueTuple{string, double}}, bool)"/>,
        /// with an RTL base only when its RTL letters are at least as many as its other letters,
        /// so a mostly-English line with a Hebrew word keeps its English phrases in order).
        /// With <paramref name="reorderRtl"/> false every line keeps PdfPig's order.</summary>
        private static List<(int Index, string Text)> LogicalOrder(
            IReadOnlyList<(string Text, double Left, double Bottom, double Top)> words, int lo, int hi, bool reorderRtl = true)
        {
            if (!reorderRtl)
            {
                var raw = new List<(int Index, string Text)>(Math.Max(0, hi - lo + 1));
                for (int k = lo; k <= hi; k++) raw.Add((k, words[k].Text ?? ""));
                return raw;
            }
            var result = new List<(int Index, string Text)>();
            int lineStart = lo;
            for (int i = lo + 1; i <= hi + 1; i++)
            {
                if (i <= hi && SameLine(words[i - 1], words[i])) continue;
                bool rtl = false;
                for (int k = lineStart; k < i && !rtl; k++) rtl = BidiReorder.ContainsRtl(words[k].Text);
                if (rtl)
                {
                    var line = new List<(string Text, double Left)>(i - lineStart);
                    for (int k = lineStart; k < i; k++) line.Add((words[k].Text ?? "", words[k].Left));
                    int rtlLetters = 0, ltrLetters = 0;
                    foreach (var (t, _) in line)
                        foreach (char c in t)
                        {
                            if (BidiReorder.IsRtl(c)) rtlLetters++;
                            else if (char.IsLetter(c)) ltrLetters++;
                        }
                    foreach (var (index, text) in BidiReorder.OrderWordsLogical(line, rtlBase: rtlLetters >= ltrLetters))
                        result.Add((lineStart + index, text ?? ""));
                }
                else
                {
                    for (int k = lineStart; k < i; k++) result.Add((k, words[k].Text ?? ""));
                }
                lineStart = i;
            }
            return result;
        }

        /// <summary>Longest stretch walked to find a line's ends (a guard against a page that reads as one line).</summary>
        private const int MaxLineWalk = 200;

        /// <summary>The index of the first word of the line that holds word <paramref name="i"/>.</summary>
        private static int LineStart(IReadOnlyList<(string Text, double Left, double Bottom, double Top)> words, int i)
        {
            int stop = Math.Max(0, i - MaxLineWalk);
            while (i > stop && SameLine(words[i - 1], words[i])) i--;
            return i;
        }

        /// <summary>The index of the last word of the line that holds word <paramref name="i"/>.</summary>
        private static int LineEnd(IReadOnlyList<(string Text, double Left, double Bottom, double Top)> words, int i)
        {
            int stop = Math.Min(words.Count - 1, i + MaxLineWalk);
            while (i < stop && SameLine(words[i], words[i + 1])) i++;
            return i;
        }

        /// <summary>Two words sit on one line when their baselines are within half a word's height.</summary>
        private static bool SameLine((string Text, double Left, double Bottom, double Top) a,
                                     (string Text, double Left, double Bottom, double Top) b)
        {
            double h = Math.Max(1, Math.Max(a.Top - a.Bottom, b.Top - b.Bottom));
            return Math.Abs(a.Bottom - b.Bottom) <= h * 0.5;
        }

        /// <summary>
        /// Every match of <paramref name="lowerQuery"/> among a page's <paramref name="words"/>: its
        /// rectangle and the words it spans (<c>FirstWord</c>..<c>FirstWord + WordCount - 1</c> in
        /// <paramref name="words"/>, as <see cref="MakeHit"/> takes them). The words are joined with
        /// single spaces, in logical order (each RTL line rebuilt by <see cref="LogicalOrder"/>,
        /// unless <paramref name="reorderRtl"/> is false: then in PdfPig's order), and the query is looked for in that
        /// text, so it can cross words and lines. A match counts once per word it starts in (a
        /// word holding the query twice is one hit, as before), and its rectangle covers the
        /// words it touches.
        /// </summary>
        private static List<((double Left, double Bottom, double Right, double Top) Rect, int FirstWord, int WordCount)> FindMatches(
            List<PageWord> words, string lowerQuery, bool reorderRtl)
        {
            var result = new List<((double, double, double, double), int, int)>();
            int n = words.Count;
            if (n == 0 || string.IsNullOrEmpty(lowerQuery)) return result;

            var order = LogicalOrder(words.ConvertAll(w => (w.Text, w.Left, w.Bottom, w.Top)), 0, n - 1, reorderRtl);

            var sb = new System.Text.StringBuilder();
            var starts = new int[order.Count];
            var ends = new int[order.Count];
            for (int k = 0; k < order.Count; k++)
            {
                if (k > 0) sb.Append(' ');
                starts[k] = sb.Length;
                sb.Append((order[k].Text ?? "").ToLowerInvariant());
                ends[k] = sb.Length;
            }
            string text = sb.ToString();

            int pos = 0;
            while (pos < text.Length)
            {
                int p = text.IndexOf(lowerQuery, pos, StringComparison.Ordinal);
                if (p < 0) break;
                int last = p + lowerQuery.Length - 1;
                // a: the word the match starts in (or, when it starts on a space, the next one);
                // b: the last word it reaches into.
                int a = WordStartingAtOrBefore(starts, p);
                if (p >= ends[a]) a++;
                int b = WordStartingAtOrBefore(starts, last);
                if (a > b || a >= order.Count) { pos = p + 1; continue; }

                double minX = double.MaxValue, minY = double.MaxValue;
                double maxX = double.MinValue, maxY = double.MinValue;
                int first = int.MaxValue, lastWord = -1;
                for (int k = a; k <= b; k++)
                {
                    int idx = order[k].Index;
                    var w = words[idx];
                    minX = Math.Min(minX, w.Left);
                    minY = Math.Min(minY, w.Bottom);
                    maxX = Math.Max(maxX, w.Right);
                    maxY = Math.Max(maxY, w.Top);
                    first = Math.Min(first, idx);
                    lastWord = Math.Max(lastWord, idx);
                }
                result.Add(((minX, minY, maxX, maxY), first, lastWord - first + 1));
                pos = ends[a];   // the next match must start in a later word
            }
            return result;
        }

        /// <summary>The last k with <c>starts[k] &lt;= at</c> (0 when there is none).</summary>
        private static int WordStartingAtOrBefore(int[] starts, int at)
        {
            int i = Array.BinarySearch(starts, at);
            if (i >= 0) return i;
            i = ~i - 1;
            return i < 0 ? 0 : i;
        }
    }
}
