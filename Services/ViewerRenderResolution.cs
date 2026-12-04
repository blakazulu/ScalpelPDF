using System;

namespace Scalpel.Services
{
    /// <summary>
    /// Pixel budget for rasterizing the pages the viewer shows. The primary page tracks
    /// DPI scale and zoom (capped so a 400% zoom on a 4K display cannot allocate a
    /// gigabyte bitmap); secondary pages (grid / continuous neighbours) keep a smaller,
    /// memory-limited budget unless the two-page layout shows them at full size.
    /// </summary>
    public static class ViewerRenderResolution
    {
        /// <summary>Long-edge pixel size for the page under the user's eye.</summary>
        public static int Primary(double dpiScaleX, double dpiScaleY, double zoomLevel) =>
            (int)Math.Min(6144,
                2048 * Math.Max(dpiScaleX, dpiScaleY) * Math.Max(1.0, zoomLevel));

        /// <summary>
        /// Canvas size (DIPs) the viewer gives a page, i.e. the frame its annotation coordinates are
        /// measured against: in single/grid/two-page view the primary renderer's bitmap (long edge =
        /// <see cref="Primary"/>) divided by the DPI scale and by zoom when it is above 1; in
        /// continuous view the canonical 2048 long edge. <paramref name="pageW"/>/<paramref name="pageH"/>
        /// are the unrotated page size in any unit (only the ratio matters) and
        /// <paramref name="rotation"/> the page's display rotation. Used when a page has annotations
        /// but has not been rendered, so a save can still place them. (0, 0) for a degenerate page.
        /// </summary>
        public static (int w, int h) CanvasDims(double pageW, double pageH, int rotation, bool continuous,
                                                double dpiScaleX, double dpiScaleY, double zoomLevel)
        {
            if (!(pageW > 0) || !(pageH > 0)) return (0, 0);
            rotation = ((rotation % 360) + 360) % 360;
            if (rotation is 90 or 270) (pageW, pageH) = (pageH, pageW);
            double longEdge = Math.Max(pageW, pageH);
            if (continuous)
                return (Math.Max(1, (int)Math.Round(2048.0 * pageW / longEdge)),
                        Math.Max(1, (int)Math.Round(2048.0 * pageH / longEdge)));
            if (!(dpiScaleX > 0)) dpiScaleX = 1.0;
            if (!(dpiScaleY > 0)) dpiScaleY = 1.0;
            int scaledMax = Primary(dpiScaleX, dpiScaleY, zoomLevel);
            double pxW = Math.Round(scaledMax * pageW / longEdge);
            double pxH = Math.Round(scaledMax * pageH / longEdge);
            double zoomFactor = Math.Max(1.0, zoomLevel);
            return (Math.Max(1, (int)Math.Round(pxW / dpiScaleX / zoomFactor)),
                    Math.Max(1, (int)Math.Round(pxH / dpiScaleY / zoomFactor)));
        }

        /// <summary>Long-edge pixel size for the other visible pages. In two-page mode the
        /// facing page is just as prominent as the primary one and shares its budget.</summary>
        public static int Secondary(bool twoPage, double dpiScaleX, double dpiScaleY, double zoomLevel) =>
            twoPage
                ? Primary(dpiScaleX, dpiScaleY, zoomLevel)
                : (int)Math.Min(3072, 1536 * Math.Max(1.0, Math.Max(dpiScaleX, dpiScaleY)));
    }
}
