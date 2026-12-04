namespace Scalpel.Services
{
    /// <summary>
    /// Decides whether a mouse-wheel step in the page view should move to the adjacent page
    /// instead of scrolling the current one. Continuous view is one long scroll and never
    /// flips. Elsewhere the wheel flips when the page fits the viewport, or when a page taller
    /// than the viewport is already at its bottom (scrolling down) or top (scrolling up).
    /// Whether the flip actually happens is then up to <see cref="WheelPageFlipGate"/>, which
    /// filters out momentum.
    /// </summary>
    public static class WheelEdgeNavigation
    {
        // Layout rounding can leave the offset a fraction of a pixel short of the extent.
        private const double EdgeTolerance = 1.0;

        public static bool IsAtEdge(bool continuous, double offset, double scrollable, int delta)
        {
            if (continuous || delta == 0) return false;
            if (scrollable <= 0) return true;
            if (delta < 0) return offset >= scrollable - EdgeTolerance;
            return offset <= EdgeTolerance;
        }
    }
}
