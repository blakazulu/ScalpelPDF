using System.IO;
using System.Threading;

namespace Scalpel.Services
{
    /// <summary>Levels offered by the "Make it smaller" wizard.</summary>
    public enum ShrinkLevel { Small, Balanced, LightTouch }

    /// <summary>How a compressed size compares with the size before (see <see cref="CompressionEstimate.Classify"/>).</summary>
    public enum SizeChange { Smaller, AboutSame, Larger }

    /// <summary>The verdict on a finished compression (see <see cref="CompressionEstimate.Check"/>).</summary>
    public enum CompressionCheck { Apply, Larger, Empty }

    public static class ShrinkLevels
    {
        public static CompressionOptions ToOptions(ShrinkLevel level) => level switch
        {
            ShrinkLevel.Small => CompressionOptions.High,
            ShrinkLevel.Balanced => CompressionOptions.Medium,
            _ => CompressionOptions.Low,
        };
    }

    /// <summary>Pure math for the size estimate: compress a few sample pages, scale up.</summary>
    public static class CompressionEstimate
    {
        /// <summary>All pages when few, else first, middle, last (distinct, ascending).</summary>
        public static int[] PickSamplePages(int totalPages, int maxSamples = 3)
        {
            if (totalPages <= 0 || maxSamples <= 0) return [];
            if (totalPages <= maxSamples) return Enumerable.Range(0, totalPages).ToArray();
            if (maxSamples == 1) return [0];
            if (maxSamples == 2) return [0, totalPages - 1];
            return [0, totalPages / 2, totalPages - 1];
        }

        /// <summary>
        /// sampleOutputBytes * totalPages / sampledPages in long math (multiply first).
        /// Safe while sampleOutputBytes * totalPages &lt; 9.2e18, e.g. 10 GB x 10k pages = 1e14.
        /// </summary>
        public static long Extrapolate(long sampleOutputBytes, int sampledPages, int totalPages)
        {
            if (sampledPages <= 0 || totalPages <= 0 || sampleOutputBytes <= 0) return 0;
            return sampleOutputBytes * totalPages / sampledPages;
        }

        public static bool WillGrow(long currentBytes, long estimatedBytes) => estimatedBytes > currentBytes;

        /// <summary>Whole percent saved: positive when <paramref name="afterBytes"/> is smaller, negative when it grew, 0 with no "before".</summary>
        public static int PercentSaved(long beforeBytes, long afterBytes)
        {
            if (beforeBytes <= 0) return 0;
            return (int)Math.Round(100.0 * (beforeBytes - afterBytes) / beforeBytes, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Ruling R15: whether a compression result replaces the document. A result larger than
        /// the document is thrown away; an empty one never applies. With no known size before
        /// (0), the result applies, as it always did.
        /// </summary>
        public static bool ShouldApply(long beforeBytes, long afterBytes) =>
            Check(beforeBytes, afterBytes) == CompressionCheck.Apply;

        /// <summary>
        /// What to do with a finished compression: apply it, keep the document because the result
        /// is larger (ruling R15, information for the user), or report a failure because the result
        /// is empty (an empty file is a broken run, not a "not smaller" result).
        /// </summary>
        public static CompressionCheck Check(long beforeBytes, long afterBytes)
        {
            if (afterBytes <= 0) return CompressionCheck.Empty;
            if (beforeBytes > 0 && afterBytes > beforeBytes) return CompressionCheck.Larger;
            return CompressionCheck.Apply;
        }

        /// <summary>
        /// Larger when <paramref name="afterBytes"/> is bigger; about the same when it saves under
        /// 1% (so nothing says "0% smaller" or "About X" for no gain); else smaller. An unknown
        /// size before (0) counts as smaller.
        /// </summary>
        public static SizeChange Classify(long beforeBytes, long afterBytes)
        {
            if (beforeBytes <= 0) return SizeChange.Smaller;
            if (afterBytes > beforeBytes) return SizeChange.Larger;
            return (beforeBytes - afterBytes) * 100 < beforeBytes ? SizeChange.AboutSame : SizeChange.Smaller;
        }

        /// <summary>The levels in the order the wizard offers them.</summary>
        public static readonly ShrinkLevel[] Levels = [ShrinkLevel.Small, ShrinkLevel.Balanced, ShrinkLevel.LightTouch];

        /// <summary>
        /// Estimated output size of each level for the whole document behind <paramref name="source"/>:
        /// its sample pages (<see cref="PickSamplePages"/>) are rendered once, compressed with each
        /// level's options into a temp file, measured and scaled up (<see cref="Extrapolate"/>).
        /// Each temp file comes from <paramref name="makeTempPath"/> and is handed back to
        /// <paramref name="releaseTempPath"/> as soon as it is measured. Checks
        /// <paramref name="ct"/> before every page render and every level (throws
        /// <see cref="OperationCanceledException"/>). An empty document gives an empty result.
        /// </summary>
        public static IReadOnlyDictionary<ShrinkLevel, long> EstimateAll(IPageRasterizer source,
            Func<string> makeTempPath, Action<string> releaseTempPath, CancellationToken ct = default)
        {
            if (source is null) throw new ArgumentNullException(nameof(source));
            ct.ThrowIfCancellationRequested();
            var result = new Dictionary<ShrinkLevel, long>();
            int total = source.PageCount;
            var samples = PickSamplePages(total);
            if (samples.Length == 0) return result;

            var sampled = new SampledPageRasterizer(source, samples, ct);
            foreach (var level in Levels)
            {
                ct.ThrowIfCancellationRequested();
                string temp = makeTempPath();
                try
                {
                    PdfCompressionService.Compress(sampled, ShrinkLevels.ToOptions(level), temp);
                    long bytes = new FileInfo(temp).Length;
                    result[level] = Extrapolate(bytes, samples.Length, total);
                }
                finally { releaseTempPath(temp); }
            }
            return result;
        }
    }

    /// <summary>
    /// A few pages of another rasterizer, seen as a document of their own: page i is
    /// <c>pages[i]</c> of the source. Each is rendered at most once and kept, so compressing the
    /// same sample at several levels pays for the render only once. Checks the token before a render.
    /// </summary>
    public sealed class SampledPageRasterizer(IPageRasterizer source, IReadOnlyList<int> pages, CancellationToken ct = default) : IPageRasterizer
    {
        private readonly Dictionary<int, RasterPage> _rendered = [];

        public int PageCount => pages.Count;

        public (double widthPt, double heightPt) PageSizePt(int pageIndex) => source.PageSizePt(pages[pageIndex]);

        public RasterPage RenderPage(int pageIndex)
        {
            if (_rendered.TryGetValue(pageIndex, out var page)) return page;
            ct.ThrowIfCancellationRequested();
            page = source.RenderPage(pages[pageIndex]);
            _rendered[pageIndex] = page;
            return page;
        }
    }

    /// <summary>Passes every call through to <paramref name="source"/>, but throws
    /// <see cref="OperationCanceledException"/> before a page render once <paramref name="ct"/> is cancelled.</summary>
    public sealed class CancellablePageRasterizer(IPageRasterizer source, CancellationToken ct) : IPageRasterizer
    {
        public int PageCount => source.PageCount;

        public (double widthPt, double heightPt) PageSizePt(int pageIndex) => source.PageSizePt(pageIndex);

        public RasterPage RenderPage(int pageIndex)
        {
            ct.ThrowIfCancellationRequested();
            return source.RenderPage(pageIndex);
        }
    }
}
