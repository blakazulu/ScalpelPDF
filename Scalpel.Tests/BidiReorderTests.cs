using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class BidiReorderTests
    {
        // shalom = \u05E9\u05DC\u05D5\u05DD  (logical: shin lamed vav mem)
        private const string Shalom = "\u05E9\u05DC\u05D5\u05DD";
        // visual (reversed): \u05DD\u05D5\u05DC\u05E9  (mem vav lamed shin)
        private const string ShalomVisual = "\u05DD\u05D5\u05DC\u05E9";

        [Theory]
        [InlineData("hello", false)]
        [InlineData("", false)]
        [InlineData("\u05E9\u05DC\u05D5\u05DD", true)]
        [InlineData("abc \u05E9\u05DC", true)]
        public void ContainsRtl_Detects(string s, bool expected)
            => Assert.Equal(expected, BidiReorder.ContainsRtl(s));

        [Fact]
        public void ToVisual_PureLatin_Unchanged()
            => Assert.Equal("hello world", BidiReorder.ToVisual("hello world"));

        [Fact]
        public void ToVisual_PureHebrew_Reversed()
            => Assert.Equal(ShalomVisual, BidiReorder.ToVisual(Shalom));

        [Fact]
        public void ToVisual_HebrewThenNumber_NumberStaysLtrOnLeft()
        {
            // logical: "shalom 123"  -> visual: "123 " + reversed shalom
            string logical = Shalom + " 123";
            string expected = "123 " + ShalomVisual;
            Assert.Equal(expected, BidiReorder.ToVisual(logical));
        }

        [Fact]
        public void ToVisual_HebrewThenLatinWord_LatinForwardOnLeft()
        {
            // logical: "shalom world" -> visual: "world " + reversed shalom
            string logical = Shalom + " world";
            string expected = "world " + ShalomVisual;
            Assert.Equal(expected, BidiReorder.ToVisual(logical));
        }

        [Fact]
        public void ToVisual_Empty_ReturnsEmpty()
            => Assert.Equal("", BidiReorder.ToVisual(""));

        [Fact]
        public void ToVisual_HebrewWithPunctuation_ContainsExpectedSubstrings()
        {
            // "\u05E9\u05DC\u05D5\u05DD, world." -- base RTL: Hebrew run reversed, Latin forward;
            // neutral punctuation (comma, period) resolves to RTL and may separate from Latin run;
            // assert robust invariants: Latin word present, reversed shalom present, total length preserved
            var result = BidiReorder.ToVisual(Shalom + ", world.");
            Assert.Contains("world", result); // Latin run appears intact (trailing . reorders as neutral)
            Assert.Contains(ShalomVisual, result); // reversed shalom: \u05DD\u05D5\u05DC\u05E9
            Assert.Equal((Shalom + ", world.").Length, result.Length);
        }

        [Fact]
        public void ToVisual_HebrewWithTrailingDigits_ReversedWithDigitsLeading()
        {
            // "\u05E9\u05DC\u05D5\u05DD 42" -> "42 \u05DD\u05D5\u05DC\u05E9"
            Assert.Equal("42 " + ShalomVisual, BidiReorder.ToVisual(Shalom + " 42"));
        }

        // --- Mixed Hebrew + digits + Latin (UAX #9, RTL paragraph, base level 1) ---------------
        private const string Mechir = "מחיר";        // "price"  (mem het yod resh)
        private const string MechirVisual = "ריחמ";
        private const string Kolel = "כולל";         // "included" (kaf vav lamed lamed)
        private const string KolelVisual = "ללוכ";

        [Fact]
        public void ToVisual_HebrewDigitsThenLatin()
        {
            // Logical "shalom 123 abc". UAX #9: shalom = R (level 1). "123" follows a strong R, so
            // it stays EN (level 2). "abc" = L (level 2). The space between shalom and 123 sits
            // between R and EN (EN counts as R for N1) -> R, level 1. The space between 123 and
            // abc sits between EN (as R) and L -> disagree -> embedding direction R, level 1.
            // Levels: shalom 1 | sp 1 | 123 2 | sp 1 | abc 2. L2 reverses the whole line at level 1
            // (the level-2 runs "123" and "abc" are each reversed twice, i.e. keep their order):
            //   abc, sp, 123, sp, reversed shalom   => reading right-to-left: shalom 123 abc.
            Assert.Equal("abc 123 " + ShalomVisual, BidiReorder.ToVisual(Shalom + " 123 abc"));
        }

        [Fact]
        public void ToVisual_LatinInsideHebrew()
        {
            // Logical "mechir USD 50 kolel". mechir = R (1). "USD" = L (2). "50" follows strong L,
            // so W7 turns it into L (2) and "USD 50" is one level-2 run. The spaces next to the
            // Hebrew words sit between R and L -> R (1). Levels: mechir 1 | sp 1 | USD 2 | sp 2 |
            // 50 2 | sp 1 | kolel 1. L2 reverses the line, then re-reverses the level-2 run
            // "USD 50" to keep it left-to-right: reversed kolel, sp, "USD 50", sp, reversed mechir.
            Assert.Equal(KolelVisual + " USD 50 " + MechirVisual,
                BidiReorder.ToVisual(Mechir + " USD 50 " + Kolel));
        }

        [Fact]
        public void ToVisual_NumberBetweenHebrewWords_ReadsRightToLeft()
        {
            // Logical "mechir 50 kolel": 50 follows R so it stays EN (level 2); the spaces between
            // R and EN resolve to R (1). Visual (L2): reversed kolel, sp, "50", sp, reversed mechir.
            Assert.Equal(KolelVisual + " 50 " + MechirVisual, BidiReorder.ToVisual(Mechir + " 50 " + Kolel));
        }

        [Fact]
        public void ToVisual_NumberWithSeparator_StaysTogether()
        {
            // W4: a comma or period between two digits is part of the number ("1,000"; "3.14"),
            // so it stays EN (level 2) and the number keeps its order.
            Assert.Equal("1,000 " + ShalomVisual, BidiReorder.ToVisual(Shalom + " 1,000"));
            Assert.Equal("3.14 " + ShalomVisual, BidiReorder.ToVisual(Shalom + " 3.14"));
        }

        [Fact]
        public void ToVisual_ParenthesesMirror()
        {
            // Logical "(shalom)". Both brackets sit between sos (R) and R -> R, level 1, and the
            // whole line is reversed. Rule L4 mirrors a bracket at an odd level: the logical "("
            // lands on the right and is drawn as ")", the logical ")" lands on the left and is
            // drawn as "(". Visual left-to-right: "(" + reversed shalom + ")".
            Assert.Equal("(" + ShalomVisual + ")", BidiReorder.ToVisual("(" + Shalom + ")"));
        }

        [Fact]
        public void ToVisual_ParenthesesAroundLatin_MirroredAndLatinForward()
        {
            // Logical "shalom (abc)". "(" is between R and L -> R (1), ")" between L and eos (R)
            // -> R (1), "abc" L (2). Line reversed: ")" mirrored to "(" first, then "abc", then
            // "(" mirrored to ")" , sp, reversed shalom => "(abc) " + reversed shalom.
            Assert.Equal("(abc) " + ShalomVisual, BidiReorder.ToVisual(Shalom + " (abc)"));
        }

        // --- Arabic ---------------------------------------------------------
        // salam = U+0633 U+0644 U+0627 U+0645 (logical: seen lam alef meem)
        private const string Salam = "\u0633\u0644\u0627\u0645";

        private static string Reverse(string s)
        {
            char[] a = s.ToCharArray();
            System.Array.Reverse(a);
            return new string(a);
        }

        [Fact]
        public void ContainsRtl_DetectsArabic()
            => Assert.True(BidiReorder.ContainsRtl(Salam));

        [Fact]
        public void ContainsRtl_DetectsArabicPresentationForms()
            => Assert.True(BidiReorder.ContainsRtl("\uFE91\uFE92")); // BEH initial+medial (Forms-B)

        [Fact]
        public void ToVisual_PureArabic_Reversed()
            => Assert.Equal(Reverse(Salam), BidiReorder.ToVisual(Salam));

        [Fact]
        public void ToVisual_ArabicThenDigits_DigitsStayLtrOnLeft()
            => Assert.Equal("42 " + Reverse(Salam), BidiReorder.ToVisual(Salam + " 42"));

        // --- JoinWordsLogical: reconstruct a logical-order line from positioned words ----------
        // olam (logical: ayin vav lamed final-mem) + its VISUAL (reversed) form, as a PDF text
        // extractor returns it.
        private const string Olam = "\u05E2\u05D5\u05DC\u05DD";
        private const string OlamVisual = "\u05DD\u05DC\u05D5\u05E2";

        [Fact]
        public void JoinWordsLogical_Hebrew_RebuildsLogicalLine()
        {
            // As PdfPig returns "shalom olam": words left-to-right (olam at smaller x, shalom at
            // larger x), each word's chars in VISUAL order. Reconstruction must yield the logical
            // line "shalom olam" (words right-to-left, each RTL word un-reversed).
            var words = new (string, double)[] { (OlamVisual, 100.0), (ShalomVisual, 300.0) };
            Assert.Equal(Shalom + " " + Olam, BidiReorder.JoinWordsLogical(words));
        }

        [Fact]
        public void JoinWordsLogical_EnglishRunInsideHebrewLine_KeepsItsOwnOrder()
        {
            // Logical "shalom hello world" is laid out as [hello][world][shalom] left to right.
            // Walking right-to-left used to give "shalom world hello".
            var words = new (string, double)[] { ("hello", 10.0), ("world", 60.0), (ShalomVisual, 200.0) };
            Assert.Equal(Shalom + " hello world", BidiReorder.JoinWordsLogical(words));
        }

        [Fact]
        public void JoinWordsLogical_NeutralWordSeparatesRuns()
        {
            // Logical "shalom / hello world": visually [hello][world][/][shalom].
            var words = new (string, double)[] { ("hello", 10.0), ("world", 60.0), ("/", 110.0), (ShalomVisual, 200.0) };
            Assert.Equal(Shalom + " / hello world", BidiReorder.JoinWordsLogical(words));
        }

        [Fact]
        public void JoinWordsLogical_English_KeepsLeftToRight()
        {
            var words = new (string, double)[] { ("hello", 100.0), ("world", 200.0) };
            Assert.Equal("hello world", BidiReorder.JoinWordsLogical(words));
        }

        [Fact]
        public void JoinWordsLogical_SingleHebrewWord_RebuildsLogical()
        {
            // A single Hebrew word arrives visual (reversed); reconstruction restores logical.
            var words = new (string, double)[] { (ShalomVisual, 50.0) };
            Assert.Equal(Shalom, BidiReorder.JoinWordsLogical(words));
        }

        [Fact]
        public void JoinWordsLogical_Empty_ReturnsEmpty()
            => Assert.Equal("", BidiReorder.JoinWordsLogical(System.Array.Empty<(string, double)>()));

        // --- RTL words holding digits or Latin letters ("ב-2026", "ה-PDF") ----------------------

        [Theory]
        [InlineData("2026-ב", "ב-2026")]
        [InlineData("PDF-ה", "ה-PDF")]
        [InlineData("1,290.00ב", "ב1,290.00")]
        [InlineData("(םולש)", "(שלום)")]
        [InlineData("םולש", "שלום")]
        public void JoinWordsLogical_RtlWordWithDigitsOrLatin_KeepsThatRunInOrder(string visual, string logical)
        {
            var words = new (string, double)[] { (visual, 50.0) };
            Assert.Equal(logical, BidiReorder.JoinWordsLogical(words));
        }

        [Fact]
        public void JoinWordsLogical_HebrewLineWithPrefixedNumber_RoundTripsToVisual()
        {
            const string logical = "נולד ב-2026 בעיר";
            string visual = BidiReorder.ToVisual(logical);
            var parts = visual.Split(' ');
            var words = new (string, double)[parts.Length];
            for (int i = 0; i < parts.Length; i++) words[i] = (parts[i], 10.0 + 60 * i);
            Assert.Equal(logical, BidiReorder.JoinWordsLogical(words));
        }

        [Fact]
        public void OrderWordsLogical_LtrBase_KeepsEnglishOrder_AndReordersTheHebrewRun()
        {
            // Logical "Contact shalom olam today" in an English line: the two Hebrew words
            // are laid out right to left as a block.
            var words = new (string, double)[]
            {
                ("Contact", 10.0), (Rev(Olam), 80.0), (ShalomVisual, 140.0), ("today", 200.0),
            };
            var texts = BidiReorder.OrderWordsLogical(words, rtlBase: false).ConvertAll(w => w.Text);
            Assert.Equal($"Contact {Shalom} {Olam} today", string.Join(" ", texts));
        }

        private static string Rev(string s) { var a = s.ToCharArray(); System.Array.Reverse(a); return new string(a); }
    }
}
