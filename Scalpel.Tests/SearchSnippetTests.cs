using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    /// <summary>The search result line of the Read panel (Services/SearchSnippet.cs).</summary>
    public class SearchSnippetTests
    {
        private static readonly string[] Ten = ["a", "b", "c", "d", "e", "f", "g", "h", "i", "j"];

        [Fact]
        public void Around_MiddleOfText_AddsEllipsesBothSides()
        {
            string s = SearchSnippet.Around(Ten, 5, 1, 2, out _, out _);
            Assert.Equal("... d e f g h ...", s);
        }

        [Fact]
        public void Around_AtStart_NoLeadingEllipsis()
        {
            string s = SearchSnippet.Around(Ten, 0, 1, 2, out _, out _);
            Assert.Equal("a b c ...", s);
        }

        [Fact]
        public void Around_AtEnd_NoTrailingEllipsis()
        {
            string s = SearchSnippet.Around(Ten, 9, 1, 2, out _, out _);
            Assert.Equal("... h i j", s);
        }

        [Fact]
        public void Around_WholeTextFits_NoEllipsis()
        {
            string s = SearchSnippet.Around(["one", "two", "three"], 1, 1, 5, out _, out _);
            Assert.Equal("one two three", s);
        }

        [Fact]
        public void Around_MatchOffsets_PointAtMatch()
        {
            string s = SearchSnippet.Around(Ten, 5, 2, 2, out int start, out int length);
            Assert.Equal("f g", s.Substring(start, length));

            string first = SearchSnippet.Around(["Hello", "world", "again"], 0, 1, 1, out int s0, out int l0);
            Assert.Equal("Hello", first.Substring(s0, l0));
            Assert.Equal(0, s0);
        }

        [Fact]
        public void Around_HebrewWords_KeepsGivenOrder()
        {
            // Words as PdfPig handed them over; Around must not reorder them (any bidi work
            // happens before or after, never inside the snippet helper).
            string[] words = ["שלום", "עולם", "טוב", "מאוד"];
            string s = SearchSnippet.Around(words, 1, 1, 1, out int start, out int length);
            Assert.Equal(words[0] + " " + words[1] + " " + words[2] + " ...", s);
            Assert.Equal(words[1], s.Substring(start, length));
        }

        [Fact]
        public void Around_CutFlags_AddEllipsesEvenWhenEveryWordFits_OffsetsStillRight()
        {
            string s = SearchSnippet.Around(["one", "two", "three"], 1, 1, 5, out int start, out int length,
                cutBefore: true, cutAfter: true);
            Assert.Equal("... one two three ...", s);
            Assert.Equal("two", s.Substring(start, length));
        }

        [Fact]
        public void Around_OutOfRange_ClampsInsteadOfThrowing()
        {
            string s = SearchSnippet.Around(Ten, 8, 5, 1, out int start, out int length);
            Assert.Equal("... h i j", s);
            Assert.Equal("i j", s.Substring(start, length));
            Assert.Equal("", SearchSnippet.Around([], 0, 1, 3, out _, out _));
        }
    }
}
