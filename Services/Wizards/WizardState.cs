namespace Scalpel.Services.Wizards
{
    /// <summary>
    /// The position and collected answers of one task wizard. WPF-free: a renderer reads it and calls
    /// <see cref="Next"/> / <see cref="Back"/> / the run methods; nothing here touches a document.
    /// </summary>
    public sealed class WizardState
    {
        public WizardState(TaskDefinition task)
        {
            Task = task;
            SelectedToolId = task.Tools.Any(t => t.Id == task.DefaultToolId) ? task.DefaultToolId : null;
        }

        public TaskDefinition Task { get; }
        public int StepIndex { get; private set; }

        /// <summary>The tool in hand on a toolbox task, or null. Per session, like the step position; not cleared by <see cref="Reset"/>.</summary>
        public string? SelectedToolId { get; private set; }

        /// <summary>The selected tool's definition, or null when nothing (or an unknown id) is selected.</summary>
        public ToolboxTool? SelectedTool => SelectedToolId is null ? null : Task.Tools.FirstOrDefault(t => t.Id == SelectedToolId);

        /// <summary>
        /// Selects a tool of this task; null deselects. Returns false, and changes nothing, for an id that is
        /// not one of <see cref="TaskDefinition.Tools"/>.
        /// </summary>
        public bool SelectTool(string? id)
        {
            if (id is null)
            {
                SelectedToolId = null;
                return true;
            }
            if (!Task.Tools.Any(t => t.Id == id)) return false;
            SelectedToolId = id;
            return true;
        }

        /// <summary>
        /// Puts down a canvas tool (Esc, or the canvas finishing a stroke): deselects the selected tool only when
        /// it arms the canvas. A panel tool such as Comments stays selected.
        /// </summary>
        public void ClearArmedTool()
        {
            if (SelectedTool?.ArmsCanvasTool == true) SelectedToolId = null;
        }

        /// <summary>False for a task with no wizard yet (empty Steps); every navigation call is then a no-op.</summary>
        public bool HasSteps => Task.Steps.Count > 0;

        /// <summary>The step on screen, or null when the task has no steps.</summary>
        public WizardStep? Current => HasSteps ? Task.Steps[StepIndex] : null;
        public IDictionary<string, string> Values { get; } = new Dictionary<string, string>();
        public bool IsRunning { get; private set; }
        public string? Error { get; private set; }

        public bool CanContinue => HasSteps && !IsRunning && (Current!.CanContinue?.Invoke(this) ?? true);

        public bool CanGoBack => HasSteps && !IsRunning && Current!.Kind != StepKind.Done && PreviousVisibleIndex() >= 0;

        private bool IsSkipped(WizardStep step) => step.Skip?.Invoke(this) ?? false;

        private bool IsCounted(WizardStep step) =>
            step.Kind != StepKind.Run && step.Kind != StepKind.Done && !IsSkipped(step);

        private int NextVisibleIndex()
        {
            for (int i = StepIndex + 1; i < Task.Steps.Count; i++)
                if (!IsSkipped(Task.Steps[i])) return i;
            return -1;
        }

        private int PreviousVisibleIndex()
        {
            for (int i = StepIndex - 1; i >= 0; i--)
                if (!IsSkipped(Task.Steps[i])) return i;
            return -1;
        }

        public bool Next()
        {
            Error = null;
            // A Run step is left through RunSucceeded/RunFailed, never by Next.
            if (!HasSteps || Current!.Kind == StepKind.Run || !CanContinue) return false;
            int i = NextVisibleIndex();
            if (i < 0) return false;
            StepIndex = i;
            return true;
        }

        /// <summary>
        /// If the current step is skipped (its Skip turned true after the state was made, e.g. a
        /// value written on entering the task), moves forward to the next step that is shown.
        /// Returns true when it moved. A running step is never left this way.
        /// </summary>
        public bool SkipHiddenSteps()
        {
            if (!HasSteps || IsRunning || !IsSkipped(Current!)) return false;
            int i = NextVisibleIndex();
            if (i < 0) return false;
            StepIndex = i;
            Error = null;
            return true;
        }

        public bool Back()
        {
            Error = null;
            if (!CanGoBack) return false;
            StepIndex = PreviousVisibleIndex();
            return true;
        }

        public void BeginRun()
        {
            if (!HasSteps) return;
            if (Current!.Kind != StepKind.Run)
                throw new InvalidOperationException("BeginRun needs the current step to be a Run step.");
            Error = null;
            IsRunning = true;
        }

        public void RunSucceeded()
        {
            IsRunning = false;
            Error = null;
            if (!HasSteps) return;
            for (int i = StepIndex + 1; i < Task.Steps.Count; i++)
            {
                if (Task.Steps[i].Kind != StepKind.Done) continue;
                StepIndex = i;
                return;
            }
            // No Done step: stay on the Run step, no longer running; the renderer treats that as finished.
        }

        /// <summary>
        /// Ruling R17: a failed run goes back to the nearest preceding step that is shown (not
        /// skipped) and is not a Run or Done step, so the user lands where the answer that failed
        /// was given (e.g. the certificate identity after a wrong password), with every value kept.
        /// </summary>
        public void RunFailed(string error)
        {
            IsRunning = false;
            Error = error;
            if (!HasSteps) return;
            for (int i = StepIndex - 1; i >= 0; i--)
            {
                var step = Task.Steps[i];
                if (step.Kind is StepKind.Run or StepKind.Done || IsSkipped(step)) continue;
                StepIndex = i;
                return;
            }
            // Every earlier step is hidden: fall back to the nearest one that is not a Run step.
            for (int i = StepIndex - 1; i >= 0; i--)
            {
                if (Task.Steps[i].Kind == StepKind.Run) continue;
                StepIndex = i;
                return;
            }
        }

        public void Reset()
        {
            StepIndex = 0;
            Values.Clear();
            IsRunning = false;
            Error = null;
        }

        /// <summary>Visible steps (not skipped, not Run/Done) up to and including the current one.</summary>
        public int VisibleStepNumber
        {
            get
            {
                int n = 0;
                if (!HasSteps) return 0;
                for (int i = 0; i <= StepIndex; i++)
                    if (IsCounted(Task.Steps[i])) n++;
                return n;
            }
        }

        public int VisibleStepCount => Task.Steps.Count(IsCounted);
    }

    /// <summary>Wizard states for one window session, one per task, so leaving a task and coming back keeps its answers.</summary>
    public sealed class WizardSessionState
    {
        private readonly Dictionary<TaskId, WizardState> _states = [];

        public TaskId? ActiveTask { get; set; }

        public WizardState For(TaskDefinition task)
        {
            if (!_states.TryGetValue(task.Id, out var state))
                _states[task.Id] = state = new WizardState(task);
            return state;
        }

        public void Clear()
        {
            _states.Clear();
            ActiveTask = null;
        }
    }
}
