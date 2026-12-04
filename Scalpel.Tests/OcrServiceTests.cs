using System;
using System.Collections.Generic;
using System.IO;
using PdfSharpCore.Fonts;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    [Collection("FontResolver")]
    public class OcrServiceTests
    {
        private static void EnsureResolver()
        {
            PdfFontResolver.Install();
        }

        // Regression: TSV must be requested via the -c parameter, NOT the `tsv` config file.
        // When --tessdata-dir is overridden to Scalpel's download folder (language data only, no
        // configs/), the `tsv` config is absent and tesseract silently emits plain text instead of
        // TSV — producing an OCR'd PDF with no searchable text layer.
        [Fact]
        public void BuildArguments_RequestsTsvViaParameter_NotConfigFile()
        {
            string args = TesseractCliOcrEngine.BuildArguments(@"C:\tmp\page.png", @"C:\data\tessdata", "eng");

            Assert.Contains("-c tessedit_create_tsv=1", args);
            Assert.Contains("--tessdata-dir \"C:\\data\\tessdata\"", args);
            Assert.Contains("-l eng", args);
            // Must NOT pass a bare `tsv` config token (the bug) — that needs configs/tsv on disk.
            Assert.DoesNotContain(" tsv", args);
        }

        [Fact]
        public void BuildArguments_OmitsTessdataDir_WhenBlank()
        {
            string args = TesseractCliOcrEngine.BuildArguments(@"C:\tmp\page.png", "", "eng");
            Assert.DoesNotContain("--tessdata-dir", args);
            Assert.Contains("-c tessedit_create_tsv=1", args);
        }

        [Fact]
        public void BuildArguments_UsesLocalThresholding()
        {
            string args = TesseractCliOcrEngine.BuildArguments(@"C:\tmp\page.png", @"C:\data\tessdata", "eng");
            Assert.Contains("-c thresholding_method=2", args);
        }

        [Fact]
        public void MissingLanguages_ReportsAbsentOnly()
        {
            string dir = Path.Combine(Path.GetTempPath(), "scalpel_td_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "eng.traineddata"), "x");
                var missing = OcrAssets.MissingLanguages(dir, new[] { "eng", "heb" });
                Assert.Equal(new[] { "heb" }, missing);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void MissingLanguages_MultiCode_ReportsOnlyAbsent()
        {
            string dir = Path.Combine(Path.GetTempPath(), "scalpel_td_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                File.WriteAllText(Path.Combine(dir, "eng.traineddata"), "x");
                Assert.Equal(new[] { "eng", "heb" }, OcrAssets.SplitLanguages("eng+heb"));
                Assert.Equal(new[] { "heb" }, OcrAssets.MissingLanguages(dir, OcrAssets.SplitLanguages("eng+heb")));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        [Fact]
        public void PickTessdataDir_CodeInBundledButNotUserDir_IsNotMissing()
        {
            string root = Path.Combine(Path.GetTempPath(), "scalpel_td_" + Guid.NewGuid().ToString("N"));
            string bundled = Path.Combine(root, "bundled"), user = Path.Combine(root, "user");
            Directory.CreateDirectory(bundled); Directory.CreateDirectory(user);
            try
            {
                File.WriteAllText(Path.Combine(bundled, "eng.traineddata"), "x");
                var codes = OcrAssets.SplitLanguages("eng");
                string dir = OcrAssets.PickTessdataDir(new[] { bundled, user }, codes, user);
                Assert.Equal(bundled, dir);
                Assert.Empty(OcrAssets.MissingLanguages(dir, codes));
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }

        [Fact]
        public void BuildArguments_OmitsThresholding_ForOldEngines()
        {
            Assert.DoesNotContain("thresholding_method", TesseractCliOcrEngine.BuildArguments("a.png", "", "eng", false));
            Assert.True(TesseractCliOcrEngine.IsVersionAtLeast53("tesseract v5.4.0.2024"));
            Assert.False(TesseractCliOcrEngine.IsVersionAtLeast53("tesseract 5.0.1"));
            Assert.False(TesseractCliOcrEngine.IsVersionAtLeast53("tesseract 4.1.1"));
        }

        private sealed class FakeRasterizer : IPageRasterizer
        {
            private readonly int _pages;
            public FakeRasterizer(int pages) { _pages = pages; }
            public int PageCount => _pages;
            public (double widthPt, double heightPt) PageSizePt(int pageIndex) => (612, 792);
            public RasterPage RenderPage(int pageIndex)
                => new RasterPage(PdfRasterToolsTests.MakeJpeg(400, 520, 85), 400, 520);
        }

        private sealed class FakeOcrEngine : IOcrEngine
        {
            private readonly string _word;
            public FakeOcrEngine(string word) { _word = word; }
            public OcrPageResult Recognize(byte[] imageBytes, double pageWidthPt, double pageHeightPt)
                => new OcrPageResult
                {
                    Words = { new OcrWord { Text = _word, XPt = 72, YPt = 100, WidthPt = 120, HeightPt = 18 } }
                };
        }

        // Records the image + point-size it was handed, and returns two words on one line.
        private sealed class CaptureOcrEngine : IOcrEngine
        {
            public byte[]? LastImage;
            public double LastWidthPt, LastHeightPt;
            public OcrPageResult Recognize(byte[] imageBytes, double pageWidthPt, double pageHeightPt)
            {
                LastImage = imageBytes;
                LastWidthPt = pageWidthPt; LastHeightPt = pageHeightPt;
                return new OcrPageResult
                {
                    Words =
                    {
                        new OcrWord { Text = "HELLO", XPt = 10, YPt = 10, WidthPt = 40, HeightPt = 18 },
                        new OcrWord { Text = "WORLD", XPt = 60, YPt = 10, WidthPt = 40, HeightPt = 18 },
                    }
                };
            }
        }

        [Fact]
        public void RecognizeRegionText_CropsToRegionPixels_AndJoinsText()
        {
            var engine = new CaptureOcrEngine();
            // FakeRasterizer renders 400x520 px @ 612x792 pt.
            string text = OcrService.RecognizeRegionText(
                new FakeRasterizer(1), engine, 0,
                fracX: 0.25, fracY: 0.5, fracW: 0.5, fracH: 0.25, rotationDegrees: 0);

            Assert.Equal("HELLO WORLD", text);
            using var img = SixLabors.ImageSharp.Image.Load(engine.LastImage!);
            Assert.Equal(200, img.Width);   // 0.5 * 400
            Assert.Equal(130, img.Height);  // 0.25 * 520
            Assert.Equal(306, engine.LastWidthPt, 1);   // 0.5 * 612
            Assert.Equal(198, engine.LastHeightPt, 1);  // 0.25 * 792
        }

        [Fact]
        public void RecognizeRegionText_Rotates90_SwapsCropDimensions()
        {
            var engine = new CaptureOcrEngine();
            OcrService.RecognizeRegionText(
                new FakeRasterizer(1), engine, 0,
                fracX: 0.25, fracY: 0.5, fracW: 0.5, fracH: 0.25, rotationDegrees: 90);

            using var img = SixLabors.ImageSharp.Image.Load(engine.LastImage!);
            Assert.Equal(130, img.Width);   // 200x130 crop rotated 90° -> 130x200
            Assert.Equal(200, img.Height);
            Assert.Equal(198, engine.LastWidthPt, 1);   // point dims swapped too
            Assert.Equal(306, engine.LastHeightPt, 1);
        }

        private static string PageText(string path, int pageNumber1Based)
        {
            using var doc = UglyToad.PdfPig.PdfDocument.Open(path);
            return doc.GetPage(pageNumber1Based).Text;
        }

        private static string Tmp() =>
            Path.Combine(Path.GetTempPath(), $"scalpel_ocr_{Guid.NewGuid():N}.pdf");

        [Fact]
        public void Write_EmbedsOcrTextAsSearchable()
        {
            EnsureResolver();
            string output = Tmp();
            try
            {
                var pages = new List<OcrPage>
                {
                    new OcrPage
                    {
                        ImageBytes = PdfRasterToolsTests.MakeJpeg(300, 200, 85),
                        WidthPt = 612, HeightPt = 792,
                        Ocr = new OcrPageResult
                        {
                            Words =
                            {
                                new OcrWord { Text = "HELLO", XPt = 72, YPt = 100, WidthPt = 80, HeightPt = 20 },
                                new OcrWord { Text = "WORLD", XPt = 160, YPt = 100, WidthPt = 80, HeightPt = 20 },
                            }
                        }
                    }
                };
                SearchableLayerWriter.Write(pages, output);

                string text = PageText(output, 1);
                Assert.Contains("HELLO", text);
                Assert.Contains("WORLD", text);
            }
            finally { Cleanup(output); }
        }

        [Fact]
        public void Write_EmptyOcr_StillProducesImagePage()
        {
            EnsureResolver();
            string output = Tmp();
            try
            {
                var pages = new List<OcrPage>
                {
                    new OcrPage
                    {
                        ImageBytes = PdfRasterToolsTests.MakeJpeg(200, 200, 85),
                        WidthPt = 400, HeightPt = 400,
                        Ocr = new OcrPageResult(),
                    }
                };
                SearchableLayerWriter.Write(pages, output);

                using var doc = PdfReader.Open(output, PdfDocumentOpenMode.ReadOnly);
                Assert.Equal(1, doc.PageCount);
                Assert.Equal(400, doc.Pages[0].Width.Point, 1);
            }
            finally { Cleanup(output); }
        }

        [Fact]
        public void MakeSearchable_RunsEnginePerPage_AndWritesAllPages()
        {
            EnsureResolver();
            string output = Tmp();
            try
            {
                OcrService.MakeSearchable(new FakeRasterizer(2), new FakeOcrEngine("SCANNED"), output);

                using (var doc = PdfReader.Open(output, PdfDocumentOpenMode.ReadOnly))
                    Assert.Equal(2, doc.PageCount);

                Assert.Contains("SCANNED", PageText(output, 1));
                Assert.Contains("SCANNED", PageText(output, 2));
            }
            finally { Cleanup(output); }
        }

        [Fact]
        public void MakeSearchable_ReportsProgressPerPage()
        {
            EnsureResolver();
            string output = Tmp();
            try
            {
                var calls = new System.Collections.Generic.List<(int cur, int total)>();
                OcrService.MakeSearchable(new FakeRasterizer(3), new FakeOcrEngine("X"), output,
                    onProgress: (cur, total) => calls.Add((cur, total)));
                // One call per page (1..3) plus a final (3,3) before writing.
                Assert.Equal(new[] { (1, 3), (2, 3), (3, 3), (3, 3) }, calls);
            }
            finally { Cleanup(output); }
        }

        [Fact]
        public void MakeSearchable_CancellationThrows_AndWritesNothing()
        {
            EnsureResolver();
            string output = Tmp();
            try
            {
                using var cts = new System.Threading.CancellationTokenSource();
                cts.Cancel();
                Assert.Throws<System.OperationCanceledException>(() =>
                    OcrService.MakeSearchable(new FakeRasterizer(2), new FakeOcrEngine("X"), output, cancel: cts.Token));
                Assert.False(File.Exists(output)); // aborted before any file was written
            }
            finally { Cleanup(output); }
        }

        private static void Cleanup(params string[] paths)
        {
            foreach (var p in paths)
                if (p != null && File.Exists(p)) { try { File.Delete(p); } catch { } }
        }
    }
}
