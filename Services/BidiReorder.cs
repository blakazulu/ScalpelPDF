using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Scalpel.Services
{
    /// <summary>
    /// Bidi reorderer: converts a logical-order string to the visual (left-to-right glyph)
    /// order PdfSharpCore's DrawString needs, and rebuilds a logical line from extracted words.
    /// Implements the UAX #9 rules that matter for Hebrew/Arabic text with numbers, Latin words
    /// and brackets (see <see cref="ToVisual"/>). Not a complete UBA: the paragraph direction is
    /// always RTL when any RTL character is present (no P2/P3 first-strong detection), and
    /// paired-bracket resolution (N0), the Arabic-letter/Arabic-number distinction (AL/AN),
    /// nonspacing marks (L3), embeddings and directional marks are not handled.
    /// Pure and defensive: never throws.
    /// </summary>
    public static class BidiReorder
    {
        public static bool ContainsRtl(string? s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (char c in s!) if (IsRtl(c)) return true;
            return false;
        }

        /// <summary>
        /// Reconstructs a single LOGICAL-order line from words as a PDF text extractor (PdfPig)
        /// returns them: words ordered left-to-right by x, and each word's characters in VISUAL
        /// order. For a Hebrew/Arabic line both axes are flipped from logical — the logical-first
        /// word sits at the largest x, and within a word the logical-first letter is the rightmost.
        /// So for an RTL line we walk words right-to-left AND reverse each RTL word's characters;
        /// LTR words/numbers keep their order. An LTR line is returned left-to-right unchanged.
        /// Pure and defensive: never throws.
        /// </summary>
        public static string JoinWordsLogical(IReadOnlyList<(string Text, double Left)> words)
        {
            if (words is null || words.Count == 0) return "";
            try { return string.Join(" ", OrderWordsLogical(words).Select(w => w.Text)); }
            catch { return string.Join(" ", words.Select(w => w.Text)); }
        }

        /// <summary>
        /// The words of <see cref="JoinWordsLogical"/> in logical order, each with the index it had in
        /// <paramref name="words"/> and its logical text (an RTL word's letters put back in reading
        /// order), so a caller can still tell which input word went where (the Read panel's search
        /// snippet marks its match this way). Pure and defensive: never throws; on a failure the
        /// words come back in their given order.
        /// </summary>
        public static List<(int Index, string Text)> OrderWordsLogical(IReadOnlyList<(string Text, double Left)> words)
            => OrderWordsLogical(words, rtlBase: true);

        /// <summary>
        /// <see cref="OrderWordsLogical(IReadOnlyList{ValueTuple{string, double}})"/> with the line's
        /// base direction given. With <paramref name="rtlBase"/> false (a mostly-English line holding
        /// a Hebrew word or two) the words read left to right, and only each run of RTL words (with
        /// any neutral or number words between them) is put back in reading order and its words'
        /// letters reversed. A line without RTL text is always read left to right. Never throws.
        /// </summary>
        public static List<(int Index, string Text)> OrderWordsLogical(IReadOnlyList<(string Text, double Left)> words, bool rtlBase)
        {
            var result = new List<(int Index, string Text)>();
            if (words is null || words.Count == 0) return result;
            try
            {
                bool rtl = ContainsRtl(string.Concat(words.Select(w => w.Text)));
                if (!rtl)
                    return Enumerable.Range(0, words.Count).OrderBy(i => words[i].Left)
                        .Select(i => (i, words[i].Text)).ToList();
                if (!rtlBase)
                {
                    var asc = Enumerable.Range(0, words.Count).OrderBy(i => words[i].Left).ToList();
                    for (int i = 0; i < asc.Count;)
                    {
                        if (!ContainsRtl(words[asc[i]].Text)) { result.Add((asc[i], words[asc[i]].Text)); i++; continue; }
                        // The RTL run: from this RTL word to the last RTL word reached through
                        // RTL, neutral or number words (no Latin letters in between).
                        int end = i;
                        for (int j = i + 1; j < asc.Count; j++)
                        {
                            string t = words[asc[j]].Text;
                            if (ContainsRtl(t)) { end = j; continue; }
                            if (HasLetter(t)) break;
                        }
                        for (int k = end; k >= i; k--)
                        {
                            string t = words[asc[k]].Text;
                            result.Add((asc[k], IsStrongLtr(t) ? t : ReverseMirror(t)));
                        }
                        i = end + 1;
                    }
                    return result;
                }

                // Walking right-to-left is right for the RTL words, but a run of consecutive LTR
                // words ("hello world" inside a Hebrew line) is laid out left-to-right as a block,
                // so the run must be put back in its own order: "שלום hello world", not
                // "שלום world hello". Only words with a strong LTR character (a Latin letter or a
                // digit) form such a run; neutral words like "/" or "-" separate runs and keep
                // their place in the RTL flow (reversed and bracket-mirrored, as ToVisual wrote them).
                // A number that follows Hebrew (or starts the line) is its own level-2 run, so
                // "שלום 12 34" is laid out as [34][12][שלום]: numbers only join a block once a word
                // with a letter is in it (W7: digits after a Latin letter are Latin).
                var desc = Enumerable.Range(0, words.Count).OrderByDescending(i => words[i].Left).ToList();
                string TextOf(int index) => words[index].Text;
                for (int i = 0; i < desc.Count;)
                {
                    if (!IsStrongLtr(TextOf(desc[i]))) { result.Add((desc[i], ReverseMirror(TextOf(desc[i])))); i++; continue; }
                    int j = i;
                    while (j < desc.Count && IsStrongLtr(TextOf(desc[j]))) j++;
                    // The stretch desc[i..j) read left to right (visual order), split into level-2
                    // runs: a word with a letter opens a run that takes every word after it; a
                    // number with no such run open is a run of its own. Runs are laid out in
                    // reverse, so they are emitted last-to-first.
                    var visual = new List<int>();
                    for (int k = j - 1; k >= i; k--) visual.Add(desc[k]);
                    var groups = new List<List<int>>();
                    foreach (int w in visual)
                    {
                        if (groups.Count > 0 && HasLetter(TextOf(groups[groups.Count - 1][0]))) groups[groups.Count - 1].Add(w);
                        else groups.Add(new List<int> { w });
                    }
                    for (int g = groups.Count - 1; g >= 0; g--)
                        foreach (int w in groups[g]) result.Add((w, TextOf(w)));
                    i = j;
                }
                return result;
            }
            catch { return Enumerable.Range(0, words.Count).Select(i => (i, words[i].Text)).ToList(); }
        }

        /// <summary>A word with no RTL letters and at least one Latin-style letter or digit.</summary>
        private static bool IsStrongLtr(string s)
        {
            if (string.IsNullOrEmpty(s) || ContainsRtl(s)) return false;
            foreach (char c in s) if (char.IsLetterOrDigit(c)) return true;
            return false;
        }

        private static bool HasLetter(string s)
        {
            foreach (char c in s) if (char.IsLetter(c)) return true;
            return false;
        }

        /// <summary>Visual word -> logical word: reverse the characters and un-mirror brackets
        /// (the inverse of what <see cref="ToVisual"/> does to a level-1 run). A run of Latin
        /// letters or digits inside the word (with a single number separator such as '.' or '-'
        /// between two of them, as W4/N1 keep it) is laid out left to right, so it keeps its own
        /// order: the visual "2026-ב" reads "ב-2026", not "ב-6202".</summary>
        internal static string ReverseMirror(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            // Units in visual order: an LTR run as one unit, every other character on its own.
            var units = new List<string>();
            int i = 0;
            while (i < s.Length)
            {
                if (!IsLtrChar(s[i])) { units.Add(Mirror(s[i]).ToString()); i++; continue; }
                int j = i + 1;
                while (j < s.Length)
                {
                    if (IsLtrChar(s[j])) { j++; continue; }
                    if (j + 1 < s.Length && IsInRunSeparator(s[j]) && IsLtrChar(s[j + 1])) { j += 2; continue; }
                    break;
                }
                units.Add(s.Substring(i, j - i));
                i = j;
            }
            units.Reverse();
            return string.Concat(units);
        }

        /// <summary>A letter or digit of a left-to-right script (Latin, Cyrillic, digits...).</summary>
        private static bool IsLtrChar(char c) => char.IsLetterOrDigit(c) && !IsRtl(c);

        private static bool IsInRunSeparator(char c) => c is '.' or ',' or ':' or '/' or '-' or '+';

        /// <summary>
        /// Logical -> visual (left-to-right glyph) order for an RTL paragraph, following the
        /// UAX #9 rules that matter for Hebrew/Arabic text with numbers, Latin words and brackets:
        /// W4/W5 (a separator or currency/percent sign inside a number stays with it), W7 (digits
        /// after a Latin letter are Latin), N1/N2 (neutrals between like directions take that
        /// direction, else the base RTL; a digit counts as RTL for this), I1/I2 (levels), L2
        /// (reverse by level) and L4 (brackets at an odd level are mirrored).
        /// </summary>
        public static string ToVisual(string? logical)
        {
            if (string.IsNullOrEmpty(logical)) return logical ?? "";
            try
            {
                if (!ContainsRtl(logical)) return logical!;
                int n = logical!.Length;

                // Types: 'R' RTL letter, 'L' other letter, 'E' digit (EN), 'N' neutral.
                char[] t = new char[n];
                for (int i = 0; i < n; i++)
                {
                    char c = logical[i];
                    if (IsRtl(c)) t[i] = 'R';
                    else if (char.IsDigit(c)) t[i] = 'E';
                    else if (char.IsLetter(c)) t[i] = 'L';
                    else t[i] = 'N';
                }

                // W4: a lone separator between two digits belongs to the number.
                for (int i = 1; i < n - 1; i++)
                    if (t[i] == 'N' && t[i - 1] == 'E' && t[i + 1] == 'E' && IsNumberSeparator(logical[i]))
                        t[i] = 'E';
                // W5: currency/percent signs next to a digit belong to the number.
                for (int i = 0; i < n; i++)
                {
                    if (t[i] != 'N' || !IsNumberTerminator(logical[i])) continue;
                    int a = i, z = i;
                    while (z + 1 < n && t[z + 1] == 'N' && IsNumberTerminator(logical[z + 1])) z++;
                    bool touches = (a > 0 && t[a - 1] == 'E') || (z + 1 < n && t[z + 1] == 'E');
                    if (touches) for (int k = a; k <= z; k++) t[k] = 'E';
                    i = z;
                }
                // W7: a digit whose nearest strong letter before it is Latin is Latin (start = RTL).
                char lastStrong = 'R';
                for (int i = 0; i < n; i++)
                {
                    if (t[i] == 'R' || t[i] == 'L') lastStrong = t[i];
                    else if (t[i] == 'E' && lastStrong == 'L') t[i] = 'L';
                }

                // N1/N2: a run of neutrals takes the direction both neighbours share (digits count
                // as RTL; text edges count as the RTL base), otherwise the base direction.
                int[] level = new int[n];
                for (int i = 0; i < n; i++)
                {
                    if (t[i] == 'R') level[i] = 1;
                    else if (t[i] == 'L' || t[i] == 'E') level[i] = 2;
                }
                for (int i = 0; i < n;)
                {
                    if (t[i] != 'N') { i++; continue; }
                    int z = i;
                    while (z + 1 < n && t[z + 1] == 'N') z++;
                    char before = i == 0 ? 'R' : (t[i - 1] == 'L' ? 'L' : 'R');
                    char after = z == n - 1 ? 'R' : (t[z + 1] == 'L' ? 'L' : 'R');
                    int lv = before == after && before == 'L' ? 2 : 1;
                    for (int k = i; k <= z; k++) level[k] = lv;
                    i = z + 1;
                }

                // L2: from the highest level down to level 1, reverse every run at or above it.
                int[] order = new int[n];
                for (int i = 0; i < n; i++) order[i] = i;
                int max = 0;
                foreach (int lv in level) if (lv > max) max = lv;
                for (int lv = max; lv >= 1; lv--)
                {
                    for (int i = 0; i < n;)
                    {
                        if (level[order[i]] < lv) { i++; continue; }
                        int z = i;
                        while (z + 1 < n && level[order[z + 1]] >= lv) z++;
                        System.Array.Reverse(order, i, z - i + 1);
                        i = z + 1;
                    }
                }

                var sb = new StringBuilder(n);
                foreach (int idx in order)
                {
                    char c = logical[idx];
                    sb.Append(level[idx] % 2 == 1 ? Mirror(c) : c);   // L4
                }
                return sb.ToString();
            }
            catch { return logical!; }
        }

        private static bool IsNumberSeparator(char c) => c is ',' or '.' or ':' or '/' or '+' or '-' or ' ';

        private static bool IsNumberTerminator(char c)
            => c is '#' or '$' or '%' or '¢' or '£' or '¤' or '¥' or '°' or '±'
                or '₪' or '€' or '‰';

        /// <summary>The mirrored glyph for a paired bracket (rule L4); other characters unchanged.</summary>
        private static char Mirror(char c) => c switch
        {
            '(' => ')', ')' => '(',
            '[' => ']', ']' => '[',
            '{' => '}', '}' => '{',
            '<' => '>', '>' => '<',
            '«' => '»', '»' => '«',
            _ => c,
        };

        // RTL scripts: Hebrew (U+0590-05FF) + Hebrew presentation forms (U+FB1D-FB4F);
        // Arabic (U+0600-06FF), Arabic Supplement (U+0750-077F), and Arabic presentation
        // forms A (U+FB50-FDFF) and B (U+FE70-FEFF). Latin digits/letters are not RTL.
        public static bool IsRtl(char c)
            => (c >= '\u0590' && c <= '\u05FF')
            || (c >= '\uFB1D' && c <= '\uFB4F')
            || (c >= '\u0600' && c <= '\u06FF')
            || (c >= '\u0750' && c <= '\u077F')
            || (c >= '\uFB50' && c <= '\uFDFF')
            || (c >= '\uFE70' && c <= '\uFEFF');
    }
}
