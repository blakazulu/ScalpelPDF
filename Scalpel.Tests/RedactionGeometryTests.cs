using System.Windows;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    /// <summary>
    /// RedactionService draws its boxes on a page that is the rasterized page AS THE USER SEES IT:
    /// already rotated, top-left origin, sized in points (width/height swapped at 90 and 270).
    /// The marks come from the rotated canvas, so converting is a pure scale into that visual
    /// space - what these tests pin is that the rotation swaps the target size and nothing else.
    /// </summary>
    public class RedactionGeometryTests
    {
        // Unrotated MediaBox 600 x 800 pt; a canvas that shows it at 1/2 scale of the visual size.
        private const double MediaW = 600, MediaH = 800;

        private static void Near(double expected, double actual) => Assert.InRange(actual, expected - 1e-6, expected + 1e-6);

        [Fact]
        public void FromCanvas_Rotate0_MatchesCurrentFormula()
        {
            // Canvas 300 x 400 (half scale) -> factor 2 on both axes, no flip.
            var r = RedactionGeometry.FromCanvas(3, new Rect(30, 40, 60, 80), 300, 400, MediaW, MediaH, 0);
            Assert.Equal(3, r.PageIndex);
            Near(60, r.XPt); Near(80, r.YPt); Near(120, r.WidthPt); Near(160, r.HeightPt);
        }

        [Fact]
        public void FromCanvas_Rotate90_BoxesTheSameContent()
        {
            // At 90 the viewer shows an 800 x 600 page. Canvas 400 x 300 (half scale), so the
            // visual page is 800 x 600 pt and the factor is 2 again.
            var r = RedactionGeometry.FromCanvas(0, new Rect(10, 20, 50, 30), 400, 300, MediaW, MediaH, 90);
            Near(20, r.XPt); Near(40, r.YPt); Near(100, r.WidthPt); Near(60, r.HeightPt);
        }

        [Fact]
        public void FromCanvas_Rotate270_BoxesTheSameContent()
        {
            var r = RedactionGeometry.FromCanvas(0, new Rect(10, 20, 50, 30), 400, 300, MediaW, MediaH, 270);
            Near(20, r.XPt); Near(40, r.YPt); Near(100, r.WidthPt); Near(60, r.HeightPt);
        }

        [Fact]
        public void FromCanvas_Rotate180_KeepsTheCanvasOrientation()
        {
            // 180 keeps the portrait size and the canvas is already upside down: no extra flip.
            var r = RedactionGeometry.FromCanvas(1, new Rect(30, 40, 60, 80), 300, 400, MediaW, MediaH, 180);
            Near(60, r.XPt); Near(80, r.YPt); Near(120, r.WidthPt); Near(160, r.HeightPt);
        }

        [Fact]
        public void FromCanvas_RotatedBoxStaysInsideTheVisualPage()
        {
            // Bottom-right corner of the canvas must land on the bottom-right of the visual page.
            foreach (int rot in new[] { 0, 90, 180, 270 })
            {
                bool sideways = rot is 90 or 270;
                double cw = sideways ? 400 : 300, ch = sideways ? 300 : 400;
                double vw = sideways ? MediaH : MediaW, vh = sideways ? MediaW : MediaH;

                var r = RedactionGeometry.FromCanvas(0, new Rect(cw - 10, ch - 10, 10, 10), cw, ch, MediaW, MediaH, rot);
                Near(vw, r.XPt + r.WidthPt);
                Near(vh, r.YPt + r.HeightPt);
            }
        }

        [Theory]
        [InlineData(0)] [InlineData(90)] [InlineData(180)] [InlineData(270)]
        public void FromCanvas_WithMediaBoxReadFromARealRotatedPage_IsNotSwappedTwice(int rot)
        {
            // Mirrors ToolsRedact_Click: unrotated MediaBox size from a real PdfSharpCore page
            // carrying /Rotate, whose Width/Height are already swapped at 90 and 270. If the box
            // were taken from Width/Height, or swapped again, the result would be wrong.
            using var doc = new PdfDocument();
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(600);
            page.Height = XUnit.FromPoint(800);
            PageRotation.Set(page, rot);

            var mb = page.MediaBox;
            double mediaW = System.Math.Abs(mb.Width), mediaH = System.Math.Abs(mb.Height);
            Near(600, mediaW); Near(800, mediaH);

            bool sideways = rot is 90 or 270;
            double cw = sideways ? 400 : 300, ch = sideways ? 300 : 400; // half the view size
            var r = RedactionGeometry.FromCanvas(0, new Rect(cw / 2, ch / 2, cw / 4, ch / 4), cw, ch, mediaW, mediaH, rot);

            double vw = sideways ? 800 : 600, vh = sideways ? 600 : 800;
            Near(vw / 2, r.XPt); Near(vh / 2, r.YPt);
            Near(vw / 4, r.WidthPt); Near(vh / 4, r.HeightPt);
        }

        [Fact]
        public void FromCanvas_NegativeAndWrappedRotation_AreNormalized()
        {
            var a = RedactionGeometry.FromCanvas(0, new Rect(10, 20, 50, 30), 400, 300, MediaW, MediaH, 90);
            var b = RedactionGeometry.FromCanvas(0, new Rect(10, 20, 50, 30), 400, 300, MediaW, MediaH, -270);
            var c = RedactionGeometry.FromCanvas(0, new Rect(10, 20, 50, 30), 400, 300, MediaW, MediaH, 450);
            Near(a.XPt, b.XPt); Near(a.WidthPt, b.WidthPt);
            Near(a.YPt, c.YPt); Near(a.HeightPt, c.HeightPt);
        }

        [Fact]
        public void FromCanvas_ZeroCanvas_DoesNotThrowOrProduceNaN()
        {
            var r = RedactionGeometry.FromCanvas(0, new Rect(1, 1, 5, 5), 0, 0, MediaW, MediaH, 90);
            Assert.False(double.IsNaN(r.XPt) || double.IsInfinity(r.WidthPt));
        }
    }
}
