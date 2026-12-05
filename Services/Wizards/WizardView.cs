namespace Scalpel.Services.Wizards
{
    /// <summary>How a step row in the wizard's step list is marked.</summary>
    public enum StepRowMark { Done, Current, Upcoming }

    /// <summary>What the wizard's primary button did.</summary>
    public enum PrimaryOutcome { None, Moved, StartRun, Restart }

    /// <summary>
    /// The renderer's decisions that do not need WPF (MainWindow.Wizard.cs draws them): which steps
    /// are listed, the footer buttons and their labels, what the primary button does, how a run's
    /// result lands, and where a Form field keeps its value.
    /// </summary>
    public static class WizardView
    {
        /// <summary>Steps listed as rows: not skipped and not Run/Done (the same steps "Step N of M" counts).</summary>
        public static IReadOnlyList<int> ListedSteps(WizardState state)
        {
            var list = new List<int>();
            var steps = state.Task.Steps;
            for (int i = 0; i < steps.Count; i++)
            {
                var step = steps[i];
                if (step.Kind is StepKind.Run or StepKind.Done) continue;
                if (step.Skip?.Invoke(state) ?? false) continue;
                list.Add(i);
            }
            return list;
        }

        public static StepRowMark RowMark(WizardState state, int index) =>
            index < state.StepIndex ? StepRowMark.Done
            : index == state.StepIndex ? StepRowMark.Current
            : StepRowMark.Upcoming;

        /// <summary>"Step N of M" is shown only on a listed step (not on Run or Done).</summary>
        public static bool ShowsCounter(WizardState state) =>
            state.Current is { } step && step.Kind is not (StepKind.Run or StepKind.Done);

        /// <summary>A Run step that has finished but has no Done step after it.</summary>
        public static bool IsFinishedRun(WizardState state) =>
            state.Current is { Kind: StepKind.Run } && !state.IsRunning;

        public static bool ShowsBack(WizardState state) => state.CanGoBack;

        /// <summary>Cancel replaces Back while a Run step is running.</summary>
        public static bool ShowsCancel(WizardState state) =>
            state.Current is { Kind: StepKind.Run } && state.IsRunning;

        /// <summary>The primary button's label key: the step's answer-dependent one, its own, else Next / Done / Working.</summary>
        public static string PrimaryKey(WizardState state)
        {
            var step = state.Current;
            if (step is null) return "Str_Wiz_Next";
            if (step.Kind == StepKind.Run && state.IsRunning) return "Str_Wiz_Working";
            if (step.PrimaryKeyFor?.Invoke(state) is { Length: > 0 } dynamicKey) return dynamicKey;
            if (!string.IsNullOrEmpty(step.PrimaryKey)) return step.PrimaryKey!;
            return step.Kind is StepKind.Done or StepKind.Run ? "Str_Wiz_Done" : "Str_Wiz_Next";
        }

        /// <summary>Done (and a finished Run) always lets the user finish; other steps follow CanContinue.</summary>
        public static bool PrimaryEnabled(WizardState state)
        {
            var step = state.Current;
            if (step is null || state.IsRunning) return false;
            if (step.Kind == StepKind.Done || IsFinishedRun(state)) return true;
            return state.CanContinue;
        }

        /// <summary>
        /// Applies the primary button to the model: Done (or a finished Run) starts the task over;
        /// any other step moves on, and landing on a Run step means the renderer starts the run.
        /// </summary>
        public static PrimaryOutcome Primary(WizardState state)
        {
            var step = state.Current;
            if (step is null || state.IsRunning) return PrimaryOutcome.None;
            if (step.Kind == StepKind.Done || IsFinishedRun(state))
            {
                state.Reset();
                return PrimaryOutcome.Restart;
            }
            if (!state.Next()) return PrimaryOutcome.None;
            return state.Current!.Kind == StepKind.Run ? PrimaryOutcome.StartRun : PrimaryOutcome.Moved;
        }

        /// <summary>
        /// Lands a run's result: null is success; a cancelled run goes back with no error text
        /// (an empty <see cref="WizardState.Error"/>, which the renderer does not show); anything
        /// else is the error to show.
        /// </summary>
        public static void CompleteRun(WizardState state, string? error, bool cancelled)
        {
            if (!state.IsRunning) return;
            if (error is null && !cancelled) state.RunSucceeded();
            else state.RunFailed(cancelled ? "" : error ?? "");
        }

        /// <summary>The <see cref="WizardState.Values"/> key of a Form field: its label, which is a localization key.</summary>
        public static string FieldKey(ToolField field) => field.Label;

        public static string ReadText(WizardState state, ToolField field) =>
            state.Values.TryGetValue(FieldKey(field), out var v) ? v : field.Value;

        public static bool ReadChecked(WizardState state, ToolField field) =>
            state.Values.TryGetValue(FieldKey(field), out var v) ? v == "1" : field.Checked;

        public static void WriteText(WizardState state, ToolField field, string value) =>
            state.Values[FieldKey(field)] = value ?? "";

        public static void WriteChecked(WizardState state, ToolField field, bool value) =>
            state.Values[FieldKey(field)] = value ? "1" : "0";

        /// <summary>The choice picked on a Choose step (stored under the step's id), or null.</summary>
        public static string? ChosenId(WizardState state, WizardStep step) =>
            state.Values.TryGetValue(step.Id, out var v) ? v : null;
    }
}
