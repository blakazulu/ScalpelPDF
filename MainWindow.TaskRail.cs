using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Task Home frame: task rail, task panel (wizard host / command list), document bar,
        // tool pill. Spec: docs/superpowers/specs/2026-12-04-task-home-redesign-design.md section 5.
        //
        // The active task is per document (DocumentSession.Wizards.ActiveTask) and is shown again
        // on a tab switch. With no document open the canvas shows HomeView; a task that needs a
        // document then shows the "Open a PDF first" card in the panel.
        // ============================================================

        private const double RailWidthExpanded = 236, RailWidthCollapsed = 64, TaskPanelWidth = 300;

        private readonly Dictionary<TaskId, RadioButton> _railButtons = [];
        private readonly List<TextBlock> _railCaptions = [];
        private readonly Dictionary<string, Button> _cmdButtons = [];
        private Dictionary<string, RoutedEventHandler>? _commandHandlers;
        private ContentControl? _toolOptionsSlot;
        private bool _suppressRailEvents;
        private bool _railCollapsed;
        private bool _taskPanelCollapsed;
        private bool _taskFrameReady;

        /// <summary>The old ribbon x:Names, kept as UI Automation ids on the command rows that replace them.</summary>
        private static readonly Dictionary<string, string> LegacyAutomationIds = new()
        {
            ["ToolSelect_Click"] = "ToolSelectBtn",
            ["ToolText_Click"] = "ToolTextBtn",
            ["ToolHighlight_Click"] = "ToolHighlightBtn",
            ["ToolDraw_Click"] = "ToolDrawBtn",
            ["ToolLine_Click"] = "ToolLineBtn",
            ["ToolImage_Click"] = "ToolImageBtn",
            ["ToolCrop_Click"] = "ToolCropBtn",
            ["ToolSignature_Click"] = "ToolSignatureBtn",
            ["ViewSingle_Checked"] = "ViewSingleBtn",
            ["ViewContinuous_Checked"] = "ViewContinuousBtn",
            ["ViewTwoPage_Checked"] = "ViewTwoPageBtn",
            ["ViewGrid_Checked"] = "ViewGridBtn",
            ["ViewFit_Click"] = "ViewFitBtn",
        };

        /// <summary>Command rows that arm a canvas tool: marked while that tool is active.</summary>
        private static readonly Dictionary<string, EditTool> CommandTools = new()
        {
            ["ToolSelect_Click"] = EditTool.Select,
            ["ToolText_Click"] = EditTool.Text,
            ["ToolHighlight_Click"] = EditTool.Highlight,
            ["ToolDraw_Click"] = EditTool.Draw,
            ["ToolLine_Click"] = EditTool.Line,
            ["ToolImage_Click"] = EditTool.Image,
            ["ToolCrop_Click"] = EditTool.Crop,
            ["ToolSignature_Click"] = EditTool.Signature,
            ["ToolsMeasure_Click"] = EditTool.Measure,
        };

        /// <summary>Command rows that pick a page layout: marked while that layout is shown.</summary>
        private static readonly Dictionary<string, ViewMode> CommandViews = new()
        {
            ["ViewSingle_Checked"] = ViewMode.Single,
            ["ViewContinuous_Checked"] = ViewMode.Continuous,
            ["ViewTwoPage_Checked"] = ViewMode.TwoPage,
            ["ViewGrid_Checked"] = ViewMode.Grid,
        };

        // ------------------------------------------------------------
        // Setup
        // ------------------------------------------------------------

        /// <summary>Builds the rail, restores the collapse states and shows the start view. Called once from the constructor.</summary>
        private void InitTaskFrame()
        {
            _railCollapsed = App.GetSetting("RailCollapsed") == "1";
            _taskPanelCollapsed = App.GetSetting("TaskPanelCollapsed") == "1";
            BuildTaskRail();
            ApplyRailCollapsed();
            ApplyPanelToggleGlyph();

            // The document bar's "Page X of N" follows the sidebar's page box and total label.
            _pageJumpBox.TextChanged += (_, _) => { if (!_pageJumpBox.IsKeyboardFocusWithin) UpdateDocBarPage(); };
            System.ComponentModel.DependencyPropertyDescriptor
                .FromProperty(TextBlock.TextProperty, typeof(TextBlock))
                ?.AddValueChanged(_pageTotalLabel, (_, _) => UpdateDocBarPage());

            // Task wizards plug their step content and actions into the renderer (MainWindow.Wizard.cs).
            RegisterFillSignWizard();
            RegisterShrinkWizard();
            // Toolbox tasks (Read, Mark up, Organize) register their tool content (MainWindow.Toolbox.cs).
            InitToolbox();
            InitWizardKeyboard();

            _taskFrameReady = true;
            RefreshTaskView();
        }

        private void BuildTaskRail()
        {
            RailTaskList.Children.Clear();
            _railButtons.Clear();
            _railCaptions.Clear();
            RailGroup? lastGroup = null;
            foreach (var task in TaskCatalog.All)
            {
                if (task.Group != RailGroup.None && task.Group != lastGroup)
                {
                    var caption = new TextBlock
                    {
                        FontFamily = (FontFamily)FindResource("FontUI"),
                        FontSize = 11, FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(10, 14, 0, 6),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    };
                    caption.SetResourceReference(TextBlock.TextProperty,
                        task.Group == RailGroup.WorkOnDocument ? "Str_Rail_GroupWork" : "Str_Rail_GroupSend");
                    caption.SetResourceReference(TextBlock.ForegroundProperty, "TextInk3");
                    RailTaskList.Children.Add(caption);
                    _railCaptions.Add(caption);
                }
                lastGroup = task.Group;

                var label = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
                label.SetResourceReference(TextBlock.TextProperty, task.TitleKey);
                var rb = new RadioButton
                {
                    Style = (Style)FindResource("RailTaskButton"),
                    GroupName = "RailTasks",
                    Tag = TryFindResource(task.Icon) as string ?? "",
                    Content = label,
                };
                rb.SetResourceReference(FrameworkElement.ToolTipProperty, task.TitleKey);
                AutomationProperties.SetAutomationId(rb, $"Rail{task.Id}Btn");
                var id = task.Id;
                rb.Checked += (_, _) => { if (!_suppressRailEvents) SetTask(id); };
                RailTaskList.Children.Add(rb);
                _railButtons[id] = rb;
            }
        }

        // ------------------------------------------------------------
        // Tasks
        // ------------------------------------------------------------

        /// <summary>The task the window shows now: the session's choice, else Home with no document, else its last task.</summary>
        private TaskId CurrentTask =>
            _s.Wizards.ActiveTask ?? (_doc is null ? TaskId.Home : _s.LastDocumentTask);

        /// <summary>
        /// Makes <paramref name="id"/> the active task of the shown document: checks its rail button and
        /// shows Home or the document with the task's panel (its wizard or command list, or the
        /// "Open a PDF first" card when it needs a document and none is open).
        /// </summary>
        public void SetTask(TaskId id)
        {
            var s = _s;
            s.Wizards.ActiveTask = id;
            if (id != TaskId.Home) s.LastDocumentTask = id;

            // Organize pages works on the page grid: entering it switches this document to Grid,
            // leaving it puts the earlier layout back (MainWindow.OrganizePanel.cs). Kept per
            // document, so a tab switch (which passes the incoming document's own task) changes nothing.
            if (s.Doc is not null)
            {
                if (id == TaskId.Organize) { if (!s.InOrganizeLayout) EnterOrganizeLayout(s); }
                else if (s.InOrganizeLayout) LeaveOrganizeLayout(s);
                // Back in Organize with the crop tool armed or put down since: Single page or Grid.
                SyncOrganizeCropView();
            }

            // Ruling R2: the Fill and sign wizard skips its field step when the document has no
            // fields, so the count is taken fresh on every entry.
            if (id == TaskId.FillSign && s.Doc is not null)
            {
                try
                {
                    var state = s.Wizards.For(TaskCatalog.Get(id));
                    state.Values["fieldCount"] = LocateFormFields(s).Count.ToString(CultureInfo.InvariantCulture);
                    // With no fields the wizard must not sit on the (now skipped) field step.
                    state.SkipHiddenSteps();
                }
                catch { }
            }

            if (id == TaskId.Home) PopulateRecentList();
            RefreshTaskView();
        }

        /// <summary>Shows or hides the task panel; the choice is remembered across restarts.</summary>
        public void ShowTaskPanel(bool visible)
        {
            // A request during the collapse animation is not dropped: the last one is applied
            // when the animation ends.
            if (_panelAnimating) { _pendingPanelVisible = visible; return; }
            bool wasShown = WizardPanelBorder.Visibility == Visibility.Visible;
            if (!visible && wasShown && MotionOn)
            {
                // Slide the panel toward its outer edge and fade it (200 ms), then take its column
                // away. +X is the outer edge in both directions: an RTL window mirrors the transform.
                _panelAnimating = true;
                _pendingPanelVisible = null;
                SlideOut(WizardPanelBorder, 24, () =>
                {
                    _panelAnimating = false;
                    ApplyTaskPanelVisible(false);
                    if (_pendingPanelVisible is bool next)
                    {
                        _pendingPanelVisible = null;
                        if (next) ShowTaskPanel(true);
                    }
                });
                return;
            }
            ApplyTaskPanelVisible(visible);
            if (visible && !wasShown && WizardPanelBorder.Visibility == Visibility.Visible)
                SlideIn(WizardPanelBorder, 24);
        }

        private void ApplyTaskPanelVisible(bool visible)
        {
            _taskPanelCollapsed = !visible;
            App.SetSetting("TaskPanelCollapsed", _taskPanelCollapsed ? "1" : "0");
            RefreshTaskView();
        }

        /// <summary>Re-applies the whole task frame for the active session (rail check, views, panel).</summary>
        private void RefreshTaskView()
        {
            if (!_taskFrameReady) return;
            var id = CurrentTask;
            CheckRailButton(id);

            bool hasDoc = _doc is not null;
            bool home = id == TaskId.Home || !hasDoc;
            HomeView.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
            if (home) DropZone.Visibility = Visibility.Visible;   // BindSessionToUi hides it for the document view

            bool panel = id != TaskId.Home && !_taskPanelCollapsed && !_fullScreen;
            WizardPanelCol.Width = new GridLength(panel ? TaskPanelWidth : 0);
            WizardPanelBorder.Visibility = panel ? Visibility.Visible : Visibility.Collapsed;
            PanelCollapseBtn.SetResourceReference(FrameworkElement.ToolTipProperty,
                _taskPanelCollapsed ? "Str_Panel_Expand" : "Str_Panel_Collapse");

            // The band stays up on Home too (HomeView covers it), so leaving Home never re-fits the page.
            DocBarBand.Visibility = hasDoc && !_fullScreen ? Visibility.Visible : Visibility.Collapsed;

            RenderTaskPanel(id);
            UpdateToolPill();
            UpdateDocBarPage();
        }

        private void CheckRailButton(TaskId id)
        {
            _suppressRailEvents = true;
            try
            {
                foreach (var kv in _railButtons) kv.Value.IsChecked = kv.Key == id;
            }
            finally { _suppressRailEvents = false; }
        }

        /// <summary>The task whose command list holds the button for <paramref name="tool"/>.</summary>
        private static TaskId TaskForTool(EditTool tool) => tool switch
        {
            EditTool.Signature => TaskId.FillSign,
            EditTool.Crop => TaskId.Organize,
            _ => TaskId.MarkUp,
        };

        // ------------------------------------------------------------
        // Task panel
        // ------------------------------------------------------------

        private void RenderTaskPanel(TaskId id)
        {
            // A toolbox task (Read, Mark up, Organize) draws its tools (MainWindow.Toolbox.cs), with
            // the command list below as "More" (ruling R1). It takes its own focus snapshot.
            if (id != TaskId.Home && TaskCatalog.Get(id) is { IsToolbox: true } toolbox
                && !(toolbox.NeedsDocument && _doc is null))
            {
                RenderToolbox(_s.Wizards.For(toolbox));
                return;
            }
            ClearShownToolbox();

            // Taken before anything is replaced (RenderWizard takes its own for the wizard path).
            bool hadFocus = PanelHasKeyboardFocus();
            _cmdButtons.Clear();
            _toolOptionsSlot = null;
            if (id == TaskId.Home) { ClearShownWizard(); WizardPanelHost.Content = null; return; }

            var task = TaskCatalog.Get(id);
            // A task with wizard steps renders its wizard (MainWindow.Wizard.cs), with the command
            // list below it as "More" (ruling R1).
            if (!(task.NeedsDocument && _doc is null))
            {
                var state = _s.Wizards.For(task);
                if (state.HasSteps) { RenderWizard(state); return; }
            }
            ClearShownWizard();
            var body = new StackPanel { Margin = new Thickness(20, 8, 20, 20) };

            var title = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = 19, FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            };
            title.SetResourceReference(TextBlock.TextProperty, task.TitleKey);
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextInk");
            body.Children.Add(title);

            var explainer = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = 13, TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 16),
            };
            explainer.SetResourceReference(TextBlock.TextProperty, task.ExplainerKey);
            explainer.SetResourceReference(TextBlock.ForegroundProperty, "TextInk2");
            body.Children.Add(explainer);

            if (task.NeedsDocument && _doc is null)
            {
                body.Children.Add(BuildOpenFirstCard());
            }
            else
            {
                // A task without wizard steps: its command list (the fallback, spec section 10).
                _toolOptionsSlot = new ContentControl { Focusable = false, IsTabStop = false };
                body.Children.Add(_toolOptionsSlot);
                RefreshToolOptions();

                foreach (var cmd in TaskCatalog.Commands(id))
                    body.Children.Add(BuildCommandRow(cmd));
                HighlightActiveCommands();
            }

            var content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Content = body,
            };
            WizardPanelHost.Content = content;
            // The keyboard focus was in the panel: give it to the first control of the new content.
            if (hadFocus) RestorePanelFocus(content, null, body);
        }

        private Border BuildOpenFirstCard()
        {
            var stack = new StackPanel();
            var head = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            };
            head.SetResourceReference(TextBlock.TextProperty, "Str_OpenFirst_Title");
            head.SetResourceReference(TextBlock.ForegroundProperty, "TextInk");
            stack.Children.Add(head);

            var text = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 14),
            };
            text.SetResourceReference(TextBlock.TextProperty, "Str_OpenFirst_Body");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextInk2");
            stack.Children.Add(text);

            var open = new Button { Style = (Style)FindResource("WizardPrimaryButton"), HorizontalAlignment = HorizontalAlignment.Left };
            open.SetResourceReference(ContentControl.ContentProperty, "Str_OpenFirst_Button");
            AutomationProperties.SetAutomationId(open, "OpenFirstBtn");
            open.Click += Open_Click;
            stack.Children.Add(open);

            var card = new Border
            {
                CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                Padding = new Thickness(16), Child = stack,
            };
            card.SetResourceReference(Border.BackgroundProperty, "StepBg");
            card.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            return card;
        }

        /// <param name="legacyId">False when a toolbox button already carries this row's old ribbon
        /// AutomationId (the row then gets its Cmd_ id, so no two controls share one).</param>
        private Button BuildCommandRow(CommandEntry cmd, bool legacyId = true)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource(cmd.Icon) as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 17,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, cmd.Danger ? "DangerRed" : "TextInk2");
            var tile = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = glyph,
            };
            tile.SetResourceReference(Border.BackgroundProperty, "RailIconTileBg");
            DockPanel.SetDock(tile, Dock.Left);

            var title = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            };
            title.SetResourceReference(TextBlock.TextProperty, cmd.TitleKey);
            title.SetResourceReference(TextBlock.ForegroundProperty, cmd.Danger ? "DangerRed" : "TextInk");
            var hint = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0),
            };
            hint.SetResourceReference(TextBlock.TextProperty, cmd.HintKey);
            hint.SetResourceReference(TextBlock.ForegroundProperty, "TextInk3");
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(title);
            texts.Children.Add(hint);

            var row = new DockPanel { LastChildFill = true };
            row.Children.Add(tile);
            row.Children.Add(texts);

            var btn = new Button { Style = (Style)FindResource("TaskCommandButton"), Content = row };
            btn.SetResourceReference(FrameworkElement.ToolTipProperty, cmd.HintKey);
            AutomationProperties.SetAutomationId(btn,
                legacyId && LegacyAutomationIds.TryGetValue(cmd.Id, out var legacy) ? legacy : "Cmd_" + cmd.Id[..cmd.Id.LastIndexOf('_')]);
            AutomationProperties.SetName(btn, Loc(cmd.TitleKey));
            var handlerId = cmd.Id;
            btn.Click += (_, _) => RunCommand(handlerId);
            _cmdButtons[cmd.Id] = btn;
            return btn;
        }

        /// <summary>Marks the command rows of the armed tool and the shown page layout (was the ribbon's active-button highlight).</summary>
        private void HighlightActiveCommands()
        {
            foreach (var kv in _cmdButtons)
            {
                string id = kv.Key;
                var btn = kv.Value;
                bool on = (CommandTools.TryGetValue(id, out var tool) && tool == _currentTool)
                          || (CommandViews.TryGetValue(id, out var vm) && vm == _viewMode);
                if (on)
                {
                    btn.SetResourceReference(Control.BackgroundProperty, "AccentDim");
                    btn.SetResourceReference(Control.BorderBrushProperty, "Accent");
                }
                else
                {
                    btn.ClearValue(Control.BackgroundProperty);
                    btn.ClearValue(Control.BorderBrushProperty);
                }
            }
        }

        /// <summary>Where the signature picker drops down from: the Signature row when it is on screen.</summary>
        private UIElement SignaturePopupAnchor()
        {
            if (_cmdButtons.TryGetValue("ToolSignature_Click", out var b) && b.IsVisible) return b;
            if (DocBar.IsVisible) return DocBar;
            return PagePreviewPanel;
        }

        // ------------------------------------------------------------
        // Command dispatch
        // ------------------------------------------------------------

        /// <summary>
        /// Runs the existing click/checked handler named <paramref name="handlerId"/> (a
        /// <see cref="CommandEntry.Id"/> or a frame command), exactly as its old button did.
        /// Returns false for an unknown id.
        /// </summary>
        public bool RunCommand(string handlerId)
        {
            _commandHandlers ??= new Dictionary<string, RoutedEventHandler>
            {
                // Read
                ["OpenSearch_Click"] = OpenSearch_Click,
                ["SidebarPagesTab_Click"] = SidebarPagesTab_Click,
                ["SidebarOutlinesTab_Click"] = SidebarOutlinesTab_Click,
                ["ViewSingle_Checked"] = ViewSingle_Checked,
                ["ViewContinuous_Checked"] = ViewContinuous_Checked,
                ["ViewTwoPage_Checked"] = ViewTwoPage_Checked,
                ["ViewGrid_Checked"] = ViewGrid_Checked,
                ["ViewFit_Click"] = ViewFit_Click,
                // Mark up
                ["ToolSelect_Click"] = ToolSelect_Click,
                ["ToolHighlight_Click"] = ToolHighlight_Click,
                ["ToolText_Click"] = ToolText_Click,
                ["ToolDraw_Click"] = ToolDraw_Click,
                ["ToolLine_Click"] = ToolLine_Click,
                ["ToolImage_Click"] = ToolImage_Click,
                ["ToolsComments_Click"] = ToolsComments_Click,
                ["ToolsMeasure_Click"] = ToolsMeasure_Click,
                ["ClearAnnotations_Click"] = ClearAnnotations_Click,
                // Fill and sign
                ["ToolSignature_Click"] = ToolSignature_Click,
                ["ToolsOcrForm_Click"] = ToolsOcrForm_Click,
                ["ToolsSign_Click"] = ToolsSign_Click,
                // Organize
                ["MoveUp_Click"] = MoveUp_Click,
                ["MoveDown_Click"] = MoveDown_Click,
                ["RotatePagesToolbar_Click"] = RotatePagesToolbar_Click,
                ["InsertBlankPage_Click"] = InsertBlankPage_Click,
                ["Delete_Click"] = Delete_Click,
                ["Merge_Click"] = Merge_Click,
                ["Split_Click"] = Split_Click,
                ["ToolCrop_Click"] = ToolCrop_Click,
                ["ToolsStraighten_Click"] = ToolsStraighten_Click,
                ["ToolsTransform_Click"] = ToolsTransform_Click,
                // Protect
                ["ToolsRedact_Click"] = ToolsRedact_Click,
                ["ToolsSanitize_Click"] = ToolsSanitize_Click,
                ["ToolsProtect_Click"] = ToolsProtect_Click,
                ["RemovePassword_Click"] = RemovePassword_Click,
                // Shrink
                ["ToolsCompress_Click"] = ToolsCompress_Click,
                // OCR
                ["ToolsOcr_Click"] = ToolsOcr_Click,
                ["ToolsOcrPageToClipboard_Click"] = ToolsOcrPageToClipboard_Click,
                ["ToolsOcrRegion_Click"] = ToolsOcrRegion_Click,
                ["ToolsOcrExtractText_Click"] = ToolsOcrExtractText_Click,
                ["ToolsOcrLanguage_Click"] = ToolsOcrLanguage_Click,
                // Stamp
                ["ToolsNumbering_Click"] = ToolsNumbering_Click,
                ["ToolsWatermark_Click"] = ToolsWatermark_Click,
                ["ToolsDocumentInfo_Click"] = ToolsDocumentInfo_Click,
                // Check and export
                ["ToolsPreflight_Click"] = ToolsPreflight_Click,
                ["ToolsCompare_Click"] = ToolsCompare_Click,
                ["SaveFlattened_Click"] = SaveFlattened_Click,
                ["ToolsExportImages_Click"] = ToolsExportImages_Click,
                // Frame: document bar
                ["Open_Click"] = Open_Click,
                ["New_Click"] = New_Click,
                ["CloseFile_Click"] = CloseFile_Click,
                ["Save_Click"] = Save_Click,
                ["SaveAs_Click"] = SaveAs_Click,
                ["Print_Click"] = Print_Click,
                ["Undo_Click"] = Undo_Click,
                ["Redo_Click"] = Redo_Click,
                ["ZoomOut_Click"] = ZoomOut_Click,
                ["ZoomIn_Click"] = ZoomIn_Click,
                // Frame: rail footer
                ["SettingsBtn_Click"] = SettingsBtn_Click,
                ["AboutTab_Click"] = AboutTab_Click,
                ["WhatsNewTab_Click"] = WhatsNewTab_Click,
                ["ShortcutHelp_Click"] = ShortcutHelp_Click,
            };
            if (!_commandHandlers.TryGetValue(handlerId, out var handler)) return false;
            // While a long document operation runs, nothing else may start (its result must land
            // in the document it started on).
            if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return false; }
            handler(this, new RoutedEventArgs());
            return true;
        }

        // ------------------------------------------------------------
        // Rail and panel chrome
        // ------------------------------------------------------------

        private void RailCollapseBtn_Click(object sender, RoutedEventArgs e)
        {
            _railCollapsed = !_railCollapsed;
            App.SetSetting("RailCollapsed", _railCollapsed ? "1" : "0");
            ApplyRailCollapsed();
        }

        private void ApplyRailCollapsed()
        {
            bool c = _railCollapsed;
            if (!_fullScreen) RailCol.Width = new GridLength(c ? RailWidthCollapsed : RailWidthExpanded);
            TaskRail.Padding = c ? new Thickness(8, 14, 8, 12) : new Thickness(12, 14, 12, 12);
            var labelVis = c ? Visibility.Collapsed : Visibility.Visible;
            RailLogoTile.Visibility = labelVis;
            RailBrandText.Visibility = labelVis;
            RailBrandRow.Margin = c ? new Thickness(0, 0, 0, 14) : new Thickness(4, 0, 0, 14);
            foreach (var cap in _railCaptions) cap.Visibility = labelVis;
            foreach (var rb in _railButtons.Values)
                if (rb.Content is FrameworkElement label) label.Visibility = labelVis;
            // Icon glyphs are not mirrored in a right-to-left window, but the rail is on the right
            // there, so "collapse" points right and "expand" points left.
            bool pointRight = c != IsRtl;
            RailCollapseBtn.Content = (string)FindResource(pointRight ? "Ico_ChevronRight" : "Ico_ChevronLeft");
            RailCollapseBtn.SetResourceReference(FrameworkElement.ToolTipProperty, c ? "Str_Rail_Expand" : "Str_Rail_Collapse");
        }

        private void PanelCollapseBtn_Click(object sender, RoutedEventArgs e) => ShowTaskPanel(_taskPanelCollapsed);

        private bool IsRtl => FlowDirection == FlowDirection.RightToLeft;

        /// <summary>Ico_Sidebar draws its panel on the left; the task panel is on the right in a
        /// left-to-right window (so the glyph is flipped) and on the left in a right-to-left one.</summary>
        private void ApplyPanelToggleGlyph()
            => PanelCollapseBtn.RenderTransform = new ScaleTransform(IsRtl ? 1 : -1, 1);

        /// <summary>Every language switch goes through here (the Settings radios, the screenshot harness).</summary>
        private void ApplyLocale(Locale locale)
        {
            LocaleManager.Apply(locale);
            OnLocaleChanged();
        }

        /// <summary>
        /// Re-does the frame text and direction that code builds rather than binds: the rail and
        /// panel toggle glyphs (the window may have changed direction), the document bar's page
        /// label, and the task panel (its command rows carry the localized title as their UIA name).
        /// </summary>
        private void OnLocaleChanged()
        {
            if (!_taskFrameReady) return;
            ApplyRailCollapsed();
            ApplyPanelToggleGlyph();
            PopulateRecentList();   // Home's time labels ("Today, 14:02") are formatted in code
            RefreshTaskView();
        }

        /// <summary>Rail footer quick toggle: Dark goes to Light, Light and High Contrast go to Dark.</summary>
        private void RailThemeToggle_Click(object sender, RoutedEventArgs e)
            => ThemeManager.ApplyTheme(ThemeManager.CurrentTheme == Theme.Dark ? Theme.Light : Theme.Dark);

        // ------------------------------------------------------------
        // Document bar
        // ------------------------------------------------------------

        private void UpdateDocBarPage()
        {
            if (!_taskFrameReady) return;
            if (_doc is null) { DocBarPageLabel.Text = ""; return; }
            int total = _doc.PageCount;
            int cur = int.TryParse(_pageJumpBox.Text, out var p) ? p : PageList.SelectedIndex + 1;
            cur = Math.Max(total > 0 ? 1 : 0, Math.Min(cur, total));
            DocBarPageLabel.Text = string.Format(Loc("Str_DocBar_PageOf"), cur, total);
        }

        /// <summary>Removing a password only makes sense for a document that had one.</summary>
        private void SaveContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (RemovePasswordItem is not null)
                RemovePasswordItem.IsEnabled = _doc is not null && _openedProtected;
        }

        // ------------------------------------------------------------
        // Tool options host + tool pill
        // ------------------------------------------------------------

        /// <summary>Gives a tool that is still armed its options again (after DeactivateSession hid them on a tab switch).</summary>
        private void RestoreArmedToolOptions()
        {
            if (_currentTool is EditTool.Draw or EditTool.Highlight or EditTool.Line) ShowDrawSettings(_currentTool);
            else if (_currentTool == EditTool.Text) ShowTextSettings();
        }

        /// <summary>Re-renders the armed tool's options into the task panel and the tool pill.</summary>
        private void RefreshToolOptions()
        {
            if (_toolOptionsSlot is not null)
            {
                // Inside a toolbox's options surface the selected tool's title is already shown,
                // so its options go in bare (MainWindow.Toolbox.cs); anywhere else they get their card.
                _toolOptionsSlot.Content = _toolOptionsKind is not EditTool kind ? null
                    : kind == _toolOptionsBareFor ? BuildToolOptionsContent(kind)
                    : BuildToolOptionsCard(kind);
            }
            UpdateToolPill();
        }

        /// <summary>True when <paramref name="element"/> is inside the tool options (panel card or pill).</summary>
        private bool IsInToolOptions(DependencyObject element) =>
            (_toolOptionsSlot is not null && IsDescendantOf(element, _toolOptionsSlot))
            || IsDescendantOf(element, ToolPill);

        /// <summary>
        /// The floating pill over the canvas: shown while a tool other than Select is armed and the
        /// task panel is not on screen. It names the tool and carries its swatches; its primary-button
        /// slot is for the current wizard step (Task 9).
        /// </summary>
        private void UpdateToolPill()
        {
            if (!_taskFrameReady) return;
            bool panelHidden = _taskPanelCollapsed || _fullScreen || CurrentTask == TaskId.Home;
            // Options shown (also re-editing placed text under Select) or a tool other than Select armed.
            bool toolActive = _toolOptionsKind is not null || _currentTool != EditTool.Select;
            // A wizard on a Tool step keeps its primary reachable here while the panel is hidden.
            var wizard = PillWizard();
            bool show = panelHidden && (toolActive || wizard is not null) && _doc is not null && CurrentTask != TaskId.Home;
            ToolPill.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show)
            {
                ToolPillOptions.Content = null;
                ToolPillPrimaryBtn.Visibility = Visibility.Collapsed;
                ToolPillDateBtn.Visibility = Visibility.Collapsed;
                return;
            }
            // Fill and sign's date step: its "Place today's date" lives in the panel, so the pill offers it too.
            ToolPillDateBtn.Visibility = IsFillSignDateStep(wizard) ? Visibility.Visible : Visibility.Collapsed;

            if (toolActive)
            {
                var (titleKey, icon) = ToolLabel(_toolOptionsKind ?? _currentTool);
                ToolPillGlyph.Text = TryFindResource(icon) as string ?? "";
                ToolPillName.SetResourceReference(TextBlock.TextProperty, titleKey);
            }
            else
            {
                // No tool armed yet: name the step instead.
                ToolPillGlyph.Text = TryFindResource(wizard!.Task.Icon) as string ?? "";
                ToolPillName.SetResourceReference(TextBlock.TextProperty, wizard.Current!.TitleKey);
            }
            ToolPillOptions.Content = _toolOptionsKind is EditTool kind ? BuildCompactToolOptions(kind) : null;

            if (wizard is not null)
            {
                string key = WizardView.PrimaryKey(wizard);
                ToolPillPrimaryBtn.SetResourceReference(ContentControl.ContentProperty, key);
                AutomationProperties.SetName(ToolPillPrimaryBtn, Loc(key));
                ToolPillPrimaryBtn.IsEnabled = WizardView.PrimaryEnabled(wizard);
                ToolPillPrimaryBtn.Visibility = Visibility.Visible;
            }
            else ToolPillPrimaryBtn.Visibility = Visibility.Collapsed;
        }

        private static (string TitleKey, string Icon) ToolLabel(EditTool tool) => tool switch
        {
            EditTool.Text => ("Str_Cmd_ToolText_Title", "Ico_Text"),
            EditTool.Highlight => ("Str_Cmd_ToolHighlight_Title", "Ico_Highlight"),
            EditTool.Draw => ("Str_Cmd_ToolDraw_Title", "Ico_Draw"),
            EditTool.Line => ("Str_Cmd_ToolLine_Title", "Ico_Line"),
            EditTool.Image => ("Str_Cmd_ToolImage_Title", "Ico_Image"),
            EditTool.Crop => ("Str_Cmd_ToolCrop_Title", "Ico_Crop"),
            EditTool.Signature => ("Str_Cmd_ToolSignature_Title", "Ico_Signature"),
            EditTool.Measure => ("Str_Cmd_ToolsMeasure_Title", "Ico_Measure"),
            _ => ("Str_Cmd_ToolSelect_Title", "Ico_Select"),
        };
    }
}
