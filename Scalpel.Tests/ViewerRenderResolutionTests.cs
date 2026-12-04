using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

public sealed class ViewerRenderResolutionTests
{
    [Theory]
    [InlineData(1.0, 1.0, 1.0, 2048)]
    [InlineData(1.5, 1.5, 1.0, 3072)]
    [InlineData(1.0, 1.0, 2.0, 4096)]
    [InlineData(2.0, 2.0, 2.0, 6144)]
    public void TwoPageSecondaryMatchesPrimary(
        double dpiX, double dpiY, double zoom, int expected)
    {
        Assert.Equal(expected, ViewerRenderResolution.Primary(dpiX, dpiY, zoom));
        Assert.Equal(expected, ViewerRenderResolution.Secondary(true, dpiX, dpiY, zoom));
    }

    [Fact]
    public void GridSecondaryRetainsMemoryLimitedBudget()
    {
        Assert.Equal(1536, ViewerRenderResolution.Secondary(false, 1.0, 1.0, 4.0));
        Assert.Equal(3072, ViewerRenderResolution.Secondary(false, 2.0, 2.0, 4.0));
    }
    // Canvas size for a page that has annotations but was never rendered: the same numbers the
    // single-page renderer (long edge = Primary budget, divided by DPI scale and zoom >= 1) and the
    // continuous view (canonical 2048 long edge) would produce, so a save can still place them.
    [Theory]
    [InlineData(612, 792, 0, 1.0, 1.0, 1.0, 1583, 2048)]
    [InlineData(612, 792, 0, 1.5, 1.5, 1.0, 1583, 2048)]
    [InlineData(612, 792, 0, 1.0, 1.0, 0.5, 1583, 2048)]
    [InlineData(612, 792, 0, 1.0, 1.0, 2.0, 1582, 2048)]   // 3165 px / 2 rounds to even, as RenderPage does
    [InlineData(612, 792, 0, 2.0, 2.0, 2.0, 1187, 1536)]   // 6144 cap at high DPI + zoom
    [InlineData(612, 792, 90, 1.0, 1.0, 1.0, 2048, 1583)]
    [InlineData(612, 792, -90, 1.0, 1.0, 1.0, 2048, 1583)]
    [InlineData(612, 792, 180, 1.0, 1.0, 1.0, 1583, 2048)]
    public void CanvasDims_MatchesTheSinglePageRenderer(
        double pageW, double pageH, int rotation, double dpiX, double dpiY, double zoom, int expW, int expH)
    {
        Assert.Equal((expW, expH),
            ViewerRenderResolution.CanvasDims(pageW, pageH, rotation, continuous: false, dpiX, dpiY, zoom));
    }

    [Fact]
    public void CanvasDims_ContinuousUsesTheCanonicalFrame()
    {
        Assert.Equal((1583, 2048), ViewerRenderResolution.CanvasDims(612, 792, 0, continuous: true, 2.0, 2.0, 3.0));
        Assert.Equal((2048, 1583), ViewerRenderResolution.CanvasDims(612, 792, 270, continuous: true, 1.0, 1.0, 1.0));
    }

    [Fact]
    public void CanvasDims_DegeneratePageGivesNoFrame()
    {
        Assert.Equal((0, 0), ViewerRenderResolution.CanvasDims(0, 792, 0, continuous: false, 1.0, 1.0, 1.0));
    }
}
