namespace Scalpel.Services.Wizards
{
    public enum TaskId { Home, Read, MarkUp, FillSign, Organize, Protect, Shrink, Ocr, Stamp, CheckExport }

    public enum RailGroup { None, WorkOnDocument, BeforeSend }

    public enum StepKind { Choose, Form, Tool, Pages, Review, Run, Done, Custom }

    /// <summary>One option on a Choose step. Keys are localization resource keys.</summary>
    public sealed record WizardChoice(string Id, string TitleKey, string HintKey, string Icon);

    /// <summary>One screen of a task wizard. Pure data: the renderer decides how each <see cref="Kind"/> looks.</summary>
    public sealed class WizardStep
    {
        public string Id { get; init; } = "";
        public StepKind Kind { get; init; }
        public string TitleKey { get; init; } = "";
        public string HintKey { get; init; } = "";
        public IReadOnlyList<WizardChoice> Choices { get; init; } = [];
        public IReadOnlyList<ToolField> Fields { get; init; } = [];

        /// <summary>Null means "always allowed to continue".</summary>
        public Func<WizardState, bool>? CanContinue { get; init; }

        /// <summary>Null or false means the step is shown; true means it is stepped over.</summary>
        public Func<WizardState, bool>? Skip { get; init; }

        /// <summary>Localization key for the primary button, when it is not the default "Continue".</summary>
        public string? PrimaryKey { get; init; }

        /// <summary>
        /// Optional label that depends on the answers so far (e.g. "Skip" while an optional step has
        /// nothing in it). Null or empty from it means <see cref="PrimaryKey"/> (or the default) applies.
        /// </summary>
        public Func<WizardState, string?>? PrimaryKeyFor { get; init; }
    }

    /// <summary>A task on the Home screen. Empty <see cref="Steps"/> means no wizard yet (the fallback command list is shown).</summary>
    public sealed class TaskDefinition
    {
        public TaskId Id { get; init; }
        public RailGroup Group { get; init; }
        public string TitleKey { get; init; } = "";
        public string ExplainerKey { get; init; } = "";
        public string Icon { get; init; } = "";
        public bool NeedsDocument { get; init; }
        public IReadOnlyList<WizardStep> Steps { get; init; } = [];
    }
}
