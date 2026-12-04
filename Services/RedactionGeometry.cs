using System;
using System.Windows;

namespace Scalpel.Services
{
    /// <summary>
    /// Converts a mark drawn on the rendered canvas into the rectangle
    /// <see cref="RedactionService.Redact"/> paints.
    ///
    /// <para>Redact rasterizes the page as the viewer shows it - /Rotate already applied - and
    /// draws its boxes on a page of that same size, so a <see cref="RedactRect"/> is in the
    /// rotated view: top-left origin, points, width and height swapped at 90 and 270. The canvas
    /// is that same view in pixels. The conversion therefore carries no flip of its own; what the
    /// rotation changes is which MediaBox side the canvas width spans. The result is routed
    /// through <see cref="PageSpaceMap"/> (canvas -> unrotated PDF space -> rotated view in
    /// points) so it shares the one tested rotation table instead of a hand-rolled scale, which
    /// is how the crop and form overlays once disagreed at 180 degrees.</para>
    /// </summary>
    public static class RedactionGeometry
    {
        public static RedactRect FromCanvas(int pageIndex, Rect canvasRect,
            double canvasWidth, double canvasHeight,
            double mediaWidthPt, double mediaHeightPt, int rotateDegrees)
        {
            int rot = PageRotation.Normalize(rotateDegrees);
            bool sideways = rot is 90 or 270;

            // Size of the rotated view in points: the canvas shows exactly this, scaled.
            double viewW = sideways ? mediaHeightPt : mediaWidthPt;
            double viewH = sideways ? mediaWidthPt : mediaHeightPt;

            var pdf = PageSpaceMap.ToPdf(canvasRect.X, canvasRect.Y, canvasRect.Width, canvasRect.Height,
                mediaWidthPt, mediaHeightPt, canvasWidth, canvasHeight, rot);
            var view = PageSpaceMap.ToCanvas(pdf.X1, pdf.Y1, pdf.X2, pdf.Y2,
                mediaWidthPt, mediaHeightPt, viewW, viewH, rot);

            return new RedactRect
            {
                PageIndex = pageIndex,
                XPt = view.X, YPt = view.Y, WidthPt = view.W, HeightPt = view.H,
            };
        }
    }
}
