using System.Collections.Generic;
using System.Linq;

namespace Scalpel.Services
{
    /// <summary>
    /// The page grid's click selection, WPF-free: a plain click selects that page only, Ctrl+click
    /// toggles it, Shift+click selects the run from the anchor to it (replacing the selection) and
    /// Ctrl+Shift+click adds that run. The result drives the page list's own selection, so the
    /// sidebar and the Organize panel follow it.
    /// </summary>
    public static class PageSelectionModel
    {
        public enum ClickKind { Plain, Toggle, Range, RangeAdd }

        public readonly record struct Result(IReadOnlyList<int> Selected, int Anchor);

        public static ClickKind KindFor(bool ctrl, bool shift) => (ctrl, shift) switch
        {
            (false, false) => ClickKind.Plain,
            (true, false)  => ClickKind.Toggle,
            (false, true)  => ClickKind.Range,
            _              => ClickKind.RangeAdd,
        };

        /// <summary>
        /// The selection after a click on <paramref name="clicked"/> (0-based) in a document of
        /// <paramref name="pageCount"/> pages. <paramref name="anchor"/> is where the last plain or
        /// Ctrl click landed; a range click keeps it, every other click moves it to the clicked page.
        /// A click outside the document changes nothing.
        /// </summary>
        public static Result Click(int pageCount, IReadOnlyList<int> current, int anchor, int clicked, ClickKind kind)
        {
            var now = OrganizeAvailability.Normalize(pageCount, current);
            if (clicked < 0 || clicked >= pageCount) return new Result(now, anchor);

            switch (kind)
            {
                case ClickKind.Toggle:
                {
                    var set = new SortedSet<int>(now);
                    if (!set.Remove(clicked)) set.Add(clicked);
                    return new Result(set.ToList(), clicked);
                }
                case ClickKind.Range:
                case ClickKind.RangeAdd:
                {
                    // No usable anchor: the click starts one.
                    if (anchor < 0 || anchor >= pageCount)
                        return new Result(kind == ClickKind.RangeAdd ? Union(now, [clicked]) : [clicked], clicked);
                    int lo = System.Math.Min(anchor, clicked), hi = System.Math.Max(anchor, clicked);
                    var run = Enumerable.Range(lo, hi - lo + 1).ToList();
                    return new Result(kind == ClickKind.RangeAdd ? Union(now, run) : run, anchor);
                }
                default:
                    return new Result([clicked], clicked);
            }
        }

        private static List<int> Union(IEnumerable<int> a, IEnumerable<int> b)
            => a.Concat(b).Distinct().OrderBy(i => i).ToList();
    }
}
