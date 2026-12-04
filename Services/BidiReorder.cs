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
            try
            {
                bool rtl = ContainsRtl(string.Concat(words.Select(w => w.Text)));
                if (!rtl)
                    return string.Join(" ", words.OrderBy(w => w.Left).Select(w => w.Text));

                // Walking right-to-left is right for the RTL words, but a run of consecutive LTR
                // words ("hello world" inside a Hebrew line) is laid out left-to-right as a block,
                // so the run must be put back in its own order: "שלום hello world", not
                // "שלום world hello". Only words with a strong LTR character (a Latin letter or a
                // digit) form such a run; neutral words like "/" or "-" separate runs and keep
                // their place in the RTL flow (reversed and bracket-mirrored, as ToVisual wrote them).
                // A number that follows Hebrew (or starts the line) is its own level-2 run, so
                // "שלום 12 34" is laid out as [34][12][שלום]: numbers only join a block once a word
                // with a letter is in it (W7: digits after a Latin letter are Latin).
                var desc = words.OrderByDescending(w => w.Left).Select(w => w.Text).ToList();
                var output = new List<string>(desc.Count);
                for (int i = 0; i < desc.Count;)
                {
                    if (!IsStrongLtr(desc[i])) { output.Add(ReverseMirror(desc[i])); i++; continue; }
                    int j = i;
                    while (j < desc.Count && IsStrongLtr(desc[j])) j++;
                    // The stretch desc[i..j) read left to right (visual order), split into level-2
                    // runs: a word with a letter opens a run that takes every word after it; a
                    // number with no such run open is a run of its own. Runs are laid out in
                    // reverse, so they are emitted last-to-first.
                    var visual = new List<string>();
                    for (int k = j - 1; k >= i; k--) visual.Add(desc[k]);
                    var groups = new List<List<string>>();
                    foreach (string w in visual)
                    {
                        if (groups.Count > 0 && HasLetter(groups[groups.Count - 1][0])) groups[groups.Count - 1].Add(w);
                        else groups.Add(new List<string> { w });
                    }
                    for (int g = groups.Count - 1; g >= 0; g--) output.AddRange(groups[g]);
                    i = j;
                }
                return string.Join(" ", output);
            }
            catch { return string.Join(" ", words.Select(w => w.Text)); }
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
        /// (the inverse of what <see cref="ToVisual"/> does to a level-1 run).</summary>
        private static string ReverseMirror(string s)
        {
            char[] a = s.ToCharArray();
            System.Array.Reverse(a);
            for (int i = 0; i < a.Length; i++) a[i] = Mirror(a[i]);
            return new string(a);
        }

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
        private static bool IsRtl(char c)
            => (c >= '\u0590' && c <= '\u05FF')
            || (c >= '\uFB1D' && c <= '\uFB4F')
            || (c >= '\u0600' && c <= '\u06FF')
            || (c >= '\u0750' && c <= '\u077F')
            || (c >= '\uFB50' && c <= '\uFDFF')
            || (c >= '\uFE70' && c <= '\uFEFF');
    }
}
