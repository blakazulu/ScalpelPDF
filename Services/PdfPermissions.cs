using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using PdfSharpCore.Pdf.IO;

namespace Scalpel.Services
{
    /// <summary>
    /// What the author of a PDF allows a reader to do, as Scalpel enforces it. A file without
    /// encryption (or one whose security dictionary cannot be understood) allows everything.
    /// </summary>
    [Flags]
    public enum PdfPermissionSet
    {
        None = 0,
        Print = 1,
        Modify = 2,
        Extract = 4,
        Annotate = 8,
        FillForms = 16,
        All = 31,
    }

    /// <summary>
    /// Reads the owner permissions (the <c>/P</c> flags of the standard security handler) from a
    /// PDF and checks an owner password. WPF-free. A file with no encryption dictionary is
    /// unrestricted (so a damaged unencrypted file is never made unopenable here), but an
    /// ENCRYPTED file whose permissions cannot be read fails closed: it is treated as allowing
    /// nothing until the owner password unlocks it.
    /// </summary>
    public static class PdfPermissions
    {
        /// <summary>
        /// The permissions recorded in <paramref name="path"/>'s <c>/Encrypt</c> dictionary.
        /// Returns <see cref="PdfPermissionSet.All"/> when the file has no <c>/Encrypt</c> entry
        /// (unencrypted, missing, or not a PDF at all). Returns <see cref="PdfPermissionSet.None"/>
        /// (fail closed) when the file IS encrypted but its permissions cannot be read: the
        /// encryption dictionary is missing or does not parse, the security handler is not the
        /// standard one, or <c>/P</c> is absent or not a number.
        /// <para>Parsed straight from the file bytes rather than through PdfSharpCore: the
        /// <c>/P</c> entry is stored unencrypted, so it can be read before (and without) the open
        /// password, and for every security revision including AES ones PdfSharpCore cannot open.</para>
        /// </summary>
        public static PdfPermissionSet Read(string path)
        {
            bool encrypted = false;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return PdfPermissionSet.All;
                var bytes = File.ReadAllBytes(path);
                var dict = FindEncryptDictionary(bytes, out encrypted);
                if (!encrypted) return PdfPermissionSet.All;
                if (dict is null) return PdfPermissionSet.None;

                if (!dict.TryGetValue("Filter", out var filter) || filter != "/Standard")
                    return PdfPermissionSet.None;
                if (!dict.TryGetValue("P", out var pText)
                    || !long.TryParse(pText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long pLong))
                    return PdfPermissionSet.None;

                int revision = 3;
                if (dict.TryGetValue("R", out var rText)
                    && int.TryParse(rText, NumberStyles.None, CultureInfo.InvariantCulture, out int r))
                    revision = r;

                // Some writers store /P as the unsigned 32-bit value; the bit pattern is what counts.
                return FromP(unchecked((int)(uint)(pLong & 0xFFFFFFFF)), revision);
            }
            catch
            {
                // Set by FindEncryptDictionary before it parses anything, so a parse failure in an
                // encrypted file still fails closed.
                return encrypted ? PdfPermissionSet.None : PdfPermissionSet.All;
            }
        }

        /// <summary>
        /// Maps a <c>/P</c> value to Scalpel's permission set (PDF 32000-1, Table 22; bits are
        /// numbered from 1): bit 3 print, bit 4 modify, bit 5 copy/extract, bit 6 add or modify
        /// annotations (which also covers filling forms), bit 9 fill in form fields even when bit 6
        /// is clear. Bit 9 only exists from revision 3 on; in revision 2 it is a reserved 1, so form
        /// filling follows bit 6 there.
        /// </summary>
        /// <remarks>Bits 11 (assemble: insert/rotate/delete pages) and 12 (high-quality print) are
        /// deliberately not mapped: page operations always need Modify and printing needs bit 3.
        /// That is stricter than Table 22 when bit 4 is clear but bit 11 set (fail-closed).</remarks>
        public static PdfPermissionSet FromP(int p, int revision)
        {
            bool Bit(int n) => (p & (1 << (n - 1))) != 0;

            var set = PdfPermissionSet.None;
            if (Bit(3)) set |= PdfPermissionSet.Print;
            if (Bit(4)) set |= PdfPermissionSet.Modify;
            if (Bit(5)) set |= PdfPermissionSet.Extract;
            if (Bit(6)) set |= PdfPermissionSet.Annotate;
            if (Bit(6) || (revision >= 3 && Bit(9))) set |= PdfPermissionSet.FillForms;
            return set;
        }

