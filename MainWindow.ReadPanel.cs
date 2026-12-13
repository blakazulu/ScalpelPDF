using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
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
        // Read and search's four tools, drawn in the task panel (plan
        // docs/superpowers/plans/2026-12-05-task-home-stage2.md, Task 4):
        //   search  - the search box (search as you type, debounced), "3 of 5", previous / next and
        //             the result list (page + snippet, the match in bold); replaces the bar that
        //             used to be injected over the canvas. The logic is in MainWindow.Search.cs.
        //   outline - the document outline as a tree (same entries as the sidebar's Outlines tab).
        //   layout  - One page / Scroll / Two pages / Grid (the same handlers as the More rows) and
        //             Fit: Width / Whole page.
        //   rotate  - Left / Right: Rotate view, a display-only turn (MainWindow.ViewMode.cs).
        // Each tool's content is rebuilt from the document on screen on every render; what belongs
        // to a document (the search query, the view rotation) is on its DocumentSession, so every
        // tab keeps its own, and the controls' closures check the session they were built for.
        // ============================================================

        /// <summary>At most this many result rows are listed ("and N more" after them).</summary>
        private const int MaxSearchRows = 500;

        // The search tool on screen (null while it is not: see TearDownSearchContent).
        private TextBox? _searchBox;
        private TextBlock? _searchCounter;
        private TextBlock? _searchSummary;
        private StackPanel? _searchResultsHost;
        private Button? _searchPrevBtn, _searchNextBtn;
        private readonly List<Button> _searchRowButtons = [];
        private DispatcherTimer? _searchDebounce;
        private DocumentSession? _searchDebounceFor;

        // The outline tree and the layout cards on screen.
        private TreeView? _readOutlineTree;
        /// <summary>Re-checks the Page layout cards (null while they are not on screen).</summary>
        private Action? _readLayoutRefresh;
        private int _readLayoutGen;

        /// <summary>Registers Read's tool content (called from InitToolbox).</summary>
        private void InitReadPanel()
        {
            RegisterToolContent(TaskId.Read, "search", _ => BuildSearchContent(), (_, _) => TearDownSearchContent());
            RegisterToolContent(TaskId.Read, "outline", _ => BuildOutlineContent(), (_, _) => _readOutlineTree = null);
            RegisterToolContent(TaskId.Read, "layout", _ => BuildLayoutContent(), (_, _) => _readLayoutRefresh = null);
            RegisterToolContent(TaskId.Read, "rotate", _ => BuildRotateContent());
        }

        /// <summary>
        /// Ctrl+F, F3 with no search on screen, and the "Find text" More row: shows Read with its
        /// search tool selected (and the panel, leaving full screen, where the panel cannot show),
        /// then focuses the search box with its text selected.
        /// </summary>
        private void ShowReadSearch(bool focusBox = true)
        {
            if (_longOps.IsBusy)
            {
                ShowToast(Loc("Str_Op_Busy"));
                return;
            }
            if (_fullScreen) ApplyFullScreen(false);   // the search lives in the task panel
            var s = _s;
            var state = s.Wizards.For(TaskCatalog.Get(TaskId.Read));
            _toolboxRefreshSuppressed++;
            try { state.SelectTool("search"); }
            finally { _toolboxRefreshSuppressed--; }

            if (CurrentTask != TaskId.Read) SetTask(TaskId.Read);
            else RefreshToolbox(s);
            if (_taskPanelCollapsed) ShowTaskPanel(true);
            if (!focusBox) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (!ReferenceEquals(s, _s) || _searchBox is not { } box) return;
                box.Focus();
                Keyboard.Focus(box);
                box.SelectAll();
            }));
        }

        // ------------------------------------------------------------
        // Search
        // ------------------------------------------------------------

        private FrameworkElement BuildSearchContent()
        {
            var s = _s;
            var root = new StackPanel();
            if (_doc is null) return root;

            var box = new TextBox
            {
                Text = s.SearchQuery ?? "",
                Padding = new Thickness(8, 6, 8, 6),
                FontFamily = (FontFamily)FindResource("FontUI"),
                VerticalContentAlignment = VerticalAlignment.Center,
                MinHeight = 34,
            };
            StyleInput(box);
            box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Accent");
            SetTextDirection(box, box.Text);
            box.ToolTip = Loc("Str_Search_Hint");
            AutomationProperties.SetAutomationId(box, "Search_Box");
            AutomationProperties.SetName(box, Loc("Str_Search_BoxName"));
            AutomationProperties.SetHelpText(box, Loc("Str_Search_Hint"));
            box.TextChanged += (_, _) => SearchBox_TextChanged(s, box);
            box.KeyDown += (_, e) => SearchBox_KeyDown(s, box, e);

            var prev = SearchNavButton(next: false);
            prev.Click += (_, _) => { if (ReferenceEquals(s, _s)) SearchPrevResult(); };
            var next = SearchNavButton(next: true);
            next.Click += (_, _) => { if (ReferenceEquals(s, _s)) SearchNextResult(); };

            // [ box ][ prev ][ next ] (mirrored in a right-to-left window)
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(next, Dock.Right);
            DockPanel.SetDock(prev, Dock.Right);
            row.Children.Add(next);
            row.Children.Add(prev);
            row.Children.Add(box);
            root.Children.Add(row);

            var counter = PanelText("", 13, "TextInk", FontWeights.SemiBold);
            counter.Margin = new Thickness(0, 10, 0, 0);
            AutomationProperties.SetAutomationId(counter, "Search_Counter");
            root.Children.Add(counter);
            var summary = PanelText("", 12, "TextInk3");
            summary.Margin = new Thickness(0, 1, 0, 0);
            AutomationProperties.SetAutomationId(summary, "Search_Summary");
            root.Children.Add(summary);

            var results = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            AutomationProperties.SetAutomationId(results, "Search_Results");
            root.Children.Add(results);

            _searchBox = box;
            _searchCounter = counter;
            _searchSummary = summary;
            _searchResultsHost = results;
            _searchPrevBtn = prev;
            _searchNextBtn = next;
            _searchRowButtons.Clear();

            UpdateSearchUi(rebuildRows: true);
            if (NormalizedQuery(s.SearchQuery).Length >= SearchMinLength)
            {
                if (SearchIsFresh(s))
                {
                    DrawAllSearchHighlights();
                }
                else
                {
                    // Results found again from THIS document (a reload dropped them, or the query
                    // changed before they were found), once the page it shows is up. The view stays
                    // where it is. A tab switch alone keeps them fresh: no search runs then.
                    int gen = _sessionGeneration;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    {
                        if (IsStale(gen) || !ReferenceEquals(s, _s) || !ReferenceEquals(_searchBox, box) || SearchIsFresh(s)) return;
                        RunSearch(s, s.SearchQuery, navigate: false);
                    }));
                }
            }
            return root;
        }

        /// <summary>The search tool leaves the screen: its controls are forgotten and its highlights removed (the results stay).</summary>
        private void TearDownSearchContent()
        {
            StopSearchDebounce();
            _searchBox = null;
            _searchCounter = null;
            _searchSummary = null;
            _searchResultsHost = null;
            _searchPrevBtn = _searchNextBtn = null;
            _searchRowButtons.Clear();
            ClearSearchHighlights();
        }

        private Button SearchNavButton(bool next)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource("Ico_Chevron") as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 16,
                RenderTransformOrigin = new Point(0.5, 0.5),
            };
            if (!next) glyph.RenderTransform = new RotateTransform(180);   // chevron-up
            string tip = Loc(next ? "Str_Search_NextTT" : "Str_Search_PrevTT");
            var b = new Button
            {
                Style = (Style)FindResource("StudioIconButton"),
                Content = glyph, Width = 34, Height = 34, Margin = new Thickness(4, 0, 0, 0),
                ToolTip = tip,
            };
            b.SetResourceReference(Control.ForegroundProperty, "TextInk2");
            AutomationProperties.SetAutomationId(b, next ? "Search_Next" : "Search_Prev");
            AutomationProperties.SetName(b, tip);
            return b;
        }

        private void SearchBox_TextChanged(DocumentSession s, TextBox box)
        {
            if (!ReferenceEquals(s, _s) || !ReferenceEquals(_searchBox, box)) return;
            s.SearchQuery = box.Text;
            SetTextDirection(box, box.Text);
            if (NormalizedQuery(box.Text).Length < SearchMinLength)
            {
                StopSearchDebounce();
                ClearSearchHighlights();
                ForgetSearchResults(s);
                UpdateSearchUi(rebuildRows: true);
                return;
            }
            // Searched once the typing pauses (the results shown until then are the previous query's).
            RestartSearchDebounce(s);
            UpdateSearchUi(rebuildRows: false);
        }

        private void SearchBox_KeyDown(DocumentSession s, TextBox box, KeyEventArgs e)
        {
            if (!ReferenceEquals(s, _s)) return;
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                // Typed just now: search at once (first match on or after this page), else step.
                if (_searchDebounceFor is not null || !SearchIsFresh(s)) RunSearch(s, box.Text, navigate: true);
                else if (Keyboard.Modifiers == ModifierKeys.Shift) SearchPrevResult();
                else SearchNextResult();
            }
            else if (e.Key == Key.Escape)
            {
                // Esc clears the box, then leaves it. It never closes the window.
                e.Handled = true;
                if (box.Text.Length > 0) box.Text = "";
                else if (!PagePreviewPanel.Focus()) Keyboard.ClearFocus();
            }
        }

        private void RestartSearchDebounce(DocumentSession s)
        {
            if (_searchDebounce is null)
            {
                _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _searchDebounce.Tick += (_, _) =>
                {
                    _searchDebounce.Stop();
                    var target = _searchDebounceFor;
                    _searchDebounceFor = null;
                    if (target is not null && ReferenceEquals(target, _s) && _searchBox is not null)
                        RunSearch(target, target.SearchQuery, navigate: true);
                };
            }
            _searchDebounce.Stop();
            _searchDebounceFor = s;
            _searchDebounce.Start();
        }

        private void StopSearchDebounce()
        {
            _searchDebounce?.Stop();
            _searchDebounceFor = null;
        }

        /// <summary>Shows the shown document's search state in the search tool (when it is on screen);
        /// <paramref name="scrollToCurrent"/> scrolls the panel to the current match's row (a jump).</summary>
        private void UpdateSearchUi(bool rebuildRows, bool scrollToCurrent = false)
        {
            if (_searchBox is null || _searchCounter is null || _searchSummary is null || _searchResultsHost is null) return;
            var s = _s;
            bool fresh = SearchIsFresh(s) && NormalizedQuery(s.SearchQuery).Length >= SearchMinLength;
            int n = fresh ? s.SearchHits.Count : 0;

            string counter = !fresh ? ""
                : s.SearchFailed ? Loc("Str_Search_Error")
                : n == 0 ? Loc("Str_Search_NoMatches")
                : string.Format(Loc("Str_Search_Counter"), Math.Max(0, s.SearchCursor) + 1, n);
            _searchCounter.Text = counter;
            _searchCounter.Visibility = counter.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            string summary = n == 0 ? ""
                : n == 1 && s.SearchPages.Count == 1 ? Loc("Str_Search_SummaryOne")
                : string.Format(Loc("Str_Search_Summary"), n, s.SearchPages.Count);
            _searchSummary.Text = summary;
            _searchSummary.Visibility = summary.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (_searchPrevBtn is not null) _searchPrevBtn.IsEnabled = n > 0;
            if (_searchNextBtn is not null) _searchNextBtn.IsEnabled = n > 0;

            if (rebuildRows)
            {
                _searchResultsHost.Children.Clear();
                _searchRowButtons.Clear();
                int shown = Math.Min(n, MaxSearchRows);
                for (int i = 0; i < shown; i++)
                {
                    var rowBtn = BuildSearchRow(s, i, s.SearchHits[i]);
                    _searchResultsHost.Children.Add(rowBtn);
                    _searchRowButtons.Add(rowBtn);
                }
                if (n > shown)
                {
                    var more = PanelText(string.Format(Loc("Str_Search_More"), n - shown), 12, "TextInk3");
                    more.Margin = new Thickness(0, 6, 0, 0);
                    AutomationProperties.SetAutomationId(more, "Search_More");
                    _searchResultsHost.Children.Add(more);
                }
            }
            MarkCurrentSearchRow(scrollToCurrent);
        }

        /// <summary>One result: "Page N" and the snippet, the matched letters in bold on the highlight colour.</summary>
        private Button BuildSearchRow(DocumentSession s, int index, SearchHit hit)
        {
            var label = PanelText(string.Format(Loc("Str_PageN"), hit.PageIndex + 1), 11.5, "TextInk3", FontWeights.SemiBold);

            string text = hit.Snippet ?? "";
            int start = Math.Max(0, Math.Min(hit.MatchStart, text.Length));
            int length = Math.Max(0, Math.Min(hit.MatchLength, text.Length - start));
            var snippet = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
            };
            snippet.SetResourceReference(TextBlock.ForegroundProperty, "TextInk2");
            if (start > 0) snippet.Inlines.Add(new Run(text.Substring(0, start)));
            var match = new Run(text.Substring(start, length)) { FontWeight = FontWeights.Bold };
            match.SetResourceReference(TextElement.BackgroundProperty, "AccentDim");
            match.SetResourceReference(TextElement.ForegroundProperty, "TextInk");
            snippet.Inlines.Add(match);
            if (start + length < text.Length) snippet.Inlines.Add(new Run(text.Substring(start + length)));
            SetTextDirection(snippet, text);   // a Hebrew or Arabic line reads right to left

            var stack = new StackPanel();
            stack.Children.Add(label);
            stack.Children.Add(snippet);

            var b = new Button
            {
                Style = (Style)FindResource("WizardLinkButton"),
                Content = stack,
                Tag = label,
                Padding = new Thickness(8, 6, 8, 6),
                Margin = new Thickness(-8, 0, -8, 2),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsTabStop = false,
            };
            AutomationProperties.SetAutomationId(b, $"Search_Hit_{index}");
            AutomationProperties.SetName(b, $"{label.Text}: {text}");
            b.Click += (_, _) => GoToSearchHit(s, index);
            return b;
        }

        /// <summary>Marks the current match's row (and makes it the list's one tab stop).</summary>
        private void MarkCurrentSearchRow(bool scrollIntoView)
        {
            int cursor = _s.SearchCursor;
            int tabRow = cursor >= 0 && cursor < _searchRowButtons.Count ? cursor : 0;
            for (int i = 0; i < _searchRowButtons.Count; i++)
            {
                var b = _searchRowButtons[i];
                bool current = i == cursor;
                if (current) b.SetResourceReference(Control.BackgroundProperty, "StepActiveBg");
                else b.ClearValue(Control.BackgroundProperty);
                if (b.Tag is TextBlock label)
                {
                    label.SetResourceReference(TextBlock.ForegroundProperty, current ? "AccentText" : "TextInk3");
                }
                b.IsTabStop = i == tabRow;
            }
            if (scrollIntoView && cursor >= 0 && cursor < _searchRowButtons.Count)
            {
                var row = _searchRowButtons[cursor];
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    try { if (row.IsVisible) row.BringIntoView(); } catch { }
                }));
            }
        }

        // ------------------------------------------------------------
        // Outline
        // ------------------------------------------------------------

        private FrameworkElement BuildOutlineContent()
        {
            var s = _s;
            var nodes = ReadOutlineNodes(_doc);
            if (nodes.Count == 0)
            {
                var none = PanelKeyText("Str_Outline_None", 12.5, "TextInk2");
                AutomationProperties.SetAutomationId(none, "Read_OutlineNone");
                return none;
            }

            var tree = new TreeView
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Margin = new Thickness(-6, 0, -6, 0),
            };
            if (TryFindResource("OutlineTreeStyle") is Style treeStyle) tree.Style = treeStyle;
            AutomationProperties.SetAutomationId(tree, "Read_OutlineTree");
            AutomationProperties.SetName(tree, Loc("Str_Tool_Read_outline_Title"));
            AddOutlineItems(tree.Items, nodes, "TextInk");

            // Keyboard and first click select an entry; a click on the entry already selected
            // still goes to its page.
            tree.SelectedItemChanged += (_, e) =>
            {
                if (e.NewValue is TreeViewItem { Tag: int page }) GoToOutlinePage(s, page);
            };
            tree.MouseLeftButtonUp += (_, e) =>
            {
                for (var d = e.OriginalSource as DependencyObject; d is not null && !ReferenceEquals(d, tree);
                     d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
                {
                    if (d is TreeViewItem { Tag: int page })
                    {
                        GoToOutlinePage(s, page);
                        return;
                    }
                }
            };
            // The tree sits in the panel's scroller: hand the wheel on to it instead of swallowing it.
            tree.PreviewMouseWheel += (_, e) =>
            {
                if (e.Handled) return;
                e.Handled = true;
                if (VisualTreeHelper.GetParent(tree) is UIElement parent)
                    parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                    {
                        RoutedEvent = UIElement.MouseWheelEvent,
                        Source = tree,
                    });
            };
            _readOutlineTree = tree;
            return tree;
        }

        private void GoToOutlinePage(DocumentSession s, int page)
        {
            if (!ReferenceEquals(s, _s) || _doc is null || page < 0 || page >= _doc.PageCount) return;
            if (PageList.SelectedIndex != page) PageList.SelectedIndex = page;
            else if (_viewMode == ViewMode.Continuous) ScrollContinuousToPage(page);
        }

        // ------------------------------------------------------------
        // Page layout
        // ------------------------------------------------------------

        private static readonly (ViewMode Mode, string Handler, string Icon)[] ReadLayouts =
        [
            (ViewMode.Single, "ViewSingle_Checked", "Ico_Single"),
            (ViewMode.Continuous, "ViewContinuous_Checked", "Ico_Continuous"),
            (ViewMode.TwoPage, "ViewTwoPage_Checked", "Ico_TwoPage"),
            (ViewMode.Grid, "ViewGrid_Checked", "Ico_Grid"),
        ];

        private FrameworkElement BuildLayoutContent()
        {
            var s = _s;
            var root = new StackPanel();
            string group = $"ReadLayout{++_readLayoutGen}";
            var cards = new List<(ViewMode Mode, RadioButton Card)>();
            bool syncing = false;

            void Sync()
            {
                syncing = true;
                try { foreach (var (mode, card) in cards) card.IsChecked = mode == _viewMode; }
                finally { syncing = false; }
            }

            foreach (var (mode, handler, icon) in ReadLayouts)
            {
                string stem = handler[..handler.LastIndexOf('_')];   // ViewSingle
                var texts = new StackPanel();
                texts.Children.Add(PanelKeyText($"Str_Cmd_{stem}_Title", 13.5, "TextInk", FontWeights.SemiBold));
                var hint = PanelKeyText($"Str_Cmd_{stem}_Hint", 12, "TextInk3");
                hint.Margin = new Thickness(0, 2, 0, 0);
                texts.Children.Add(hint);
                var card = new RadioButton
                {
                    Style = (Style)FindResource("WizardChoiceCard"),
                    GroupName = group,
                    Tag = TryFindResource(icon) as string,
                    Content = texts,
                    Padding = new Thickness(10),
                    Margin = new Thickness(0, 0, 0, 8),
                };
                AutomationProperties.SetAutomationId(card, $"Read_Layout_{mode}");
                AutomationProperties.SetName(card, Loc($"Str_Cmd_{stem}_Title"));
                string h = handler;
                card.Checked += (_, _) =>
                {
                    if (syncing || !ReferenceEquals(s, _s)) return;
                    // The same handler as the More row (refused while a long operation runs).
                    RunCommand(h);
                    Sync();
                };
                cards.Add((mode, card));
                root.Children.Add(card);
            }
            Sync();
            _readLayoutRefresh = Sync;

            var caption = new TextBlock { Style = (Style)FindResource("PanelGroupCaption") };
            caption.SetResourceReference(TextBlock.TextProperty, "Str_Cmd_ViewFit_Title");
            root.Children.Add(caption);

            var fits = new UniformGrid { Columns = 2 };
            var width = ReadPanelButton(Loc("Str_Read_FitWidth"), "Read_FitWidth", null, mirrorGlyph: false);
            width.Margin = new Thickness(0, 0, 4, 0);
            width.Click += (_, _) => { if (ReferenceEquals(s, _s)) RunCommand("ViewFit_Click"); };
            var page = ReadPanelButton(Loc("Str_Read_FitPage"), "Read_FitPage", null, mirrorGlyph: false);
            page.Margin = new Thickness(4, 0, 0, 0);
            page.Click += (_, _) =>
            {
                if (!ReferenceEquals(s, _s) || _doc is null) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                FitToPage();
            };
            fits.Children.Add(width);
            fits.Children.Add(page);
            root.Children.Add(fits);
            return root;
        }

        /// <summary>A secondary button of the Read panel: an optional glyph, then a label that wraps if it must.</summary>
        private Button ReadPanelButton(string label, string automationId, string? icon, bool mirrorGlyph)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            if (icon is not null)
            {
                var glyph = new TextBlock
                {
                    Text = TryFindResource(icon) as string ?? "",
                    FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 16,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
                    RenderTransformOrigin = new Point(0.5, 0.5),
                };
                if (mirrorGlyph) glyph.RenderTransform = new ScaleTransform(-1, 1);
                content.Children.Add(glyph);
            }
            content.Children.Add(new TextBlock
            {
                Text = label, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var b = new Button
            {
                Style = (Style)FindResource("WizardSecondaryButton"), Content = content,
                Height = double.NaN, MinHeight = 40, Padding = new Thickness(10, 6, 10, 6),
            };
            AutomationProperties.SetAutomationId(b, automationId);
            AutomationProperties.SetName(b, label);
            return b;
        }

        // ------------------------------------------------------------
        // Rotate view
        // ------------------------------------------------------------

        private FrameworkElement BuildRotateContent()
        {
            var s = _s;
            var root = new StackPanel();
            var buttons = new UniformGrid { Columns = 2 };
            // Ico_Rotate turns clockwise; mirrored it turns the other way (no new glyph, ruling R7).
            var left = ReadPanelButton(Loc("Str_Read_RotateLeft"), "Read_RotateLeft", "Ico_Rotate", mirrorGlyph: true);
            left.Margin = new Thickness(0, 0, 4, 0);
            left.Click += (_, _) => RotateViewBy(s, -90);
            var right = ReadPanelButton(Loc("Str_Read_RotateRight"), "Read_RotateRight", "Ico_Rotate", mirrorGlyph: false);
            right.Margin = new Thickness(4, 0, 0, 0);
            right.Click += (_, _) => RotateViewBy(s, 90);
            buttons.Children.Add(left);
            buttons.Children.Add(right);
            root.Children.Add(buttons);

            var note = PanelKeyText("Str_Read_RotateNote", 12, "TextInk3");
            note.Margin = new Thickness(0, 10, 0, 0);
            AutomationProperties.SetAutomationId(note, "Read_RotateNote");
            root.Children.Add(note);
            return root;
        }

        private void RotateViewBy(DocumentSession s, int delta)
        {
            if (!ReferenceEquals(s, _s) || _doc is null) return;
            if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
            SetViewRotation(_viewRotation + delta);
        }

        // ------------------------------------------------------------
        // Keyboard
        // ------------------------------------------------------------

        /// <summary>
        /// Called from OnPreviewKeyDown before the window's own keys: the outline tree keeps its
        /// arrow keys (they would otherwise turn pages), Enter on an entry goes to its page; in the
        /// result list Up / Down move between rows and Space opens one. True when the key was used.
        /// </summary>
        private bool HandleReadPanelKey(KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.None) return false;
            if (Keyboard.FocusedElement is not DependencyObject focused) return false;
            try
            {
                if (_readOutlineTree is { } tree && IsDescendantOf(focused, tree))
                {
                    if (e.Key == Key.Enter && tree.SelectedItem is TreeViewItem { Tag: int page })
                    {
                        GoToOutlinePage(_s, page);
                        e.Handled = true;
                        return true;
                    }
                    // Left to the TreeView itself (not handled here, so it still gets them).
                    return e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End
                        or Key.Add or Key.Subtract or Key.Multiply or Key.Space;
                }
                if (focused is Button b && _searchRowButtons.IndexOf(b) is int i and >= 0)
                {
                    if (e.Key is Key.Up or Key.Down)
                    {
                        int to = i + (e.Key == Key.Down ? 1 : -1);
                        if (to >= 0 && to < _searchRowButtons.Count)
                        {
                            foreach (var r in _searchRowButtons) r.IsTabStop = false;
                            _searchRowButtons[to].IsTabStop = true;
                            _searchRowButtons[to].Focus();
                        }
                        e.Handled = true;
                        return true;
                    }
                    if (e.Key == Key.Space)
                    {
                        GoToSearchHit(_s, i);
                        e.Handled = true;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }
}
