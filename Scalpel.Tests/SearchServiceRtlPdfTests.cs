using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PdfSharpCore.Drawing;
using Scalpel.Services;
using Xunit;
using PigDocument = UglyToad.PdfPig.PdfDocument;

namespace Scalpel.Tests
{
    /// <summary>
    /// Full-text search over real right-to-left PDFs, with the query typed the normal way
    /// (logical order). PdfPig sorts a line's letters by x, so a Hebrew or Arabic word comes
    /// back with its letters in visual order whatever order the file stores them in; these
    /// tests prove a logical query still finds it, with the right count, rectangle and snippet.
    /// <para>Fixtures/rtl-hebrew-arabic-chrome.pdf was printed by headless Chrome
    /// (Skia PDF, HarfBuzz shaping, the bundled Noto fonts) from this HTML, one paragraph per
    /// line: dir="rtl" "שלום עולם יפה מאוד", dir="rtl" "חשבונית 2026 עבור Scalpel PDF",
    /// dir="rtl" "مرحبا بالعالم الجميل", "alpha beta gamma beta", "Привет мир". Chrome writes
    /// the Hebrew glyphs in visual order inside a /ReversedChars marked-content span, and gives
    /// its Arabic glyphs presentation-form (or no) ToUnicode entries plus /ActualText spans,
    /// which PdfPig ignores.</para>
    /// </summary>
    [Collection("FontResolver")]
    public class SearchServiceRtlPdfTests
    {
        private const string Shalom = "שלום";
        private const string Olam = "עולם";

        private static string Rev(string s) { var a = s.ToCharArray(); Array.Reverse(a); return new string(a); }