        /// <summary>True when <paramref name="granted"/> includes at least one of
        /// <paramref name="anyOf"/>; <see cref="PdfPermissionSet.None"/> means nothing is needed.</summary>
        public static bool IsAllowed(PdfPermissionSet granted, PdfPermissionSet anyOf) =>
            anyOf == PdfPermissionSet.None || (granted & anyOf) != 0;

        /// <summary>
        /// Whether writing the document out (Save, Save As, flatten, extract pages, protect, sign,
        /// remove password) first needs the owner password. Scalpel writes unprotected PDFs, so the
        /// output of a document with ANY restriction would carry none of them: only an owner unlock
        /// may do that, whatever single permission the write would otherwise seem to need.
        /// </summary>
        public static bool WriteOutNeedsUnlock(PdfPermissionSet granted) => granted != PdfPermissionSet.All;

        /// <summary>
        /// True only when <paramref name="ownerPassword"/> opens <paramref name="path"/> with owner
        /// rights.
        /// <para>How: PdfSharpCore's standard security handler can tell the two passwords apart.
        /// It first authenticates the password as the OWNER password against <c>/O</c> (PDF
        /// 32000-1 7.6.3.4, Algorithm 7), then as the user password against <c>/U</c>, and it only
        /// lets a <see cref="PdfDocumentOpenMode.Modify"/> open succeed with the owner password -
        /// the user password alone throws "the owner password is required". So a successful
        /// Modify open is the proof. (Its <c>HasOwnerPermissions</c> flag is NOT used: it also
        /// reads true after a read-only open with the user password.)</para>
        /// <para>Control probe (fail closed): PdfSharpCore only applies its security handler when
        /// the trailer's <c>/Encrypt</c> is an indirect reference. When it is an inline dictionary
        /// (how MuPDF and PyMuPDF write every encrypted file) the library ignores the encryption
        /// and a Modify open succeeds with any password. So after a successful open, a random
        /// password that cannot be right is tried too; if that ALSO opens, the check is meaningless
        /// for this file and every password is refused. Such a file stays restricted.</para>
        /// <para>Measured with PdfSharpCore 1.3.67: RC4 (40/128-bit), AES-128 and AES-256 files
        /// with an indirect <c>/Encrypt</c> unlock with the owner password and with nothing
        /// else.</para>
        /// <para>The empty string is a real attempt, not a refusal: a file can carry restrictions
        /// with no owner password at all, and then "" is what unlocks it.</para>
        /// </summary>
        public static bool TryUnlock(string path, string ownerPassword)
        {
            if (string.IsNullOrEmpty(path) || ownerPassword is null) return false;
            if (!OpensForModify(path, ownerPassword)) return false;
            return !OpensForModify(path, "scalpel-probe-" + Guid.NewGuid().ToString("N"));
        }

