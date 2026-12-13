namespace Scalpel.Services.Wizards
{
    /// <summary>What clicking (or pressing Enter / Space on) a toolbox tool does.</summary>
    public enum ToolActivation
    {
        /// <summary>Put the tool's canvas tool in hand (SetTool), which selects it.</summary>
        Arm,
        /// <summary>The armed tool was clicked again: back to Select, and the tool is deselected.</summary>
        PutDown,
        /// <summary>Select a panel tool (no canvas tool).</summary>
        Select,
        /// <summary>Fold the selected row of an action list.</summary>
        Deselect,
        /// <summary>Nothing changes (the selected tool of an icon strip clicked again).</summary>
        Keep,
    }

    /// <summary>
    /// The toolbox renderer's decisions that do not need WPF (MainWindow.Toolbox.cs draws them):
    /// how many strip columns, arrow-key movement, which toolbox tool a canvas tool is, what a
    /// click on a tool does, and the panel's string keys.
    /// </summary>
    public static class ToolboxView
    {
        /// <summary>Content of a tool whose panel part is not built yet.</summary>
        public const string PlaceholderKey = "Str_Toolbox_ComingSoon";

        private const int MaxStripColumns = 4;

        /// <summary>
        /// The canvas tools (EditTool names) the toolbox tools put in hand. Kept as names so this
        /// stays WPF- and model-free; MainWindow parses them into EditTool.
        /// </summary>
        private static readonly (TaskId Task, string ToolId, string EditTool)[] CanvasTools =
        [
            (TaskId.MarkUp, "highlight", "Highlight"),
            (TaskId.MarkUp, "text", "Text"),
            (TaskId.MarkUp, "draw", "Draw"),
            (TaskId.MarkUp, "line", "Line"),
            (TaskId.MarkUp, "image", "Image"),
            (TaskId.MarkUp, "measure", "Measure"),
            (TaskId.Organize, "crop", "Crop"),
        ];

        /// <summary>Columns of an icon strip: 4 for 4 to 8 tools (two rows at most), one per tool below that.</summary>
        public static int StripColumns(int toolCount) => toolCount <= 3 ? Math.Max(1, toolCount) : MaxStripColumns;

        /// <summary>
        /// The index an arrow key moves to: <paramref name="delta"/> is +1 / -1 for Right / Left
        /// (mirrored when <paramref name="rtl"/>, where the strip runs right to left) or plus or
        /// minus the column count for Down / Up (pass rtl false). Wraps at both ends. -1 for an
        /// empty strip; an index outside the strip starts at the first tool.
        /// </summary>
        public static int NextIndex(int current, int count, int delta, bool rtl)
        {
            if (count <= 0) return -1;
            if (current < 0 || current >= count) return 0;
            int step = rtl ? -delta : delta;
            return ((current + step) % count + count) % count;
        }

        /// <summary>The tool of <paramref name="task"/> that puts canvas tool <paramref name="editToolName"/> in hand, or null (Select, or another task's tool).</summary>
        public static string? ToolForCanvasTool(TaskId task, string editToolName)
        {
            foreach (var (t, toolId, edit) in CanvasTools)
                if (t == task && edit == editToolName) return toolId;
            return null;
        }

        /// <summary>The canvas tool (EditTool name) that tool <paramref name="toolId"/> of <paramref name="task"/> puts in hand, or null.</summary>
        public static string? CanvasToolName(TaskId task, string toolId)
        {
            foreach (var (t, id, edit) in CanvasTools)
                if (t == task && id == toolId) return edit;
            return null;
        }

        /// <summary>
        /// What a click on <paramref name="tool"/> does. <paramref name="isSelected"/> means the
        /// tool is the selected one (and, for a tool that arms the canvas, its canvas tool is the
        /// one in hand). An arming tool toggles between armed and put down; a panel tool is
        /// selected, and clicking it again keeps it in a strip and folds it in an action list.
        /// </summary>
        public static ToolActivation Activate(ToolboxTool tool, bool isSelected, PanelLayout layout)
        {
            if (tool.ArmsCanvasTool) return isSelected ? ToolActivation.PutDown : ToolActivation.Arm;
            if (!isSelected) return ToolActivation.Select;
            return layout == PanelLayout.ActionList ? ToolActivation.Deselect : ToolActivation.Keep;
        }

        /// <summary>
        /// True when picking a panel tool of <paramref name="task"/> first puts the canvas tool
        /// down (Mark up's Comments and Clear, Organize's actions). Read's tools only look at the
        /// document, so a pen in hand stays armed.
        /// </summary>
        public static bool PutsDownCanvasToolFirst(TaskId task) => task is TaskId.MarkUp or TaskId.Organize;

        /// <summary>
        /// Brings every toolbox of one document in step with the canvas tool in hand
        /// (<paramref name="editToolName"/>, an EditTool name): the tool that arms it is selected,
        /// and any other armed tool is deselected; panel tools (Comments, Search...) are left alone.
        /// Returns true when a selection changed.
        /// </summary>
        public static bool SyncToCanvasTool(WizardSessionState session, string editToolName)
        {
            bool changed = false;
            foreach (var task in TaskCatalog.All)
            {
                if (!task.IsToolbox) continue;
                var state = session.For(task);
                string? before = state.SelectedToolId;
                if (ToolForCanvasTool(task.Id, editToolName) is string id) state.SelectTool(id);
                else state.ClearArmedTool();
                if (before != state.SelectedToolId) changed = true;
            }
            return changed;
        }

        /// <summary>
        /// A tab switch with canvas tool <paramref name="editToolName"/> in hand (the armed tool is
        /// window-wide and survives the switch). The incoming document keeps its own selected tool:
        /// when, in the task that owns the armed tool (Mark up for Draw, Organize for Crop), it shows
        /// a panel tool (Comments, Clear, an Organize action), nothing is changed and the method
        /// returns true, meaning the caller puts the canvas tool down (Select). Otherwise the
        /// incoming toolboxes follow the armed tool (<see cref="SyncToCanvasTool"/>) and it returns false.
        /// </summary>
        public static bool PutsDownCanvasToolOnSwitch(WizardSessionState incoming, string editToolName)
        {
            foreach (var task in TaskCatalog.All)
            {
                if (!task.IsToolbox || ToolForCanvasTool(task.Id, editToolName) is null) continue;
                if (incoming.For(task).SelectedTool is { ArmsCanvasTool: false }) return true;
            }
            SyncToCanvasTool(incoming, editToolName);
            return false;
        }

        /// <summary>The footer tip line of a toolbox task.</summary>
        public static string TipKey(TaskId task) => $"Str_Toolbox_{task}_Tip";
    }
}
