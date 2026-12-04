using System;
using System.Collections.Generic;
using System.IO;

namespace Scalpel.Services
{
    /// <summary>
    /// Decides whether a superseded temp working copy may be deleted (WPF-free, pure).
    ///
    /// Every temp reload writes a fresh working file and leaves the previous one behind until the
    /// tab closes. The previous one can go - but never while something still points at it: the
    /// session's current file, the user's original file (the first reload swaps a document that
    /// was opened directly, so its "previous working file" IS the user's real PDF), or any other
    /// path the caller names in <c>referenced</c>. Paths compare as full paths, case-insensitively.
    /// Callers must only ever ask about the ACTIVE session's own files.
    /// </summary>
    internal static class TempReleasePolicy
    {
        public static bool CanDelete(string candidate, string? currentFile, string? originalFile,
                                     IEnumerable<string> referenced)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return false;
            string key = Normalize(candidate);
            if (currentFile is not null && Same(key, currentFile)) return false;
            if (originalFile is not null && Same(key, originalFile)) return false;
            if (referenced is not null)
                foreach (var r in referenced)
                    if (!string.IsNullOrWhiteSpace(r) && Same(key, r)) return false;
            return true;
        }

        private static bool Same(string normalizedKey, string other)
            => string.Equals(normalizedKey, Normalize(other), StringComparison.OrdinalIgnoreCase);

        private static string Normalize(string path)
        {
            try { return Path.GetFullPath(path); }
            catch { return path; }
        }
    }
}
