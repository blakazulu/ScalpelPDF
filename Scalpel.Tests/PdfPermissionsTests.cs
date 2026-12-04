using System;
using System.IO;
using System.Text;
using PdfSharpCore.Pdf;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    [Collection("FontResolver")]
    public class PdfPermissionsTests
    {
        private static string MakeBlankPdf()
        {
            PdfFontResolver.Install();
            string path = Path.Combine(Path.GetTempPath(), $"scalpel_perm_in_{Guid.NewGuid():N}.pdf");
            using var doc = new PdfDocument();
            doc.AddPage();
            doc.Save(path);
            return path;
        }

        private static string Tmp() =>
            Path.Combine(Path.GetTempPath(), $"scalpel_perm_out_{Guid.NewGuid():N}.pdf");

        /// <summary>A protected copy of a blank page, built with the app's own Protect tool.</summary>
        private static string Protected(EncryptionOptions opts)
        {
            string input = MakeBlankPdf();
            string output = Tmp();
            try { PdfEncryptionService.Protect(input, output, opts); }
            finally { Cleanup(input); }
            return output;
        }

        [Fact]
        public void Read_Unencrypted_ReturnsAll()
        {
            string path = MakeBlankPdf();
            try { Assert.Equal(PdfPermissionSet.All, PdfPermissions.Read(path)); }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_NoPrint_ClearsPrintOnly()
        {
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "u", OwnerPassword = "o", AllowPrint = false,
            });
            try { Assert.Equal(PdfPermissionSet.All & ~PdfPermissionSet.Print, PdfPermissions.Read(path)); }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_EmptyUserPassword_NoModify_ClearsModify()
        {
            // The common real-world case: anyone can open the file, but the author set an owner
            // password that forbids editing.
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "", OwnerPassword = "owner", AllowModify = false,
            });
            try { Assert.Equal(PdfPermissionSet.All & ~PdfPermissionSet.Modify, PdfPermissions.Read(path)); }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_NoCopy_ClearsExtractOnly()
        {
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "", OwnerPassword = "owner", AllowCopy = false,
            });
            try { Assert.Equal(PdfPermissionSet.All & ~PdfPermissionSet.Extract, PdfPermissions.Read(path)); }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_NoAnnotate_ClearsAnnotateAndFillForms()
        {
            // Protect clears both bit 6 (annotate) and bit 9 (fill forms) when annotating is off.
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "", OwnerPassword = "owner", AllowAnnotate = false,
            });
            try
            {
                Assert.Equal(PdfPermissionSet.Print | PdfPermissionSet.Modify | PdfPermissionSet.Extract,
                             PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_UserPasswordFile_NeedsNoPassword()
        {
            // /P sits unencrypted in the /Encrypt dictionary, so it is readable before the user
            // has typed the open password.
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "secret", OwnerPassword = "owner", AllowCopy = false, AllowPrint = false,
            });
            try
            {
                Assert.Equal(PdfPermissionSet.Modify | PdfPermissionSet.Annotate | PdfPermissionSet.FillForms,
                             PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void TryUnlock_OwnerPassword_True()
        {
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "u", OwnerPassword = "o", AllowModify = false,
            });
            try { Assert.True(PdfPermissions.TryUnlock(path, "o")); }
            finally { Cleanup(path); }
        }

        [Fact]
        public void TryUnlock_OwnerPassword_EmptyUserPassword_True()
        {
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "", OwnerPassword = "owner", AllowModify = false,
            });
            try { Assert.True(PdfPermissions.TryUnlock(path, "owner")); }
            finally { Cleanup(path); }
        }

        [Fact]
        public void TryUnlock_UserPassword_False()
        {
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "u", OwnerPassword = "o", AllowModify = false,
            });
            try { Assert.False(PdfPermissions.TryUnlock(path, "u")); }
            finally { Cleanup(path); }
        }

        [Fact]
        public void TryUnlock_WrongOrEmptyPassword_False()
        {
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "", OwnerPassword = "owner", AllowModify = false,
            });
            try
            {
                Assert.False(PdfPermissions.TryUnlock(path, "nope"));
                Assert.False(PdfPermissions.TryUnlock(path, ""));
                Assert.False(PdfPermissions.TryUnlock(path, null!));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void TryUnlock_EmptyOwnerPassword_UnlocksWithEmptyString()
        {
            // Restrictions with no owner password at all (qpdf --encrypt "" "" writes these): the
            // empty string IS the owner password. PdfSharpCore refuses to write such a file, so
            // the fixture is built by hand.
            string path = EmptyPasswordsRestrictedPdf(p: -12);
            try
            {
                Assert.True(PdfPermissions.WriteOutNeedsUnlock(PdfPermissions.Read(path)));
                Assert.True(PdfPermissions.TryUnlock(path, ""));
                Assert.False(PdfPermissions.TryUnlock(path, "nope"));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void TryUnlock_InlineEncryptDictionary_FailsClosed()
        {
            // MuPDF / PyMuPDF write /Encrypt as an inline trailer dictionary. PdfSharpCore only
            // applies its security handler to an indirect /Encrypt, so it opens such a file in
            // Modify mode with ANY password - a successful open proves nothing there. TryUnlock
            // must refuse every password rather than unlock on a wrong one.
            string path = RestrictedRc4Pdf(p: -12, ownerPassword: "owner", inlineEncrypt: true);
            try
            {
                Assert.True(PdfPermissions.WriteOutNeedsUnlock(PdfPermissions.Read(path)));
                Assert.False(PdfPermissions.TryUnlock(path, "wrong"));
                Assert.False(PdfPermissions.TryUnlock(path, ""));
                Assert.False(PdfPermissions.TryUnlock(path, "owner"));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void TryUnlock_SameFileWithIndirectEncrypt_OnlyOwnerPasswordUnlocks()
        {
            // Control for the test above: the same hand-built file with an indirect /Encrypt is
            // checked properly, so the fixture's owner password is right.
            string path = RestrictedRc4Pdf(p: -12, ownerPassword: "owner", inlineEncrypt: false);
            try
            {
                Assert.True(PdfPermissions.TryUnlock(path, "owner"));
                Assert.False(PdfPermissions.TryUnlock(path, "wrong"));
                Assert.False(PdfPermissions.TryUnlock(path, ""));
            }
            finally { Cleanup(path); }
        }

        private static string EmptyPasswordsRestrictedPdf(int p) => RestrictedRc4Pdf(p, "", inlineEncrypt: false);

        /// <summary>
        /// A one-page PDF encrypted with the standard handler, revision 2 (40-bit RC4), with an
        /// empty user password and the given owner password (PDF 32000-1 7.6.3.3/7.6.3.4,
        /// Algorithms 2-4). It holds no strings or streams, so nothing else needs encrypting.
        /// <paramref name="inlineEncrypt"/> writes the encryption dictionary inline in the trailer
        /// (as MuPDF does) instead of as an indirect object.
        /// </summary>
        private static string RestrictedRc4Pdf(int p, string ownerPassword, bool inlineEncrypt)
        {
            byte[] pad =
            [
                0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
                0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
            ];
            byte[] id = [0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF, 0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF];
            using var md5 = System.Security.Cryptography.MD5.Create();

            // Padded owner password: its bytes, then the padding string, 32 bytes in all.
            byte[] ownerBytes = Latin1(ownerPassword);
            byte[] paddedOwner = new byte[32];
            int n = Math.Min(ownerBytes.Length, 32);
            Array.Copy(ownerBytes, paddedOwner, n);
            Array.Copy(pad, 0, paddedOwner, n, 32 - n);

            // Algorithm 3: O = RC4(MD5(padded owner password)[0..5], padded user password).
            byte[] ownerKey = new byte[5];
            Array.Copy(md5.ComputeHash(paddedOwner), ownerKey, 5);
            byte[] o = Rc4(ownerKey, pad);

            // Algorithm 2: key = MD5(padded user password + O + P (LE) + ID[0])[0..5].
            using var ms = new MemoryStream();
            ms.Write(pad, 0, 32);
            ms.Write(o, 0, 32);
            ms.Write(BitConverter.GetBytes(p), 0, 4);
            ms.Write(id, 0, id.Length);
            byte[] key = new byte[5];
            Array.Copy(md5.ComputeHash(ms.ToArray()), key, 5);

            // Algorithm 4: U = RC4(key, padding).
            byte[] u = Rc4(key, pad);

            static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "");
            string encryptDict = $"<< /Filter /Standard /V 1 /R 2 /Length 40 /O <{Hex(o)}> /U <{Hex(u)}> /P {p} >>";
            string[] objects = inlineEncrypt
                ?
                [
                    "<< /Type /Catalog /Pages 2 0 R >>",
                    "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                    "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>",
                ]
                :
                [
                    "<< /Type /Catalog /Pages 2 0 R >>",
                    "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
                    "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>",
                    encryptDict,
                ];
            string encryptEntry = inlineEncrypt ? encryptDict : "4 0 R";
            var sb = new StringBuilder("%PDF-1.4\n");
            var offsets = new int[objects.Length];
            for (int i = 0; i < objects.Length; i++)
            {
                offsets[i] = sb.Length;
                sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
            }
            int xref = sb.Length;
            sb.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f\r\n");
            foreach (int off in offsets) sb.Append($"{off:D10} 00000 n\r\n");
            sb.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R /Encrypt {encryptEntry} /ID [<{Hex(id)}> <{Hex(id)}>] >>\n");
            sb.Append($"startxref\n{xref}\n%%EOF\n");

            string path = Tmp();
            File.WriteAllBytes(path, Latin1(sb.ToString()));
            return path;
        }

        private static byte[] Rc4(byte[] key, byte[] data)
        {
            var s = new byte[256];
            for (int i = 0; i < 256; i++) s[i] = (byte)i;
            for (int i = 0, j = 0; i < 256; i++)
            {
                j = (j + s[i] + key[i % key.Length]) & 0xFF;
                (s[i], s[j]) = (s[j], s[i]);
            }
            var output = new byte[data.Length];
            for (int n = 0, i = 0, j = 0; n < data.Length; n++)
            {
                i = (i + 1) & 0xFF;
                j = (j + s[i]) & 0xFF;
                (s[i], s[j]) = (s[j], s[i]);
                output[n] = (byte)(data[n] ^ s[(s[i] + s[j]) & 0xFF]);
            }
            return output;
        }

        [Fact]
        public void Read_Garbage_ReturnsAll()
        {
            string path = Tmp();
            try
            {
                var rng = new Random(42);
                var bytes = new byte[4096];
                rng.NextBytes(bytes);
                File.WriteAllBytes(path, bytes);
                Assert.Equal(PdfPermissionSet.All, PdfPermissions.Read(path));
                Assert.Equal(PdfPermissionSet.All, PdfPermissions.Read(path + ".missing"));
                Assert.Equal(PdfPermissionSet.All, PdfPermissions.Read(""));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_TruncatedEncryptDictionary_FailsClosed()
        {
            // The file IS encrypted but its encryption dictionary does not parse: restricted.
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1("%PDF-1.4\n5 0 obj\n<< /Filter /Standard /P -44 /R 3 /O (abc\ntrailer\n<< /Encrypt 5 0 R >>\n"));
                Assert.Equal(PdfPermissionSet.None, PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_EncryptWithoutP_FailsClosed()
        {
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1(
                    "%PDF-1.4\n4 0 obj\n<< /Filter /Standard /V 2 /R 3 /O (x) /U (y) >>\nendobj\ntrailer\n<< /Encrypt 4 0 R >>\n"));
                Assert.Equal(PdfPermissionSet.None, PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Theory]
        [InlineData("<< /Filter /Standard /V 2 /R 3 /P abc >>")]   // /P is not a number
        [InlineData("<< /Filter /Standard /V 2 /R 3 /P -4 ")]      // dictionary never closes
        public void Read_UnparsableP_FailsClosed(string dict)
        {
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1("%PDF-1.4\n4 0 obj\n" + dict + "\nendobj\ntrailer\n<< /Encrypt 4 0 R >>\n"));
                Assert.Equal(PdfPermissionSet.None, PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_EncryptObjectMissing_FailsClosed()
        {
            // The trailer names an encryption dictionary that is not in the file.
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1("%PDF-1.4\n1 0 obj\n<< /Type /Catalog >>\nendobj\ntrailer\n<< /Encrypt 9 0 R >>\n"));
                Assert.Equal(PdfPermissionSet.None, PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_DirectEncryptDictionary_AndPermsKeyIsNotP()
        {
            // An inline /Encrypt dictionary (as an xref-stream trailer may carry) whose /Perms
            // entry must not be mistaken for /P. /P -8 clears bit 3 only: no print.
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1(
                    "%PDF-1.7\n1 0 obj\n<< /Type /XRef /Encrypt << /Filter /Standard /V 5 /R 6 " +
                    "/Perms <0011> /CF << /StdCF << /CFM /AESV3 /Length 32 >> >> /O (a\\)b) /P -8 >> /Size 2 >>\nendobj\n"));
                Assert.Equal(PdfPermissionSet.All & ~PdfPermissionSet.Print, PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_IncrementalUpdate_UsesLatestEncryptDictionary()
        {
            // Object 7 is rewritten by a later update; the later definition wins.
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1(
                    "%PDF-1.4\n7 0 obj\n<< /Filter /Standard /V 2 /R 3 /P -4 >>\nendobj\n" +
                    "trailer\n<< /Encrypt 7 0 R >>\n%%EOF\n" +
                    "7 0 obj\n<< /Filter /Standard /V 2 /R 3 /P -12 >>\nendobj\n" +
                    "trailer\n<< /Encrypt 7 0 R >>\n%%EOF\n"));
                Assert.Equal(PdfPermissionSet.All & ~PdfPermissionSet.Modify, PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Fact]
        public void Read_NonStandardSecurityHandler_FailsClosed()
        {
            // Public-key security keeps its permissions inside the encrypted recipients list, which
            // Scalpel cannot read: the file is encrypted, so it is treated as restricted.
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1(
                    "%PDF-1.4\n3 0 obj\n<< /Filter /Adobe.PubSec /V 4 /P -4 >>\nendobj\ntrailer\n<< /Encrypt 3 0 R >>\n"));
                Assert.Equal(PdfPermissionSet.None, PdfPermissions.Read(path));
            }
            finally { Cleanup(path); }
        }

        [Theory]
        // bit 3 print, 4 modify, 5 extract, 6 annotate, 9 fill forms (PDF 32000-1 Table 22)
        [InlineData(-4, 3, PdfPermissionSet.All)]
        [InlineData(-44, 3, PdfPermissionSet.Print | PdfPermissionSet.Extract | PdfPermissionSet.FillForms)] // 8 + 32 cleared
        [InlineData(-292, 3, PdfPermissionSet.Print | PdfPermissionSet.Modify | PdfPermissionSet.Extract)] // 32 + 256 cleared
        [InlineData(-36, 3, PdfPermissionSet.Print | PdfPermissionSet.Modify | PdfPermissionSet.Extract | PdfPermissionSet.FillForms)] // bit 6 off, bit 9 on
        [InlineData(-32, 3, PdfPermissionSet.Annotate | PdfPermissionSet.FillForms)] // 4+8+16 cleared, 32 on
        [InlineData(-36, 2, PdfPermissionSet.Print | PdfPermissionSet.Modify | PdfPermissionSet.Extract)] // R2: forms follow bit 6
        public void FromP_MapsTable22Bits(int p, int revision, PdfPermissionSet expected)
        {
            Assert.Equal(expected, PdfPermissions.FromP(p, revision));
        }

        [Theory]
        [InlineData(PdfPermissionSet.All, PdfPermissionSet.Print, true)]
        [InlineData(PdfPermissionSet.Print, PdfPermissionSet.Print, true)]
        [InlineData(PdfPermissionSet.Print, PdfPermissionSet.Modify, false)]
        [InlineData(PdfPermissionSet.Annotate, PdfPermissionSet.Annotate | PdfPermissionSet.Modify, true)]
        [InlineData(PdfPermissionSet.None, PdfPermissionSet.Annotate | PdfPermissionSet.Modify, false)]
        [InlineData(PdfPermissionSet.None, PdfPermissionSet.None, true)]   // nothing needed
        public void IsAllowed_AnyOfSemantics(PdfPermissionSet granted, PdfPermissionSet anyOf, bool expected)
        {
            Assert.Equal(expected, PdfPermissions.IsAllowed(granted, anyOf));
        }

        [Theory]
        [InlineData(PdfPermissionSet.All, false)]
        [InlineData(PdfPermissionSet.All & ~PdfPermissionSet.Print, true)]       // Modify allowed, still restricted
        [InlineData(PdfPermissionSet.All & ~PdfPermissionSet.Modify, true)]
        [InlineData(PdfPermissionSet.Extract, true)]
        [InlineData(PdfPermissionSet.None, true)]
        public void WriteOutNeedsUnlock_AnyRestriction(PdfPermissionSet granted, bool expected)
        {
            // Scalpel writes unprotected PDFs, so writing out a document that has ANY restriction
            // would drop them all: only an owner unlock may do that.
            Assert.Equal(expected, PdfPermissions.WriteOutNeedsUnlock(granted));
        }

        [Fact]
        public void Import_OwnerRestrictedFile_OpensWithoutPassword()
        {
            // Why Merge must check each incoming file itself: PdfSharpCore only demands the owner
            // password for Modify, so an Import open (what Merge uses) gets the pages of a
            // restricted file with no password at all.
            string path = Protected(new EncryptionOptions
            {
                UserPassword = "", OwnerPassword = "owner", AllowModify = false, AllowCopy = false,
            });
            try
            {
                using var doc = PdfSharpCore.Pdf.IO.PdfReader.Open(path, PdfSharpCore.Pdf.IO.PdfDocumentOpenMode.Import);
                Assert.Equal(1, doc.PageCount);
                Assert.True(PdfPermissions.WriteOutNeedsUnlock(PdfPermissions.Read(path)));
            }
            finally { Cleanup(path); }
        }

        private static byte[] Latin1(string s) => Encoding.GetEncoding(28591).GetBytes(s);

        private static void Cleanup(params string[] paths)
        {
            foreach (var p in paths)
                if (p != null && File.Exists(p)) { try { File.Delete(p); } catch { } }
        }
    }
}
