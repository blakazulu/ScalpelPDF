using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Fill and sign wizard (Task 10). Steps are in Services/Wizards/TaskCatalog.cs:
        //   fields (Custom)   "N fields found", Previous / Next field, Fill from a photo or scan
        //   signature (Tool)  the saved-signature list (shared with the popup), Create, Import;
        //                     optional (ruling R16): the primary reads "Skip" until
        //                     Values["signaturesPlaced"] > 0
        //   date (Tool)       "Place today's date" arms the Text tool with today's date prefilled
        //                     (also on the tool pill while the panel is collapsed)
        //   review (Review)   summary + Save (Save_Click; moves on only when the save really wrote),
        //                     "Save writes your changes into <file>"
        //                     + the "Advanced: sign with a digital certificate" link
        //   done (Done)       saved: Save as, back to Home
        //   cert-options / cert-identity (Form), cert-run (Run), cert-done (Done): the certificate
        //                     path, run through SignWithCertificateAsync (MainWindow.Tools.cs).
        //
        // Counting: PlaceSignature calls OnFillSignSignaturePlaced (counted while the signature step
        // is current); undo/redo of a placement and deleting a signature (or undoing that) adjust it
        // through OnFillSignSignatureDelta. The date counts when its prefilled text box is committed
        // (CommitActiveTextBox -> OnFillSignDatePlaced). Everything is written into the state of the
        // session the change happened in (the active one), so each tab keeps its own wizard.
        // ============================================================

        /// <summary>One-shot text for the next text box the Text tool places ("Place today's date").
        /// Tool-arming state like _pendingSignature: cleared when another tool is armed.</summary>
        private string? _pendingTextPrefill;

        /// <summary>The text box that "Place today's date" prefilled, until it is committed or dropped.</summary>
        private TextBox? _dateTextBox;

        /// <summary>The Text tool is armed because of "Place today's date" (SetTool clears it), so
        /// leaving the date step disarms it instead of letting it follow into Review.</summary>
        private bool _dateToolArmed;

        private const string FillSignPanelError = "panelError";
        private const string FillSignPanelErrorStep = "panelErrorStep";

        private static WizardState FillSignStateOf(DocumentSession s) => s.Wizards.For(TaskCatalog.Get(TaskId.FillSign));

        private void RegisterFillSignWizard()
        {
            const TaskId T = TaskId.FillSign;
            RegisterStepContent(T, "fields", BuildFillSignFields);
            RegisterStepContent(T, "signature", BuildFillSignSignature);
            RegisterStepContent(T, "cert-options", BuildCertSource);
            // The date step's content is torn down on every re-render; once the render that follows
            // no longer shows the date step (Next, Back, another task, Home), drop the armed date.
            RegisterStepContent(T, "date", BuildFillSignDate, (state, _) =>
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                    new Action(() => LeaveDateStepIfGone(state))));
            RegisterStepContent(T, "review", BuildFillSignReview);
            RegisterStepPrimary(T, "review", FillSignSave);
            RegisterStepContent(T, "done", BuildFillSignDone);
            RegisterStepContent(T, "cert-identity", BuildCertIdentity);
            RegisterStepPrimary(T, "cert-identity", (state, _) => FillSignWriteOutAllowed(state, "cert-identity"));
            RegisterRunAction(T, FillSignCertRunAsync);
            RegisterStepContent(T, "cert-done", BuildCertDone);
        }

        // ------------------------------------------------------------
        // Counters fed by the canvas
        // ------------------------------------------------------------

        private static int FillSignInt(WizardState state, string key) =>
            state.Values.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

        /// <summary>A signature was placed in the active document (PlaceSignature).</summary>
        private void OnFillSignSignaturePlaced()
        {
            var state = FillSignStateOf(_s);
            if (state.Current?.Id != "signature" || state.IsRunning) return;
            state.Values["signaturesPlaced"] = (FillSignInt(state, "signaturesPlaced") + 1).ToString(CultureInfo.InvariantCulture);
            RefreshFillSign(state);
        }

        /// <summary>
        /// A signature left or came back to the active document by undo / redo / delete. Only a
        /// wizard that has counted a placement follows it (signatures added before the wizard
        /// started are not its business); the count never goes below zero.
        /// </summary>
        private void OnFillSignSignatureDelta(int delta)
        {
            var state = FillSignStateOf(_s);
            if (state.IsRunning || !state.Values.ContainsKey("signaturesPlaced")) return;
            int n = Math.Max(0, FillSignInt(state, "signaturesPlaced") + delta);
            state.Values["signaturesPlaced"] = n.ToString(CultureInfo.InvariantCulture);
            RefreshFillSign(state);
        }

        /// <summary>The "Place today's date" text box was committed with text (CommitActiveTextBox).</summary>
        private void OnFillSignDatePlaced()
        {
            var state = FillSignStateOf(_s);
            if (state.IsRunning) return;
            state.Values["dateAdded"] = "1";
            RefreshFillSign(state);
        }

        /// <summary>Redraws the wizard when it is on screen (its texts changed), else just re-checks its primary.</summary>
        private void RefreshFillSign(WizardState state)
        {
            if (IsShownWizard(state)) RenderWizard(state);
            else OnWizardValuesChanged(state);
        }

        // ------------------------------------------------------------
        // Small building blocks
        // ------------------------------------------------------------

        private Button FillSignButton(string key, string icon, string automationId, Action onClick, bool enabled = true)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource(icon) as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 16,
                Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(TextBlock.TextProperty, key);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(glyph);
            row.Children.Add(label);
            var b = new Button
            {
                Style = (Style)FindResource("WizardSecondaryButton"),
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 8),
                IsEnabled = enabled,
            };
            AutomationProperties.SetAutomationId(b, automationId);
            AutomationProperties.SetName(b, Loc(key));
            b.Click += (_, _) => onClick();
            return b;
        }

        /// <summary>A short line with a leading glyph (the review summary, "N signatures placed").</summary>
        private FrameworkElement FillSignLine(string text, string icon, string brushKey, string? automationId = null)
        {
            var glyph = new TextBlock
            {
                Text = TryFindResource(icon) as string ?? "",
                FontFamily = (FontFamily)FindResource("FontIcon"), FontSize = 15,
                Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top,
            };
            glyph.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            DockPanel.SetDock(glyph, Dock.Left);
            var tb = PanelText(text, 13, "TextInk");
            var dock = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            dock.Children.Add(glyph);
            dock.Children.Add(tb);
            if (automationId is not null)
            {
                // On the text: a DockPanel has no automation peer.
                AutomationProperties.SetAutomationId(tb, automationId);
                AutomationProperties.SetName(tb, text);
            }
            return dock;
        }

        /// <summary>The in-panel refusal (e.g. the owner password was not given) for <paramref name="stepId"/>, if any.</summary>
        private void AddFillSignPanelError(Panel host, WizardState state, string stepId)
        {
            if (state.Values.TryGetValue(FillSignPanelErrorStep, out var at) && at == stepId
                && state.Values.TryGetValue(FillSignPanelError, out var msg) && !string.IsNullOrEmpty(msg))
                host.Children.Add(BuildErrorBanner(msg));
        }

        private static void ClearFillSignPanelError(WizardState state)
        {
            state.Values.Remove(FillSignPanelError);
            state.Values.Remove(FillSignPanelErrorStep);
        }

        /// <summary>
        /// The write-out gate for the wizard (Save, certificate signing): a restricted document needs
        /// the owner password. A refusal stays on the step with the reason in the panel; every value
        /// entered so far is kept.
        /// </summary>
        private bool FillSignWriteOutAllowed(WizardState state, string stepId)
        {
            ClearFillSignPanelError(state);
            if (EnsureUnrestrictedForWriteOut()) return true;
            state.Values[FillSignPanelError] = Loc("Str_Perm_Restricted");
            state.Values[FillSignPanelErrorStep] = stepId;
            Logger.Info("Wizard", "fillsign.writeout.refused", "Write-out refused by owner permissions", new { step = stepId });
            return false;
        }

        // ------------------------------------------------------------
        // fields
        // ------------------------------------------------------------

        private FrameworkElement BuildFillSignFields(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            int count = FillSignInt(state, "fieldCount");
            var found = PanelText(string.Format(Loc("Str_Sign_FieldsHint"), count), 13, "TextInk2");
            found.Margin = new Thickness(0, 0, 0, 10);
            AutomationProperties.SetAutomationId(found, "FillSignFieldCount");
            AutomationProperties.SetName(found, found.Text);
            stack.Children.Add(found);

            var current = PanelText("", 12.5, "TextInk3");
            current.Margin = new Thickness(0, 0, 0, 8);
            current.TextTrimming = TextTrimming.CharacterEllipsis;
            current.TextWrapping = TextWrapping.NoWrap;
            AutomationProperties.SetAutomationId(current, "FillSignCurrentField");
            ShowCurrentFieldName(state, current);

            // One per row: side by side they truncate in the longer languages. Icon glyphs are not
            // mirrored in a right-to-left window, so "next" points left there (a language switch re-renders).
            stack.Children.Add(FillSignButton("Str_Sign_NextField", IsRtl ? "Ico_ChevronLeft" : "Ico_ChevronRight", "FillSignNextField",
                () => StepFormField(state, +1, current), count > 0));
            stack.Children.Add(FillSignButton("Str_Sign_PrevField", IsRtl ? "Ico_ChevronRight" : "Ico_ChevronLeft", "FillSignPrevField",
                () => StepFormField(state, -1, current), count > 0));
            stack.Children.Add(current);

            stack.Children.Add(FillSignButton("Str_Sign_FillFromScan", "Ico_FillForm", "FillSignFromScan",
                () => RunCommand("ToolsOcrForm_Click")));
            return stack;
        }

        /// <summary>Moves the field cursor (kept in the wizard state, so per document) and focuses that field.</summary>
        private void StepFormField(WizardState state, int direction, TextBlock label)
        {
            if (_doc is null || !IsShownWizard(state)) return;
            IReadOnlyList<FormFieldRef> fields;
            try { fields = LocateFormFields(_s); } catch { return; }
            if (fields.Count == 0) return;
            int cursor = state.Values.TryGetValue("fieldCursor", out var c)
                         && int.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ci) ? ci : -1;
            cursor = cursor < 0
                ? (direction > 0 ? 0 : fields.Count - 1)
                : ((cursor + direction) % fields.Count + fields.Count) % fields.Count;
            state.Values["fieldCursor"] = cursor.ToString(CultureInfo.InvariantCulture);
            var f = fields[cursor];
            ShowCurrentFieldName(state, label, fields);
            FocusFormField(f.PageIndex, f.ObjectNumber);
        }

        private void ShowCurrentFieldName(WizardState state, TextBlock label, IReadOnlyList<FormFieldRef>? fields = null)
        {
            label.Text = "";
            if (!state.Values.TryGetValue("fieldCursor", out var c)
                || !int.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) || i < 0) return;
            try { fields ??= LocateFormFields(_s); } catch { return; }
            if (i >= fields.Count) return;
            var f = fields[i];
            // "3 / 7 - p. 2 - Name": numbers and the field's own name, so nothing here needs translating.
            label.Text = $"{i + 1} / {fields.Count}  ·  {f.PageIndex + 1}  ·  {f.Name}";
            AutomationProperties.SetName(label, label.Text);
        }

        // ------------------------------------------------------------
        // signature
        // ------------------------------------------------------------

        private FrameworkElement BuildFillSignSignature(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            if (FillSignInt(state, "fieldCount") == 0 && state.Values.ContainsKey("fieldCount"))
            {
                var none = PanelKeyText("Str_Sign_NoFields", 12.5, "TextInk3");
                none.Margin = new Thickness(0, 0, 0, 10);
                AutomationProperties.SetAutomationId(none, "FillSignNoFields");
                stack.Children.Add(none);
            }

            int placed = FillSignInt(state, "signaturesPlaced");
            if (placed > 0)
                stack.Children.Add(FillSignLine(string.Format(Loc("Str_Sign_Placed"), placed), "Ico_Check", "AccentText", "FillSignPlaced"));

            var list = new StackPanel { Margin = new Thickness(-4, 0, 0, 8) };
            AutomationProperties.SetAutomationId(list, "FillSignSignatureList");
            UiPopulateSignatureList(list, sig => ArmSignaturePlacement(sig));
            stack.Children.Add(list);

            stack.Children.Add(FillSignButton("Str_Sign_Create", "Ico_Signature", "FillSignCreate", () =>
            {
                if (!ArmSignatureTool()) return;
                OpenSignatureCreator();   // a saved signature is armed for placement
                if (_pendingSignature is null && _currentTool == EditTool.Signature) SetTool(EditTool.Select);
                if (IsShownWizard(state)) RenderWizard(state);   // the new signature joins the list
            }));
            stack.Children.Add(FillSignButton("Str_Sign_Import", "Ico_Image", "FillSignImport", () =>
            {
                if (!ArmSignatureTool()) return;
                ImportImageSignature(reshowPopup: false);
                if (_pendingSignature is null && _currentTool == EditTool.Signature) SetTool(EditTool.Select);
                if (IsShownWizard(state)) RenderWizard(state);
            }));
            return stack;
        }

        /// <summary>Arms the Signature tool for Create / Import (owner permissions may refuse it).</summary>
        private bool ArmSignatureTool()
        {
            if (_doc is null) return false;
            if (_currentTool != EditTool.Signature) SetTool(EditTool.Signature);
            return _currentTool == EditTool.Signature;
        }

        // ------------------------------------------------------------
        // date
        // ------------------------------------------------------------

        private FrameworkElement BuildFillSignDate(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            if (state.Values.TryGetValue("dateAdded", out var d) && d == "1")
                stack.Children.Add(FillSignLine(Loc("Str_Sign_DateAdded"), "Ico_Check", "AccentText", "FillSignDateAdded"));
            stack.Children.Add(FillSignButton("Str_Sign_PlaceDate", "Ico_Text", "FillSignPlaceDate", ArmDatePlacement));
            return stack;
        }

        /// <summary>
        /// "Place today's date": arms the Text tool so the next click on a page drops a text box
        /// already holding today's date in the current culture's short date format; it is placed like
        /// any other text (edit it, then Enter or click away).
        /// </summary>
        private void ArmDatePlacement()
        {
            if (_doc is null) return;
            SetTool(EditTool.Text);
            if (_currentTool != EditTool.Text) return;   // refused (owner permissions)
            _pendingTextPrefill = DateTime.Today.ToString("d", CultureInfo.CurrentCulture);
            _dateToolArmed = true;
        }

        /// <summary>
        /// After the date step's content went away: unless the date step is on screen again (a
        /// re-render of the same step), the prefill is dropped and a Text tool the date button armed
        /// is put back to Select, so neither follows into Review or another task.
        /// </summary>
        private void LeaveDateStepIfGone(WizardState state)
        {
            bool ours = ReferenceEquals(FillSignStateOf(_s), state);
            if (ours && IsShownWizard(state) && state.Current?.Id == "date") return;
            _pendingTextPrefill = null;
            if (ours && _dateToolArmed && _currentTool == EditTool.Text) SetTool(EditTool.Select);
            _dateToolArmed = false;
        }

        /// <summary>A tab switch: the date armed in the outgoing document must not reach the next one.</summary>
        private void ForgetDatePlacement()
        {
            _pendingTextPrefill = null;
            _dateTextBox = null;
            _dateToolArmed = false;
        }

        // ------------------------------------------------------------
        // review
        // ------------------------------------------------------------

        private FrameworkElement BuildFillSignReview(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            AutomationProperties.SetAutomationId(stack, "FillSignSummary");
            if (FillSignInt(state, "fieldCount") > 0)
                stack.Children.Add(FillSignLine(string.Format(Loc("Str_Sign_FieldsFilled"), CountFilledFormFields(_s)),
                    "Ico_FillForm", "TextInk2", "FillSignSummaryFields"));
            stack.Children.Add(FillSignLine(string.Format(Loc("Str_Sign_Placed"), FillSignInt(state, "signaturesPlaced")),
                "Ico_Signature", "TextInk2", "FillSignSummarySignatures"));
            bool date = state.Values.TryGetValue("dateAdded", out var d) && d == "1";
            stack.Children.Add(FillSignLine(Loc(date ? "Str_Sign_DateAdded" : "Str_Sign_DateNotAdded"),
                date ? "Ico_Check" : "Ico_Text", "TextInk2", "FillSignSummaryDate"));
            AddFillSignPanelError(stack, state, "review");

            // The advanced path: a digitally signed copy instead of (or as well as) the plain save.
            // A link (WizardLinkButton: no fixed height or clipping, so a link that wraps to two or
            // three lines in the longer languages is never cut; hover wash and keyboard-focus ring).
            var link = new Button
            {
                Style = (Style)FindResource("WizardLinkButton"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(-6, 6, -6, 2),   // the padding lines the text up with the summary
                IsEnabled = !state.IsRunning,
            };
            var text = PanelKeyText("Str_Sign_CertLink", 12.5, "AccentText", FontWeights.SemiBold);
            text.TextDecorations = TextDecorations.Underline;
            text.TextWrapping = TextWrapping.Wrap;
            link.Content = text;
            AutomationProperties.SetAutomationId(link, "FillSignCertLink");
            AutomationProperties.SetName(link, Loc("Str_Sign_CertLink"));
            link.Click += (_, _) =>
            {
                if (!IsShownWizard(state) || state.IsRunning) return;
                if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return; }
                ClearFillSignPanelError(state);
                state.Values[TaskCatalog.FillSignPathKey] = TaskCatalog.FillSignCertPath;
                if (state.Next()) _wizardSlide = 1;
                else state.Values.Remove(TaskCatalog.FillSignPathKey);
                RenderWizard(state);
            };
            stack.Children.Add(link);
            return stack;
        }

        /// <summary>
        /// The review step's Save: the normal Save (Save_Click: overwrites the original with every
        /// mark and field burned in). Moves on to Done only when the save really wrote the file.
        /// </summary>
        private bool FillSignSave(WizardState state, DocumentSession s)
        {
            // The plain save, not the certificate path.
            state.Values.Remove(TaskCatalog.FillSignPathKey);
            if (!FillSignWriteOutAllowed(state, "review")) return false;

            // The save path counts every write of the user's file that completed (Save, or the Save
            // As it falls back to), so a refusal, a cancelled dialog or a failure all leave it as is.
            int writesBefore = s.SavesWritten;
            Save_Click(this, new RoutedEventArgs());

            bool saved = ReferenceEquals(_s, s) && s.SavesWritten > writesBefore
                         && s.Doc is not null && !string.IsNullOrEmpty(s.OriginalPath);
            if (saved) state.Values["savedPath"] = s.OriginalPath!;
            Logger.Info("Wizard", saved ? "fillsign.save.success" : "fillsign.save.notdone", "Fill and sign save", new { saved });
            return saved;
        }

        // ------------------------------------------------------------
        // done
        // ------------------------------------------------------------

        private FrameworkElement BuildFillSignDone(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            if (state.Values.TryGetValue("savedPath", out var path) && !string.IsNullOrEmpty(path))
            {
                var where = PanelText(string.Format(Loc("Str_Sign_SavedTo"), Path.GetFileName(path)), 13, "TextInk2");
                where.Margin = new Thickness(0, 0, 0, 12);
                where.ToolTip = path;
                AutomationProperties.SetAutomationId(where, "FillSignSavedTo");
                AutomationProperties.SetName(where, where.Text);
                stack.Children.Add(where);
            }
            stack.Children.Add(FillSignButton("Str_Wiz_SaveAs", "Ico_Save", "FillSignSaveAs", () => RunCommand("SaveAs_Click")));
            stack.Children.Add(FillSignButton("Str_Wiz_BackHome", "Ico_Home", "FillSignBackHome", () => SetTask(TaskId.Home)));
            return stack;
        }

        // ------------------------------------------------------------
        // certificate path
        // ------------------------------------------------------------

        /// <summary>
        /// The certificate source on cert-options, above the step's fixed fields: a file, or the
        /// Windows certificate store - offered only where the store is available, like the Tools
        /// menu path. Without it the source is always a file.
        /// </summary>
        private FrameworkElement BuildCertSource(WizardState state)
        {
            if (!Scalpel.Services.Signing.WindowsCertificateStore.IsAvailable)
            {
                state.Values["Str_Sign_Source"] = "Str_Sign_SourceFile";
                return new StackPanel { Visibility = Visibility.Collapsed };
            }
            return BuildFormField(state, new ToolField("Str_Sign_Source", ToolFieldKind.Combo, value: "Str_Sign_SourceFile",
                options: ["Str_Sign_SourceFile", "Str_Sign_SourceStore"]));
        }

        private FrameworkElement BuildCertIdentity(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            if (TaskCatalog.CertFromStore(state))
            {
                var certs = Scalpel.Services.Signing.WindowsCertificateStore.ListSigningCertificates();
                if (certs.Count == 0)
                {
                    var none = PanelKeyText("Str_Sign_NoCerts", 12.5, "TextInk2");
                    none.Margin = new Thickness(0, 0, 0, 10);
                    AutomationProperties.SetAutomationId(none, "FillSignNoCerts");
                    stack.Children.Add(none);
                    state.Values.Remove("certThumb");
                }
                else
                {
                    var label = PanelKeyText("Str_Sign_CertLabel", 12.5, "TextInk2");
                    label.Margin = new Thickness(0, 0, 0, 4);
                    stack.Children.Add(label);
                    var combo = new ComboBox { Style = (Style)FindResource("DarkComboBox"), Height = 32, FontSize = 13, Margin = new Thickness(0, 0, 0, 12) };
                    foreach (var c in certs)
                        combo.Items.Add(new ComboBoxItem { Content = Scalpel.Services.Signing.WindowsCertificateStore.Describe(c), Tag = c.Thumbprint });
                    string chosen = state.Values.TryGetValue("certThumb", out var t) ? t : "";
                    int idx = certs.ToList().FindIndex(c => string.Equals(c.Thumbprint, chosen, StringComparison.OrdinalIgnoreCase));
                    if (idx < 0) { idx = 0; state.Values["certThumb"] = certs[0].Thumbprint; }
                    combo.SelectedIndex = idx;
                    combo.IsEnabled = !state.IsRunning;
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedItem is ComboBoxItem { Tag: string th })
                        {
                            state.Values["certThumb"] = th;
                            OnWizardValuesChanged(state);
                        }
                    };
                    AutomationProperties.SetAutomationId(combo, "FillSignCertCombo");
                    AutomationProperties.SetName(combo, Loc("Str_Sign_CertLabel"));
                    stack.Children.Add(combo);
                }
            }
            else
            {
                var label = PanelKeyText("Str_Sign_SourceFile", 12.5, "TextInk2");
                label.Margin = new Thickness(0, 0, 0, 4);
                stack.Children.Add(label);
                string file = state.Values.TryGetValue("certPfx", out var p) ? p : "";
                if (!string.IsNullOrEmpty(file))
                {
                    var name = PanelText(Path.GetFileName(file), 13, "TextInk", FontWeights.Medium);
                    name.ToolTip = file;
                    name.Margin = new Thickness(0, 0, 0, 6);
                    AutomationProperties.SetAutomationId(name, "FillSignCertFile");
                    AutomationProperties.SetName(name, name.Text);
                    stack.Children.Add(name);
                }
                stack.Children.Add(FillSignButton("Str_Sign_PickCert", "Ico_Certificate", "FillSignPickCert", () =>
                {
                    var ofd = new OpenFileDialog
                    {
                        Filter = "Certificate files|*.pfx;*.p12|All files|*.*",
                        Title = Loc("Str_Sign_PickCert"),
                    };
                    SeedPickerFolder(ofd, LastFolders.Certificate);
                    if (ofd.ShowDialog(this) != true) return;
                    RememberPickerFolder(LastFolders.Certificate, ofd.FileName);
                    state.Values["certPfx"] = ofd.FileName;
                    if (IsShownWizard(state)) RenderWizard(state);
                }, !state.IsRunning));

                var pwLabel = PanelKeyText("Str_Sign_Password", 12.5, "TextInk2");
                pwLabel.Margin = new Thickness(0, 4, 0, 4);
                stack.Children.Add(pwLabel);
                var pb = new PasswordBox
                {
                    Password = state.Values.TryGetValue("certPassword", out var pw) ? pw : "",
                    Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 12),
                    IsEnabled = !state.IsRunning,
                };
                StyleInput(pb);
                pb.SetResourceReference(PasswordBox.CaretBrushProperty, "Accent");
                pb.PasswordChanged += (_, _) => state.Values["certPassword"] = pb.Password;
                AutomationProperties.SetAutomationId(pb, "FillSignCertPassword");
                AutomationProperties.SetName(pb, Loc("Str_Sign_Password"));
                stack.Children.Add(pb);
            }
            AddFillSignPanelError(stack, state, "cert-identity");
            stack.Children.Add(BuildWhereItGoes("Str_Wiz_SavesNewFile"));
            return stack;
        }

        /// <summary>The cert-run step: builds the options from the wizard's answers and signs (under _longOps, held by the renderer).</summary>
        private async Task<string?> FillSignCertRunAsync(WizardState state, DocumentSession s)
        {
            string Value(string key) => state.Values.TryGetValue(key, out var v) ? v : "";

            string original = !string.IsNullOrEmpty(s.OriginalPath)
                ? s.OriginalPath!
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), s.DisplayName);
            var opts = new CertSignOptions
            {
                Timestamp = Value("Str_Sign_Timestamp") == "1",
                TimestampUrl = App.GetSetting("SignTimestampUrl"),
                Visible = CertSignOptions.PositionFromKey(Value("Str_Sign_Visible")),
                Reason = Value("Str_Sign_Reason"),
                Ltv = Value("Str_Sign_Ltv") == "1",
                OutputPath = CertSignOptions.SignedCopyPath(original, File.Exists),
            };

            // The signed copy goes next to the original; when that folder cannot be written (a
            // read-only share, a protected folder) ask where, with the -signed.pdf name proposed.
            if (!CertSignOptions.FolderIsWritable(Path.GetDirectoryName(opts.OutputPath)))
            {
                var dlg = new SaveFileDialog
                {
                    Filter = "PDF files|*.pdf", Title = Loc("Str_Sign_SaveAs"),
                    CheckFileExists = false, CheckPathExists = true,
                    FileName = Path.GetFileName(opts.OutputPath),
                };
                try { dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } catch { }
                Logger.Info("Wizard", "fillsign.cert.output_readonly", "Signed copy folder not writable; asking where to save");
                if (dlg.ShowDialog(this) != true) return Loc("Str_Sign_SaveCancelled");
                opts.OutputPath = ChosenPath(dlg, "pdf");
            }

            if (TaskCatalog.CertFromStore(state))
            {
                var cert = Scalpel.Services.Signing.WindowsCertificateStore.ListSigningCertificates()
                    .FirstOrDefault(c => string.Equals(c.Thumbprint, Value("certThumb"), StringComparison.OrdinalIgnoreCase));
                if (cert is null) return Loc("Str_Sign_NoCerts");
                opts.StoreSigner = cert;
                opts.StoreChain = Scalpel.Services.Signing.WindowsCertificateStore.BuildChain(cert);
            }
            else
            {
                opts.PfxPath = Value("certPfx");
                opts.PfxPassword = Value("certPassword");
            }

            string? error = await SignWithCertificateAsync(opts, s);
            if (error is not null) return $"{Loc("Str_Sign_Failed")}: {error}";
            state.Values["signedPath"] = opts.OutputPath;
            state.Values.Remove("certPassword");   // not kept in memory longer than needed
            return null;
        }

        private FrameworkElement BuildCertDone(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            if (state.Values.TryGetValue("signedPath", out var path) && !string.IsNullOrEmpty(path))
            {
                var where = PanelText(string.Format(Loc("Str_Sign_Done"), Path.GetFileName(path)), 13, "TextInk");
                where.Margin = new Thickness(0, 0, 0, 12);
                where.ToolTip = path;
                AutomationProperties.SetAutomationId(where, "FillSignSignedTo");
                AutomationProperties.SetName(where, where.Text);
                stack.Children.Add(where);
                stack.Children.Add(FillSignButton("Str_Sign_OpenSigned", "Ico_Certificate", "FillSignOpenSigned", () =>
                {
                    if (File.Exists(path)) OpenInTab(path);
                }));
            }
            return stack;
        }
    }
}
