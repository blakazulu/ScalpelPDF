using System.Text;

namespace Scalpel.Services
{
    /// <summary>
    /// Which page actions of the Organize pages panel (MainWindow.OrganizePanel.cs) the current page
    /// selection allows. WPF-free so the rules are unit tested (Task Home stage 2, Task 5; review
    /// focus 3): nothing selected disables every selection action, selecting every page disables
    /// Delete ("a document needs at least one page"), a selection holding the first page cannot move
    /// earlier and one holding the last page cannot move later. Rotate and Extract need a selection.
    /// </summary>
    public readonly record struct OrganizeAvailability(bool Earlier, bool Later, bool Rotate, bool Delete, bool Extract, string? DeleteBlockedKey)
    {
        /// <summary>Why a selection action is off when no page is selected.</summary>
        public const string NoSelectionKey = "Str_Org_NoSelection";
        /// <summary>Why Delete is off when every page is selected.</summary>
        public const string DeleteAllBlockedKey = "Str_Org_DeleteAll_Blocked";
        /// <summary>Why Move earlier is off when the first page is selected.</summary>
        public const string FirstPageKey = "Str_Org_FirstPage_Blocked";
        /// <summary>Why Move later is off when the last page is selected.</summary>
        public const string LastPageKey = "Str_Org_LastPage_Blocked";

        /// <summary>The actions allowed for <paramref name="selected"/> (0-based) in a document of <paramref name="pageCount"/> pages.</summary>
        public static OrganizeAvailability For(int pageCount, IReadOnlyList<int> selected)
        {
            var pages = Normalize(pageCount, selected);
            if (pages.Count == 0) return new(false, false, false, false, false, NoSelectionKey);
            bool all = pages.Count >= pageCount;
            return new(
                Earlier: pages[0] > 0,
                Later: pages[pages.Count - 1] < pageCount - 1,
                Rotate: true,
                Delete: !all,
                Extract: true,
                DeleteBlockedKey: all ? DeleteAllBlockedKey : null);
        }

        /// <summary>
        /// The string key that says why Organize tool <paramref name="toolId"/> (earlier, later,
        /// rotateLeft, rotateRight, delete, extract) is off for this selection, or null when it is on
        /// (and for tools that do not depend on the selection).
        /// </summary>
        public static string? BlockedKey(string toolId, int pageCount, IReadOnlyList<int> selected)
        {
            var a = For(pageCount, selected);
            bool none = Normalize(pageCount, selected).Count == 0;
            return toolId switch
            {
                "earlier" => a.Earlier ? null : none ? NoSelectionKey : FirstPageKey,
                "later" => a.Later ? null : none ? NoSelectionKey : LastPageKey,
                "rotateLeft" or "rotateRight" => a.Rotate ? null : NoSelectionKey,
                "delete" => a.DeleteBlockedKey,
                "extract" => a.Extract ? null : NoSelectionKey,
                _ => null,
            };
        }

        /// <summary>The selected pages that exist, without duplicates, in page order.</summary>
        public static IReadOnlyList<int> Normalize(int pageCount, IEnumerable<int> selected) =>
            (selected ?? []).Where(i => i >= 0 && i < pageCount).Distinct().OrderBy(i => i).ToList();

        /// <summary>
        /// The 1-based page list a person reads, from 0-based indices: "2", "2, 3", "2-4", "1-3, 5, 7"
        /// (runs of three or more pages are joined with a plain hyphen).
        /// </summary>
        public static string PageListText(IEnumerable<int> zeroBased)
        {
            var pages = (zeroBased ?? []).Where(i => i >= 0).Distinct().OrderBy(i => i).ToList();
            var sb = new StringBuilder();
            for (int i = 0; i < pages.Count;)
            {
                int j = i;
                while (j + 1 < pages.Count && pages[j + 1] == pages[j] + 1) j++;
                if (sb.Length > 0) sb.Append(", ");
                if (j - i >= 2) sb.Append(pages[i] + 1).Append('-').Append(pages[j] + 1);
                else
                {
                    sb.Append(pages[i] + 1);
                    if (j > i) sb.Append(", ").Append(pages[j] + 1);
                }
                i = j + 1;
            }
            return sb.ToString();
        }

        /// <summary>Where "Insert blank page" puts the page (0-based index it follows): after the last selected page, else after the last page.</summary>
        public static int InsertAfter(int pageCount, IReadOnlyList<int> selected)
        {
            var pages = Normalize(pageCount, selected);
            return pages.Count > 0 ? pages[pages.Count - 1] : pageCount - 1;
        }

        /// <summary>
        /// The page order after Move earlier (<paramref name="delta"/> -1) or Move later (+1) of the
        /// <paramref name="selected"/> pages, as a newToOld map (<see cref="AnnotationPageRemap"/>):
        /// each selected page swaps with its neighbour, in the order MainWindow applies the moves
        /// (earlier: first page first; later: last page first), so a block of pages moves together
        /// and keeps its order. A move that would take a page past either end changes nothing.
        /// </summary>
        public static List<int> StepMap(int pageCount, IReadOnlyList<int> selected, int delta)
        {
            var map = Enumerable.Range(0, Math.Max(0, pageCount)).ToList();
            var pages = Normalize(pageCount, selected);
            if (pages.Count == 0 || (delta != -1 && delta != 1)) return map;
            if (delta < 0 ? pages[0] == 0 : pages[pages.Count - 1] == pageCount - 1) return map;
            foreach (int p in StepOrder(pages, delta))
                (map[p], map[p + delta]) = (map[p + delta], map[p]);
            return map;
        }

        /// <summary>The order the selected pages are moved in, one place each (see <see cref="StepMap"/>).</summary>
        public static IEnumerable<int> StepOrder(IReadOnlyList<int> normalizedPages, int delta) =>
            delta < 0 ? normalizedPages : normalizedPages.Reverse();
    }
}