        private static bool OpensForModify(string path, string password)
        {
            try
            {
                using var doc = PdfReader.Open(path, password, PdfDocumentOpenMode.Modify);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // ---- raw /Encrypt lookup -----------------------------------------------------------------

        /// <summary>
        /// Finds the document's encryption dictionary and returns its top-level entries (key
        /// without the slash -> raw value text; nested values are skipped). The LAST
        /// <c>/Encrypt</c> entry in the file is used, since an incremental update appends a new
        /// trailer, and an indirect reference resolves to the LAST definition of that object for
        /// the same reason.
        /// <para><paramref name="present"/> is set to true as soon as a real <c>/Encrypt</c> entry
        /// (an inline dictionary or an "n g R" reference) is found, BEFORE its dictionary is read,
        /// so the caller can fail closed when the rest throws. Returns null when there is no such
        /// entry (<paramref name="present"/> false) or when the referenced object is missing or is
        /// not a dictionary (<paramref name="present"/> true).</para>
        /// </summary>
        private static Dictionary<string, string>? FindEncryptDictionary(byte[] b, out bool present)
        {
            present = false;
            var key = Encoding.ASCII.GetBytes("/Encrypt");
            for (int at = LastIndexOf(b, key, b.Length - 1); at >= 0; at = LastIndexOf(b, key, at - 1))
            {
                int pos = at + key.Length;
                // "/EncryptMetadata" (a key INSIDE the encryption dictionary) is a different name.
                if (pos < b.Length && IsRegular(b[pos])) continue;
                SkipWhitespaceAndComments(b, ref pos);
                if (pos >= b.Length) continue;

                if (StartsWith(b, pos, "<<"))
                {
                    present = true;
                    return ReadDictionary(b, ref pos);
                }

                if (!TryReadInt(b, ref pos, out int objNum)) continue;
                SkipWhitespaceAndComments(b, ref pos);
                if (!TryReadInt(b, ref pos, out int gen)) continue;
                SkipWhitespaceAndComments(b, ref pos);
                if (pos >= b.Length || b[pos] != (byte)'R') continue;

                present = true;
                int body = FindObjectBody(b, objNum, gen);
                if (body < 0) return null;
                SkipWhitespaceAndComments(b, ref body);
                if (!StartsWith(b, body, "<<")) return null;
                return ReadDictionary(b, ref body);
            }
            return null;
        }

        /// <summary>Position just after the last "<paramref name="num"/> <paramref name="gen"/> obj"
        /// header in the file, or -1.</summary>
        private static int FindObjectBody(byte[] b, int num, int gen)
        {
            var digits = Encoding.ASCII.GetBytes(num.ToString(CultureInfo.InvariantCulture));
            for (int at = LastIndexOf(b, digits, b.Length - 1); at >= 0; at = LastIndexOf(b, digits, at - 1))
            {
                if (at > 0 && IsRegular(b[at - 1])) continue;   // part of a longer number or name
                int pos = at;
                if (!TryReadInt(b, ref pos, out int n) || n != num) continue;
                if (!SkipWhitespace(b, ref pos)) continue;
                if (!TryReadInt(b, ref pos, out int g) || g != gen) continue;
                if (!SkipWhitespace(b, ref pos)) continue;
                if (!StartsWith(b, pos, "obj")) continue;
                pos += 3;
                if (pos < b.Length && IsRegular(b[pos])) continue;
                return pos;
            }
            return -1;
        }

        /// <summary>Reads the dictionary starting at "&lt;&lt;" at <paramref name="pos"/>.
        /// Throws on malformed input (the caller treats that as "unreadable").</summary>
        private static Dictionary<string, string> ReadDictionary(byte[] b, ref int pos)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            Expect(b, ref pos, "<<");
            while (true)
            {
                SkipWhitespaceAndComments(b, ref pos);
                if (pos >= b.Length) throw new FormatException("unterminated dictionary");
                if (StartsWith(b, pos, ">>")) { pos += 2; return result; }
                if (b[pos] != (byte)'/') throw new FormatException("dictionary key expected");
                string key = ReadName(b, ref pos).Substring(1);
                SkipWhitespaceAndComments(b, ref pos);
                result[key] = ReadValue(b, ref pos);
            }
        }

        /// <summary>Reads one value; names and numbers come back as text, compound values are
        /// skipped and returned as an empty string.</summary>
        private static string ReadValue(byte[] b, ref int pos)
        {
            if (pos >= b.Length) throw new FormatException("value expected");
            byte c = b[pos];
            if (c == (byte)'/') return ReadName(b, ref pos);
            if (StartsWith(b, pos, "<<")) { ReadDictionary(b, ref pos); return ""; }
            if (c == (byte)'<') { SkipHexString(b, ref pos); return ""; }
            if (c == (byte)'(') { SkipLiteralString(b, ref pos); return ""; }
            if (c == (byte)'[') { SkipArray(b, ref pos); return ""; }

            string token = ReadToken(b, ref pos);
            if (token.Length == 0) throw new FormatException("value expected");
            // "12 0 R": an indirect reference. Report it as such so it is never read as a number.
            int save = pos;
            SkipWhitespaceAndComments(b, ref pos);
            if (TryReadInt(b, ref pos, out _))
            {
                SkipWhitespaceAndComments(b, ref pos);
                if (pos < b.Length && b[pos] == (byte)'R' && (pos + 1 >= b.Length || !IsRegular(b[pos + 1])))
                {
                    pos++;
                    return "ref";
                }
            }
            pos = save;
            return token;
        }

        private static void SkipArray(byte[] b, ref int pos)
        {
            pos++;   // '['
            while (true)
            {
                SkipWhitespaceAndComments(b, ref pos);
                if (pos >= b.Length) throw new FormatException("unterminated array");
                if (b[pos] == (byte)']') { pos++; return; }
                ReadValue(b, ref pos);
            }
        }

        private static void SkipHexString(byte[] b, ref int pos)
        {
            int end = Array.IndexOf(b, (byte)'>', pos + 1);
            if (end < 0) throw new FormatException("unterminated hex string");
            pos = end + 1;
        }

        private static void SkipLiteralString(byte[] b, ref int pos)
        {
            int depth = 0;
            for (; pos < b.Length; pos++)
            {
                byte c = b[pos];
                if (c == (byte)'\\') { pos++; continue; }   // escaped byte, including \( and \)
                if (c == (byte)'(') depth++;
                else if (c == (byte)')' && --depth == 0) { pos++; return; }
            }
            throw new FormatException("unterminated literal string");
        }

        private static string ReadName(byte[] b, ref int pos)
        {
            int start = pos++;   // the '/'
            while (pos < b.Length && IsRegular(b[pos])) pos++;
            return Encoding.ASCII.GetString(b, start, pos - start);
        }

        private static string ReadToken(byte[] b, ref int pos)
        {
            int start = pos;
            while (pos < b.Length && IsRegular(b[pos])) pos++;
            return Encoding.ASCII.GetString(b, start, pos - start);
        }

        private static bool TryReadInt(byte[] b, ref int pos, out int value)
        {
            value = 0;
            int start = pos;
            while (pos < b.Length && b[pos] >= (byte)'0' && b[pos] <= (byte)'9') pos++;
            if (pos == start || pos - start > 10) { pos = start; return false; }
            if (pos < b.Length && IsRegular(b[pos])) { pos = start; return false; }
            if (!int.TryParse(Encoding.ASCII.GetString(b, start, pos - start), NumberStyles.None,
                              CultureInfo.InvariantCulture, out value)) { pos = start; return false; }
            return true;
        }

        private static void Expect(byte[] b, ref int pos, string s)
        {
            if (!StartsWith(b, pos, s)) throw new FormatException($"'{s}' expected");
            pos += s.Length;
        }

        /// <summary>Skips at least one whitespace byte; false when there was none.</summary>
        private static bool SkipWhitespace(byte[] b, ref int pos)
        {
            int start = pos;
            while (pos < b.Length && IsWhitespace(b[pos])) pos++;
            return pos > start;
        }

        private static void SkipWhitespaceAndComments(byte[] b, ref int pos)
        {
            while (pos < b.Length)
            {
                if (IsWhitespace(b[pos])) { pos++; continue; }
                if (b[pos] == (byte)'%')
                {
                    while (pos < b.Length && b[pos] != (byte)'\n' && b[pos] != (byte)'\r') pos++;
                    continue;
                }
                break;
            }
        }

        private static bool StartsWith(byte[] b, int pos, string s)
        {
            if (pos < 0 || pos + s.Length > b.Length) return false;
            for (int i = 0; i < s.Length; i++)
                if (b[pos + i] != (byte)s[i]) return false;
            return true;
        }

        /// <summary>Last index of <paramref name="needle"/> starting at or before <paramref name="from"/>.</summary>
        private static int LastIndexOf(byte[] hay, byte[] needle, int from)
        {
            for (int i = Math.Min(from, hay.Length - needle.Length); i >= 0; i--)
            {
                if (hay[i] != needle[0]) continue;
                int k = 1;
                while (k < needle.Length && hay[i + k] == needle[k]) k++;
                if (k == needle.Length) return i;
            }
            return -1;
        }

        // PDF 32000-1 7.2.2: white-space and delimiter characters; everything else is "regular".
        private static bool IsWhitespace(byte c) => c is 0 or 9 or 10 or 12 or 13 or 32;

        private static bool IsDelimiter(byte c) =>
            c is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']'
              or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

        private static bool IsRegular(byte c) => !IsWhitespace(c) && !IsDelimiter(c);
    }
}
