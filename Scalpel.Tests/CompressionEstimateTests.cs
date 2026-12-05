using System.IO;
using System.Threading;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

public class CompressionEstimateTests
{
    [Fact]
    public void PickSamplePages_SmallDocTakesAll() =>
        Assert.Equal(new[] { 0, 1 }, CompressionEstimate.PickSamplePages(2));

    [Fact]
    public void PickSamplePages_SpreadsFirstMiddleLast() =>
        Assert.Equal(new[] { 0, 5, 9 }, CompressionEstimate.PickSamplePages(10));

    [Fact]
    public void PickSamplePages_SinglePage() =>
        Assert.Equal(new[] { 0 }, CompressionEstimate.PickSamplePages(1));

    [Fact]
    public void Extrapolate_ScalesLinearly() =>
        Assert.Equal(1_200_000L, CompressionEstimate.Extrapolate(300_000, 3, 12));

    [Fact]
    public void Extrapolate_ZeroSampled_ReturnsZero() =>
        Assert.Equal(0L, CompressionEstimate.Extrapolate(300_000, 0, 12));

    [Fact]
    public void WillGrow_FlagsLargerEstimate()
    {
        Assert.True(CompressionEstimate.WillGrow(100, 101));
        Assert.False(CompressionEstimate.WillGrow(100, 100));
        Assert.False(CompressionEstimate.WillGrow(100, 50));
    }

    [Fact]
    public void ShrinkLevels_MapToExistingOptions()
    {
        Assert.Equal(30, ShrinkLevels.ToOptions(ShrinkLevel.Small).JpegQuality);
        Assert.Equal(50, ShrinkLevels.ToOptions(ShrinkLevel.Balanced).JpegQuality);
        Assert.Equal(75, ShrinkLevels.ToOptions(ShrinkLevel.LightTouch).JpegQuality);
    }

    [Theory]
    [InlineData(1000, 250, 75)]
    [InlineData(1000, 1000, 0)]
    [InlineData(1000, 1200, -20)]
    [InlineData(3, 2, 33)]
    [InlineData(0, 500, 0)]
    public void PercentSaved_PositiveWhenSmaller(long before, long after, int expected) =>
        Assert.Equal(expected, CompressionEstimate.PercentSaved(before, after));

    // Ruling R15: a compression result that is larger than the document is not applied.
    [Theory]
    [InlineData(1000, 400, true)]
    [InlineData(1000, 1000, true)]    // not larger: applied (the Done step says "about the same size")
    [InlineData(1000, 1001, false)]   // larger: thrown away, nothing changes
    [InlineData(0, 500, true)]        // the size before is unknown: applied, as before R15
    [InlineData(1000, 0, false)]      // an empty output is never applied
    public void ShouldApply_OnlyWhenNotLarger(long before, long after, bool expected) =>
        Assert.Equal(expected, CompressionEstimate.ShouldApply(before, after));

    // An empty output is a failed run (reported as an error), not a "not smaller" result.
    [Theory]
    [InlineData(1000, 400, CompressionCheck.Apply)]
    [InlineData(1000, 1000, CompressionCheck.Apply)]
    [InlineData(0, 500, CompressionCheck.Apply)]
    [InlineData(1000, 1001, CompressionCheck.Larger)]
    [InlineData(1000, 0, CompressionCheck.Empty)]
    [InlineData(0, 0, CompressionCheck.Empty)]
    [InlineData(1000, -1, CompressionCheck.Empty)]
    public void Check_EmptyOutputIsAFailureNotLarger(long before, long after, CompressionCheck expected) =>
        Assert.Equal(expected, CompressionEstimate.Check(before, after));

    [Theory]
    [InlineData(1000, 400, SizeChange.Smaller)]
    [InlineData(1000, 990, SizeChange.Smaller)]     // exactly 1% smaller
    [InlineData(1000, 995, SizeChange.AboutSame)]   // under 1%: not "0% smaller"
    [InlineData(1000, 1000, SizeChange.AboutSame)]  // equal: no misleading "About X"
    [InlineData(1000, 1001, SizeChange.Larger)]
    public void Classify_SmallerAboutTheSameOrLarger(long before, long after, SizeChange expected) =>
        Assert.Equal(expected, CompressionEstimate.Classify(before, after));
}

