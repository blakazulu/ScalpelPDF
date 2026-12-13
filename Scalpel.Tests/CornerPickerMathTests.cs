using System.Windows;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

/// <summary>
/// The corner maths of Straighten's on-canvas picker (Task Home stage 2, Task 6): the default
/// corners the picker starts from, keeping a dragged corner on the image, and whether the four
/// corners still outline a page (Apply is off while they do not).
/// </summary>
public sealed class CornerPickerMathTests
{
    [Fact]
    public void DefaultCorners_InsetMatchesStraightenWindow()
    {
        // StraightenWindow started its handles 6% in from each edge, as fractions of the image:
        // (0.06, 0.06), (0.94, 0.06), (0.94, 0.94), (0.06, 0.94), in the order top-left,
        // top-right, bottom-right, bottom-left that PerspectiveWarp expects.
        var unit = CornerPickerMath.DefaultCorners(1, 1);
        Assert.Equal(4, unit.Length);
        AssertNear(new Point(0.06, 0.06), unit[0]);
        AssertNear(new Point(0.94, 0.06), unit[1]);
        AssertNear(new Point(0.94, 0.94), unit[2]);
        AssertNear(new Point(0.06, 0.94), unit[3]);

        // In pixels the inset scales with each side.
        var px = CornerPickerMath.DefaultCorners(1000, 500);
        AssertNear(new Point(60, 30), px[0]);
        AssertNear(new Point(940, 30), px[1]);
        AssertNear(new Point(940, 470), px[2]);
        AssertNear(new Point(60, 470), px[3]);

        Assert.True(CornerPickerMath.IsConvex(unit));
        Assert.False(PerspectiveWarp.IsIdentity(unit));   // the start is not "nothing to do"
    }

    [Fact]
    public void DefaultCorners_ReturnsAFreshArrayEachTime()
    {
        var a = CornerPickerMath.DefaultCorners(1, 1);
        a[0] = new Point(0.5, 0.5);
        AssertNear(new Point(0.06, 0.06), CornerPickerMath.DefaultCorners(1, 1)[0]);
    }

    [Fact]
    public void Clamp_KeepsInsideImage()
    {
        AssertNear(new Point(30, 40), CornerPickerMath.Clamp(new Point(30, 40), 100, 200));   // inside: unchanged
        AssertNear(new Point(0, 0), CornerPickerMath.Clamp(new Point(-5, -1), 100, 200));
        AssertNear(new Point(100, 200), CornerPickerMath.Clamp(new Point(150, 260), 100, 200));
        AssertNear(new Point(0, 200), CornerPickerMath.Clamp(new Point(-0.1, 999), 100, 200));
        AssertNear(new Point(100, 0), CornerPickerMath.Clamp(new Point(101, -3), 100, 200));
        // Edges are inside.
        AssertNear(new Point(100, 200), CornerPickerMath.Clamp(new Point(100, 200), 100, 200));
        // A degenerate image (nothing laid out yet) clamps to its origin, never to a negative size.
        AssertNear(new Point(0, 0), CornerPickerMath.Clamp(new Point(5, 5), 0, -1));
        // NaN (a mouse position read before layout) lands on the origin rather than poisoning the corner.
        AssertNear(new Point(0, 0), CornerPickerMath.Clamp(new Point(double.NaN, double.NaN), 100, 200));
    }

    [Fact]
    public void IsConvex_TrueForRectangle_FalseForBowTie()
    {
        Point[] rectangle = [new(0, 0), new(1, 0), new(1, 1), new(0, 1)];
        Assert.True(CornerPickerMath.IsConvex(rectangle));

        // A skewed but convex quadrilateral, as a photographed page usually is.
        Point[] skewed = [new(0.1, 0.05), new(0.85, 0.12), new(0.95, 0.9), new(0.02, 0.8)];
        Assert.True(CornerPickerMath.IsConvex(skewed));

        // Counter-clockwise is still a page outline (PerspectiveWarp accepts either winding).
        Point[] reversed = [new(0, 0), new(0, 1), new(1, 1), new(1, 0)];
        Assert.True(CornerPickerMath.IsConvex(reversed));

        // Top-right and bottom-right swapped: the edges cross.
        Point[] bowTie = [new(0, 0), new(1, 1), new(1, 0), new(0, 1)];
        Assert.False(CornerPickerMath.IsConvex(bowTie));

        // One corner pushed inside the others: a dart, not convex.
        Point[] dart = [new(0, 0), new(1, 0), new(0.3, 0.3), new(0, 1)];
        Assert.False(CornerPickerMath.IsConvex(dart));

        // Two corners on top of each other, or three in a line: no usable page.
        Point[] collapsed = [new(0, 0), new(0, 0), new(1, 1), new(0, 1)];
        Assert.False(CornerPickerMath.IsConvex(collapsed));
        Point[] line = [new(0, 0), new(0.5, 0), new(1, 0), new(0, 1)];
        Assert.False(CornerPickerMath.IsConvex(line));

        // Anything but four corners is not a page.
        Assert.False(CornerPickerMath.IsConvex([new(0, 0), new(1, 0), new(1, 1)]));
        Assert.False(CornerPickerMath.IsConvex(null!));
    }

    [Fact]
    public void IsConvex_AgreesWithPerspectiveWarp()
    {
        // Whatever the picker lets through, the warp must accept, and the reverse: Apply is enabled
        // exactly when it can succeed (for a quadrilateral of real size).
        Point[][] cases =
        [
            [new(0.06, 0.06), new(0.94, 0.06), new(0.94, 0.94), new(0.06, 0.94)],
            [new(0.2, 0.1), new(0.9, 0.2), new(0.8, 0.9), new(0.1, 0.7)],
            [new(0, 0), new(1, 1), new(1, 0), new(0, 1)],
            [new(0, 0), new(1, 0), new(0.3, 0.3), new(0, 1)],
        ];
        var source = System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96,
            System.Windows.Media.PixelFormats.Bgra32, null, new byte[64 * 64 * 4], 64 * 4);
        foreach (var corners in cases)
        {
            bool warps;
            try { PerspectiveWarp.Apply(source, corners); warps = true; }
            catch (InvalidOperationException) { warps = false; }
            Assert.Equal(warps, CornerPickerMath.IsConvex(corners));
        }
    }

    [Fact]
    public void NearestCorner_PicksTheClosestWithinReach()
    {
        Point[] corners = [new(10, 10), new(90, 10), new(90, 90), new(10, 90)];
        Assert.Equal(0, CornerPickerMath.NearestCorner(corners, new Point(12, 14), 30));
        Assert.Equal(2, CornerPickerMath.NearestCorner(corners, new Point(80, 75), 30));
        // Too far from every corner: a stray click does not grab one.
        Assert.Equal(-1, CornerPickerMath.NearestCorner(corners, new Point(50, 50), 30));
        // Exactly at the reach still grabs.
        Assert.Equal(1, CornerPickerMath.NearestCorner(corners, new Point(90, 40), 30));
    }

    private static void AssertNear(Point expected, Point actual)
    {
        Assert.Equal(expected.X, actual.X, 6);
        Assert.Equal(expected.Y, actual.Y, 6);
    }
}
