using System;
using System.Collections.Generic;
using System.Linq;

namespace Scalpel.Services
{
    /// <summary>
    /// Pure most-recently-used list logic for recently-opened files. No registry, no WPF — the
    /// caller persists the serialized string. Entries are de-duplicated case-insensitively (Windows
    /// paths are case-insensitive), most-recent first, capped to a maximum. The list is serialized
    /// as a '|'-joined string; '|' is illegal in Windows paths, so it is a safe separator.
    /// </summary>
    public sealed record RecentEntry(string Path, DateTime? OpenedUtc);

    public static class RecentFiles
    {
        public const int DefaultMax = 10;

        // Each entry is "path" or "path?<utc ticks>" ('?' is illegal in Windows paths).
        public static List<RecentEntry> ParseEntries(string? raw)
        {
            var result = new List<RecentEntry>();
            if (string.IsNullOrEmpty(raw)) return result;
            foreach (var part in raw!.Split('|'))
            {
                var s = part.Trim();
                if (s.Length == 0) continue;
                DateTime? when = null;
                int q = s.LastIndexOf('?');
                if (q >= 0)
                {
                    var tail = s.Substring(q + 1);
                    s = s.Substring(0, q).Trim();
                    if (long.TryParse(tail, out long ticks) && ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
                        when = new DateTime(ticks, DateTimeKind.Utc);
                }
                if (s.Length == 0) continue;
                result.Add(new RecentEntry(s, when));
            }
            return result;
        }

        public static string SerializeEntries(IEnumerable<RecentEntry> list) =>
            string.Join("|", list.Select(e => e.OpenedUtc is DateTime t ? e.Path + "?" + t.ToUniversalTime().Ticks : e.Path));

        public static List<RecentEntry> AddEntry(IReadOnlyList<RecentEntry> current, string path, DateTime openedUtc, int max = DefaultMax)
        {
            var result = new List<RecentEntry> { new RecentEntry(path, openedUtc) };
            result.AddRange(current.Where(e => !string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)));
            if (result.Count > max) result.RemoveRange(max, result.Count - max);
            return result;
        }

        public static List<RecentEntry> RemoveEntry(IReadOnlyList<RecentEntry> current, string path) =>
            current.Where(e => !string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)).ToList();

        // Path-only view of the same setting (timestamps stripped).
        public static List<string> Parse(string? raw) =>
            ParseEntries(raw).Select(e => e.Path).ToList();

        public static string Serialize(IEnumerable<string> list) => string.Join("|", list);

        public static List<string> Add(IReadOnlyList<string> current, string path, int max = DefaultMax)
        {
            var result = new List<string> { path };
            result.AddRange(current.Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)));
            if (result.Count > max) result.RemoveRange(max, result.Count - max);
            return result;
        }

        public static List<string> Remove(IReadOnlyList<string> current, string path) =>
            current.Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)).ToList();
    }
}