        private static string ChromeFixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "rtl-hebrew-arabic-chrome.pdf");

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Scalpel.csproj"))) dir = dir.Parent;
            return dir?.FullName ?? "";
        }

        private static void EnsureFonts()
        {
            PdfFontResolver.Install();
            foreach (var (fam, file) in new[] { ("Noto Sans Hebrew", "NotoSansHebrew-Regular.ttf"), ("Noto Sans Arabic", "NotoSansArabic-Regular.ttf"), ("Noto Sans", "NotoSans-Regular.ttf") })
                PdfFontResolver.Instance.RegisterBundledFont(fam, File.ReadAllBytes(Path.Combine(RepoRoot(), "Resources", "Fonts", file)), false, false);
        }

        /// <summary>The bounding box PdfPig gives the page-0 word whose text is <paramref name="pigText"/>.</summary>
        private static (double Left, double Bottom, double Right, double Top) WordBox(string path, string pigText)
        {
            using var doc = PigDocument.Open(path);
            var bb = doc.GetPage(1).GetWords().First(w => w.Text == pigText).BoundingBox;
            return (bb.Left, bb.Bottom, bb.Right, bb.Top);
        }

        private static string Marked(SearchHit hit) => hit.Snippet.Substring(hit.MatchStart, hit.MatchLength);

        // ---- Hebrew, Chrome-made -------------------------------------------------------------

        [Fact]
        public void Chrome_HebrewWord_LogicalQuery_Found_WithItsRectAndSnippet()
        {
            var r = new SearchService().Search(ChromeFixture, Shalom);
            Assert.Equal(1, r.TotalHits);
            var hit = Assert.Single(r.Hits);
            Assert.Equal(0, hit.PageIndex);
            Assert.StartsWith($"{Shalom} {Olam} יפה מאוד", hit.Snippet);
            Assert.Equal(Shalom, Marked(hit));
            Assert.Equal(WordBox(ChromeFixture, Rev(Shalom)), Assert.Single(r.PageRects[0]));
        }

        [Fact]
        public void Chrome_HebrewTwoWords_LogicalQuery_Found_RectSpansBoth()
        {
            var r = new SearchService().Search(ChromeFixture, $"{Shalom} {Olam}");
            Assert.Equal(1, r.TotalHits);
            Assert.Equal($"{Shalom} {Olam}", Marked(Assert.Single(r.Hits)));
            var a = WordBox(ChromeFixture, Rev(Shalom));
            var b = WordBox(ChromeFixture, Rev(Olam));
            var rect = Assert.Single(r.PageRects[0]);
            Assert.Equal(Math.Min(a.Left, b.Left), rect.Left, 3);
            Assert.Equal(Math.Max(a.Right, b.Right), rect.Right, 3);
        }

        [Fact]
        public void Chrome_HebrewPartOfWord_Found_AndOnlyThoseLettersMarked()
        {
            // "בונ" is inside "חשבונית".
            var r = new SearchService().Search(ChromeFixture, "בונ");
            Assert.Equal(1, r.TotalHits);
            Assert.Equal("בונ", Marked(Assert.Single(r.Hits)));
            Assert.Equal(WordBox(ChromeFixture, Rev("חשבונית")), Assert.Single(r.PageRects[0]));
        }

        [Theory]
        [InlineData("חשבונית 2026")]
        [InlineData("2026 עבור")]
        [InlineData("עבור Scalpel")]
        [InlineData("עבור Scalpel PDF")]
        public void Chrome_HebrewMixedWithDigitsOrLatin_LogicalQuery_Found(string query)
        {
            var r = new SearchService().Search(ChromeFixture, query);
            Assert.Equal(1, r.TotalHits);
            Assert.Equal(query, Marked(Assert.Single(r.Hits)));
        }

        [Fact]
        public void Chrome_SingleHebrewLetter_CountsEachWordOnce()
        {
            // vav is in shalom, olam, meod, cheshbonit and avur: one hit per word, never two.
            var r = new SearchService().Search(ChromeFixture, "ו");
            Assert.Equal(5, r.TotalHits);
            Assert.Equal(5, r.Hits.Count);
            Assert.Equal(5, r.PageRects[0].Count);
        }

        [Fact]
        public void Chrome_OnlyLogicalMatchesCount_NotAnotherWordsReversedLetters()
        {
            // "lamed vav" is in shalom (logical). Olam's letters as PdfPig gives them (visual,
            // "mem lamed vav ayin") hold it too, but olam does not contain it: one hit, on shalom.
            var r = new SearchService().Search(ChromeFixture, "לו");
            Assert.Equal(1, r.TotalHits);
            Assert.Equal(WordBox(ChromeFixture, Rev(Shalom)), Assert.Single(r.PageRects[0]));
        }

        [Theory]
        [InlineData("Scalpel", 1)]
        [InlineData("BETA", 2)]
        [InlineData("beta gamma", 1)]
        [InlineData("МИР", 1)]
        [InlineData("привет мир", 1)]
        public void Chrome_LatinAndCyrillic_StillFound(string query, int hits)
        {
            var r = new SearchService().Search(ChromeFixture, query);
            Assert.Equal(hits, r.TotalHits);
            foreach (var hit in r.Hits)
                Assert.Equal(query.ToLowerInvariant(), Marked(hit).ToLowerInvariant());
        }

        [Fact]
        public void Chrome_ArabicWord_PresentationForms_LogicalBaseLetterQuery_Found()
        {
            // PdfPig reads this word as presentation forms in visual order, with the ba of
            // "bil-alam" lost (Chrome maps that glyph to U+0000 and keeps the letter in
            // /ActualText). The rest of the word, "al-alam", must still be found.
            var r = new SearchService().Search(ChromeFixture, "العالم");
            Assert.Equal(1, r.TotalHits);
            Assert.Equal("العالم", Marked(Assert.Single(r.Hits)));
        }

        // ---- Hebrew written in logical stream order --------------------------------------------

        [Fact]
        public void LogicalStreamOrder_HebrewPlacedRightToLeft_LogicalQuery_Found()
        {
            // A producer that writes the letters in reading order but places each one right to
            // left: PdfPig still sorts them by x, so the word again reads visually.
            EnsureFonts();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_rtlsearch_{Guid.NewGuid():N}.pdf");
            try
            {
                using (var d = new PdfSharpCore.Pdf.PdfDocument())
                {
                    var pg = d.AddPage();
                    using var g = XGraphics.FromPdfPage(pg);
                    var f = new XFont("Noto Sans Hebrew", 20);
                    double x = 400;
                    foreach (char c in $"{Shalom} {Olam}")
                    {
                        x -= g.MeasureString(c.ToString(), f).Width;
                        g.DrawString(c.ToString(), f, XBrushes.Black, new XPoint(x, 100));
                    }
                    d.Save(path);
                }
                var r = new SearchService().Search(path, $"{Shalom} {Olam}");
                Assert.Equal(1, r.TotalHits);
                var hit = Assert.Single(r.Hits);
                Assert.Equal($"{Shalom} {Olam}", hit.Snippet);
                Assert.Equal($"{Shalom} {Olam}", Marked(hit));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        // ---- Arabic shaped and burned in the way Scalpel itself does it -----------------------

        private static string MakeShapedArabicPdf()
        {
            EnsureFonts();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_arsearch_{Guid.NewGuid():N}.pdf");
            using var d = new PdfSharpCore.Pdf.PdfDocument();
            var pg = d.AddPage();
            using var g = XGraphics.FromPdfPage(pg);
            var f = new XFont("Noto Sans Arabic", 20);
            g.DrawString(BidiReorder.ToVisual(ArabicShaper.Shape("مرحبا بالعالم الجميل")), f, XBrushes.Black, new XPoint(72, 100));
            g.DrawString(BidiReorder.ToVisual(ArabicShaper.Shape("سلام عليكم")), f, XBrushes.Black, new XPoint(72, 160));
            d.Save(path);
            return path;
        }

        [Theory]
        [InlineData("مرحبا")]
        [InlineData("بالعالم الجميل")]
        [InlineData("سلام")]          // lam-alef ligature in the file
        [InlineData("سلام عليكم")]
        public void ShapedArabic_LogicalBaseLetterQuery_Found_AndMarked(string query)
        {
            string path = MakeShapedArabicPdf();
            try
            {
                var r = new SearchService().Search(path, query);
                Assert.Equal(1, r.TotalHits);
                Assert.Equal(query, Marked(Assert.Single(r.Hits)));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void ScalpelBurnedHebrew_LogicalQuery_Found()
        {
            // Hebrew as Scalpel burns it in on save: BidiReorder.ToVisual, then one DrawString.
            EnsureFonts();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_hesearch2_{Guid.NewGuid():N}.pdf");
            try
            {
                using (var d = new PdfSharpCore.Pdf.PdfDocument())
                {
                    var pg = d.AddPage();
                    using var g = XGraphics.FromPdfPage(pg);
                    g.DrawString(BidiReorder.ToVisual("מסמך עברית מלא ומאומת"), new XFont("Noto Sans Hebrew", 20),
                        XBrushes.Black, new XPoint(72, 100));
                    d.Save(path);
                }
                var r = new SearchService().Search(path, "עברית מלא");
                Assert.Equal(1, r.TotalHits);
                var hit = Assert.Single(r.Hits);
                Assert.Equal("מסמך עברית מלא ומאומת", hit.Snippet);
                Assert.Equal("עברית מלא", Marked(hit));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void ScalpelBurnedCyrillic_Found()
        {
            PdfFontResolver.Install();
            PdfFontResolver.Instance.RegisterBundledFont("Noto Sans",
                File.ReadAllBytes(Path.Combine(RepoRoot(), "Resources", "Fonts", "NotoSans-Regular.ttf")), false, false);
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_rusearch_{Guid.NewGuid():N}.pdf");
            try
            {
                using (var d = new PdfSharpCore.Pdf.PdfDocument())
                {
                    var pg = d.AddPage();
                    using var g = XGraphics.FromPdfPage(pg);
                    g.DrawString("Привет мир и всё", new XFont("Noto Sans", 20), XBrushes.Black, new XPoint(72, 100));
                    d.Save(path);
                }
                var r = new SearchService().Search(path, "МИР И");
                Assert.Equal(1, r.TotalHits);
                Assert.Equal("мир и", Marked(Assert.Single(r.Hits)));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void Latin_MatchAcrossTwoLines_StillFoundOnce()
        {
            PdfFontResolver.Install();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_latin2_{Guid.NewGuid():N}.pdf");
            try
            {
                using (var d = new PdfSharpCore.Pdf.PdfDocument())
                {
                    var pg = d.AddPage();
                    using var g = XGraphics.FromPdfPage(pg);
                    g.DrawString("alpha beta", new XFont("Arial", 18), XBrushes.Black, new XPoint(72, 100));
                    g.DrawString("gamma delta", new XFont("Arial", 18), XBrushes.Black, new XPoint(72, 130));
                    d.Save(path);
                }
                var r = new SearchService().Search(path, "beta gamma");
                Assert.Equal(1, r.TotalHits);
                Assert.Equal("beta gamma", Marked(Assert.Single(r.Hits)));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void ShapedArabic_Snippet_ReadsInLogicalBaseLetters()
        {
            string path = MakeShapedArabicPdf();
            try
            {
                var hit = Assert.Single(new SearchService().Search(path, "مرحبا").Hits);
                Assert.StartsWith("مرحبا بالعالم الجميل", hit.Snippet);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        // ---- fix round 1: prefixed numbers, page direction, English lines, normalization ------

        /// <summary>One page per entry; each line drawn either the way Scalpel burns RTL text in
        /// (BidiReorder.ToVisual, right to left on screen) or left to right as typed
        /// (<c>backwards</c>: the file displays the Hebrew reversed, as some old tools do).</summary>
        private static string MakePdf(params (string[] Lines, bool Backwards)[] pages)
        {
            EnsureFonts();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_rtlpages_{Guid.NewGuid():N}.pdf");
            using var d = new PdfSharpCore.Pdf.PdfDocument();
            foreach (var (lines, backwards) in pages)
            {
                var pg = d.AddPage();
                using var g = XGraphics.FromPdfPage(pg);
                double y = 100;
                foreach (var line in lines)
                {
                    // Each run in a face that has its letters, left to right (as DrawTextRun does).
                    double x = 72;
                    foreach (var (text, fam) in ScriptRuns.Split(backwards ? line : ScriptRuns.ToVisual(line), "Noto Sans Hebrew", Covers))
                    {
                        var font = new XFont(fam, 20);
                        g.DrawString(text, font, XBrushes.Black, new XPoint(x, y));
                        x += g.MeasureString(text, font).Width;
                    }
                    y += 40;
                }
            }
            d.Save(path);
            return path;
        }

        private static bool Covers(string family, int cp) =>
            PdfFontResolver.Instance.TryGetExactFontBytes(family, false, false, out var b) && TrueTypeCmap.CoversCodepoint(b, cp);

        [Theory]
        [InlineData("2026", "ב-2026")]
        [InlineData("ב-2026", "ב-2026")]
        [InlineData("PDF", "PDF")]
        [InlineData("ה-PDF", "ה-PDF")]
        public void PrefixedNumberOrLatin_InHebrewLine_Found(string query, string marked)
        {
            string path = MakePdf((new[] { "נולד ב-2026 בעיר", "קובץ ה-PDF החדש" }, false));
            try
            {
                var r = new SearchService().Search(path, query);
                Assert.Equal(1, r.TotalHits);
                var hit = Assert.Single(r.Hits);
                Assert.Contains(marked, hit.Snippet);
                Assert.Equal(query, Marked(hit));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void PrefixedNumber_SnippetReadsCorrectly()
        {
            string path = MakePdf((new[] { "נולד ב-2026 בעיר" }, false));
            try
            {
                var hit = Assert.Single(new SearchService().Search(path, "2026").Hits);
                Assert.Equal("נולד ב-2026 בעיר", hit.Snippet);
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void AbsentWord_ReversedLettersOfAnotherWord_NoFalseHit()
        {
            // "dalet gimel" is not on the page; "neged" holds "gimel dalet". No hit, anywhere.
            string path = MakePdf((new[] { "נגד שלום" }, false));
            try { Assert.Equal(0, new SearchService().Search(path, "דג").TotalHits); }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void PageDrawnLeftToRight_StillMatches_WithReadableSnippet()
        {
            string path = MakePdf((new[] { "שלום עולם" }, true));
            try
            {
                var r = new SearchService().Search(path, Shalom);
                Assert.Equal(1, r.TotalHits);
                var hit = Assert.Single(r.Hits);
                Assert.Equal($"{Shalom} {Olam}", hit.Snippet);
                Assert.Equal(Shalom, Marked(hit));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void MergedFile_OneBackwardsPage_OneNormalPage_MatchesOnBoth()
        {
            string path = MakePdf((new[] { "שלום עולם" }, true), (new[] { "שלום עולם" }, false));
            try
            {
                var r = new SearchService().Search(path, $"{Shalom} {Olam}");
                Assert.Equal(2, r.TotalHits);
                Assert.Equal([0, 1], r.Hits.ConvertAll(h => h.PageIndex));
                foreach (var hit in r.Hits)
                {
                    Assert.Equal($"{Shalom} {Olam}", hit.Snippet);
                    Assert.Equal($"{Shalom} {Olam}", Marked(hit));
                }
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void EnglishLineWithHebrewWord_EnglishPhraseAcrossIt_Found()
        {
            // Logical "Contact shalom today for more": mostly English, so it reads left to right.
            EnsureFonts();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_enhe_{Guid.NewGuid():N}.pdf");
            try
            {
                using (var d = new PdfSharpCore.Pdf.PdfDocument())
                {
                    var pg = d.AddPage();
                    using var g = XGraphics.FromPdfPage(pg);
                    var lat = new XFont("Arial", 18);
                    var heb = new XFont("Noto Sans Hebrew", 18);
                    double x = 72;
                    foreach (var (text, font) in new[] { ("Contact ", lat), (BidiReorder.ToVisual(Shalom), heb), (" today for more", lat) })
                    {
                        g.DrawString(text, font, XBrushes.Black, new XPoint(x, 100));
                        x += g.MeasureString(text, font).Width;
                    }
                    d.Save(path);
                }
                foreach (var q in new[] { $"contact {Shalom} today", "today for", Shalom })
                {
                    var r = new SearchService().Search(path, q);
                    Assert.Equal(1, r.TotalHits);
                    Assert.Equal(q, Marked(Assert.Single(r.Hits)).ToLowerInvariant());
                }
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Fact]
        public void NormalizeWord_FoldsLettersOnly()
        {
            string Ch(int cp) => ((char)cp).ToString();
            // lam-alef (U+FEFB) -> lam alef; reversed in a visual-order word.
            Assert.Equal(Ch(0x0644) + Ch(0x0627), SearchService.NormalizeWord(Ch(0xFEFB), visualOrder: false));
            Assert.Equal(Ch(0x0627) + Ch(0x0644), SearchService.NormalizeWord(Ch(0xFEFB), visualOrder: true));
            // A harakat form (fathatan, U+FE70) is only a mark: dropped.
            Assert.Equal(Ch(0x0628), SearchService.NormalizeWord(Ch(0xFE91) + Ch(0xFE70), visualOrder: false));
            // Word ligatures (U+FDF2 Allah, U+FDFA salla) stay as they are.
            Assert.Equal(Ch(0xFDF2), SearchService.NormalizeWord(Ch(0xFDF2), visualOrder: false));
            Assert.Equal(Ch(0xFDFA), SearchService.NormalizeWord(Ch(0xFDFA), visualOrder: false));
            // U+0000 dropped; Latin untouched.
            Assert.Equal("ab", SearchService.NormalizeWord("a" + Ch(0) + "b", visualOrder: true));
        }
    }
}
