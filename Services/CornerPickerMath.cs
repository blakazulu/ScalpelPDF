using System;
using System.Windows;

namespace Scalpel.Services
{
    /// <summary>
    /// The corner maths of Straighten's on-canvas picker (<c>CornerPicker</c>, Task Home stage 2,
    /// Task 6), kept WPF-control-free so it is unit tested. Corners are always in the order
    /// top-left, top-right, bottom-right, bottom-left, the order <see cref="PerspectiveWarp"/> takes.
    /// </summary>
    public static class CornerPickerMath
    {
        /// <summary>How far in from each edge the corners start, as a fraction of that side
        /// (the inset the old StraightenWindow used).</summary>
        public const double DefaultInset = 0.06;

        /// <summary>The corners the picker starts from in a <paramref name="w"/> x <paramref name="h"/>
        /// image: <see cref="DefaultInset"/> in from every edge. Pass 1, 1 for fractions of the image.
        /// A new array every call.</summary>
        public static Point[] DefaultCorners(double w, double h)
        {
            double l = DefaultInset * w, r = (1 - DefaultInset) * w;
            double t = DefaultInset * h, b = (1 - DefaultInset) * h;
            return [new Point(l, t), new Point(r, t), new Point(r, b), new Point(l, b)];
        }

        /// <summary><paramref name="p"/> moved onto the <paramref name="w"/> x <paramref name="h"/> image
        /// (edges included), so a corner dragged past the picture stops at its edge. A size of zero or
        /// less, or a NaN coordinate, gives 0 on that axis.</summary>
        public static Point Clamp(Point p, double w, double h) =>
            new(ClampAxis(p.X, w), ClampAxis(p.Y, h));

        private static double ClampAxis(double v, double size)
        {
            if (double.IsNaN(v) || double.IsNaN(size) || size <= 0) return 0;
            return v < 0 ? 0 : v > size ? size : v;
        }

        /// <summary>
        /// True when the four corners outline a page: a convex quadrilateral whose edges do not
        /// cross, with no two corners on top of each other and no three in a line. Either winding
        /// counts. This is the test <see cref="PerspectiveWarp.Apply"/> makes before it warps, so
        /// Apply is offered exactly when it can run.
        /// </summary>
        public static bool IsConvex(Point[] corners)
        {
            if (corners is null || corners.Length != 4) return false;
            double sign = 0;
            for (int i = 0; i < 4; i++)
            {
                Point a = corners[i], b = corners[(i + 1) % 4], c = corners[(i + 2) % 4];
                double cross = (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);
                if (double.IsNaN(cross) || Math.Abs(cross) < 0.000001) return false;
                if (sign == 0) sign = Math.Sign(cross);
                else if (Math.Sign(cross) != sign) return false;
            }
            return true;
        }

        /// <summary>The index of the corner nearest to <paramref name="p"/> if it is within
        /// <paramref name="reach"/> (same units as the corners), else -1: a click away from every
        /// handle grabs nothing.</summary>
        public static int NearestCorner(Point[] corners, Point p, double reach)
        {
            if (corners is null) return -1;
            int pick = -1;
            double best = double.MaxValue;
            for (int i = 0; i < corners.Length; i++)
            {
                double dx = p.X - corners[i].X, dy = p.Y - corners[i].Y;
                double d = dx * dx + dy * dy;
                if (d < best) { best = d; pick = i; }
            }
            return pick >= 0 && best <= reach * reach ? pick : -1;
        }
    }
}
