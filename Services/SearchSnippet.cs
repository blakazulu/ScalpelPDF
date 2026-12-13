namespace Scalpel.Services
{
    /// <summary>
    /// The text line a search result shows in the Read panel: the matched words with a few words
    /// of context on each side. WPF-free and unit tested (SearchSnippetTests).
    /// </summary>
    internal static class SearchSnippet
    {
        /// <summary>What marks text cut away before or after the snippet.</summary>
        public const string Ellipsis = "...";

        /// <summary>
        /// Joins <paramref name="wordCount"/> words from <paramref name="firstWord"/> of
        /// <paramref name="words"/>, with at most <paramref name="context"/> words on each side, using
        /// single spaces. A leading "... " / trailing " ..." marks words cut away. The words are
        /// kept in the order given (right-to-left text is not reordered here).
        /// <paramref name="matchStart"/> / <paramref name="matchLength"/> locate the matched words
        /// in the returned text. Out-of-range arguments are clamped; no words gives "".
        /// <paramref name="cutBefore"/> / <paramref name="cutAfter"/> say the text goes on beyond
        /// <paramref name="words"/> itself, so the ellipsis shows on that side even when every word
        /// given fits.
        /// </summary>
        public static string Around(IReadOnlyList<string> words, int firstWord, int wordCount, int context,
            out int matchStart, out int matchLength, bool cutBefore = false, bool cutAfter = false)
        {
            matchStart = 0;
            matchLength = 0;
            if (words is null || words.Count == 0) return "";

            int first = Math.Max(0, Math.Min(firstWord, words.Count - 1));
            int last = Math.Max(first, Math.Min(words.Count - 1, first + Math.Max(1, wordCount) - 1));
            context = Math.Max(0, context);
            int from = Math.Max(0, first - context);
            int to = Math.Min(words.Count - 1, last + context);

            var sb = new System.Text.StringBuilder();
            if (from > 0 || cutBefore) sb.Append(Ellipsis).Append(' ');
            for (int i = from; i <= to; i++)
            {
                if (i > from) sb.Append(' ');
                if (i == first) matchStart = sb.Length;
                sb.Append(words[i] ?? "");
                if (i == last) matchLength = sb.Length - matchStart;
            }
            if (to < words.Count - 1 || cutAfter) sb.Append(' ').Append(Ellipsis);
            return sb.ToString();
        }
    }
}
