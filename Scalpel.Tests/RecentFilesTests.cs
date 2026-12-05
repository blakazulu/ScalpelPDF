using System.Collections.Generic;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class RecentFilesTests
    {
        [Fact]
        public void Add_PrependsNewPath()
        {
            var result = RecentFiles.Add(new List<string> { @"C:\a.pdf" }, @"C:\b.pdf");
            Assert.Equal(new[] { @"C:\b.pdf", @"C:\a.pdf" }, result);
        }

        [Fact]
        public void Add_DedupesCaseInsensitive_AndMovesToFront()
        {
            var result = RecentFiles.Add(new List<string> { @"C:\a.pdf", @"C:\b.pdf" }, @"C:\A.PDF");
            Assert.Equal(new[] { @"C:\A.PDF", @"C:\b.pdf" }, result);
        }

        [Fact]
        public void Add_CapsAtMax_DroppingOldest()
        {
            var current = new List<string>();
            for (int i = 0; i < 10; i++) current.Add($@"C:\f{i}.pdf");
            var result = RecentFiles.Add(current, @"C:\new.pdf", max: 10);
            Assert.Equal(10, result.Count);
            Assert.Equal(@"C:\new.pdf", result[0]);
            Assert.DoesNotContain(@"C:\f9.pdf", result); // oldest dropped
        }

        [Fact]
        public void Remove_IsCaseInsensitive()
        {
            var result = RecentFiles.Remove(new List<string> { @"C:\a.pdf", @"C:\b.pdf" }, @"C:\A.PDF");
            Assert.Equal(new[] { @"C:\b.pdf" }, result);
        }

        [Fact]
        public void Parse_DropsEmptyAndWhitespaceEntries()
        {
            var result = RecentFiles.Parse(@"C:\a.pdf||  |C:\b.pdf");
            Assert.Equal(new[] { @"C:\a.pdf", @"C:\b.pdf" }, result);
        }

        [Fact]
        public void Parse_NullOrEmpty_ReturnsEmpty()
        {
            Assert.Empty(RecentFiles.Parse(null));
            Assert.Empty(RecentFiles.Parse(""));
        }

        [Fact]
        public void ParseEntries_ReadsLegacyPathOnlyFormat()
        {
            var r = RecentFiles.ParseEntries(@"C:\a.pdf|C:\b.pdf");
            Assert.Equal(2, r.Count);
            Assert.Equal(@"C:\a.pdf", r[0].Path);
            Assert.Null(r[0].OpenedUtc);
        }

        [Fact]
        public void ParseEntries_ReadsTicks()
        {
            var t = new System.DateTime(2026, 12, 4, 10, 0, 0, System.DateTimeKind.Utc);
            var r = RecentFiles.ParseEntries($@"C:\a.pdf?{t.Ticks}");
            Assert.Equal(@"C:\a.pdf", r[0].Path);
            Assert.Equal(t, r[0].OpenedUtc);
            Assert.Equal(System.DateTimeKind.Utc, r[0].OpenedUtc!.Value.Kind);
        }

        [Fact]
        public void SerializeEntries_RoundTrips()
        {
            var t = new System.DateTime(2026, 12, 4, 10, 0, 0, System.DateTimeKind.Utc);
            var list = new List<RecentEntry> { new(@"C:\a b.pdf", t), new(@"C:\文件.pdf", null) };
            var round = RecentFiles.ParseEntries(RecentFiles.SerializeEntries(list));
            Assert.Equal(list, round);
        }

        [Fact]
        public void AddEntry_MovesToFrontDedupesCaseInsensitiveAndCaps()
        {
            var t = new System.DateTime(2026, 12, 4, 0, 0, 0, System.DateTimeKind.Utc);
            var cur = new List<RecentEntry>();
            for (int i = 0; i < 10; i++) cur.Add(new RecentEntry($@"C:\f{i}.pdf", t));
            var r = RecentFiles.AddEntry(cur, @"C:\F3.PDF", t.AddHours(1), max: 10);
            Assert.Equal(10, r.Count);
            Assert.Equal(@"C:\F3.PDF", r[0].Path);
            Assert.Equal(t.AddHours(1), r[0].OpenedUtc);
            Assert.Single(r, e => string.Equals(e.Path, @"C:\f3.pdf", System.StringComparison.OrdinalIgnoreCase));
            var r2 = RecentFiles.AddEntry(cur, @"C:\new.pdf", t, max: 10);
            Assert.Equal(10, r2.Count);
            Assert.DoesNotContain(r2, e => e.Path == @"C:\f9.pdf");
        }

        [Fact]
        public void RemoveEntry_IsCaseInsensitive_AndKeepsOtherTimestamps()
        {
            var t = new System.DateTime(2026, 12, 4, 0, 0, 0, System.DateTimeKind.Utc);
            var r = RecentFiles.RemoveEntry(new List<RecentEntry> { new(@"C:\a.pdf", t), new(@"C:\b.pdf", t) }, @"C:\A.PDF");
            Assert.Equal(new[] { new RecentEntry(@"C:\b.pdf", t) }, r);
        }

        [Fact]
        public void ParseEntries_IgnoresGarbageTicks()
        {
            var r = RecentFiles.ParseEntries(@"C:\a.pdf?xyz");
            Assert.Equal(@"C:\a.pdf", r[0].Path);
            Assert.Null(r[0].OpenedUtc);
        }

        [Fact]
        public void LegacyParse_StripsTimestamps()
        {
            Assert.Equal(new[] { @"C:\a.pdf" }, RecentFiles.Parse(@"C:\a.pdf?123"));
        }

        [Fact]
        public void Serialize_RoundTrips_WithSpacesAndUnicode()
        {
            var list = new List<string> { @"C:\My Docs\contrato señor.pdf", @"C:\文件.pdf" };
            var round = RecentFiles.Parse(RecentFiles.Serialize(list));
            Assert.Equal(list, round);
        }
    }
}
