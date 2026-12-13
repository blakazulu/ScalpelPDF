using System;
using System.IO;
using PdfSharpCore.Drawing;
using PdfSharpCore.Fonts;
using PdfSharpCore.Pdf;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class SearchServiceTests
    {
        private readonly SearchService _svc = new();

        [Fact]
        public void Search_EmptyQuery_ReturnsEmpty()
        {
            var result = _svc.Search("irrelevant.pdf", "");
            Assert.Empty(result.ResultPages);
            Assert.Equal(0, result.TotalHits);
        }

        [Fact]
        public void Search_WhitespaceQuery_ReturnsEmpty()
        {
            var result = _svc.Search("irrelevant.pdf", "   ");
            Assert.Empty(result.ResultPages);
            Assert.Equal(0, result.TotalHits);
        }

        [Fact]
        public void Search_EmptyFilePath_ReturnsEmpty()
        {
            var result = _svc.Search("", "hello");
            Assert.Empty(result.ResultPages);
            Assert.Equal(0, result.TotalHits);
        }

        [Fact]
        public void Search_MissingFile_ReturnsEmpty()
        {
            // Should not throw; non-existent file produces no results.
            var result = _svc.Search(@"C:\does\not\exist.pdf", "hello");
            Assert.Empty(result.ResultPages);
            Assert.Equal(0, result.TotalHits);
        }

        [Fact]
        public void SearchResult_PageRects_EmptyByDefault()
        {
            var result = new SearchResult();
            Assert.Empty(result.PageRects);
            Assert.Empty(result.ResultPages);
            Assert.Equal(0, result.TotalHits);
        }
    }

    /// <summary>
    /// SearchResult.Hits: one entry per match, for the Read panel's result list. In the
    /// FontResolver collection because building the test PDF draws text.
    /// </summary>
    [Collection("FontResolver")]
    public class SearchServiceHitsTests
    {
        // page 0: "alpha beta gamma beta", page 1: "delta beta epsilon"
        private static string MakeTwoPagePdf()
        {
            PdfFontResolver.Install();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_hits_{Guid.NewGuid():N}.pdf");
            using var doc = new PdfDocument();
            foreach (var line in new[] { "alpha beta gamma beta", "delta beta epsilon" })
            {
                var page = doc.AddPage();
                using var gfx = XGraphics.FromPdfPage(page);
                gfx.DrawString(line, new XFont("Arial", 18), XBrushes.Black, new XPoint(72, 100));
            }
            doc.Save(path);
            return path;
        }

        [Fact]
        public void Search_ReturnsHitPerMatch_WithPageIndex()
        {
            string path = MakeTwoPagePdf();
            try
            {
                var result = new SearchService().Search(path, "Beta");
                Assert.Equal(3, result.TotalHits);
                Assert.Equal(result.TotalHits, result.Hits.Count);
                Assert.Equal([0, 0, 1], result.Hits.ConvertAll(h => h.PageIndex));
                foreach (var hit in result.Hits)
                {
                    Assert.Equal("beta", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
                    Assert.Contains("beta", hit.Snippet);
                }
                Assert.StartsWith("alpha beta", result.Hits[0].Snippet);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void Search_PartOfWord_MarksOnlyTheMatchedLetters()
        {
            string path = MakeTwoPagePdf();
            try
            {
                var result = new SearchService().Search(path, "silo");
                var hit = Assert.Single(result.Hits);
                Assert.Equal(1, hit.PageIndex);
                Assert.Equal("silo", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void Search_AcrossWords_CountsEachMatchOnce()
        {
            string path = MakeTwoPagePdf();
            try
            {
                var result = new SearchService().Search(path, "beta gamma");
                var hit = Assert.Single(result.Hits);
                Assert.Equal(1, result.TotalHits);
                Assert.Equal(0, hit.PageIndex);
                Assert.Equal("beta gamma", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void Search_BlankQuery_NoHits()
        {
            string path = MakeTwoPagePdf();
            try
            {
                Assert.Empty(new SearchService().Search(path, "").Hits);
                Assert.Empty(new SearchService().Search(path, "   ").Hits);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void Search_ReturnsPageSize_ForEveryResultPage()
        {
            string path = MakeTwoPagePdf();
            try
            {
                var result = new SearchService().Search(path, "beta");
                Assert.Equal([0, 1], result.PageSizes.Keys.OrderBy(k => k).ToList());
                foreach (var size in result.PageSizes.Values)
                {
                    Assert.True(size.Width > 500 && size.Width < 700, $"width {size.Width}");
                    Assert.True(size.Height > 700 && size.Height < 900, $"height {size.Height}");
                }
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }
    }

    /// <summary>
    /// Snippets of Hebrew / Arabic lines: PdfPig returns an RTL line's words left to right with
    /// each word's letters in visual order, so <see cref="SearchService.MakeHit"/> rebuilds the
    /// logical line (as <see cref="BidiReorder.JoinWordsLogical"/> does) and the bold part must
    /// still point at the matched text.
    /// </summary>
    public class SearchServiceRtlSnippetTests
    {
        // shalom, olam, yafe, meod (logical order)
        private const string Shalom = "שלום";
        private const string Olam = "עולם";
        private const string Yafe = "יפה";
        private const string Meod = "מאוד";

        private static string Rev(string s) { var a = s.ToCharArray(); Array.Reverse(a); return new string(a); }

        /// <summary>One line as PdfPig gives it: left to right, letters of an RTL word reversed.</summary>
        private static List<(string Text, double Left, double Bottom, double Top)> VisualLine(double bottom, params string[] leftToRight)
        {
            var list = new List<(string, double, double, double)>();
            for (int i = 0; i < leftToRight.Length; i++) list.Add((leftToRight[i], 10 + 60 * i, bottom, bottom + 12));
            return list;
        }

        [Fact]
        public void MakeHit_HebrewLine_ReadsInLogicalOrder_AndMarksTheMatch()
        {
            // Logical "shalom olam yafe meod" laid out right to left.
            var words = VisualLine(700, Rev(Meod), Rev(Yafe), Rev(Olam), Rev(Shalom));
            // The matched word is PdfPig's index 2; Search passes the query as typed.
            var hit = SearchService.MakeHit(0, words, 2, 1, Olam);
            Assert.Equal($"{Shalom} {Olam} {Yafe} {Meod}", hit.Snippet);
            Assert.Equal(Shalom.Length + 1, hit.MatchStart);
            Assert.Equal(Olam, hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }

        [Fact]
        public void MakeHit_HebrewMultiWordMatch_MarksBothWordsInLogicalOrder()
        {
            var words = VisualLine(700, Rev(Yafe), Rev(Olam), Rev(Shalom));
            var hit = SearchService.MakeHit(0, words, 0, 2, $"{Olam} {Yafe}");
            Assert.Equal($"{Shalom} {Olam} {Yafe}", hit.Snippet);
            Assert.Equal($"{Olam} {Yafe}", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }

        [Fact]
        public void MakeHit_LatinWordInHebrewLine_KeepsItsPlace()
        {
            // Logical "shalom hello olam".
            var words = VisualLine(700, Rev(Olam), "hello", Rev(Shalom));
            var hit = SearchService.MakeHit(0, words, 1, 1, "hello");
            Assert.Equal($"{Shalom} hello {Olam}", hit.Snippet);
            Assert.Equal("hello", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }

        [Fact]
        public void MakeHit_EachLineReorderedOnItsOwn_LineOrderKept()
        {
            var words = VisualLine(700, Rev(Olam), Rev(Shalom));
            words.AddRange(VisualLine(680, "alpha", "beta"));
            var hit = SearchService.MakeHit(0, words, 3, 1, "beta");
            Assert.Equal($"{Shalom} {Olam} alpha beta", hit.Snippet);
            Assert.Equal("beta", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }

        [Fact]
        public void MakeHit_LatinLine_Unchanged()
        {
            var words = VisualLine(700, "one", "two", "three");
            var hit = SearchService.MakeHit(0, words, 1, 1, "tw");
            Assert.Equal("one two three", hit.Snippet);
            Assert.Equal("tw", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }

        private static string[] Numbered(string prefix, int count)
            => Enumerable.Range(0, count).Select(i => prefix + i).ToArray();

        [Fact]
        public void MakeHit_LongLine_EllipsisOnBothSides_MarkStillOnTheMatch()
        {
            var words = VisualLine(700, Numbered("w", 20));
            var hit = SearchService.MakeHit(0, words, 10, 1, "w10");
            int c = SearchService.SnippetContextWords;
            string expected = "... " + string.Join(" ", Enumerable.Range(10 - c, 2 * c + 1).Select(i => "w" + i)) + " ...";
            Assert.Equal(expected, hit.Snippet);
            Assert.Equal("w10", hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }

        [Fact]
        public void MakeHit_EarlierLineCutAway_LeadingEllipsis()
        {
            // Line 1 (words 0..3) is left out entirely: the snippet starts exactly at line 2's
            // first word, yet text comes before it on the page.
            var words = VisualLine(700, Numbered("a", 4));
            words.AddRange(VisualLine(680, Numbered("b", 8)));
            int first = 4 + SearchService.SnippetContextWords;   // the 7th word of line 2
            var hit = SearchService.MakeHit(0, words, first, 1, "b" + SearchService.SnippetContextWords);
            Assert.StartsWith("... b0 ", hit.Snippet);
            Assert.False(hit.Snippet.EndsWith(" ..."));
            Assert.Equal("b" + SearchService.SnippetContextWords, hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }

        [Fact]
        public void MakeHit_ShortPage_NoEllipsis()
        {
            var words = VisualLine(700, "alpha", "beta");
            words.AddRange(VisualLine(680, "gamma"));
            var hit = SearchService.MakeHit(0, words, 2, 1, "gamma");
            Assert.Equal("alpha beta gamma", hit.Snippet);
        }

        [Fact]
        public void MakeHit_LongHebrewLine_EllipsisInLogicalOrder_MarkStillOnTheMatch()
        {
            // 15 distinct Hebrew words (a letter doubled, so reversing its letters changes nothing),
            // logical order L0..L14, laid out right to left.
            var logicalWords = Enumerable.Range(0, 15).Select(i => new string((char)(0x05D0 + i), 2)).ToArray();
            var visual = Enumerable.Reverse(logicalWords).ToArray();
            var words = VisualLine(700, visual);
            int matchLogical = 7;
            int matchVisual = 14 - matchLogical;
            var hit = SearchService.MakeHit(0, words, matchVisual, 1, logicalWords[matchLogical]);
            int c = SearchService.SnippetContextWords;
            string expected = "... " + string.Join(" ", logicalWords.Skip(matchLogical - c).Take(2 * c + 1)) + " ...";
            Assert.Equal(expected, hit.Snippet);
            Assert.Equal(logicalWords[matchLogical], hit.Snippet.Substring(hit.MatchStart, hit.MatchLength));
        }
    }

    /// <summary>
    /// Hebrew search round-trip tests. In the [Collection("FontResolver")] group because they
    /// mutate <see cref="GlobalFontSettings.FontResolver"/>.
    /// </summary>
    [Collection("FontResolver")]
    public class SearchServiceHebrewTests
    {
        [Fact]
        public void Search_FindsHebrewWord_InLogicalOrderPdf()
        {
            // Build a PDF that stores a Hebrew word in logical order (no bidi reorder),
            // which is how real Hebrew PDFs store text and what PdfPig extracts.
            FontEmbeddingTestsEnsureResolver();
            // \u05E9\u05DC\u05D5\u05DD = shin lamed vav mem-sofit = shalom
            string word = "\u05E9\u05DC\u05D5\u05DD"; // shalom
            string path = Path.Combine(Path.GetTempPath(),
                $"scalpel_hesearch_{Guid.NewGuid():N}.pdf");
            try
            {
                using (var doc = new PdfDocument())
                {
                    var page = doc.AddPage();
                    using var gfx = XGraphics.FromPdfPage(page);
                    gfx.DrawString(word, new XFont("Noto Sans Hebrew", 20),
                        XBrushes.Black, new XPoint(72, 72));
                    doc.Save(path);
                }
                // PdfSharpCore + Noto Sans Hebrew emits a /ToUnicode CMap, so PdfPig
                // can recover the Hebrew Unicode text. SearchService.Search finds it.
                var svc = new SearchService();
                var results = svc.Search(path, word);
                Assert.NotEmpty(results.ResultPages);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        private static void FontEmbeddingTestsEnsureResolver()
        {
            PdfFontResolver.Install();
            // Ensure Noto Sans Hebrew is registered for this headless test.
            string noto = Path.Combine(RepoRootForSearch(), "Resources", "Fonts", "NotoSansHebrew-Regular.ttf");
            Assert.True(File.Exists(noto), $"Noto Sans Hebrew font file not found at {noto}");
            PdfFontResolver.Instance.RegisterBundledFont("Noto Sans Hebrew", File.ReadAllBytes(noto), false, false);
        }

        private static string RepoRootForSearch()
        {
            var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Scalpel.csproj")))
                dir = dir.Parent;
            return dir?.FullName ?? "";
        }
    }
}
