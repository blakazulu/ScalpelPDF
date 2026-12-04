using System.Collections.Generic;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class TempReleasePolicyTests
    {
        private const string Old = @"C:\Users\x\AppData\Local\Scalpel\Temp\scalpel_p1_temp_old.pdf";
        private const string Cur = @"C:\Users\x\AppData\Local\Scalpel\Temp\scalpel_p1_temp_new.pdf";
        private const string Orig = @"C:\Docs\report.pdf";

        [Fact]
        public void CanDelete_Unreferenced_True()
            => Assert.True(TempReleasePolicy.CanDelete(Old, Cur, Orig, new[] { @"C:\other\a.pdf" }));

        [Fact]
        public void CanDelete_IsCurrent_False()
            => Assert.False(TempReleasePolicy.CanDelete(Cur, Cur, Orig, new List<string>()));

        [Fact]
        public void CanDelete_IsOriginal_False()
            => Assert.False(TempReleasePolicy.CanDelete(Orig, Cur, Orig, new List<string>()));

        [Fact]
        public void CanDelete_InUndoStack_False()
            => Assert.False(TempReleasePolicy.CanDelete(Old, Cur, Orig, new[] { Old }));

        [Fact]
        public void CanDelete_CaseDiffers_StillFalse()
        {
            Assert.False(TempReleasePolicy.CanDelete(Old.ToUpperInvariant(), Cur, Orig, new[] { Old }));
            Assert.False(TempReleasePolicy.CanDelete(Orig.ToLowerInvariant(), Cur, Orig, new List<string>()));
            Assert.False(TempReleasePolicy.CanDelete(Cur.ToUpperInvariant(), Cur, Orig, new List<string>()));
        }

        [Fact]
        public void CanDelete_NullOrEmptyCandidate_False()
        {
            Assert.False(TempReleasePolicy.CanDelete("", Cur, Orig, new List<string>()));
            Assert.False(TempReleasePolicy.CanDelete(null!, Cur, Orig, new List<string>()));
        }

        [Fact]
        public void CanDelete_SaveChain_KeepsOnlyTheCopyThumbnailsRead()
        {
            // Save swaps the working copy but leaves the thumbnails on the one they were built from.
            // Save 1: W0 -> C1, thumbnails still read W0, so W0 stays.
            const string W0 = @"C:\Users\x\AppData\Local\Scalpel\Temp\scalpel_p1_temp_w0.pdf";
            const string C1 = @"C:\Users\x\AppData\Local\Scalpel\Temp\scalpel_p1_clean_c1.pdf";
            const string C2 = @"C:\Users\x\AppData\Local\Scalpel\Temp\scalpel_p1_clean_c2.pdf";
            Assert.False(TempReleasePolicy.CanDelete(W0, C1, Orig, new[] { W0 }));
            // Save 2: C1 -> C2; nothing reads C1 any more.
            Assert.True(TempReleasePolicy.CanDelete(C1, C2, Orig, new[] { W0 }));
            // A later page-op reload moves the thumbnails to its new file: W0 can go then.
            Assert.True(TempReleasePolicy.CanDelete(W0, Cur, Orig, new[] { Cur }));
        }

        [Fact]
        public void CanDelete_NullCurrentAndOriginal_StillSafeForUnreferenced()
            => Assert.True(TempReleasePolicy.CanDelete(Old, null, null, new List<string>()));
    }
}
