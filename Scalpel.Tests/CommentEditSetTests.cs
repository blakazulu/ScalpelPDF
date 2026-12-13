using System.Collections.Generic;
using System.Linq;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    /// <summary>
    /// The pending comment edits Mark up's Comments panel collects before "Apply changes"
    /// (Services/CommentEditSet.cs). Nothing here touches a PDF: the set only remembers what the
    /// user did to each comment and hands ApplyCommentEdits the changed ones.
    /// </summary>
    public class CommentEditSetTests
    {
        private static PdfComment Note(int page, int annot, string text, string author = "Dana") =>
            new(page + 1, "Text", author, text, "D:20261201120000", false, page, annot);

        private static CommentEditSet Three() =>
            new([Note(0, 0, "first"), Note(0, 1, "second"), Note(1, 0, "third")]);

        [Fact]
        public void SetText_ThenHasChanges()
        {
            var set = Three();
            Assert.False(set.HasChanges);
            Assert.Empty(set.Pending);

            set.SetText(1, "second, corrected");

            Assert.True(set.HasChanges);
            var change = Assert.Single(set.Pending);
            Assert.Same(set.Comments[1], change.Comment);
            Assert.Equal("second, corrected", change.Text);
            Assert.Equal("Dana", change.Author);
            Assert.False(change.Deleted);
        }

        [Fact]
        public void SetText_BackToTheOriginal_IsNoChange()
        {
            var set = Three();
            set.SetText(0, "edited");
            set.SetText(0, "first");
            Assert.False(set.HasChanges);
            Assert.Empty(set.Pending);
        }

        [Fact]
        public void SetAuthor_IsAChange()
        {
            var set = Three();
            set.SetAuthor(2, "Lee");
            var change = Assert.Single(set.Pending);
            Assert.Equal("Lee", change.Author);
            Assert.Equal("third", change.Text);
        }

        [Fact]
        public void MarkDeletedTwice_Restores()
        {
            var set = Three();
            set.MarkDeleted(0, true);
            Assert.True(set.HasChanges);
            Assert.True(set.IsDeleted(0));
            Assert.True(Assert.Single(set.Pending).Deleted);

            set.MarkDeleted(0, false);
            Assert.False(set.HasChanges);
            Assert.False(set.IsDeleted(0));
            Assert.Empty(set.Pending);
        }

        [Fact]
        public void Deleted_KeepsTheTypedTextForWhenItIsRestored()
        {
            var set = Three();
            set.SetText(0, "typed");
            set.MarkDeleted(0, true);
            set.MarkDeleted(0, false);
            Assert.Equal("typed", set.TextOf(0));
            Assert.Equal("typed", Assert.Single(set.Pending).Text);
        }

        [Fact]
        public void EditingOne_KeepsOthersPendingEdit()
        {
            var set = Three();
            set.SetText(0, "one");
            set.MarkDeleted(2, true);
            set.SetText(1, "two");
            set.SetText(1, "two, again");

            var pending = set.Pending;
            Assert.Equal(3, pending.Count);
            // In document order, each with its own edit.
            Assert.Equal("one", pending[0].Text);
            Assert.Equal("two, again", pending[1].Text);
            Assert.True(pending[2].Deleted);
            Assert.Same(set.Comments[2], pending[2].Comment);
        }

        [Fact]
        public void Discard_ClearsAll()
        {
            var set = Three();
            set.SetText(0, "one");
            set.SetAuthor(1, "Lee");
            set.MarkDeleted(2, true);

            set.Discard();

            Assert.False(set.HasChanges);
            Assert.Empty(set.Pending);
            Assert.Equal("first", set.TextOf(0));
            Assert.Equal("Dana", set.AuthorOf(1));
            Assert.False(set.IsDeleted(2));
        }

        [Fact]
        public void Pending_PreservesRtlTextVerbatim()
        {
            const string hebrew = "שלום עולם, page 2 תוקן";
            const string author = "דנה";
            var set = Three();
            set.SetText(0, hebrew);
            set.SetAuthor(0, author);

            var change = Assert.Single(set.Pending);
            Assert.Equal(hebrew, change.Text);           // logical order, unchanged, no reordering
            Assert.Equal(author, change.Author);
            Assert.Equal(hebrew.Length, change.Text.Length);
        }

        [Fact]
        public void Many_Comments_150_AllAddressable()
        {
            var comments = Enumerable.Range(0, 150).Select(i => Note(i / 10, i % 10, $"note {i}")).ToList();
            var set = new CommentEditSet(comments);
            Assert.Equal(150, set.Count);

            for (int i = 0; i < 150; i += 3) set.SetText(i, $"edited {i}");
            set.MarkDeleted(149, true);

            var pending = set.Pending;
            Assert.Equal(51, pending.Count);   // 0, 3, ..., 147 edited (50) + 149 deleted
            Assert.Equal("edited 147", pending[49].Text);
            Assert.True(pending[50].Deleted);
            Assert.Same(comments[149], pending[50].Comment);
            Assert.Equal("note 148", set.TextOf(148));
        }

        [Fact]
        public void IndexOutsideTheList_Throws()
        {
            var set = Three();
            Assert.Throws<System.ArgumentOutOfRangeException>(() => set.SetText(3, "x"));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => set.MarkDeleted(-1, true));
        }

        [Theory]
        [InlineData("שלום world", true)]      // Hebrew first
        [InlineData("12. مرحبا", true)]   // digits are weak: Arabic decides
        [InlineData("Hello שלום", false)]      // Latin first
        [InlineData("Привет", false)] // Cyrillic is left to right
        public void StartsRightToLeft_ByFirstStrongCharacter(string text, bool rtl)
        {
            Assert.Equal(rtl, CommentEditSet.StartsRightToLeft(text));
        }

        [Theory]
        [InlineData("")]
        [InlineData("  123 - ...")]
        public void StartsRightToLeft_NullWithoutAStrongCharacter(string text)
        {
            Assert.Null(CommentEditSet.StartsRightToLeft(text));
        }

        [Theory]
        [InlineData("D:20261201143005", 2026, 12, 1, 14, 30)]
        [InlineData("D:20261201143005+02'00'", 2026, 12, 1, 14, 30)]
        [InlineData("D:202612011430", 2026, 12, 1, 14, 30)]
        [InlineData("D:20261201", 2026, 12, 1, 0, 0)]
        [InlineData("20261201143005Z", 2026, 12, 1, 14, 30)]
        public void TryParsePdfDate_ReadsTheFileStamp(string raw, int y, int mo, int d, int h, int mi)
        {
            Assert.True(CommentEditSet.TryParsePdfDate(raw, out var when));
            Assert.Equal(new System.DateTime(y, mo, d, h, mi, when.Second), when);
        }

        [Theory]
        [InlineData("")]
        [InlineData("yesterday")]
        [InlineData("D:2026")]
        [InlineData("D:20261345")]
        public void TryParsePdfDate_RefusesWhatIsNotADate(string raw)
        {
            Assert.False(CommentEditSet.TryParsePdfDate(raw, out _));
        }

        [Fact]
        public void IsFor_TheSameCommentsOnly()
        {
            var set = Three();
            Assert.True(set.IsFor([Note(0, 0, "first"), Note(0, 1, "second"), Note(1, 0, "third")]));
            Assert.False(set.IsFor([Note(0, 0, "first"), Note(0, 1, "second")]));
            Assert.False(set.IsFor([Note(0, 0, "first"), Note(0, 1, "changed"), Note(1, 0, "third")]));
        }
    }
}
