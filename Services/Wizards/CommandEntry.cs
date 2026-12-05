namespace Scalpel.Services.Wizards
{
    /// <summary>
    /// One legacy command listed under a task. <see cref="Id"/> is the existing click-handler name
    /// (for example "ToolsCompress_Click"); keys are localization resource keys.
    /// </summary>
    public sealed record CommandEntry(string Id, string TitleKey, string HintKey, string Icon, bool Danger = false);
}
