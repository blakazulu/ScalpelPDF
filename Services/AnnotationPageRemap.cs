using System;
using System.Collections.Generic;
using System.Linq;

namespace Scalpel.Services
{
    /// <summary>
    /// Carries per-page overlay annotations through page operations that change page identity
    /// (delete, move, reorder, insert). Annotations are keyed by 0-based page index, so any
    /// operation that shifts pages has to shift the keys with them; clearing the dictionary
    /// threw away unsaved work on every untouched page.
    /// <para>A mapping is a "newToOld" list: <c>newToOld[newIndex]</c> is the page's index before
    /// the operation, or -1 for a page that did not exist before (an inserted page).</para>
    /// </summary>
    public static class AnnotationPageRemap
    {
        /// <summary>Re-keys <paramref name="byPage"/> through <paramref name="newToOld"/>. Old pages
        /// absent from the mapping (deleted) are dropped; empty lists are omitted. Returns a new
        /// dictionary with copied lists, leaving the input untouched.</summary>
        public static Dictionary<int, List<T>> Apply<T>(IReadOnlyDictionary<int, List<T>> byPage, IReadOnlyList<int> newToOld)
        {
            var result = new Dictionary<int, List<T>>();
            for (int n = 0; n < newToOld.Count; n++)
            {
                int old = newToOld[n];
                if (old < 0) continue;
                if (byPage.TryGetValue(old, out var list) && list.Count > 0)
                    result[n] = [.. list];
            }
            return result;
        }

        /// <summary>Re-keys any per-page value (for example a page's render dims, the canvas frame its
        /// annotation coordinates are measured against) through <paramref name="newToOld"/>. Deleted
        /// pages are dropped and inserted pages get no entry. Returns a new dictionary.</summary>
        public static Dictionary<int, TValue> RemapValues<TValue>(IReadOnlyDictionary<int, TValue> byPage, IReadOnlyList<int> newToOld)
        {
            var result = new Dictionary<int, TValue>();
            for (int n = 0; n < newToOld.Count; n++)
            {
                int old = newToOld[n];
                if (old >= 0 && byPage.TryGetValue(old, out var value)) result[n] = value;
            }
            return result;
        }

        /// <summary>old index -> new index for every surviving page (deleted and inserted pages
        /// have no entry). Used to retarget undo/redo entries that name a page.</summary>
        public static Dictionary<int, int> OldToNew(IReadOnlyList<int> newToOld)
        {
            var map = new Dictionary<int, int>();
            for (int n = 0; n < newToOld.Count; n++)
                if (newToOld[n] >= 0) map[newToOld[n]] = n;
            return map;
        }

        /// <summary>Mapping for deleting the given pages from a document of <paramref name="pageCount"/>
        /// pages. Duplicate and out-of-range indexes are ignored.</summary>
        public static List<int> ForDelete(int pageCount, IEnumerable<int> deleted)
        {
            var gone = new HashSet<int>(deleted);
            var map = new List<int>();
            for (int i = 0; i < pageCount; i++)
                if (!gone.Contains(i)) map.Add(i);
            return map;
        }

        /// <summary>Mapping for taking page <paramref name="from"/> out and re-inserting it so it ends
        /// up at index <paramref name="to"/> (its final position, after the removal).</summary>
        public static List<int> ForMove(int pageCount, int from, int to)
        {
            var map = Enumerable.Range(0, pageCount).ToList();
            if (from < 0 || from >= pageCount || to < 0 || to >= pageCount) return map;
            map.RemoveAt(from);
            map.Insert(to, from);
            return map;
        }

        /// <summary>Mapping for replacing page <paramref name="page"/> with new content (Straighten:
        /// a picture of the page with its own marks already burned in). Every other page keeps its
        /// index; the replaced page maps to -1, so its overlays, render dims and annotation-level
        /// undo entries are dropped rather than drawn a second time over the picture. An
        /// out-of-range <paramref name="page"/> gives the identity.</summary>
        public static List<int> ForReplacePage(int pageCount, int page)
        {
            var map = Enumerable.Range(0, pageCount).ToList();
            if (page >= 0 && page < pageCount) map[page] = -1;
            return map;
        }

        /// <summary>Mapping for inserting one blank page at index <paramref name="at"/> of a document
        /// that had <paramref name="pageCount"/> pages. The new page maps to -1.</summary>
        public static List<int> ForInsert(int pageCount, int at)
        {
            var map = Enumerable.Range(0, pageCount).ToList();
            map.Insert(Math.Max(0, Math.Min(at, pageCount)), -1);
            return map;
        }
    }
}
