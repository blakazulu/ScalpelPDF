using System.Collections.Generic;
using System.Linq;

namespace Scalpel.Services
{
    /// <summary>
    /// Copies and puts back per-page document state (overlay annotations, render dims, undo and
    /// redo stacks) around an operation that may have to be rolled back. Straighten drops the
    /// straightened page's overlays and undo entries before it reloads; when the reload cannot
    /// keep the change, this restores everything exactly as it was.
    /// </summary>
    public static class PageStateSnapshot
    {
        /// <summary>A copy of <paramref name="byPage"/> whose lists are copies too (the items are shared).</summary>
        public static Dictionary<int, List<T>> CopyLists<T>(IReadOnlyDictionary<int, List<T>> byPage) =>
            byPage.ToDictionary(kv => kv.Key, kv => new List<T>(kv.Value));

        /// <summary>Makes <paramref name="target"/> hold exactly the pages and items of <paramref name="snapshot"/>.</summary>
        public static void RestoreLists<T>(IDictionary<int, List<T>> target, IReadOnlyDictionary<int, List<T>> snapshot)
        {
            target.Clear();
            foreach (var kv in snapshot) target[kv.Key] = new List<T>(kv.Value);
        }

        /// <summary>A copy of <paramref name="byPage"/>.</summary>
        public static Dictionary<int, TValue> CopyValues<TValue>(IReadOnlyDictionary<int, TValue> byPage) =>
            byPage.ToDictionary(kv => kv.Key, kv => kv.Value);

        /// <summary>Makes <paramref name="target"/> hold exactly the entries of <paramref name="snapshot"/>.</summary>
        public static void RestoreValues<TValue>(IDictionary<int, TValue> target, IReadOnlyDictionary<int, TValue> snapshot)
        {
            target.Clear();
            foreach (var kv in snapshot) target[kv.Key] = kv.Value;
        }

        /// <summary>The entries of <paramref name="stack"/>, top first.</summary>
        public static T[] CopyStack<T>(Stack<T> stack) => stack.ToArray();

        /// <summary>Makes <paramref name="stack"/> hold <paramref name="snapshot"/> (top first) in the same order.</summary>
        public static void RestoreStack<T>(Stack<T> stack, T[] snapshot)
        {
            stack.Clear();
            for (int i = snapshot.Length - 1; i >= 0; i--) stack.Push(snapshot[i]);
        }
    }
}