/// <summary>The background size estimate and the run's cancellation, against a fake rasterizer.</summary>
[Collection("FontResolver")]
public class CompressionEstimateRunTests
{
    private sealed class CountingRasterizer(int pages) : IPageRasterizer
    {
        public readonly List<int> Rendered = [];
        public int PageCount => pages;
        public (double widthPt, double heightPt) PageSizePt(int pageIndex) => (612, 792);
        public RasterPage RenderPage(int pageIndex)
        {
            Rendered.Add(pageIndex);
            return new RasterPage(PdfRasterToolsTests.MakeJpeg(400, 520, 95), 400, 520);
        }
    }

    private static string MakeTemp() =>
        Path.Combine(Path.GetTempPath(), $"scalpel_estimate_{Guid.NewGuid():N}.pdf");

    private static void Release(string p)
    {
        try { File.Delete(p); } catch { }
    }

    [Fact]
    public void SampledRasterizer_MapsAndRendersEachSampleOnce()
    {
        var source = new CountingRasterizer(10);
        var sampled = new SampledPageRasterizer(source, [0, 5, 9]);
        Assert.Equal(3, sampled.PageCount);
        for (int pass = 0; pass < 3; pass++)
            for (int i = 0; i < sampled.PageCount; i++) sampled.RenderPage(i);
        Assert.Equal([0, 5, 9], source.Rendered.ToArray());
    }

    [Fact]
    public void EstimateAll_GivesEveryLevelSmallestForSmall()
    {
        PdfFontResolver.Install();
        var source = new CountingRasterizer(10);
        var est = CompressionEstimate.EstimateAll(source, MakeTemp, Release);

        Assert.Equal(3, est.Count);
        Assert.True(est[ShrinkLevel.Small] > 0);
        Assert.True(est[ShrinkLevel.Small] < est[ShrinkLevel.Balanced], $"{est[ShrinkLevel.Small]} vs {est[ShrinkLevel.Balanced]}");
        Assert.True(est[ShrinkLevel.Balanced] < est[ShrinkLevel.LightTouch], $"{est[ShrinkLevel.Balanced]} vs {est[ShrinkLevel.LightTouch]}");
        // Three sample pages (first, middle, last), each rendered once for all three levels.
        Assert.Equal([0, 5, 9], source.Rendered.ToArray());
    }

    [Fact]
    public void EstimateAll_ScalesTheSampleToTheWholeDocument()
    {
        PdfFontResolver.Install();
        var three = CompressionEstimate.EstimateAll(new CountingRasterizer(3), MakeTemp, Release);
        var thirty = CompressionEstimate.EstimateAll(new CountingRasterizer(30), MakeTemp, Release);
        // Same pages, ten times as many: about ten times the size.
        double ratio = (double)thirty[ShrinkLevel.Balanced] / three[ShrinkLevel.Balanced];
        Assert.InRange(ratio, 9.5, 10.5);
    }

    [Fact]
    public void EstimateAll_ReleasesItsTempFiles()
    {
        PdfFontResolver.Install();
        var made = new List<string>();
        CompressionEstimate.EstimateAll(new CountingRasterizer(2),
            () => { var p = MakeTemp(); made.Add(p); return p; }, Release);
        Assert.Equal(3, made.Count);
        Assert.All(made, p => Assert.False(File.Exists(p)));
    }

    [Fact]
    public void EstimateAll_StopsWhenCancelled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var source = new CountingRasterizer(5);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            CompressionEstimate.EstimateAll(source, MakeTemp, Release, cts.Token));
        Assert.Empty(source.Rendered);
    }

    [Fact]
    public void EstimateAll_EmptyDocumentGivesNothing()
    {
        var est = CompressionEstimate.EstimateAll(new CountingRasterizer(0), MakeTemp, Release);
        Assert.Empty(est);
    }

    [Fact]
    public void CancellableRasterizer_PassesThroughUntilCancelled()
    {
        using var cts = new CancellationTokenSource();
        var source = new CountingRasterizer(4);
        var r = new CancellablePageRasterizer(source, cts.Token);
        Assert.Equal(4, r.PageCount);
        Assert.Equal((612d, 792d), r.PageSizePt(1));
        r.RenderPage(0);
        r.RenderPage(1);
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => r.RenderPage(2));
        Assert.Equal([0, 1], source.Rendered.ToArray());
    }
}
