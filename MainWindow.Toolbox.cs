using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Toolbox renderer: draws a toolbox task (TaskDefinition.Tools) into the task panel.
        // Plan: docs/superpowers/plans/2026-12-05-task-home-stage2.md, Task 2. Mockup:
        // mockups/redesign-r2/stage2-toolbox-panels.html, option B (icon strip) and Organize.
        //
        // Two layouts, both followed by a footer tip and the task's command list as "More" (R1):
        //   IconStrip  (Read, Mark up) - a grid of ToolStripButton toggles, then ONE options
        //              surface for the selected tool (title, hint, the tool's content);
        //   ActionList (Organize)      - grouped ActionRowButton rows; the selected row's content
        //              opens right under it.
        // The selected tool is per document (WizardState.SelectedToolId on the session). A tool
        // that arms the canvas (ToolboxTool.ArmsCanvasTool) is selected exactly while its canvas
        // tool is in hand: SetTool (MainWindow.ToolSelection.cs) calls SyncToolboxToTool however
        // the tool was armed (strip, shortcut, pill, More row, context menu), and putting the tool
        // down (clicking it again, Esc, any SetTool(Select)) deselects it.
        //
        // Tool content plugs in through RegisterToolContent, with the same lifetime rules as
        // RegisterStepContent: torn down before every re-render and from DeactivateSession.
        // Drawing tools (Highlight, Text, Draw, Line) show the tool options (BuildToolOptionsContent)
        // through _toolOptionsSlot, so swatch clicks and the pill keep working as before; a tool
        // with nothing registered yet shows the "Coming in this stage" placeholder.
        //
        // Keyboard: the strip is one tab stop; arrow keys move between its buttons (mirrored in a
        // right-to-left window), Enter or Space selects. Action rows are tab stops and Up / Down
        // move between them. A re-render puts the focus back where it was in the panel.
        // ============================================================

        private readonly Dictionary<(TaskId Task, string Tool), Func<WizardState, FrameworkElement>> _toolContent = [];
        private readonly Dictionary<(TaskId Task, string Tool), Action<WizardState, FrameworkElement>> _toolTeardown = [];
        /// <summary>Tools whose click runs an action at once instead of selecting them (RegisterToolAction).</summary>
        private readonly Dictionary<(TaskId Task, string Tool), Action> _toolActions = [];
        /// <summary>Per action-list task: whether a row is enabled now and the line under its title (RegisterToolRowState).</summary>
        private readonly Dictionary<TaskId, Func<WizardState, ToolboxTool, ToolRowState>> _toolRowStates = [];
        /// <summary>The tool id under which an action-list task registers the content shown above its rows.</summary>
        private const string ToolboxHeaderId = "@header";
        /// <summary>Tool content on screen now, torn down before the next render (see RegisterToolContent).</summary>
        private readonly List<(TaskId Task, string Tool, WizardState State, FrameworkElement Content)> _liveToolContent = [];
        /// <summary>The toolbox the panel shows now (null when it shows a wizard, a command list, Home or the open-first card).</summary>
        private WizardState? _shownToolbox;
        /// <summary>The shown toolbox's buttons, by tool id, and in tool order per layout (arrow-key movement).</summary>
        private readonly Dictionary<string, ToggleButton> _toolButtons = [];
        private readonly List<ToggleButton> _toolStripButtons = [];
        private readonly List<ToggleButton> _actionRows = [];
        private int _toolStripColumns = 1;
        /// <summary>The drawing tool whose options _toolOptionsSlot shows bare, inside the toolbox's
        /// options surface (null: the slot shows the options in their own card).</summary>
        private EditTool? _toolOptionsBareFor;
        /// <summary>While above zero, SetTool does not redraw the toolbox (the caller redraws once at the end).</summary>
        private int _toolboxRefreshSuppressed;
        // Mark up's Measure surface (built by its registered content, cleared by its teardown).
        private TextBlock? _measureReadoutText;
        private FrameworkElement? _measureReadoutPanel;

        /// <summary>
        /// Toolbox rows whose old ribbon button had an AutomationId (LegacyAutomationIds): the id
        /// moves onto the toolbox button, so E2E selectors such as ToolTextBtn keep working.
        /// </summary>
        private static readonly Dictionary<(TaskId Task, string Tool), string> ToolLegacyHandlers = new()
        {
            [(TaskId.MarkUp, "highlight")] = "ToolHighlight_Click",
            [(TaskId.MarkUp, "text")] = "ToolText_Click",
            [(TaskId.MarkUp, "draw")] = "ToolDraw_Click",
            [(TaskId.MarkUp, "line")] = "ToolLine_Click",
            [(TaskId.MarkUp, "image")] = "ToolImage_Click",
            [(TaskId.Organize, "crop")] = "ToolCrop_Click",
        };

        // ------------------------------------------------------------
        // Hooks
        // ------------------------------------------------------------

        /// <summary>
        /// Content for tool <paramref name="toolId"/> of toolbox task <paramref name="task"/>, built
        /// fresh on every render: under the strip in the options surface, or under the row of an
        /// action list. Same teardown contract as <see cref="RegisterStepContent"/>: the content is
        /// thrown away before every re-render and whenever the panel stops showing this toolbox (on
        /// a tab switch from DeactivateSession, while _s is still the content's own session);
        /// <paramref name="teardown"/> runs then, exactly once, and an IDisposable content is disposed.
        /// </summary>
        public void RegisterToolContent(TaskId task, string toolId, Func<WizardState, FrameworkElement> build,
            Action<WizardState, FrameworkElement>? teardown = null)
        {
            _toolContent[(task, toolId)] = build;
            if (teardown is null) _toolTeardown.Remove((task, toolId));
            else _toolTeardown[(task, toolId)] = teardown;
        }

        /// <summary>
        /// Makes tool <paramref name="toolId"/> of <paramref name="task"/> a one-click action: a click,
        /// Enter or Space runs <paramref name="action"/> (refused while a long operation runs) and the
        /// tool is not selected (Organize's Move earlier / later and Rotate rows).
        /// </summary>
        public void RegisterToolAction(TaskId task, string toolId, Action action) => _toolActions[(task, toolId)] = action;

        /// <summary>
        /// For an action-list task: asked for every row on every render, whether the row is enabled
        /// and the text under its title (null: the tool's hint). A disabled row shows folded.
        /// </summary>
        public void RegisterToolRowState(TaskId task, Func<WizardState, ToolboxTool, ToolRowState> state) => _toolRowStates[task] = state;

        /// <summary>An action row's state (see RegisterToolRowState).</summary>
        public readonly record struct ToolRowState(bool Enabled, string? Hint = null);

        private ToolRowState RowStateFor(WizardState state, ToolboxTool tool)
        {
            if (!_toolRowStates.TryGetValue(state.Task.Id, out var get)) return new ToolRowState(true);
            try { return get(state, tool); }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Toolbox", "toolbox.rowstate.fail", "Tool row state failed", ex,
                    new { task = state.Task.Id.ToString(), tool = tool.Id });
                return new ToolRowState(true);
            }
        }

        private void TearDownToolContent()
        {
            if (_liveToolContent.Count == 0) return;
            var live = _liveToolContent.ToArray();
            _liveToolContent.Clear();
            foreach (var (task, toolId, state, content) in live)
            {
                try
                {
                    if (_toolTeardown.TryGetValue((task, toolId), out var teardown)) teardown(state, content);
                }
                catch (Exception ex)
                {
                    Scalpel.Services.Logger.Error("Toolbox", "toolbox.content.teardown_fail", "Tool content teardown failed", ex,
                        new { task = task.ToString(), tool = toolId });
                }
                try { (content as IDisposable)?.Dispose(); } catch { }
            }
        }

        /// <summary>The panel no longer shows a toolbox: tears its tool content down and forgets its buttons.</summary>
        private void ClearShownToolbox()
        {
            TearDownToolContent();
            _shownToolbox = null;
            _toolButtons.Clear();
            _toolStripButtons.Clear();
            _actionRows.Clear();
            _toolOptionsBareFor = null;
        }

        /// <summary>Registers the tool content this task owns (called once from InitTaskFrame).</summary>
        private void InitToolbox()
        {
            // Image: arming it is the whole tool (a click on the page asks for the picture).
            RegisterToolContent(TaskId.MarkUp, "image", _ => PanelKeyText("Str_Toolbox_Image_Place", 12.5, "TextInk2"));

            // Measure: the hint, then the document's last reading (it follows a drag live).
            RegisterToolContent(TaskId.MarkUp, "measure", _ =>
            {
                var stack = new StackPanel();
                stack.Children.Add(PanelKeyText("Str_Measure_Hint", 12.5, "TextInk2"));
                var panel = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
                panel.Children.Add(PanelKeyText("Str_Toolbox_Measure_Last", 12, "TextInk3", FontWeights.Medium));
                var value = PanelText(_lastMeasurement ?? "", 15, "TextInk", FontWeights.SemiBold);
                value.Margin = new Thickness(0, 3, 0, 0);
                AutomationProperties.SetAutomationId(value, "MeasureReadout");
                panel.Children.Add(value);
                panel.Visibility = _lastMeasurement is null ? Visibility.Collapsed : Visibility.Visible;
                stack.Children.Add(panel);
                _measureReadoutText = value;
                _measureReadoutPanel = panel;
                return stack;
            }, (_, _) =>
            {
                _measureReadoutText = null;
                _measureReadoutPanel = null;
            });

            // Comments and Clear (MainWindow.Comments.cs).
            InitCommentsAndClear();

            // Read's search, outline, layout and rotate (MainWindow.ReadPanel.cs).
            InitReadPanel();

            // Organize pages: the selection bar and the page actions (MainWindow.OrganizePanel.cs).
            InitOrganizePanel();
        }

        /// <summary>Shows <paramref name="reading"/> in Mark up's Measure surface, when it is on screen.</summary>
        private void ShowMeasureReadout(string reading)
        {
            if (_measureReadoutText is null) return;
            _measureReadoutText.Text = reading;
            if (_measureReadoutPanel is not null) _measureReadoutPanel.Visibility = Visibility.Visible;
        }

        // ------------------------------------------------------------
        // Tool <-> canvas tool
        // ------------------------------------------------------------

        /// <summary>The canvas tool that tool <paramref name="toolId"/> of <paramref name="task"/> puts in hand, or null.</summary>
        private static EditTool? CanvasToolFor(TaskId task, string toolId) =>
            ToolboxView.CanvasToolName(task, toolId) is string name && Enum.TryParse<EditTool>(name, out var tool) ? tool : null;

        /// <summary>
        /// Brings session <paramref name="s"/>'s toolboxes in step with the canvas tool in hand:
        /// the tool that arms <paramref name="tool"/> is selected, and any other armed tool is
        /// deselected (panel tools such as Comments are left alone). With <paramref name="refresh"/>,
        /// a toolbox on screen whose selection changed is redrawn.
        /// </summary>
        private void SyncToolboxToTool(DocumentSession s, EditTool tool, bool refresh)
        {
            bool changed = ToolboxView.SyncToCanvasTool(s.Wizards, tool.ToString());
            if (refresh && changed && _toolboxRefreshSuppressed == 0) RefreshToolbox(s);
        }

        /// <summary>Redraws the toolbox of <paramref name="s"/> if it is the one on screen; otherwise does nothing.</summary>
        private void RefreshToolbox(DocumentSession s)
        {
            if (!_taskFrameReady || !ReferenceEquals(_s, s) || _shownToolbox is not { } state) return;
            if (CurrentTask != state.Task.Id || !ReferenceEquals(s.Wizards.For(state.Task), state)) return;
            RenderToolbox(state);
        }

        // ------------------------------------------------------------
        // Clicking a tool
        // ------------------------------------------------------------

        /// <summary>A click, Enter or Space on tool <paramref name="toolId"/> of the shown toolbox.</summary>
        private void ActivateTool(TaskId taskId, string toolId)
        {
            var s = _s;
            if (CurrentTask != taskId || TaskCatalog.ToolFor(taskId, toolId) is not { } tool)
            {
                RefreshToolbox(s);   // the clicked toggle flipped itself: draw the real state again
                return;
            }
            var task = TaskCatalog.Get(taskId);
            var state = s.Wizards.For(task);
            // Nothing starts while a long document operation runs (its result must land in its own document).
            if (_longOps.IsBusy)
            {
                ShowToast(Loc("Str_Op_Busy"));
                RefreshToolbox(s);   // the clicked toggle flipped itself: draw the real state again
                return;
            }

            if (_toolActions.TryGetValue((taskId, toolId), out var action))
            {
                // A one-click action: runs on the spot and leaves the selection as it is. A canvas
                // tool in hand is put down first, as picking a panel tool of this task does.
                _toolboxRefreshSuppressed++;
                try
                {
                    if (ToolboxView.PutsDownCanvasToolFirst(taskId) && _currentTool != EditTool.Select)
                        SetTool(EditTool.Select);
                }
                finally { _toolboxRefreshSuppressed--; }
                try { action(); }
                catch (Exception ex)
                {
                    Scalpel.Services.Logger.Error("Toolbox", "toolbox.action.fail", "Tool action failed", ex,
                        new { task = taskId.ToString(), tool = toolId });
                }
                RefreshToolbox(s);   // the clicked toggle flipped itself: draw the real state again
                return;
            }

            var canvas = CanvasToolFor(taskId, toolId);
            bool isSelected = state.SelectedToolId == toolId && (canvas is null || _currentTool == canvas);
            _toolboxRefreshSuppressed++;
            try
            {
                switch (ToolboxView.Activate(tool, isSelected, task.Layout))
                {
                    case ToolActivation.Arm:
                        // SetTool selects the tool (SyncToolboxToTool) only if it really armed:
                        // owner permissions can refuse it.
                        if (canvas == EditTool.Measure) ToolsMeasure_Click(this, new RoutedEventArgs());
                        else SetTool(canvas!.Value);
                        break;
                    case ToolActivation.PutDown:
                        SetTool(EditTool.Select);   // deselects it through SyncToolboxToTool
                        break;
                    case ToolActivation.Select:
                        if (ToolboxView.PutsDownCanvasToolFirst(taskId) && _currentTool != EditTool.Select)
                            SetTool(EditTool.Select);
                        state.SelectTool(toolId);
                        break;
                    case ToolActivation.Deselect:
                        state.SelectTool(null);
                        break;
                }
            }
            finally { _toolboxRefreshSuppressed--; }
            // Always redraw: the clicked toggle flipped itself, and a refused tool must show unselected.
            RefreshToolbox(s);
        }

        // ------------------------------------------------------------
        // Render
        // ------------------------------------------------------------

        /// <summary>
        /// Draws toolbox <paramref name="state"/> into the task panel: the task title and explainer,
        /// the tools (icon strip with one options surface, or grouped action rows with the open
        /// row's content under it), the footer tip and the command list as "More". Only the shown
        /// document's toolbox for the shown task is drawn; anything else is ignored.
        /// </summary>
        public void RenderToolbox(WizardState state)
        {
            if (!_taskFrameReady || !state.Task.IsToolbox) return;
            if (CurrentTask != state.Task.Id || !ReferenceEquals(_s.Wizards.For(state.Task), state)) return;
            if (state.Task.NeedsDocument && _doc is null) return;   // RenderTaskPanel shows the open-first card

            // Where the focus is, taken before anything is replaced.
            bool hadFocus = PanelHasKeyboardFocus();
            string? focusedTool = _toolButtons.FirstOrDefault(kv => kv.Value.IsKeyboardFocused).Key;
            string? focusedCmd = _cmdButtons.FirstOrDefault(kv => kv.Value.IsKeyboardFocused).Key;
            bool moreFocused = Keyboard.FocusedElement is ToggleButton fe
                               && AutomationProperties.GetAutomationId(fe) == "WizMoreToggle";
            // Any other focused control with an AutomationId (e.g. Organize's "Select all") is found
            // again by that id in the new content.
            string? focusedId = hadFocus && focusedTool is null && focusedCmd is null && !moreFocused
                                && Keyboard.FocusedElement is DependencyObject fd
                ? AutomationProperties.GetAutomationId(fd) : null;

            ClearShownWizard();
            ClearShownToolbox();
            _cmdButtons.Clear();
            _toolOptionsSlot = null;
            _shownToolbox = state;

            var task = state.Task;
            var body = new StackPanel { Margin = new Thickness(20, 8, 20, 20) };
            body.Children.Add(PanelKeyText(task.TitleKey, 19, "TextInk", FontWeights.SemiBold));
            var explainer = PanelKeyText(task.ExplainerKey, 13, "TextInk2");
            explainer.Margin = new Thickness(0, 6, 0, 14);
            body.Children.Add(explainer);

            FrameworkElement? focusFallback;
            if (task.Layout == PanelLayout.ActionList)
            {
                // Options of a tool armed elsewhere (e.g. re-editing placed text) keep their card.
                _toolOptionsSlot = new ContentControl { Focusable = false, IsTabStop = false };
                body.Children.Add(_toolOptionsSlot);
                if (BuildRegisteredContent(state, ToolboxHeaderId) is { } header) body.Children.Add(header);
                focusFallback = BuildActionList(state, body);
            }
            else
            {
                var strip = BuildToolStrip(state, focusedTool);
                body.Children.Add(strip);
                focusFallback = strip;
                if (state.SelectedTool is { } selected) body.Children.Add(BuildToolSurface(state, selected));
                if (_toolOptionsSlot is null)
                {
                    // No drawing tool selected: options shown anyway (text re-edited under Select) get their card.
                    _toolOptionsSlot = new ContentControl { Focusable = false, IsTabStop = false, Margin = new Thickness(0, 10, 0, 0) };
                    body.Children.Add(_toolOptionsSlot);
                }
            }

            var commands = TaskCatalog.Commands(task.Id);
            if (commands.Count > 0)
            {
                var moved = new HashSet<string>(ToolLegacyHandlers.Where(kv => kv.Key.Task == task.Id).Select(kv => kv.Value));
                body.Children.Add(BuildMoreSection(task.Id, commands, running: false, handler => !moved.Contains(handler)));
            }

            var footer = BuildToolboxTip(task.Id);
            DockPanel.SetDock(footer, Dock.Bottom);
            var root = new DockPanel { LastChildFill = true };
            root.Children.Add(footer);
            root.Children.Add(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Content = body,
            });
            WizardPanelHost.Content = root;

            RefreshToolOptions();      // fills the slot and updates the tool pill
            HighlightActiveCommands();

            if (hadFocus)
            {
                Control? preferred = null;
                if (focusedTool is not null && _toolButtons.TryGetValue(focusedTool, out var tb)) preferred = tb;
                else if (focusedCmd is not null && _cmdButtons.TryGetValue(focusedCmd, out var cb)) preferred = cb;
                else if (moreFocused) preferred = FindByAutomationId(body, "WizMoreToggle") as Control;
                else if (!string.IsNullOrEmpty(focusedId) && FindByAutomationId(body, focusedId!) is Control { IsEnabled: true } same)
                    preferred = same;
                RestorePanelFocus(root, preferred, focusFallback);
            }
        }

        /// <summary>The icon strip: one ToolStripButton per tool, a single tab stop (the focused, else the selected, else the first tool).</summary>
        private UniformGrid BuildToolStrip(WizardState state, string? focusedTool)
        {
            var tools = state.Task.Tools;
            _toolStripColumns = ToolboxView.StripColumns(tools.Count);
            var grid = new UniformGrid { Columns = _toolStripColumns, Margin = new Thickness(-3, 0, -3, 0) };
            AutomationProperties.SetAutomationId(grid, $"ToolStrip_{state.Task.Id}");
            AutomationProperties.SetName(grid, Loc(state.Task.TitleKey));

            string? tabTool = focusedTool ?? state.SelectedToolId;
            int tabIndex = Math.Max(0, tools.ToList().FindIndex(t => t.Id == tabTool));
            for (int i = 0; i < tools.Count; i++)
            {
                var b = BuildStripButton(state, tools[i]);
                b.IsTabStop = i == tabIndex;
                grid.Children.Add(b);
                _toolStripButtons.Add(b);
            }
            return grid;
        }

        private ToggleButton BuildStripButton(WizardState state, ToolboxTool tool)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource(tool.Icon) as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 19, FontWeight = FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4),
            };
            // The label inherits the button's font and colour (the selected and danger looks come from the style).
            var label = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                LineHeight = 13.5, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 27,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            label.SetResourceReference(TextBlock.TextProperty, tool.TitleKey);
            var content = new StackPanel();
            content.Children.Add(glyph);
            content.Children.Add(label);

            var b = new ToolboxToggle
            {
                Style = (Style)FindResource("ToolStripButton"),
                Content = content,
                Tag = tool.Danger ? "Danger" : null,
                IsChecked = state.SelectedToolId == tool.Id,
            };
            DecorateToolButton(b, state.Task.Id, tool);
            return b;
        }

        /// <summary>Tooltip, UI Automation name / help / id and the click wiring every toolbox button shares.</summary>
        private void DecorateToolButton(ToolboxToggle b, TaskId task, ToolboxTool tool)
        {
            string hint = Loc(tool.HintKey);
            b.ToolTip = tool.ShortcutText is { Length: > 0 } key ? $"{hint} ({key})" : hint;
            // Icon-only strip buttons are named by their localized title (global constraint).
            AutomationProperties.SetName(b, Loc(tool.TitleKey));
            AutomationProperties.SetHelpText(b, hint);
            if (tool.ShortcutText is { Length: > 0 } accel) AutomationProperties.SetAcceleratorKey(b, accel);
            AutomationProperties.SetAutomationId(b, ToolAutomationId(task, tool.Id));
            // Checked / Unchecked, not Click: a mouse click, Invoke and the UIA Toggle pattern all flip
            // the toggle, but the Toggle pattern raises no Click. IsChecked was set before this wiring.
            var id = tool.Id;
            b.Checked += (_, _) => ActivateTool(task, id);
            b.Unchecked += (_, _) => ActivateTool(task, id);
            _toolButtons[tool.Id] = b;
        }

        private static string ToolAutomationId(TaskId task, string toolId) =>
            ToolLegacyHandlers.TryGetValue((task, toolId), out var handler) && LegacyAutomationIds.TryGetValue(handler, out var legacy)
                ? legacy
                : $"Tool_{task}_{toolId}";

        /// <summary>The selected tool's card under the strip: title, hint (with its key), then its content.</summary>
        private Border BuildToolSurface(WizardState state, ToolboxTool tool)
        {
            var stack = new StackPanel();
            stack.Children.Add(PanelKeyText(tool.TitleKey, 13.5, tool.Danger ? "DangerRed" : "TextInk", FontWeights.SemiBold));
            string hint = Loc(tool.HintKey);
            var hintText = PanelText(tool.ShortcutText is { Length: > 0 } key ? $"{hint} ({key})" : hint, 12, "TextInk3");
            hintText.Margin = new Thickness(0, 2, 0, 0);
            stack.Children.Add(hintText);
            if (BuildToolContent(state, tool) is { } content) stack.Children.Add(content);

            var surface = new Border { Style = (Style)FindResource("ToolOptionsSurface"), Child = stack };
            AutomationProperties.SetAutomationId(surface, "ToolOptionsSurface");
            return surface;
        }

        /// <summary>
        /// The content of <paramref name="tool"/>: its registered content, else (a drawing tool) the
        /// tool options slot, else nothing for a canvas tool, else the placeholder. Wrapped with
        /// the spacing it needs under a title or a row.
        /// </summary>
        private FrameworkElement? BuildToolContent(WizardState state, ToolboxTool tool)
        {
            var taskId = state.Task.Id;
            FrameworkElement? content = null;
            if (_toolContent.ContainsKey((taskId, tool.Id)))
            {
                content = BuildRegisteredContent(state, tool.Id);
            }
            else if (CanvasToolFor(taskId, tool.Id) is EditTool kind
                     && kind is EditTool.Highlight or EditTool.Text or EditTool.Draw or EditTool.Line)
            {
                // Today's tool options (swatches, size, opacity, the Text size box), filled by RefreshToolOptions.
                _toolOptionsSlot = new ContentControl { Focusable = false, IsTabStop = false };
                _toolOptionsBareFor = kind;
                content = _toolOptionsSlot;
            }
            else if (!tool.ArmsCanvasTool)
            {
                var placeholder = PanelKeyText(ToolboxView.PlaceholderKey, 12.5, "TextInk3");
                placeholder.FontStyle = FontStyles.Italic;
                AutomationProperties.SetAutomationId(placeholder, "ToolPlaceholder");
                content = placeholder;
            }
            return content is null ? null : new Border { Margin = new Thickness(0, 8, 0, 0), Child = content };
        }

        /// <summary>Builds the content registered under <paramref name="toolId"/> (a row's id, or ToolboxHeaderId for
        /// the content above the rows; null if none or it failed) and tracks it for teardown.</summary>
        private FrameworkElement? BuildRegisteredContent(WizardState state, string toolId)
        {
            var taskId = state.Task.Id;
            if (!_toolContent.TryGetValue((taskId, toolId), out var build)) return null;
            try
            {
                var content = build(state);
                if (content is not null) _liveToolContent.Add((taskId, toolId, state, content));
                return content;
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Toolbox", "toolbox.content.fail", "Tool content failed to build", ex,
                    new { task = taskId.ToString(), tool = toolId });
                return null;
            }
        }

        /// <summary>The grouped action rows (Organize); the open row's content follows it. Returns the first row.</summary>
        private FrameworkElement? BuildActionList(WizardState state, StackPanel body)
        {
            string? group = null;
            FrameworkElement? first = null;
            foreach (var tool in state.Task.Tools)
            {
                if (tool.GroupKey is { } key && key != group)
                {
                    var caption = new TextBlock { Style = (Style)FindResource("PanelGroupCaption") };
                    caption.SetResourceReference(TextBlock.TextProperty, key);
                    body.Children.Add(caption);
                }
                group = tool.GroupKey;

                var rowState = RowStateFor(state, tool);
                var row = BuildActionRow(state, tool, rowState);
                body.Children.Add(row);
                _actionRows.Add(row);
                if (rowState.Enabled) first ??= row;
                // A disabled row shows folded (its tool stays selected and opens again once it is enabled).
                if (rowState.Enabled && state.SelectedToolId == tool.Id && BuildToolContent(state, tool) is { } content)
                {
                    content.Margin = new Thickness(12, 0, 4, 10);
                    body.Children.Add(content);
                }
            }
            return first;
        }

        private ToggleButton BuildActionRow(WizardState state, ToolboxTool tool, ToolRowState rowState)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource(tool.Icon) as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, tool.Danger ? "DangerRed" : "TextInk2");
            var tile = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Child = glyph,
            };
            tile.SetResourceReference(Border.BackgroundProperty, "RailIconTileBg");
            DockPanel.SetDock(tile, Dock.Left);

            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(PanelKeyText(tool.TitleKey, 13.5, tool.Danger ? "DangerRed" : "TextInk", FontWeights.Medium));
            var hint = rowState.Hint is { } line ? PanelText(line, 12, "TextInk3") : PanelKeyText(tool.HintKey, 12, "TextInk3");
            hint.Margin = new Thickness(0, 1, 0, 0);
            texts.Children.Add(hint);

            var dock = new DockPanel { LastChildFill = true };
            dock.Children.Add(tile);
            dock.Children.Add(texts);

            var row = new ToolboxToggle
            {
                Style = (Style)FindResource("ActionRowButton"),
                Content = dock,
                IsChecked = rowState.Enabled && state.SelectedToolId == tool.Id,
                IsEnabled = rowState.Enabled,
            };
            DecorateToolButton(row, state.Task.Id, tool);
            // A disabled row says why in its own text (e.g. "Select pages first"), which the
            // screen reader reads as the row's help text.
            if (rowState.Hint is { } why) AutomationProperties.SetHelpText(row, why);
            return row;
        }

        /// <summary>The footer line under the panel (Str_Toolbox_&lt;Task&gt;_Tip).</summary>
        private Border BuildToolboxTip(TaskId task)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource("Ico_Info") as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 14,
                Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "TextInk3");
            DockPanel.SetDock(glyph, Dock.Left);
            var text = PanelKeyText(ToolboxView.TipKey(task), 12, "TextInk3");
            var dock = new DockPanel();
            dock.Children.Add(glyph);
            dock.Children.Add(text);
            var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 12, 20, 12), Child = dock };
            footer.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            AutomationProperties.SetAutomationId(footer, "ToolboxTip");
            return footer;
        }

        private static DependencyObject? FindByAutomationId(DependencyObject root, string id)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is not DependencyObject d) continue;
                if (AutomationProperties.GetAutomationId(d) == id) return d;
                if (FindByAutomationId(d, id) is { } found) return found;
            }
            return null;
        }

        // ------------------------------------------------------------
        // Keyboard
        // ------------------------------------------------------------

        /// <summary>
        /// Arrow keys, Enter and Space on a focused toolbox button (called first from
        /// OnPreviewKeyDown). True when the key was used.
        /// </summary>
        private bool HandleToolboxKey(KeyEventArgs e)
        {
            if (_shownToolbox is not { } state || Keyboard.Modifiers != ModifierKeys.None) return false;
            if (Keyboard.FocusedElement is not ToggleButton focused) return false;
            int si = _toolStripButtons.IndexOf(focused);
            int ri = si < 0 ? _actionRows.IndexOf(focused) : -1;
            if (si < 0 && ri < 0) return false;
            var tools = state.Task.Tools;
            int index = si >= 0 ? si : ri;
            if (index >= tools.Count) return false;

            switch (e.Key)
            {
                case Key.Enter:
                case Key.Space:
                    ActivateTool(state.Task.Id, tools[index].Id);
                    e.Handled = true;
                    return true;
                case Key.Left:
                case Key.Right:
                    if (si < 0) return false;   // action rows: Left / Right keep their page meaning
                    MoveToolFocus(_toolStripButtons, si, e.Key == Key.Right ? 1 : -1, IsRtl, roving: true);
                    e.Handled = true;
                    return true;
                case Key.Up:
                case Key.Down:
                    int down = e.Key == Key.Down ? 1 : -1;
                    if (si >= 0) MoveToolFocus(_toolStripButtons, si, down * _toolStripColumns, rtl: false, roving: true);
                    else MoveToolFocus(_actionRows, ri, down, rtl: false, roving: false);
                    e.Handled = true;
                    return true;
            }
            return false;
        }

        /// <summary>Moves the focus along <paramref name="buttons"/>; a roving strip hands its single tab stop along.</summary>
        private static void MoveToolFocus(List<ToggleButton> buttons, int from, int delta, bool rtl, bool roving)
        {
            int to = ToolboxView.NextIndex(from, buttons.Count, delta, rtl);
            // Disabled rows (Organize with nothing selected) cannot take the focus: step over them.
            for (int guard = 0; to >= 0 && !buttons[to].IsEnabled && guard < buttons.Count; guard++)
                to = ToolboxView.NextIndex(to, buttons.Count, delta, rtl);
            if (to < 0 || !buttons[to].IsEnabled) return;
            var target = buttons[to];
            if (roving)
                foreach (var b in buttons) b.IsTabStop = ReferenceEquals(b, target);
            target.Focus();
        }

        // ------------------------------------------------------------
        // Toolbox toggle: a ToggleButton that UI Automation can also Invoke
        // ------------------------------------------------------------

        /// <summary>
        /// The toolbox's strip buttons and action rows. A plain ToggleButton offers only the Toggle
        /// pattern; this one also offers Invoke, which clicks it, so automation that clicks by Invoke
        /// (the E2E harness re-clicks ToolTextBtn to commit a text box) acts on it like a mouse click.
        /// </summary>
        private sealed class ToolboxToggle : ToggleButton
        {
            internal void PerformClick() => OnClick();

            protected override AutomationPeer OnCreateAutomationPeer() => new ToolboxTogglePeer(this);
        }

        private sealed class ToolboxTogglePeer(ToolboxToggle owner) : ToggleButtonAutomationPeer(owner), IInvokeProvider
        {
            public override object GetPattern(PatternInterface patternInterface) =>
                patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);

            void IInvokeProvider.Invoke()
            {
                if (!IsEnabled()) throw new ElementNotEnabledException();
                // Like ButtonAutomationPeer: the click runs after the automation call returns.
                var button = (ToolboxToggle)Owner;
                button.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(button.PerformClick));
            }
        }
    }
}
