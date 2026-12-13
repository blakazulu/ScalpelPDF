using System;
using System.Collections.Generic;
using System.Linq;

namespace Scalpel.Services
{
    /// <summary>
    /// The comment edits Mark up's Comments panel collects before "Apply changes"
    /// (MainWindow.Comments.cs). WPF-free and PDF-free: it only remembers, per comment, the text
    /// and author the user typed and whether the comment is marked for deletion, and hands
    /// <c>ApplyCommentEdits</c> the changed ones (<see cref="Pending"/>).
    ///
    /// <para>Comments are addressed by their index in <see cref="Comments"/>. Text is kept exactly
    /// as typed (logical order for Hebrew and Arabic); nothing here reorders or trims it.</para>
    /// </summary>
    public sealed class CommentEditSet
    {
        private readonly string[] _text;
        private readonly string[] _author;
        private readonly bool[] _deleted;

        public CommentEditSet(IReadOnlyList<PdfComment> comments)
        {
            Comments = comments ?? throw new ArgumentNullException(nameof(comments));
            _text = comments.Select(c => c.Contents ?? string.Empty).ToArray();
            _author = comments.Select(c => c.Author ?? string.Empty).ToArray();
            _deleted = new bool[comments.Count];
        }

        /// <summary>The comments as read from the document, in document order.</summary>
        public IReadOnlyList<PdfComment> Comments { get; }

        public int Count => Comments.Count;

        public string TextOf(int index) => _text[Check(index)];
        public string AuthorOf(int index) => _author[Check(index)];
        public bool IsDeleted(int index) => _deleted[Check(index)];

        /// <summary>True when the comment's text or author differs from the document (deleted or not).</summary>
        public bool IsEdited(int index)
        {
            Check(index);
            return !string.Equals(_text[index], Comments[index].Contents ?? string.Empty, StringComparison.Ordinal)
                || !string.Equals(_author[index], Comments[index].Author ?? string.Empty, StringComparison.Ordinal);
        }

        public void SetText(int index, string text) => _text[Check(index)] = text ?? string.Empty;

        public void SetAuthor(int index, string author) => _author[Check(index)] = author ?? string.Empty;

        /// <summary>Marks a comment for deletion, or (false) keeps it again. The typed text is kept either way.</summary>
        public void MarkDeleted(int index, bool deleted) => _deleted[Check(index)] = deleted;

        public bool HasChanges
        {
            get
            {
                for (int i = 0; i < Count; i++)
                    if (_deleted[i] || IsEdited(i)) return true;
                return false;
            }
        }

        /// <summary>
        /// The changed comments in document order, in the shape <c>ApplyCommentEdits</c> takes:
        /// each with the text and author to write, or Deleted.
        /// </summary>
        public IReadOnlyList<(PdfComment Comment, string Text, string Author, bool Deleted)> Pending
        {
            get
            {
                var list = new List<(PdfComment, string, string, bool)>();
                for (int i = 0; i < Count; i++)
                    if (_deleted[i] || IsEdited(i)) list.Add((Comments[i], _text[i], _author[i], _deleted[i]));
                return list;
            }
        }

        /// <summary>Forgets every edit: each comment goes back to what the document says.</summary>
        public void Discard()
        {
            for (int i = 0; i < Count; i++)
            {
                _text[i] = Comments[i].Contents ?? string.Empty;
                _author[i] = Comments[i].Author ?? string.Empty;
                _deleted[i] = false;
            }
        }

        /// <summary>
        /// True when <paramref name="comments"/> (read from the document again) are the same comments
        /// this set was made for, so its edits still apply to them.
        /// </summary>
        public bool IsFor(IReadOnlyList<PdfComment> comments) =>
            comments is not null && comments.Count == Count && comments.SequenceEqual(Comments);

        /// <summary>
        /// The direction a comment's text reads in, by its first strong character: true for Hebrew
        /// or Arabic, false for any other letter, null when there is no letter at all (digits and
        /// punctuation are weak and do not decide).
        /// </summary>
        public static bool? StartsRightToLeft(string? text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            foreach (char c in text!)
            {
                if (IsRtlLetter(c)) return true;
                if (char.IsLetter(c)) return false;
            }
            return null;
        }

        private static bool IsRtlLetter(char c) =>
            (c >= '֐' && c <= 'ࣿ')      // Hebrew, Arabic, Syriac, Thaana, NKo, Samaritan, Arabic ext.
            || (c >= 'יִ' && c <= '﷿')   // Hebrew and Arabic presentation forms A
            || (c >= 'ﹰ' && c <= '﻿');  // Arabic presentation forms B

        /// <summary>
        /// Reads a PDF date (/M, e.g. "D:20261201143005+02'00'"): at least the year, month and day;
        /// hours, minutes and seconds when present. The time zone is ignored (the file's own clock
        /// is what the reviewer saw). False for anything that is not such a date.
        /// </summary>
        public static bool TryParsePdfDate(string? raw, out DateTime when)
        {
            when = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw!.Trim();
            if (s.StartsWith("D:", StringComparison.Ordinal)) s = s.Substring(2);
            int digits = 0;
            while (digits < s.Length && digits < 14 && char.IsDigit(s[digits])) digits++;
            if (digits < 8) return false;

            int Part(int start, int length, int fallback) =>
                digits >= start + length ? int.Parse(s.Substring(start, length), System.Globalization.CultureInfo.InvariantCulture) : fallback;
            try
            {
                int year = Part(0, 4, 0), month = Part(4, 2, 1), day = Part(6, 2, 1);
                int hour = Part(8, 2, 0), minute = Part(10, 2, 0), second = Part(12, 2, 0);
                if (month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
                if (hour > 23 || minute > 59 || second > 59) return false;
                when = new DateTime(year, month, day, hour, minute, second);
                return true;
            }
            catch { return false; }
        }

        private int Check(int index)
        {
            if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
            return index;
        }
    }
}
