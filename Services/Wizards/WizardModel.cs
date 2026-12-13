namespace Scalpel.Services.Wizards
{
    public enum TaskId { Home, Read, MarkUp, FillSign, Organize, Protect, Shrink, Ocr, Stamp, CheckExport }

    public enum RailGroup { None, WorkOnDocument, BeforeSend }

    public enum StepKind { Choose, Form, Tool, Pages, Review, Run, Done, Custom }

    /// <summary>One option on a Choose step. Keys are localization resource keys.</summary>
    public sealed record WizardChoice(string Id, string TitleKey, string HintKey, string Icon);

    /// <summary>How a task panel without steps is drawn: an icon strip of tools, or a grouped action list.</summary>
    public enum PanelLayout { Steps, IconStrip, ActionList }

    /// <summary>
    /// One tool in a toolbox task (Read, Mark up, Organize). Keys are localization resource keys; <see cref="Icon"/>
    /// is an existing <c>Ico_*</c> key. <see cref="ArmsCanvasTool"/> means choosing it puts a canvas tool in hand
    /// (so Esc has to put it down again); <see cref="GroupKey"/> groups rows in an action list.
    /// </summary>
    public sealed record ToolboxTool(
        string Id,
        string TitleKey,
        string HintKey,
        string Icon,
        string? ShortcutText = null,
        bool Danger = false,
        string? GroupKey = null,
        bool ArmsCanvasTool = false);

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

        /// <summary>Tools of a toolbox task. Empty for a wizard or a task with no panel yet.</summary>
        public IReadOnlyList<ToolboxTool> Tools { get; init; } = [];

        /// <summary>How the panel is drawn when <see cref="Tools"/> is used.</summary>
        public PanelLayout Layout { get; init; } = PanelLayout.Steps;

        /// <summary>Tool selected when a session first opens this task (null: nothing selected).</summary>
        public string? DefaultToolId { get; init; }

        public bool IsToolbox => Tools.Count > 0;
    }
}
