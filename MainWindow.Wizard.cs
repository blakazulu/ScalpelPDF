using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Wizard renderer: draws any WizardState into the task panel (WizardPanelHost).
        // Spec: docs/superpowers/specs/2026-12-04-task-home-redesign-design.md section 7.
        //
        // The renderer always rebuilds from the state (a language switch re-renders through
        // RefreshTaskView), so every input writes into state.Values the moment it changes.
        // Tasks plug in through three hooks, all keyed by TaskId:
        //   RegisterStepContent  - what a Custom / Tool / Pages / Review / Run / Done step shows
        //                          (and, for a Choose or Form step, extra content above its cards
        //                          or fields; a Choose step with content shows it INSTEAD of the
        //                          default cards, see BuildChoiceCard);
        //   RegisterRunAction    - the work of a Run step (runs under _longOps, ruling R3);
        //   RegisterStepPrimary  - optional work the primary button does on a step before moving on.
        // The model decisions (listed steps, footer labels, what the primary does, how a run
        // lands) are in Services/Wizards/WizardView.cs, which is unit tested.
        //
        // Keyboard: a render that replaces the panel while the keyboard focus is inside it puts
        // the focus back on the new primary button (or, when that is disabled, the first control
        // of the step's part) once the new content is loaded. The primary is the Enter (IsDefault)
        // button only while the focus is inside the panel, so Enter on the canvas never fires it.
        // A Review step's hint that holds "{0}" gets the shown document's file name.
        // ============================================================

        private readonly Dictionary<(TaskId Task, string Step), Func<WizardState, FrameworkElement>> _stepContent = [];
        private readonly Dictionary<(TaskId Task, string Step), Action<WizardState, FrameworkElement>> _stepTeardown = [];
        /// <summary>Step content on screen now, torn down before the next render (see RegisterStepContent).</summary>
        private readonly List<(TaskId Task, string Step, WizardState State, FrameworkElement Content)> _liveStepContent = [];
        private readonly Dictionary<(TaskId Task, string Step), Func<WizardState, DocumentSession, bool>> _stepPrimary = [];
        private readonly Dictionary<TaskId, Func<WizardState, DocumentSession, CancellationToken, Task<string?>>> _runActions = [];
        private readonly HashSet<TaskId> _cancellableRuns = [];
        /// <summary>Runs in flight, by the state they belong to (each state belongs to one session).</summary>
        private readonly Dictionary<WizardState, CancellationTokenSource> _wizardRuns = [];
        /// <summary>Tasks whose "More" list is open (a view preference, not document state).</summary>
        private readonly HashSet<TaskId> _moreExpanded = [];
        /// <summary>The wizard the panel shows now (null when it shows a command list, Home or the open-first card).</summary>
        private WizardState? _shownWizard;
        private Button? _wizardPrimaryBtn;
        /// <summary>Direction of the next render's step transition: 1 forward, -1 back, 0 none.</summary>
        private int _wizardSlide;
        /// <summary>Bumped per render so each render's choice cards form their own radio group.</summary>
        private int _wizardRenderGen;
        private bool _panelAnimating;
        /// <summary>The last ShowTaskPanel request made while the panel was animating; applied when it ends.</summary>
        private bool? _pendingPanelVisible;

        private const double WizardMotionMs = 200;

        // ------------------------------------------------------------
        // Hooks
        // ------------------------------------------------------------

        /// <summary>
        /// Content for step <paramref name="stepId"/> of <paramref name="task"/>, built fresh on every render.
        /// <para>
        /// Teardown contract: the renderer throws the content away before every re-render (a step
        /// change, a value change that re-renders, a language switch, the panel collapsing or
        /// expanding) and whenever the panel stops showing this wizard (another task, Home, a tab
        /// switch, the document closing). On a tab switch it runs from DeactivateSession, before
        /// the active session (_s) changes, so _s is still the content's own session; on every
        /// other path it runs before the panel is rebuilt. At that moment it calls <paramref name="teardown"/> (if
        /// given) with the state and the content it built, then disposes the content if it
        /// implements <see cref="IDisposable"/>. Step content MUST unsubscribe every long-lived
        /// handler there (events on MainWindow, the session, services, timers), or the old
        /// content keeps running against a panel it is no longer in. Teardown runs on the UI
        /// thread, exactly once per built content; exceptions from it are logged and swallowed.
        /// </para>
        /// </summary>
        public void RegisterStepContent(TaskId task, string stepId, Func<WizardState, FrameworkElement> build,
            Action<WizardState, FrameworkElement>? teardown = null)
        {
            _stepContent[(task, stepId)] = build;
            if (teardown is null) _stepTeardown.Remove((task, stepId));
            else _stepTeardown[(task, stepId)] = teardown;
        }

        /// <summary>Runs the teardown for every piece of step content on screen (see <see cref="RegisterStepContent"/>).</summary>
        private void TearDownStepContent()
        {
            if (_liveStepContent.Count == 0) return;
            var live = _liveStepContent.ToArray();
            _liveStepContent.Clear();
            foreach (var (task, stepId, state, content) in live)
            {
                try
                {
                    if (_stepTeardown.TryGetValue((task, stepId), out var teardown)) teardown(state, content);
                }
                catch (Exception ex)
                {
                    Scalpel.Services.Logger.Error("Wizard", "wizard.content.teardown_fail", "Step content teardown failed", ex,
                        new { task = task.ToString(), step = stepId });
                }
                try { (content as IDisposable)?.Dispose(); } catch { }
            }
        }

        /// <summary>
        /// The work of <paramref name="task"/>'s Run step. Returns null on success or the error to
        /// show. The renderer calls BeginRun, awaits this under <c>_longOps</c> with the session the
        /// run started in, then RunSucceeded / RunFailed on that session's state. No Cancel button.
        /// </summary>
        private void RegisterRunAction(TaskId task, Func<WizardState, DocumentSession, Task<string?>> run)
        {
            _runActions[task] = (st, s, _) => run(st, s);
            _cancellableRuns.Remove(task);
        }

        /// <summary>A cancellable Run step: the panel shows Cancel, which cancels <c>ct</c>. A
        /// cancelled run (an OperationCanceledException, or an error after Cancel) goes back with no error.</summary>
        private void RegisterRunAction(TaskId task, Func<WizardState, DocumentSession, CancellationToken, Task<string?>> run)
        {
            _runActions[task] = run;
            _cancellableRuns.Add(task);
        }

        /// <summary>
        /// Work the primary button does on step <paramref name="stepId"/> before the wizard moves on
        /// (for example Save on a Review step). Return false to stay on the step.
        /// </summary>
        private void RegisterStepPrimary(TaskId task, string stepId, Func<WizardState, DocumentSession, bool> action)
            => _stepPrimary[(task, stepId)] = action;

        /// <summary>
        /// Call after code outside the panel changed <paramref name="state"/>'s values (a signature
        /// placed, an estimate arrived): re-checks the primary button in the panel and the tool pill.
        /// Call <see cref="RenderWizard"/> instead when the step's content itself must change.
        /// </summary>
        public void OnWizardValuesChanged(WizardState state)
        {
            if (ReferenceEquals(_shownWizard, state) && _wizardPrimaryBtn is not null)
            {
                _wizardPrimaryBtn.IsEnabled = WizardView.PrimaryEnabled(state);
                SetWizardPrimaryLabel(_wizardPrimaryBtn, WizardView.PrimaryKey(state));   // e.g. Skip -> Next
            }
            UpdateToolPill();
        }

        private void SetWizardPrimaryLabel(Button primary, string key)
        {
            primary.SetResourceReference(ContentControl.ContentProperty, key);
            AutomationProperties.SetName(primary, Loc(key));
        }

        // ------------------------------------------------------------
        // Keyboard focus across re-renders
        // ------------------------------------------------------------

        /// <summary>Called once (InitTaskFrame): keeps the primary the Enter button only while the focus is in the panel.</summary>
        private void InitWizardKeyboard()
        {
            // Every focus move in the window, not IsKeyboardFocusWithinChanged: that flag goes stale
            // while the focused element is a button the last render just removed.
            AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => SyncWizardPrimaryDefault()), true);
            AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => SyncWizardPrimaryDefault()), true);
        }

        private void SyncWizardPrimaryDefault()
        {
            if (_wizardPrimaryBtn is not null)
                _wizardPrimaryBtn.IsDefault = PanelHasKeyboardFocus();
        }

        /// <summary>True when the focused element is really inside the task panel now (a removed
        /// element that still holds the focus is not).</summary>
        private bool PanelHasKeyboardFocus()
        {
            try
            {
                return Keyboard.FocusedElement is Visual v && IsDescendantOf(v, WizardPanelHost);
            }
            catch { return false; }
        }

        /// <summary>
        /// After a render that replaced the panel while it had the keyboard focus: once the new
        /// content is loaded, focuses <paramref name="preferred"/> when it can take it, else the
        /// first control of <paramref name="fallback"/>, else the first control of the panel. Does
        /// nothing if the panel changed again meanwhile or the focus already went somewhere real.
        /// </summary>
        private void RestorePanelFocus(object content, Control? preferred, DependencyObject? fallback)
        {
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
            {
                try
                {
                    // The panel changed again, or the focus already went into the new content or somewhere real.
                    if (!ReferenceEquals(WizardPanelHost.Content, content) || PanelHasKeyboardFocus() || !FocusWasLost()) return;
                    if (preferred is { IsEnabled: true, IsVisible: true, Focusable: true } && preferred.Focus()) return;
                    if (fallback is not null && FirstFocusable(fallback) is { } inStep && inStep.Focus()) return;
                    if (content is DependencyObject root && FirstFocusable(root) is { } any) any.Focus();
                }
                catch { /* focus is a convenience; never let it break a render */ }
                finally { SyncWizardPrimaryDefault(); }
            }));
        }

        /// <summary>True when the keyboard focus is nowhere useful: nothing, the window itself, or an element that left the window.</summary>
        private bool FocusWasLost()
        {
            var f = Keyboard.FocusedElement as DependencyObject;
            if (f is null || ReferenceEquals(f, this)) return true;
            if (f is UIElement { IsVisible: false }) return true;
            try { return f is Visual && !IsDescendantOf(f, this); } catch { return false; }
        }

        /// <summary>The first enabled, visible tab stop under <paramref name="root"/> (depth first, visual tree).</summary>
        private static UIElement? FirstFocusable(DependencyObject root)
        {
            int n = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is UIElement { IsVisible: true, IsEnabled: true, Focusable: true } el
                    && (el is not Control c || c.IsTabStop))
                    return el;
                if (child is UIElement { IsVisible: false }) continue;
                if (FirstFocusable(child) is { } found) return found;
            }
            return null;
        }

        // ------------------------------------------------------------
        // Render
        // ------------------------------------------------------------

        /// <summary>The panel no longer shows a wizard (a command list, Home or the open-first card).</summary>
        private void ClearShownWizard()
        {
            TearDownStepContent();
            _shownWizard = null;
            ReleaseWizardPrimary();
        }

        /// <summary>The primary on screen is going away: it stops being the Enter button (a
        /// detached default button must not stay registered for Enter).</summary>
        private void ReleaseWizardPrimary()
        {
            if (_wizardPrimaryBtn is not null) _wizardPrimaryBtn.IsDefault = false;
            _wizardPrimaryBtn = null;
        }

        private bool IsShownWizard(WizardState state) =>
            ReferenceEquals(_shownWizard, state) && CurrentTask == state.Task.Id;

        /// <summary>
        /// Draws <paramref name="state"/> into the task panel: header (step counter, task title,
        /// explainer), the step list, the current step's body, the error banner, the tool options,
        /// the task's command list as "More", and the footer (Back or Cancel, and the primary).
        /// Only the shown document's wizard for the shown task is drawn; anything else is ignored.
        /// </summary>
        public void RenderWizard(WizardState state)
        {
            if (!_taskFrameReady || !state.HasSteps) return;
            if (CurrentTask != state.Task.Id || !ReferenceEquals(_s.Wizards.For(state.Task), state)) return;

            // Taken before anything is replaced: the old content takes the focus with it.
            bool hadFocus = PanelHasKeyboardFocus();
            ReleaseWizardPrimary();
            TearDownStepContent();   // the content built by the previous render goes away now
            int slide = _wizardSlide;
            _wizardSlide = 0;
            bool sameWizard = ReferenceEquals(_shownWizard, state);
            _shownWizard = state;
            _wizardRenderGen++;
            _cmdButtons.Clear();

            var task = state.Task;
            var step = state.Current!;
            var body = new StackPanel { Margin = new Thickness(20, 8, 20, 20) };

            // Header
            if (WizardView.ShowsCounter(state))
            {
                var counter = PanelText(string.Format(Loc("Str_Wiz_StepOf"), state.VisibleStepNumber, state.VisibleStepCount),
                    11.5, "AccentText", FontWeights.SemiBold);
                counter.Margin = new Thickness(0, 0, 0, 4);
                AutomationProperties.SetAutomationId(counter, "WizStepCounter");
                body.Children.Add(counter);
            }
            var title = PanelKeyText(task.TitleKey, 19, "TextInk", FontWeights.SemiBold);
            body.Children.Add(title);
            var explainer = PanelKeyText(task.ExplainerKey, 13, "TextInk2");
            explainer.Margin = new Thickness(0, 6, 0, 16);
            body.Children.Add(explainer);

            // The current step's part: its body, the armed tool's options (Tool steps arm tools; the
            // More list can too) and the error. It sits right under the current step's row, like an
            // open accordion section (Run and Done have no row: it follows the list), and it is what
            // slides on a step change.
            var stepPart = new StackPanel();
            if (BuildStepBody(state, step) is { } stepBody) stepPart.Children.Add(stepBody);
            _toolOptionsSlot = new ContentControl { Focusable = false, IsTabStop = false };
            _toolOptionsBareFor = null;   // a wizard shows the options in their own card
            stepPart.Children.Add(_toolOptionsSlot);
            if (!string.IsNullOrEmpty(state.Error)) stepPart.Children.Add(BuildErrorBanner(state.Error!));
            stepPart.Margin = new Thickness(0, 0, 0, 10);

            bool placed = false;
            int number = 0;
            foreach (int i in WizardView.ListedSteps(state))
            {
                body.Children.Add(BuildStepRow(state, i, ++number));
                if (i == state.StepIndex) { body.Children.Add(stepPart); placed = true; }
            }
            if (!placed) body.Children.Add(stepPart);

            var commands = TaskCatalog.Commands(task.Id);
            if (commands.Count > 0) body.Children.Add(BuildMoreSection(task.Id, commands, state.IsRunning));

            var footer = BuildWizardFooter(state);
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
            if (sameWizard && slide != 0) SlideIn(stepPart, 14 * slide);
            SyncWizardPrimaryDefault();
            if (hadFocus) RestorePanelFocus(root, _wizardPrimaryBtn, stepPart);
        }

        private TextBlock PanelText(string text, double size, string brushKey, FontWeight? weight = null)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontFamily = (FontFamily)FindResource("FontUI"),
                FontSize = size, TextWrapping = TextWrapping.Wrap,
                FontWeight = weight ?? FontWeights.Normal,
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            return tb;
        }

        private TextBlock PanelKeyText(string key, double size, string brushKey, FontWeight? weight = null)
        {
            var tb = PanelText("", size, brushKey, weight);
            tb.SetResourceReference(TextBlock.TextProperty, key);
            return tb;
        }

        /// <summary>A localized string when <paramref name="keyOrText"/> is a resource key, else the text itself.</summary>
        private string LocOrText(string keyOrText) => TryFindResource(keyOrText) as string ?? keyOrText;

        private ToggleButton BuildStepRow(WizardState state, int index, int number)
        {
            var step = state.Task.Steps[index];
            var mark = WizardView.RowMark(state, index);

            var texts = new StackPanel();
            texts.Children.Add(PanelKeyText(step.TitleKey, 13.5, "TextInk", FontWeights.Medium));
            // A Review step's hint is its where-it-goes line, shown in the step body instead; a
            // finished step shows only its title, to keep the list short.
            if (step.Kind != StepKind.Review && mark != StepRowMark.Done && !string.IsNullOrEmpty(step.HintKey))
            {
                var hint = PanelKeyText(step.HintKey, 12.5, "TextInk3");
                hint.Margin = new Thickness(0, 2, 0, 0);
                texts.Children.Add(hint);
            }

            var row = new ToggleButton
            {
                Style = (Style)FindResource("WizardStepRow"),
                Tag = number.ToString(CultureInfo.InvariantCulture),
                Content = texts,
                IsThreeState = true,
            };
            bool? marked = mark switch { StepRowMark.Done => null, StepRowMark.Current => true, _ => false };
            row.IsChecked = marked;
            AutomationProperties.SetAutomationId(row, "WizStep_" + step.Id);
            AutomationProperties.SetName(row, Loc(step.TitleKey));

            if (mark == StepRowMark.Done && !state.IsRunning)
            {
                // A finished step is a way back to it.
                row.SetResourceReference(FrameworkElement.ToolTipProperty, "Str_Wiz_Back");
                row.Click += (_, _) =>
                {
                    row.IsChecked = marked;
                    WizardBackTo(state, index);
                };
            }
            else
            {
                row.IsHitTestVisible = false;
                row.Focusable = false;
            }
            return row;
        }

        private FrameworkElement? BuildStepBody(WizardState state, WizardStep step)
        {
            var host = new StackPanel { Margin = new Thickness(0) };

            // Run and Done are not in the step list, so they carry their own heading.
            if (step.Kind is StepKind.Run or StepKind.Done)
            {
                host.Children.Add(PanelKeyText(step.TitleKey, 15, "TextInk", FontWeights.SemiBold));
                if (!string.IsNullOrEmpty(step.HintKey))
                {
                    var hint = PanelKeyText(step.HintKey, 13, "TextInk2");
                    hint.Margin = new Thickness(0, 4, 0, 10);
                    host.Children.Add(hint);
                }
            }

            FrameworkElement? custom = null;
            if (_stepContent.TryGetValue((state.Task.Id, step.Id), out var build))
            {
                try
                {
                    custom = build(state);
                    if (custom is not null) _liveStepContent.Add((state.Task.Id, step.Id, state, custom));
                }
                catch (Exception ex)
                {
                    Scalpel.Services.Logger.Error("Wizard", "wizard.content.fail", "Step content failed to build", ex,
                        new { task = state.Task.Id.ToString(), step = step.Id });
                }
            }

            switch (step.Kind)
            {
                case StepKind.Choose:
                    if (custom is not null) host.Children.Add(custom);
                    else foreach (var choice in step.Choices) host.Children.Add(BuildChoiceCard(state, step, choice));
                    break;

                case StepKind.Form:
                    if (custom is not null) host.Children.Add(custom);
                    foreach (var field in step.Fields) host.Children.Add(BuildFormField(state, field));
                    break;

                case StepKind.Review:
                    if (custom is not null) host.Children.Add(custom);
                    if (!string.IsNullOrEmpty(step.HintKey)) host.Children.Add(BuildWhereItGoes(step.HintKey));
                    break;

                case StepKind.Run:
                    if (state.IsRunning) host.Children.Add(BuildRunProgress());
                    if (custom is not null) host.Children.Add(custom);
                    break;

                default:   // Tool, Pages, Custom, Done
                    if (custom is not null) host.Children.Add(custom);
                    break;
            }
            return host.Children.Count > 0 ? host : null;
        }

        /// <summary>
        /// One option card of a Choose step; checking it stores the choice id under the step id.
        /// Public to step content: a Choose step that registers content (e.g. cards with a live
        /// estimate in <paramref name="extra"/>) builds its cards with this.
        /// </summary>
        private RadioButton BuildChoiceCard(WizardState state, WizardStep step, WizardChoice choice, FrameworkElement? extra = null)
        {
            var texts = new StackPanel();
            texts.Children.Add(PanelKeyText(choice.TitleKey, 13.5, "TextInk", FontWeights.SemiBold));
            if (!string.IsNullOrEmpty(choice.HintKey))
            {
                var hint = PanelKeyText(choice.HintKey, 12.5, "TextInk3");
                hint.Margin = new Thickness(0, 2, 0, 0);
                texts.Children.Add(hint);
            }
            if (extra is not null) texts.Children.Add(extra);

            var card = new RadioButton
            {
                Style = (Style)FindResource("WizardChoiceCard"),
                GroupName = $"WizChoice{_wizardRenderGen}_{step.Id}",
                Tag = string.IsNullOrEmpty(choice.Icon) ? null : TryFindResource(choice.Icon) as string,
                Content = texts,
                IsChecked = WizardView.ChosenId(state, step) == choice.Id,
                IsEnabled = !state.IsRunning,
            };
            AutomationProperties.SetAutomationId(card, "WizChoice_" + choice.Id);
            AutomationProperties.SetName(card, Loc(choice.TitleKey));
            card.Checked += (_, _) =>
            {
                state.Values[step.Id] = choice.Id;
                OnWizardValuesChanged(state);
            };
            return card;
        }

        /// <summary>A Form field, built like ShowToolForm builds it but inline; it writes state.Values on every change.</summary>
        private FrameworkElement BuildFormField(WizardState state, ToolField field)
        {
            var font = (FontFamily)FindResource("FontUI");
            string automationId = "WizField_" + new string(field.Label.Where(char.IsLetterOrDigit).ToArray());
            bool isKey = TryFindResource(field.Label) is string;

            if (field.Kind == ToolFieldKind.Check)
            {
                var cb = new CheckBox
                {
                    IsChecked = WizardView.ReadChecked(state, field),
                    FontFamily = font, FontSize = 13, Margin = new Thickness(0, 2, 0, 12),
                    IsEnabled = !state.IsRunning,
                };
                // The label is our own TextBlock: the stock CheckBox template dims its content text
                // in the dark themes.
                cb.Content = isKey ? PanelKeyText(field.Label, 13, "TextInk") : PanelText(field.Label, 13, "TextInk");
                cb.SetResourceReference(Control.ForegroundProperty, "TextInk");
                AutomationProperties.SetAutomationId(cb, automationId);
                AutomationProperties.SetName(cb, LocOrText(field.Label));
                cb.Checked += (_, _) => { WizardView.WriteChecked(state, field, true); OnWizardValuesChanged(state); };
                cb.Unchecked += (_, _) => { WizardView.WriteChecked(state, field, false); OnWizardValuesChanged(state); };
                return cb;
            }

            var wrap = new StackPanel();
            var label = isKey ? PanelKeyText(field.Label, 12.5, "TextInk2") : PanelText(field.Label, 12.5, "TextInk2");
            label.Margin = new Thickness(0, 0, 0, 4);
            wrap.Children.Add(label);

            Control ctrl;
            if (field.Kind == ToolFieldKind.Combo)
            {
                var combo = new ComboBox { Style = (Style)FindResource("DarkComboBox"), Height = 32, FontSize = 13 };
                var opts = field.Options ?? [];
                foreach (var o in opts) combo.Items.Add(new ComboBoxItem { Content = LocOrText(o), Tag = o });
                int idx = Array.IndexOf(opts, WizardView.ReadText(state, field));
                if (idx < 0 && opts.Length > 0)
                {
                    idx = 0;
                    WizardView.WriteText(state, field, opts[0]);   // the value matches what is shown
                }
                combo.SelectedIndex = idx;
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedItem is ComboBoxItem { Tag: string v })
                    {
                        WizardView.WriteText(state, field, v);
                        OnWizardValuesChanged(state);
                    }
                };
                ctrl = combo;
            }
            else if (field.Kind == ToolFieldKind.Password)
            {
                var pb = new PasswordBox { Password = WizardView.ReadText(state, field), Padding = new Thickness(8, 6, 8, 6) };
                pb.PasswordChanged += (_, _) => { WizardView.WriteText(state, field, pb.Password); OnWizardValuesChanged(state); };
                StyleInput(pb);
                pb.SetResourceReference(PasswordBox.CaretBrushProperty, "Accent");
                ctrl = pb;
            }
            else
            {
                var tb = new TextBox { Text = WizardView.ReadText(state, field), Padding = new Thickness(8, 6, 8, 6), FontFamily = font };
                if (field.Kind == ToolFieldKind.Int)
                {
                    tb.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
                    DataObject.AddPastingHandler(tb, (_, e) =>
                    {
                        if (e.DataObject.GetData(typeof(string)) is not string t || !t.All(char.IsDigit)) e.CancelCommand();
                    });
                }
                tb.TextChanged += (_, _) => { WizardView.WriteText(state, field, tb.Text); OnWizardValuesChanged(state); };
                StyleInput(tb);
                tb.SetResourceReference(TextBoxBase.CaretBrushProperty, "Accent");
                ctrl = tb;
            }
            ctrl.Margin = new Thickness(0, 0, 0, 12);
            ctrl.IsEnabled = !state.IsRunning;
            AutomationProperties.SetAutomationId(ctrl, automationId);
            AutomationProperties.SetName(ctrl, LocOrText(field.Label));
            wrap.Children.Add(ctrl);
            return wrap;
        }

        private static void StyleInput(Control c)
        {
            c.FontSize = 13;
            c.BorderThickness = new Thickness(1);
            c.SetResourceReference(Control.BackgroundProperty, "CardBg");
            c.SetResourceReference(Control.ForegroundProperty, "TextInk");
            c.SetResourceReference(Control.BorderBrushProperty, "LineStrong");
        }

        /// <summary>The Review step's "where the result goes" line (its HintKey, "{0}" = the document's
        /// file name; global constraint: no undo promise).</summary>
        private Border BuildWhereItGoes(string key)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource("Ico_Info") as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 16,
                Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentText");
            DockPanel.SetDock(glyph, Dock.Left);
            // "{0}" is the shown document's file name (a language switch re-renders, so plain text is fine).
            string loc = Loc(key);
            TextBlock text;
            if (loc.Contains("{0}"))
            {
                string formatted;
                try { formatted = string.Format(loc, _s.DisplayName); } catch (FormatException) { formatted = loc; }
                text = PanelText(formatted, 12.5, "TextInk");
            }
            else text = PanelKeyText(key, 12.5, "TextInk");
            var dock = new DockPanel();
            dock.Children.Add(glyph);
            dock.Children.Add(text);
            var note = new Border
            {
                CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 6, 0, 4), Child = dock,
            };
            note.SetResourceReference(Border.BackgroundProperty, "AccentDim");
            AutomationProperties.SetAutomationId(note, "WizWhereItGoes");
            return note;
        }

        private FrameworkElement BuildRunProgress()
        {
            var stack = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            stack.Children.Add(PanelKeyText("Str_Wiz_Working", 13, "TextInk2"));
            var bar = new ProgressBar
            {
                IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 10, 0, 0), BorderThickness = new Thickness(0),
            };
            bar.SetResourceReference(Control.ForegroundProperty, "Accent");
            bar.SetResourceReference(Control.BackgroundProperty, "LineSoft");
            AutomationProperties.SetAutomationId(bar, "WizRunProgress");
            stack.Children.Add(bar);
            return stack;
        }

        private Border BuildErrorBanner(string error)
        {
            var stack = new StackPanel();
            stack.Children.Add(PanelKeyText("Str_Wiz_ErrorTitle", 13, "DangerRed", FontWeights.SemiBold));
            var msg = PanelText(error, 12.5, "TextInk2");
            msg.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(msg);
            var banner = new Border
            {
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 10, 0, 0), Child = stack,
            };
            banner.SetResourceReference(Border.BackgroundProperty, "StepBg");
            banner.SetResourceReference(Border.BorderBrushProperty, "DangerRed");
            AutomationProperties.SetAutomationId(banner, "WizError");
            return banner;
        }

        /// <summary>The task's command list under the wizard (ruling R1), folded under "More".</summary>
        /// <param name="keepsLegacyId">For a toolbox: false for the rows whose old ribbon AutomationId
        /// moved onto a toolbox button (see BuildCommandRow). Null keeps every row's own id.</param>
        private FrameworkElement BuildMoreSection(TaskId id, IReadOnlyList<CommandEntry> commands, bool running,
            Func<string, bool>? keepsLegacyId = null)
        {
            var list = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            foreach (var cmd in commands) list.Children.Add(BuildCommandRow(cmd, keepsLegacyId?.Invoke(cmd.Id) ?? true));
            bool open = _moreExpanded.Contains(id);
            list.Visibility = open ? Visibility.Visible : Visibility.Collapsed;

            var toggle = new ToggleButton { Style = (Style)FindResource("WizardMoreToggle"), IsChecked = open, IsEnabled = !running };
            toggle.SetResourceReference(ContentControl.ContentProperty, "Str_Panel_More");
            AutomationProperties.SetAutomationId(toggle, "WizMoreToggle");
            AutomationProperties.SetName(toggle, Loc("Str_Panel_More"));
            toggle.Checked += (_, _) =>
            {
                _moreExpanded.Add(id);
                list.Visibility = Visibility.Visible;
                SlideIn(list, 0, -6);
            };
            toggle.Unchecked += (_, _) =>
            {
                _moreExpanded.Remove(id);
                list.Visibility = Visibility.Collapsed;
            };

            var section = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
            var rule = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 8) };
            rule.SetResourceReference(Border.BackgroundProperty, "LineSoft");
            section.Children.Add(rule);
            section.Children.Add(toggle);
            section.Children.Add(list);
            return section;
        }

        private Border BuildWizardFooter(WizardState state)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Button? secondary = null;
            if (WizardView.ShowsCancel(state))
            {
                if (_cancellableRuns.Contains(state.Task.Id))
                {
                    secondary = WizardSecondary("Str_Wiz_Cancel", "WizCancelBtn");
                    secondary.IsEnabled = !(_wizardRuns.TryGetValue(state, out var cts) && cts.IsCancellationRequested);
                    secondary.Click += (_, _) => CancelWizardRun(state);
                }
            }
            else if (WizardView.ShowsBack(state))
            {
                secondary = WizardSecondary("Str_Wiz_Back", "WizBackBtn");
                secondary.Click += (_, _) => WizardBack(state);
            }
            if (secondary is not null)
            {
                secondary.Margin = new Thickness(0, 0, 8, 0);
                grid.Children.Add(secondary);
            }

            var primary = new Button
            {
                Style = (Style)FindResource("WizardPrimaryButton"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = WizardView.PrimaryEnabled(state),
                IsDefault = false,   // SyncWizardPrimaryDefault: only while the focus is in the panel
            };
            SetWizardPrimaryLabel(primary, WizardView.PrimaryKey(state));
            AutomationProperties.SetAutomationId(primary, "WizPrimaryBtn");
            primary.Click += (_, _) => WizardPrimary(state);
            Grid.SetColumn(primary, 1);
            grid.Children.Add(primary);
            _wizardPrimaryBtn = primary;

            var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(20, 16, 20, 16), Child = grid };
            footer.SetResourceReference(Border.BorderBrushProperty, "LineSoft");
            return footer;
        }

        private Button WizardSecondary(string key, string automationId)
        {
            var b = new Button { Style = (Style)FindResource("WizardSecondaryButton") };
            b.SetResourceReference(ContentControl.ContentProperty, key);
            AutomationProperties.SetAutomationId(b, automationId);
            AutomationProperties.SetName(b, Loc(key));
            return b;
        }

        // ------------------------------------------------------------
        // Navigation and the run
        // ------------------------------------------------------------

        private void WizardBack(WizardState state)
        {
            if (!IsShownWizard(state) || !state.Back()) return;
            _wizardSlide = -1;
            RenderWizard(state);
        }

        private void WizardBackTo(WizardState state, int index)
        {
            if (!IsShownWizard(state)) return;
            bool moved = false;
            while (state.StepIndex > index && state.Back()) moved = true;
            if (!moved) return;
            _wizardSlide = -1;
            RenderWizard(state);
        }

        /// <summary>The primary button (panel footer or tool pill) of the shown wizard.</summary>
        private void WizardPrimary(WizardState state)
        {
            if (!IsShownWizard(state)) return;
            if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
            var s = _s;
            var step = state.Current;
            if (step is null) return;

            if (step.Kind != StepKind.Done && !WizardView.IsFinishedRun(state)
                && _stepPrimary.TryGetValue((state.Task.Id, step.Id), out var action))
            {
                bool go;
                try { go = action(state, s); }
                catch (Exception ex)
                {
                    Scalpel.Services.Logger.Error("Wizard", "wizard.primary.fail", "Step primary action failed", ex,
                        new { task = state.Task.Id.ToString(), step = step.Id });
                    go = false;
                }
                // The action may have shown a dialog, switched tabs or tasks: carry on only where it started.
                if (!go || !ReferenceEquals(_s, s) || !IsShownWizard(state))
                {
                    if (IsShownWizard(state)) RenderWizard(state);
                    return;
                }
            }

            switch (WizardView.Primary(state))
            {
                case PrimaryOutcome.Moved:
                    _wizardSlide = 1;
                    RenderWizard(state);
                    break;
                case PrimaryOutcome.StartRun:
                    _wizardSlide = 1;
                    _ = RunWizardStepAsync(state, s);
                    break;
                case PrimaryOutcome.Restart:
                    // SetTask, not a bare render: entering the task refreshes what it computes on
                    // entry (ruling R2's field count).
                    _wizardSlide = -1;
                    SetTask(state.Task.Id);
                    break;
            }
        }

        private void CancelWizardRun(WizardState state)
        {
            if (!_wizardRuns.TryGetValue(state, out var cts)) return;
            try { cts.Cancel(); } catch { }
            if (IsShownWizard(state)) RenderWizard(state);   // disables Cancel
        }

        /// <summary>
        /// Runs the task's registered run action for <paramref name="state"/>, which belongs to
        /// session <paramref name="s"/> (pinned before the await). The action runs under
        /// <c>_longOps</c> (ruling R3: actions never take it themselves); the result lands in that
        /// session's wizard state, and the panel re-renders only if that session is still shown.
        /// </summary>
        private async Task RunWizardStepAsync(WizardState state, DocumentSession s)
        {
            var id = state.Task.Id;
            // Every path, a throw included, completes the run, drops the _wizardRuns entry and
            // disposes the token source, so a wizard can never stay stuck on "running".
            bool completed = false;
            CancellationTokenSource? cts = null;
            try
            {
                state.BeginRun();
                if (!_runActions.TryGetValue(id, out var run))
                {
                    Scalpel.Services.Logger.Error("Wizard", "wizard.run.missing", "No run action registered", null, new { task = id.ToString() });
                    WizardView.CompleteRun(state, "No run action is registered for this task.", cancelled: false);
                    completed = true;
                    RenderWizardIfShown(s, state);
                    return;
                }

                string? error;
                bool cancelled = false;
                using (_longOps.Begin())
                {
                    cts = new CancellationTokenSource();
                    _wizardRuns[state] = cts;
                    RenderWizardIfShown(s, state);
                    try { error = await run(state, s, cts.Token); }
                    catch (OperationCanceledException) { error = null; cancelled = true; }
                    catch (Exception ex)
                    {
                        Scalpel.Services.Logger.Error("Wizard", "wizard.run.fail", "Wizard run failed", ex, new { task = id.ToString() });
                        error = ex.Message;
                    }
                    _wizardRuns.Remove(state);   // before the re-render below; finally repeats it for a throw
                    // A run that still finished (null) is a success even if Cancel came late.
                    if (error is not null && cts.IsCancellationRequested) cancelled = true;
                }

                // The result lands in this state, which belongs to session s (pinned before the
                // await), whichever tab is shown now.
                WizardView.CompleteRun(state, error, cancelled);
                completed = true;
                RenderWizardIfShown(s, state);
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Wizard", "wizard.run.render", "Wizard run bookkeeping failed", ex);
                if (!completed)
                {
                    try { WizardView.CompleteRun(state, ex.Message, cancelled: false); completed = true; } catch { }
                    try { RenderWizardIfShown(s, state); } catch { }
                }
            }
            finally
            {
                _wizardRuns.Remove(state);
                try { cts?.Dispose(); } catch { }
            }
        }

        private void RenderWizardIfShown(DocumentSession s, WizardState state)
        {
            if (ReferenceEquals(_s, s) && CurrentTask == state.Task.Id && ReferenceEquals(s.Wizards.For(state.Task), state))
                RenderWizard(state);
            else
                UpdateToolPill();
        }

        // ------------------------------------------------------------
        // Tool pill: the current Tool step's primary while the panel is hidden
        // ------------------------------------------------------------

        /// <summary>The shown wizard when its current step is a Tool step (the pill then carries its primary).</summary>
        private WizardState? PillWizard() =>
            _shownWizard is { } w && w.Current?.Kind == StepKind.Tool && CurrentTask == w.Task.Id
            && ReferenceEquals(_s.Wizards.For(w.Task), w) ? w : null;

        private static bool IsFillSignDateStep(WizardState? w) =>
            w is not null && w.Task.Id == TaskId.FillSign && w.Current?.Id == "date" && !w.IsRunning;

        /// <summary>The pill's "Place today's date" (Fill and sign's date step with the panel collapsed).</summary>
        private void ToolPillDateBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!IsFillSignDateStep(PillWizard())) return;
            ArmDatePlacement();
        }

        private void ToolPillPrimaryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (PillWizard() is not { } w) return;
            WizardPrimary(w);
            // The next step is not a canvas tool: bring the panel back so the flow is never stuck
            // behind a collapsed panel.
            if (IsShownWizard(w) && w.Current?.Kind != StepKind.Tool && _taskPanelCollapsed && !_fullScreen)
                ShowTaskPanel(true);
        }

        // ------------------------------------------------------------
        // Motion (~200 ms ease-out; instant when client-area animation is off)
        // ------------------------------------------------------------

        private static bool MotionOn => SystemParameters.ClientAreaAnimation;

        /// <summary>Slides <paramref name="el"/> in from an offset while fading it in.</summary>
        private static void SlideIn(UIElement el, double fromX, double fromY = 0)
        {
            if (!MotionOn) return;
            var tt = new TranslateTransform(fromX, fromY);
            el.RenderTransform = tt;
            var dur = new Duration(TimeSpan.FromMilliseconds(WizardMotionMs));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            if (fromX != 0) tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, 0, dur) { EasingFunction = ease });
            if (fromY != 0) tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, dur) { EasingFunction = ease });
        }

        /// <summary>Slides <paramref name="el"/> out toward <paramref name="toX"/> while fading it, then runs <paramref name="done"/>.</summary>
        private static void SlideOut(UIElement el, double toX, Action done)
        {
            var tt = new TranslateTransform();
            el.RenderTransform = tt;
            var dur = new Duration(TimeSpan.FromMilliseconds(WizardMotionMs));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var fade = new DoubleAnimation(1, 0, dur) { EasingFunction = ease };
            fade.Completed += (_, _) =>
            {
                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 1;
                el.RenderTransform = Transform.Identity;
                done();
            };
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, toX, dur) { EasingFunction = ease });
            el.BeginAnimation(UIElement.OpacityProperty, fade);
        }
    }
}
