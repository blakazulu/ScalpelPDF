using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Mark up's Comments and Clear tools, drawn in the task panel (plan
        // docs/superpowers/plans/2026-12-05-task-home-stage2.md, Task 3). They replace the
        // CommentsWindow dialog and the instant "Clear Page Annotations".
        //
        // Comments: one card per comment the document carries (PdfComments.Read, free to read).
        // Edits collect in the session's CommentEditSet and are written only by "Apply changes",
        // which goes through RequirePermission(Annotate | Modify) and ApplyCommentEdits exactly as
        // the dialog's Save did. The cards are rebuilt from the active document on every render;
        // the pending edits survive re-renders in the same tab and are discarded (with a status
        // line) when the tab is left (DeactivateSession), so they can never land in another tab.
        //
        // Clear: "Remove the N marks on this page" (the overlay marks of the current page), then an
        // in-panel Keep / Remove confirmation, then ClearPageMarks. Not on the undo stack (as before).
        // ============================================================

        /// <summary>Redraws Mark up's Clear surface for the current page (null while it is not on screen).</summary>
        private Action? _clearSurfaceRefresh;
        /// <summary>True while "Apply changes" writes (a re-render during its reload must not report the edits as stale).</summary>
        private bool _applyingCommentEdits;

        /// <summary>Registers the Comments and Clear tool content (called from InitToolbox).</summary>
        private void InitCommentsAndClear()
        {
            RegisterToolContent(TaskId.MarkUp, "comments", _ => BuildCommentsContent());
            RegisterToolContent(TaskId.MarkUp, "clear", _ => BuildClearContent(), (_, _) => _clearSurfaceRefresh = null);
        }

        /// <summary>
        /// Shows Mark up with panel tool <paramref name="toolId"/> (Comments or Clear) selected: the
        /// canvas tool is put down first, as a click on the strip does. Used by the More rows and
        /// the page context menu.
        /// </summary>
        private void ShowMarkUpTool(string toolId)
        {
            if (!RequireOpenDoc()) return;
            // The context menu can get here while a long operation runs (RunCommand already refuses).
            if (_longOps.IsBusy)
            {
                ShowToast(Loc("Str_Op_Busy"));
                return;
            }
            var s = _s;
            var state = s.Wizards.For(TaskCatalog.Get(TaskId.MarkUp));
            _toolboxRefreshSuppressed++;
            try
            {
                if (_currentTool != EditTool.Select) SetTool(EditTool.Select);
                state.SelectTool(toolId);
            }
            finally { _toolboxRefreshSuppressed--; }

            if (CurrentTask != TaskId.MarkUp) SetTask(TaskId.MarkUp);
            else RefreshToolbox(s);
            if (_taskPanelCollapsed) ShowTaskPanel(true);
        }

        // ------------------------------------------------------------
        // Comments
        // ------------------------------------------------------------

        private FrameworkElement BuildCommentsContent()
        {
            var s = _s;
            var root = new StackPanel();
            if (_doc is null) return root;

            var comments = PdfComments.Read(_doc);
            if (comments.Count == 0)
            {
                s.CommentEdits = null;
                s.CommentEditorsOpen.Clear();
                var none = PanelKeyText("Str_Comments_None", 12.5, "TextInk2");
                AutomationProperties.SetAutomationId(none, "Cmt_None");
                root.Children.Add(none);
                return root;
            }

            // The pending edits still apply when the document carries the same comments; otherwise
            // (undo, a reload, a page operation) they are for comments that are gone or moved.
            if (s.CommentEdits is not { } set || !set.IsFor(comments))
            {
                // (Not while Apply itself reloads the document: those edits were just written.)
                if (s.CommentEdits?.HasChanges == true && !_applyingCommentEdits) SetStatus(Loc("Str_Cmt_Stale"));
                set = new CommentEditSet(comments);
                s.CommentEdits = set;
                s.CommentEditorsOpen.Clear();
            }

            var summary = PanelText(string.Format(Loc("Str_Comments_Summary"), comments.Count), 12.5, "TextInk2", FontWeights.Medium);
            AutomationProperties.SetAutomationId(summary, "Cmt_Summary");
            root.Children.Add(summary);
            var hint = PanelKeyText("Str_Cmt_Hint", 12, "TextInk3");
            hint.Margin = new Thickness(0, 2, 0, 10);
            root.Children.Add(hint);

            // Apply / Discard: shown only while something is pending, above the list so a long list
            // does not hide it.
            var apply = new Button
            {
                Style = (Style)FindResource("WizardPrimaryButton"),
                Content = Loc("Str_Cmt_Apply"),
                Margin = new Thickness(0, 0, 8, 0),
            };
            AutomationProperties.SetAutomationId(apply, "Cmt_Apply");
            apply.Click += (_, _) => ApplyPendingCommentEdits(s);
            var discard = new Button { Style = (Style)FindResource("WizardSecondaryButton"), Content = Loc("Str_Cmt_Discard") };
            AutomationProperties.SetAutomationId(discard, "Cmt_Discard");
            discard.Click += (_, _) => DiscardPendingCommentEdits(s);
            var applyBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            applyBar.Children.Add(apply);
            applyBar.Children.Add(discard);
            void SyncApplyBar() => applyBar.Visibility = set.HasChanges ? Visibility.Visible : Visibility.Collapsed;
            SyncApplyBar();
            root.Children.Add(applyBar);

            for (int i = 0; i < set.Count; i++)
                root.Children.Add(BuildCommentCard(s, set, i, SyncApplyBar));
            return root;
        }

        /// <summary>One comment: author, page and date, the text (in its own direction), then Go to page, Edit and Delete.</summary>
        private Border BuildCommentCard(DocumentSession s, CommentEditSet set, int index, Action changed)
        {
            var comment = set.Comments[index];
            var stack = new StackPanel();

            var author = PanelText("", 13, "TextInk", FontWeights.SemiBold);
            stack.Children.Add(author);

            string meta = string.Format(Loc("Str_Cmt_Page"), comment.PageNumber);
            if (CommentEditSet.TryParsePdfDate(comment.Modified, out var when))
                meta += "  ·  " + when.ToString("g", CultureInfo.CurrentCulture);
            var metaText = PanelText(meta, 11.5, "TextInk3");
            metaText.Margin = new Thickness(0, 1, 0, 6);
            stack.Children.Add(metaText);

            var text = PanelText("", 12.5, "TextInk2");
            AutomationProperties.SetAutomationId(text, $"Cmt_Text_{index}");
            stack.Children.Add(text);

            var deletedNote = PanelKeyText("Str_Cmt_WillDelete", 11.5, "DangerRed", FontWeights.Medium);
            deletedNote.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(deletedNote);

            // The edit boxes are made the first time they are opened (a long list stays light).
            var editor = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            stack.Children.Add(editor);

            var links = new WrapPanel { Margin = new Thickness(-6, 6, 0, -4) };
            var goTo = CommentLink(Loc("Str_Cmt_GoTo"), $"Cmt_GoTo_{index}", "TextInk2");
            goTo.Click += (_, _) => GoToCommentPage(s, comment);
            var editBtn = CommentLink("", $"Cmt_Edit_{index}", "TextInk2");
            var deleteBtn = CommentLink("", $"Cmt_Delete_{index}", "DangerRed");
            links.Children.Add(goTo);
            links.Children.Add(editBtn);
            links.Children.Add(deleteBtn);
            stack.Children.Add(links);

            var card = new Border
            {
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8), Child = stack,
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBg");
            card.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            AutomationProperties.SetAutomationId(card, $"Cmt_Card_{index}");

            void Update()
            {
                string who = set.AuthorOf(index);
                author.Text = who.Length > 0 ? who : comment.Kind;
                SetTextDirection(author, who);
                string body = set.TextOf(index);
                text.Text = body.Length > 0 ? body : Loc("Str_Cmt_NoText");
                SetTextDirection(text, body);
                bool deleted = set.IsDeleted(index);
                text.TextDecorations = deleted ? TextDecorations.Strikethrough : null;
                deletedNote.Visibility = deleted ? Visibility.Visible : Visibility.Collapsed;
                author.Opacity = text.Opacity = metaText.Opacity = deleted ? 0.55 : 1;
                bool open = s.CommentEditorsOpen.Contains(index) && !deleted;
                editor.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                SetLinkText(editBtn, Loc(open ? "Str_Cmt_EditDone" : "Str_Cmt_Edit"));
                editBtn.IsEnabled = !deleted;
                SetLinkText(deleteBtn, Loc(deleted ? "Str_Cmt_Restore" : "Str_Cmt_Delete"));
                changed();
            }

            void EnsureEditor()
            {
                if (editor.Children.Count > 0) return;
                editor.Children.Add(PanelKeyText("Str_Cmt_Author", 11.5, "TextInk3", FontWeights.Medium));
                var authorBox = CommentInput(set.AuthorOf(index), $"Cmt_AuthorBox_{index}", Loc("Str_Cmt_Author"), multiline: false);
                authorBox.TextChanged += (_, _) => { set.SetAuthor(index, authorBox.Text); Update(); };
                editor.Children.Add(authorBox);
                editor.Children.Add(PanelKeyText("Str_Cmt_Text", 11.5, "TextInk3", FontWeights.Medium));
                var textBox = CommentInput(set.TextOf(index), $"Cmt_TextBox_{index}", Loc("Str_Cmt_Text"), multiline: true);
                textBox.TextChanged += (_, _) => { set.SetText(index, textBox.Text); Update(); };
                editor.Children.Add(textBox);
            }

            editBtn.Click += (_, _) =>
            {
                if (!s.CommentEditorsOpen.Remove(index))
                {
                    s.CommentEditorsOpen.Add(index);
                    EnsureEditor();
                }
                Update();
                if (s.CommentEditorsOpen.Contains(index) && editor.Children.Count > 3 && editor.Children[3] is TextBox tb)
                {
                    tb.Focus();
                    tb.CaretIndex = tb.Text.Length;
                }
            };
            deleteBtn.Click += (_, _) =>
            {
                set.MarkDeleted(index, !set.IsDeleted(index));
                Update();
            };

            if (s.CommentEditorsOpen.Contains(index)) EnsureEditor();
            Update();
            return card;
        }

        /// <summary>A text link on a comment card (Go to page, Edit, Delete).</summary>
        private Button CommentLink(string label, string automationId, string brushKey)
        {
            var tb = PanelText(label, 12, brushKey, FontWeights.Medium);
            tb.TextWrapping = TextWrapping.NoWrap;
            var b = new Button { Style = (Style)FindResource("WizardLinkButton"), Content = tb, Margin = new Thickness(0, 0, 2, 0) };
            AutomationProperties.SetAutomationId(b, automationId);
            AutomationProperties.SetName(b, label);
            return b;
        }

        private static void SetLinkText(Button link, string label)
        {
            if (link.Content is TextBlock tb) tb.Text = label;
            AutomationProperties.SetName(link, label);
        }

        /// <summary>An edit box on a comment card; it reads in its text's own direction.</summary>
        private TextBox CommentInput(string value, string automationId, string name, bool multiline)
        {
            var tb = new TextBox
            {
                Text = value, Padding = new Thickness(8, 6, 8, 6),
                FontFamily = (FontFamily)FindResource("FontUI"),
                Margin = new Thickness(0, 3, 0, 8),
            };
            if (multiline)
            {
                tb.AcceptsReturn = true;
                tb.TextWrapping = TextWrapping.Wrap;
                tb.MinHeight = 64;
                tb.MaxHeight = 220;
                tb.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            StyleInput(tb);
            tb.SetResourceReference(TextBoxBase.CaretBrushProperty, "Accent");
            SetTextDirection(tb, value);
            // Re-checked as the user types: Hebrew or Arabic typed into an empty or Latin box turns it right to left.
            tb.TextChanged += (_, _) => SetTextDirection(tb, tb.Text);
            AutomationProperties.SetAutomationId(tb, automationId);
            AutomationProperties.SetName(tb, name);
            return tb;
        }

        /// <summary>Hebrew or Arabic text reads right to left, other text left to right; no letters: the window's direction.</summary>
        private static void SetTextDirection(FrameworkElement element, string text)
        {
            switch (CommentEditSet.StartsRightToLeft(text))
            {
                case true: element.FlowDirection = FlowDirection.RightToLeft; break;
                case false: element.FlowDirection = FlowDirection.LeftToRight; break;
                default: element.ClearValue(FrameworkElement.FlowDirectionProperty); break;
            }
        }

        private void GoToCommentPage(DocumentSession s, PdfComment comment)
        {
            if (!ReferenceEquals(s, _s) || _doc is null) return;
            int page = comment.PageIndex >= 0 ? comment.PageIndex : comment.PageNumber - 1;
            if (page >= 0 && page < _doc.PageCount) PageList.SelectedIndex = page;
        }

        /// <summary>"Apply changes": writes the pending edits into the open document (owner permission first, as before).</summary>
        private void ApplyPendingCommentEdits(DocumentSession s)
        {
            if (!ReferenceEquals(s, _s) || _doc is null || s.CommentEdits is not { HasChanges: true } set) return;
            if (_longOps.IsBusy)
            {
                ShowToast(Loc("Str_Op_Busy"));
                return;
            }
            try
            {
                // The edits locate their comments by page and position: they must still be the
                // comments the edits were made on (an undo since then may have changed them).
                if (!set.IsFor(PdfComments.Read(_doc)))
                {
                    s.CommentEdits = null;
                    s.CommentEditorsOpen.Clear();
                    SetStatus(Loc("Str_Cmt_Stale"));
                    RefreshToolbox(s);
                    return;
                }
                // Reading the notes is free; changing or deleting them is annotating.
                if (!RequirePermission(PdfPermissionSet.Annotate | PdfPermissionSet.Modify)) return;
                if (!ReferenceEquals(s, _s) || _doc is null) return;

                _applyingCommentEdits = true;
                try { ApplyCommentEdits(set.Pending); }
                finally { _applyingCommentEdits = false; }
                // Cleared only once the write succeeded: if it throws, the edits stay pending.
                if (ReferenceEquals(s.CommentEdits, set))
                {
                    s.CommentEdits = null;
                    s.CommentEditorsOpen.Clear();
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Tools", "comments.fail", ex.Message, ex);
                ScalpelDialog.Show(this, ex.Message, Loc("Str_Tool_Comments"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            RefreshToolbox(s);
        }

        private void DiscardPendingCommentEdits(DocumentSession s)
        {
            if (!ReferenceEquals(s, _s)) return;
            s.CommentEdits?.Discard();
            s.CommentEditorsOpen.Clear();
            SetStatus(Loc("Str_Cmt_Discarded"));
            RefreshToolbox(s);
        }

        /// <summary>
        /// The active tab is being left (DeactivateSession): its comment edits not applied yet are
        /// discarded, with a status line, so they can never be applied to another document.
        /// </summary>
        private void DiscardCommentEditsOnLeave()
        {
            var s = _s;
            bool had = s.CommentEdits?.HasChanges == true;
            s.CommentEdits = null;
            s.CommentEditorsOpen.Clear();
            if (!had) return;

            string message = string.Format(Loc("Str_Cmt_DiscardedOnSwitch"), s.DisplayName);
            Logger.Info("Tools", "comments.discarded", "Pending comment edits discarded on leaving the tab");
            ShowToast(message);
            // After the switch: the incoming tab sets its own status line first.
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => SetStatus(message)));
        }

        // ------------------------------------------------------------
        // Clear
        // ------------------------------------------------------------

        private int PageMarkCount(int pageIndex) =>
            pageIndex >= 0 && _annotations.TryGetValue(pageIndex, out var list) ? list.Count : 0;

        /// <summary>
        /// Removes every overlay mark on page <paramref name="pageIndex"/> (what "Clear Page
        /// Annotations" did). Returns how many were removed. Not on the undo stack, as before.
        /// </summary>
        private int ClearPageMarks(int pageIndex)
        {
            if (pageIndex < 0) return 0;
            int removed = 0;
            if (_annotations.TryGetValue(pageIndex, out var list) && list.Count > 0)
            {
                removed = list.Count;
                list.Clear();
                MarkDirty();
            }
            ClearSelection();
            // Redraw the page's own surface: in Scroll, Grid and Two pages that is its overlay in
            // _continuousCanvases, not _annotationCanvas (which shows only the primary page, and
            // also carries form fields and search highlights that must stay). A page not on screen
            // has nothing to redraw.
            if (_continuousCanvases.ContainsKey(pageIndex)
                || (_viewMode != ViewMode.Continuous && _annotationCanvas.Tag is int shown && shown == pageIndex))
                RenderAllAnnotations(pageIndex);
            SetStatus(Loc("Str_Clear_Done"));
            Logger.Info("Edit", "annotations.cleared", "Page marks cleared", new { page = pageIndex + 1, removed });
            return removed;
        }

        /// <summary>The Clear surface: the remove button for the current page, then the Keep / Remove confirmation.</summary>
        private FrameworkElement BuildClearContent()
        {
            // Focusable (not a tab stop) so the focus has somewhere to land when its button goes away.
            var host = new StackPanel { Focusable = true };
            KeyboardNavigation.SetIsTabStop(host, false);
            AutomationProperties.SetAutomationId(host, "Clear_Surface");
            bool confirming = false;
            int shownPage = PageList.SelectedIndex;

            void Fill()
            {
                bool hadFocus = host.IsKeyboardFocusWithin;
                host.Children.Clear();
                int page = PageList.SelectedIndex;
                if (page != shownPage) confirming = false;
                shownPage = page;
                int count = PageMarkCount(page);
                if (count == 0) confirming = false;

                if (!confirming)
                {
                    string label = count switch
                    {
                        0 => Loc("Str_Clear_None"),
                        1 => Loc("Str_Clear_RemoveOne"),
                        _ => string.Format(Loc("Str_Clear_RemoveMany"), count),
                    };
                    var remove = ClearButton(label, "Clear_Remove");
                    remove.IsEnabled = count > 0;
                    remove.HorizontalAlignment = HorizontalAlignment.Stretch;
                    remove.Click += (_, _) =>
                    {
                        if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                        confirming = true;
                        Fill();
                    };
                    host.Children.Add(remove);
                    // The focused button may just have gone (Remove cleared the page): keep the focus
                    // in the surface rather than dropping it out of the panel.
                    if (hadFocus)
                    {
                        if (remove.IsEnabled) remove.Focus();
                        else host.Focus();
                    }
                    return;
                }

                var card = new Border
                {
                    CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1.5),
                    Padding = new Thickness(12, 10, 12, 12),
                };
                card.SetResourceReference(Border.BackgroundProperty, "CardBg");
                card.SetResourceReference(Border.BorderBrushProperty, "DangerRed");
                AutomationProperties.SetAutomationId(card, "Clear_Confirm");
                var stack = new StackPanel();
                stack.Children.Add(PanelText(string.Format(Loc("Str_Clear_Confirm"), page + 1), 12.5, "TextInk", FontWeights.Medium));
                var buttons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 10, 0, 0) };
                var keep = new Button
                {
                    Style = (Style)FindResource("WizardSecondaryButton"), Content = Loc("Str_Clear_Keep"),
                    Margin = new Thickness(0, 0, 4, 0),
                };
                AutomationProperties.SetAutomationId(keep, "Clear_Keep");
                keep.Click += (_, _) => { confirming = false; Fill(); };
                var confirm = ClearButton(Loc("Str_Clear_Remove"), "Clear_ConfirmRemove");
                confirm.Margin = new Thickness(4, 0, 0, 0);
                confirm.Click += (_, _) =>
                {
                    if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                    ClearPageMarks(shownPage);
                    confirming = false;
                    Fill();
                };
                buttons.Children.Add(keep);
                buttons.Children.Add(confirm);
                stack.Children.Add(buttons);
                card.Child = stack;
                host.Children.Add(card);
                // The safe choice takes the focus.
                if (hadFocus) keep.Focus();
            }

            _clearSurfaceRefresh = Fill;
            Fill();
            return host;
        }

        /// <summary>A danger-coloured secondary button (the Clear actions).</summary>
        private Button ClearButton(string label, string automationId)
        {
            // Wraps instead of clipping: some languages need two lines in the 300 px panel.
            var text = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            var b = new Button
            {
                Style = (Style)FindResource("WizardSecondaryButton"), Content = text,
                Height = double.NaN, MinHeight = 40, Padding = new Thickness(14, 8, 14, 8),
            };
            AutomationProperties.SetName(b, label);
            b.SetResourceReference(Control.ForegroundProperty, "DangerRed");
            b.SetResourceReference(Control.BorderBrushProperty, "DangerRed");
            AutomationProperties.SetAutomationId(b, automationId);
            return b;
        }
    }
}
