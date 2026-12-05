using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Make it smaller wizard (Task 11). Steps are in Services/Wizards/TaskCatalog.cs:
        //   level (Choose)   "Now 1.4 MB" and one card per level (Small / Balanced / Light touch),
        //                    each with its estimate: "Estimating...", then "About 0.4 MB", "About
        //                    the same size", or "May get larger" (no number that promises a saving)
        //   review (Review)  the chosen level, the size now, the estimate (or "not ready yet"), the
        //                    image note or the "may not shrink" warning, the owner-password refusal;
        //                    primary "Make it smaller" (asks for the owner password when restricted)
        //   run (Run)        CompressSessionAsync (MainWindow.Tools.cs), cancellable between pages
        //   done (Done)      "1.4 MB -> 0.4 MB" and the percent saved (or "about the same size"),
        //                    Save, Save as; or, when the result would have been larger (ruling R15),
        //                    that nothing was changed
        //
        // The estimate. Entering the level or review step makes sure one exists for the session's
        // working file (s.WorkingPath, the file PDFium shows) in its current version (path, length,
        // write time): it runs once per document version and is kept in that session's wizard
        // state. It works on a snapshot: the working file is copied into a temp file on the UI
        // thread in chunks, each read opening and closing the file within one dispatcher slice, so
        // a save (also on the UI thread) never finds the user's file held open; a file that changed
        // during the copy is copied again. The snapshot is rasterized on a worker thread through
        // DocnetPageRasterizer (every native call on the PdfiumGate thread, the reader opened
        // through PinnedDocReader), its sample pages compressed at each level and scaled up
        // (CompressionEstimate.EstimateAll). Nothing touches the live PdfDocument.
        // One estimate per wizard (state) at a time. It keeps running from level to review (the
        // result is keyed by session and version, so a late write is safe) and is cancelled once
        // the wizard is no longer on screen on one of those two steps: a tab switch, another task,
        // Home, the run starting. A result that completed is kept even if the cancel came just
        // after. A document change under the step (MarkDirty -> OnShrinkDocumentMaybeChanged)
        // restarts it when the working file's version changed.
        // ============================================================

        private const string ShrinkEstVersion = "estVersion";
        private const string ShrinkEstCurrent = "estCurrent";
        private const string ShrinkEstFailed = "estFailed";
        private const string ShrinkBefore = "before";
        private const string ShrinkAfter = "after";
        private const string ShrinkOutcome = "outcome";
        private const string ShrinkOutcomeNotSmaller = "notSmaller";
        private static string ShrinkEstKey(ShrinkLevel level) => "est" + level;

        /// <summary>The level step's content on screen: the texts the estimate fills in.</summary>
        private sealed class ShrinkLevelView(WizardState state)
        {
            public WizardState State { get; } = state;
            /// <summary>False once the content was torn down: nothing may write to it any more.</summary>
            public bool Live = true;
            public TextBlock? CurrentSize;
            public readonly Dictionary<ShrinkLevel, TextBlock> Estimates = [];
        }

        /// <summary>An estimate in flight for one wizard (one session) and one version of its working file.</summary>
        private sealed class ShrinkEstimateJob(CancellationTokenSource cts, string version)
        {
            public CancellationTokenSource Cts { get; } = cts;
            public string Version { get; } = version;
        }

        /// <summary>Estimates in flight, by the wizard they belong to (like _wizardRuns).</summary>
        private readonly Dictionary<WizardState, ShrinkEstimateJob> _shrinkJobs = [];
        /// <summary>The level step content on screen now (view state of the panel).</summary>
        private ShrinkLevelView? _shrinkView;
        private bool _shrinkRecheckQueued;

        private static WizardState ShrinkStateOf(DocumentSession s) => s.Wizards.For(TaskCatalog.Get(TaskId.Shrink));

        /// <summary>The window is closing: cancels every size estimate in flight (each stops before
        /// its next page render), so none is left rendering while PDFium shuts down.</summary>
        private void CancelShrinkEstimates()
        {
            foreach (var job in _shrinkJobs.Values.ToArray())
            {
                try { job.Cts.Cancel(); } catch { /* already finished and disposed */ }
            }
        }

        private void RegisterShrinkWizard()
        {
            const TaskId T = TaskId.Shrink;
            RegisterStepContent(T, "level", BuildShrinkLevel, (state, content) =>
            {
                if (content.Tag is ShrinkLevelView view)
                {
                    view.Live = false;
                    if (ReferenceEquals(_shrinkView, view)) _shrinkView = null;
                }
                AfterShrinkContentGone(state);
            });
            RegisterStepContent(T, "review", BuildShrinkReview, (state, _) => AfterShrinkContentGone(state));
            RegisterStepPrimary(T, "review", ShrinkAllowed);
            RegisterRunAction(T, ShrinkRunAsync);   // the cancellable overload: Cancel stops between pages
            RegisterStepContent(T, "done", BuildShrinkDone);
        }

        // ------------------------------------------------------------
        // Values
        // ------------------------------------------------------------

        /// <summary>The working file's version: its full path, length and write time ("" when there is none).</summary>
        private static string ShrinkSourceVersion(string? path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                var fi = new FileInfo(path);
                return fi.Exists ? $"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}" : "";
            }
            catch { return ""; }
        }

        private static bool ShrinkLong(WizardState state, string key, out long value)
        {
            value = 0;
            return state.Values.TryGetValue(key, out var v)
                   && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool HasShrinkEstimate(WizardState state, string version) =>
            version.Length > 0 && state.Values.TryGetValue(ShrinkEstVersion, out var v) && v == version;

        /// <summary>The estimate for <paramref name="level"/> made for this version of the working file, if there is one.</summary>
        private static bool TryShrinkEstimate(WizardState state, string version, ShrinkLevel level, out long current, out long estimate)
        {
            estimate = 0;
            current = 0;
            return HasShrinkEstimate(state, version)
                   && ShrinkLong(state, ShrinkEstCurrent, out current)
                   && ShrinkLong(state, ShrinkEstKey(level), out estimate) && estimate > 0;
        }

        private static bool ShrinkEstimateFailed(WizardState state, string version) =>
            version.Length > 0 && state.Values.TryGetValue(ShrinkEstFailed, out var f) && f == version;

        private static void ClearShrinkEstimate(WizardState state)
        {
            state.Values.Remove(ShrinkEstVersion);
            state.Values.Remove(ShrinkEstCurrent);
            state.Values.Remove(ShrinkEstFailed);
            foreach (var level in CompressionEstimate.Levels) state.Values.Remove(ShrinkEstKey(level));
        }

        private static string ShrinkLevelTitleKey(WizardState state, ShrinkLevel level) =>
            state.Task.Steps.SelectMany(s => s.Choices).FirstOrDefault(c => c.Id == level.ToString())?.TitleKey ?? level.ToString();

        /// <summary>The estimate line for a level: text key or text, and its brush.</summary>
        private (string Text, string Brush) ShrinkEstimateText(long current, long estimate) =>
            CompressionEstimate.Classify(current, estimate) switch
            {
                SizeChange.Larger => (Loc("Str_Shrink_MayGrow"), "DangerRed"),
                SizeChange.AboutSame => (Loc("Str_Shrink_AboutSame"), "TextInk2"),
                _ => (string.Format(Loc("Str_Shrink_About"), FmtSize(estimate)), "AccentText"),
            };

        // ------------------------------------------------------------
        // The estimate
        // ------------------------------------------------------------

        /// <summary>The estimate is wanted while this wizard is on screen on its level or review step.</summary>
        private bool ShrinkEstimateWanted(WizardState state) =>
            IsShownWizard(state) && ReferenceEquals(ShrinkStateOf(_s), state) && !state.IsRunning
            && state.Current?.Id is "level" or "review";

        /// <summary>Level or review content went away: once the next render has happened, stop the
        /// estimate unless the wizard is still on one of those steps (a step change between them,
        /// a language switch or a panel collapse keeps it).</summary>
        private void AfterShrinkContentGone(WizardState state) =>
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (ShrinkEstimateWanted(state) || !_shrinkJobs.TryGetValue(state, out var job)) return;
                try { job.Cts.Cancel(); } catch { }
            }));

        /// <summary>
        /// Shows the estimate for <paramref name="s"/>'s working file when there is one for its
        /// current version, else starts it (cancelling one for an older version).
        /// </summary>
        private async void EnsureShrinkEstimate(WizardState state, DocumentSession s)
        {
            try
            {
                if (!ReferenceEquals(_s, s) || s.Doc is null || !ShrinkEstimateWanted(state)) return;
                string path = s.WorkingPath ?? "";
                string version = ShrinkSourceVersion(path);
                if (version.Length == 0 || HasShrinkEstimate(state, version) || ShrinkEstimateFailed(state, version))
                {
                    RefreshShrinkEstimate(state, rerenderReview: false);
                    return;
                }
                if (_shrinkJobs.TryGetValue(state, out var running))
                {
                    if (running.Version == version) return;   // already on it
                    try { running.Cts.Cancel(); } catch { }
                }

                var cts = new CancellationTokenSource();
                var ct = cts.Token;
                var job = new ShrinkEstimateJob(cts, version);
                _shrinkJobs[state] = job;
                ClearShrinkEstimate(state);
                RefreshShrinkEstimate(state, rerenderReview: false);

                Guid owner = s.Id;
                long current = SafeLen(path);
                int pages = s.Doc.PageCount;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                Logger.Info("Wizard", "shrink.estimate.start", "Size estimate started", new { pages, current });

                IReadOnlyDictionary<ShrinkLevel, long>? estimate = null;
                Exception? error = null;
                bool changedWhileCopying = false;
                bool cancelRequested;
                string? snapshot = null;
                try
                {
                    snapshot = App.MakeTempFile("estimate-src", owner);
                    if (!await SnapshotWorkingFileAsync(path, snapshot, version, ct))
                        changedWhileCopying = true;
                    else
                    {
                        string copy = snapshot;
                        estimate = await Task.Run(() =>
                        {
                            // Native calls only on the PDFium thread (DocnetPageRasterizer marshals them);
                            // the JPEG work and the PDF writing stay on this worker.
                            using var rasterizer = new DocnetPageRasterizer(copy, 2200);
                            return CompressionEstimate.EstimateAll(rasterizer,
                                () => App.MakeTempFile("estimate", owner), p => App.ReleaseTempFile(p), ct);
                        }, ct);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex) { error = ex; }
                finally
                {
                    cancelRequested = cts.IsCancellationRequested;
                    if (_shrinkJobs.TryGetValue(state, out var cur) && ReferenceEquals(cur, job)) _shrinkJobs.Remove(state);
                    cts.Dispose();
                    // The rasterizer is disposed by now (the worker finished or never started).
                    App.ReleaseTempFile(snapshot);
                }

                // A result that completed is kept even when the cancel landed just after it.
                if (estimate is null && (cancelRequested || error is null && !changedWhileCopying))
                {
                    Logger.Info("Wizard", "shrink.estimate.cancelled", "Size estimate cancelled", new { ms = clock.ElapsedMilliseconds });
                    return;
                }
                // Only into the wizard it started for, and only while the working file is the one measured.
                if (!ReferenceEquals(ShrinkStateOf(s), state)) return;
                if (changedWhileCopying || ShrinkSourceVersion(s.WorkingPath) != version)
                {
                    if (ReferenceEquals(_s, s)) EnsureShrinkEstimate(state, s);
                    return;
                }

                if (error is not null || estimate is null || estimate.Count == 0)
                {
                    state.Values[ShrinkEstFailed] = version;
                    if (error is not null)
                        Logger.Error("Wizard", "shrink.estimate.fail", "Size estimate failed", error, new { pages });
                }
                else
                {
                    state.Values[ShrinkEstVersion] = version;
                    state.Values[ShrinkEstCurrent] = current.ToString(CultureInfo.InvariantCulture);
                    foreach (var kv in estimate)
                        state.Values[ShrinkEstKey(kv.Key)] = kv.Value.ToString(CultureInfo.InvariantCulture);
                    Logger.Info("Wizard", "shrink.estimate.done", "Size estimate ready", new
                    {
                        pages, current, ms = clock.ElapsedMilliseconds,
                        small = estimate[ShrinkLevel.Small], balanced = estimate[ShrinkLevel.Balanced],
                        light = estimate[ShrinkLevel.LightTouch],
                    });
                }
                RefreshShrinkEstimate(state, rerenderReview: true);
            }
            catch (Exception ex)
            {
                Logger.Error("Wizard", "shrink.estimate.bookkeeping", "Size estimate bookkeeping failed", ex);
            }
        }

        /// <summary>
        /// Copies the working file into <paramref name="snapshot"/> on the UI thread, a chunk per
        /// dispatcher slice. Each chunk opens the file (sharing read, write and delete), reads and
        /// closes it before yielding, so a save (on the UI thread too) never meets an open handle.
        /// False when the file changed during the copy (its version is not <paramref name="version"/>).
        /// </summary>
        private static async Task<bool> SnapshotWorkingFileAsync(string path, string snapshot, string version, CancellationToken ct)
        {
            const int Chunk = 4 << 20;
            var buffer = new byte[Chunk];
            using (var output = new FileStream(snapshot, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                long offset = 0;
                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    int read = 0;
                    using (var input = new FileStream(path, FileMode.Open, FileAccess.Read,
                               FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan))
                    {
                        if (offset < input.Length)
                        {
                            input.Position = offset;
                            int n;
                            while (read < Chunk && (n = input.Read(buffer, read, Chunk - read)) > 0) read += n;
                        }
                    }
                    if (read == 0) break;
                    output.Write(buffer, 0, read);
                    offset += read;
                    await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                }
            }
            return ShrinkSourceVersion(path) == version;
        }

        /// <summary>The estimate (or its absence) changed: update what is on screen for <paramref name="state"/>.</summary>
        private void RefreshShrinkEstimate(WizardState state, bool rerenderReview)
        {
            if (IsShownWizard(state) && ReferenceEquals(ShrinkStateOf(_s), state))
            {
                if (_shrinkView is { Live: true } view && ReferenceEquals(view.State, state)) ShowShrinkEstimate(view);
                else if (rerenderReview && state.Current?.Id == "review") RenderWizard(state);
            }
            OnWizardValuesChanged(state);
        }

        /// <summary>
        /// Called on every document change (MarkDirty). With the Shrink wizard on screen for the
        /// active document, re-checks once things settle: a new working file restarts the
        /// estimate; anything else (a mark, a field value) keeps it, since it measures the file.
        /// </summary>
        private void OnShrinkDocumentMaybeChanged()
        {
            if (_shrinkRecheckQueued || _shownWizard is not { } state || state.Task.Id != TaskId.Shrink) return;
            _shrinkRecheckQueued = true;
            var s = _s;
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                _shrinkRecheckQueued = false;
                if (ReferenceEquals(_s, s) && ShrinkEstimateWanted(state)) EnsureShrinkEstimate(state, s);
            }));
        }

        // ------------------------------------------------------------
        // level
        // ------------------------------------------------------------

        private FrameworkElement BuildShrinkLevel(WizardState state)
        {
            var step = state.Task.Steps.First(s => s.Id == "level");
            var view = new ShrinkLevelView(state);
            var stack = new StackPanel { Tag = view };

            view.CurrentSize = PanelText("", 13, "TextInk2");
            view.CurrentSize.Margin = new Thickness(0, 0, 0, 12);
            AutomationProperties.SetAutomationId(view.CurrentSize, "ShrinkCurrentSize");
            stack.Children.Add(view.CurrentSize);

            foreach (var choice in step.Choices)
            {
                if (!Enum.TryParse<ShrinkLevel>(choice.Id, out var level)) continue;
                var estimate = PanelText("", 12.5, "TextInk2", FontWeights.SemiBold);
                estimate.Margin = new Thickness(0, 4, 0, 0);
                AutomationProperties.SetAutomationId(estimate, "ShrinkEstimate_" + choice.Id);
                view.Estimates[level] = estimate;
                stack.Children.Add(BuildChoiceCard(state, step, choice, estimate));
            }

            _shrinkView = view;
            ShowShrinkEstimate(view);
            QueueShrinkEstimate(state);
            return stack;
        }

        /// <summary>After this render: a cached estimate for this version just shows; else it starts.</summary>
        private void QueueShrinkEstimate(WizardState state)
        {
            var s = _s;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => EnsureShrinkEstimate(state, s)));
        }

        /// <summary>Writes the size now and each card's estimate line from the wizard state.</summary>
        private void ShowShrinkEstimate(ShrinkLevelView view)
        {
            if (!view.Live) return;
            var state = view.State;
            string? path = _s.WorkingPath;
            string version = ShrinkSourceVersion(path);
            long now = version.Length > 0 ? SafeLen(path!) : 0;

            if (view.CurrentSize is { } size)
            {
                size.Text = now > 0 ? string.Format(Loc("Str_Shrink_CurrentSize"), FmtSize(now)) : "";
                size.Visibility = now > 0 ? Visibility.Visible : Visibility.Collapsed;
                AutomationProperties.SetName(size, size.Text);
            }

            bool failed = version.Length == 0 || ShrinkEstimateFailed(state, version);
            foreach (var kv in view.Estimates)
            {
                var tb = kv.Value;
                if (TryShrinkEstimate(state, version, kv.Key, out long current, out long estimate))
                {
                    var (text, brush) = ShrinkEstimateText(current, estimate);
                    tb.Text = text;
                    tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
                    tb.Visibility = Visibility.Visible;
                }
                else if (failed)
                {
                    tb.Text = "";
                    tb.Visibility = Visibility.Collapsed;
                }
                else
                {
                    tb.Text = Loc("Str_Shrink_Estimating");
                    tb.SetResourceReference(TextBlock.ForegroundProperty, "TextInk3");
                    tb.Visibility = Visibility.Visible;
                }
                AutomationProperties.SetName(tb, tb.Text);
            }
        }

        // ------------------------------------------------------------
        // review
        // ------------------------------------------------------------

        private FrameworkElement BuildShrinkReview(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            AutomationProperties.SetAutomationId(stack, "ShrinkSummary");
            var level = TaskCatalog.ChosenShrinkLevel(state);
            if (level is { } chosen)
                stack.Children.Add(FillSignLine(Loc(ShrinkLevelTitleKey(state, chosen)), "Ico_Compress", "TextInk2", "ShrinkSummaryLevel"));

            string? path = _s.WorkingPath;
            string version = ShrinkSourceVersion(path);
            long now = version.Length > 0 ? SafeLen(path!) : 0;
            if (now > 0)
                stack.Children.Add(FillSignLine(string.Format(Loc("Str_Shrink_CurrentSize"), FmtSize(now)), "Ico_Info", "TextInk2", "ShrinkSummaryNow"));

            // The warning only when the estimate says so (or could not be made); a pending estimate
            // shows a neutral line and fills in when it lands (RefreshShrinkEstimate re-renders).
            bool warn;
            if (level is { } l && TryShrinkEstimate(state, version, l, out long current, out long estimate))
            {
                // "About the same size" warns too: the image conversion would buy nothing.
                warn = CompressionEstimate.Classify(current, estimate) != SizeChange.Smaller;
                var (text, brush) = ShrinkEstimateText(current, estimate);
                stack.Children.Add(FillSignLine(text, warn ? "Ico_Info" : "Ico_Check", brush, "ShrinkSummaryEstimate"));
            }
            else if (version.Length == 0 || ShrinkEstimateFailed(state, version))
            {
                warn = true;
            }
            else
            {
                warn = false;
                stack.Children.Add(FillSignLine(Loc("Str_Shrink_EstimatePending"), "Ico_Info", "TextInk3", "ShrinkSummaryEstimate"));
                QueueShrinkEstimate(state);   // carried on from the level step, or started here
            }

            var note = PanelKeyText(warn ? "Str_Shrink_GrowWarning" : "Str_Shrink_ImageNote", 12.5, "TextInk2");
            note.Margin = new Thickness(0, 6, 0, 2);
            AutomationProperties.SetAutomationId(note, warn ? "ShrinkGrowWarning" : "ShrinkImageNote");
            stack.Children.Add(note);

            AddFillSignPanelError(stack, state, "review");
            return stack;
        }

        /// <summary>
        /// The review step's primary: compression needs the document's Modify permission (the owner
        /// password is asked, like the Tools menu path). A refusal stays on review with the reason in
        /// the panel; the chosen level is kept.
        /// </summary>
        private bool ShrinkAllowed(WizardState state, DocumentSession s)
        {
            ClearFillSignPanelError(state);
            if (TaskCatalog.ChosenShrinkLevel(state) is null || s.Doc is null) return false;
            if (RequirePermission(PdfPermissionSet.Modify)) return true;
            state.Values[FillSignPanelError] = Loc("Str_Perm_Restricted");
            state.Values[FillSignPanelErrorStep] = "review";
            Logger.Info("Wizard", "shrink.refused", "Compression refused by owner permissions");
            return false;
        }

        // ------------------------------------------------------------
        // run
        // ------------------------------------------------------------

        /// <summary>The run step: compresses the session's document at the chosen level (under _longOps, held by the renderer).</summary>
        private async Task<string?> ShrinkRunAsync(WizardState state, DocumentSession s, CancellationToken ct)
        {
            if (TaskCatalog.ChosenShrinkLevel(state) is not { } level) return Loc("Str_Shrink_NoLevel");
            Logger.Info("Wizard", "shrink.run.start", "Make it smaller started", new { level = level.ToString() });

            var result = await CompressSessionAsync(s, ShrinkLevels.ToOptions(level), ct);
            if (result.Outcome == CompressOutcome.Failed) return result.Error ?? Loc("Str_Shrink_Status_Failed");

            state.Values[ShrinkBefore] = result.Before.ToString(CultureInfo.InvariantCulture);
            state.Values[ShrinkAfter] = result.After.ToString(CultureInfo.InvariantCulture);
            if (result.Outcome == CompressOutcome.NotSmaller)
                state.Values[ShrinkOutcome] = ShrinkOutcomeNotSmaller;   // nothing changed: the estimate still holds
            else
            {
                state.Values.Remove(ShrinkOutcome);
                ClearShrinkEstimate(state);   // a new document: the next round estimates afresh
            }
            Logger.Info("Wizard", "shrink.run.done", "Make it smaller finished", new
            {
                level = level.ToString(), outcome = result.Outcome.ToString(), before = result.Before, after = result.After,
                saved = CompressionEstimate.PercentSaved(result.Before, result.After),
            });
            return null;
        }

        // ------------------------------------------------------------
        // done
        // ------------------------------------------------------------

        private FrameworkElement BuildShrinkDone(WizardState state)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            bool sizes = ShrinkLong(state, ShrinkBefore, out long before) & ShrinkLong(state, ShrinkAfter, out long after);

            if (state.Values.TryGetValue(ShrinkOutcome, out var outcome) && outcome == ShrinkOutcomeNotSmaller)
            {
                // Ruling R15: the larger result was thrown away; the document is as it was (not dirty).
                stack.Children.Add(FillSignLine(string.Format(Loc("Str_Shrink_Grew"), FmtSize(before), FmtSize(after)),
                    "Ico_Info", "AccentText", "ShrinkNotSmaller"));
                return stack;
            }

            if (sizes)
            {
                var result = PanelText(string.Format(Loc("Str_Shrink_Result"), FmtSize(before), FmtSize(after)), 20, "TextInk", FontWeights.SemiBold);
                result.Margin = new Thickness(0, 0, 0, 4);
                AutomationProperties.SetAutomationId(result, "ShrinkResult");
                AutomationProperties.SetName(result, result.Text);
                stack.Children.Add(result);

                // Applied results are never larger (R15); under 1% saved reads "about the same size".
                var change = CompressionEstimate.Classify(before, after) == SizeChange.Smaller
                    ? PanelText(string.Format(Loc("Str_Shrink_SavedPct"), CompressionEstimate.PercentSaved(before, after)), 13, "AccentText", FontWeights.SemiBold)
                    : PanelText(Loc("Str_Shrink_AboutSame"), 13, "TextInk2", FontWeights.SemiBold);
                change.Margin = new Thickness(0, 0, 0, 14);
                AutomationProperties.SetAutomationId(change, "ShrinkSaved");
                AutomationProperties.SetName(change, change.Text);
                stack.Children.Add(change);
            }
            stack.Children.Add(FillSignButton("Str_Wiz_Save", "Ico_Save", "ShrinkSave", () => RunCommand("Save_Click")));
            stack.Children.Add(FillSignButton("Str_Wiz_SaveAs", "Ico_Save", "ShrinkSaveAs", () => RunCommand("SaveAs_Click")));
            return stack;
        }
    }
}
