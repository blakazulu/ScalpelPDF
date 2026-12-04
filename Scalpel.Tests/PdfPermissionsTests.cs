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
        public void Read_TruncatedEncryptDictionary_ReturnsAll()
        {
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1("%PDF-1.4\n5 0 obj\n<< /Filter /Standard /P -44 /R 3 /O (abc\ntrailer\n<< /Encrypt 5 0 R >>\n"));
                Assert.Equal(PdfPermissionSet.All, PdfPermissions.Read(path));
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
        public void Read_NonStandardSecurityHandler_ReturnsAll()
        {
            // Public-key security keeps its permissions inside the encrypted recipients list.
            string path = Tmp();
            try
            {
                File.WriteAllBytes(path, Latin1(
                    "%PDF-1.4\n3 0 obj\n<< /Filter /Adobe.PubSec /V 4 /P -4 >>\nendobj\ntrailer\n<< /Encrypt 3 0 R >>\n"));
                Assert.Equal(PdfPermissionSet.All, PdfPermissions.Read(path));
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
