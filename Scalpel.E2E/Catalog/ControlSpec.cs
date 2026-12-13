namespace Scalpel.E2E;

/// <summary>
/// Where a catalogued control lives, i.e. what <see cref="AppDriver.EnsureSurface"/> must show
/// before the control is in the automation tree. One value per rail task (Task Home: the task
/// panel shows only the chosen task's commands), plus the always-visible frame (rail, top strip,
/// document bar, sidebar) and the Settings overlay.
/// </summary>
public enum Surface
{
    AlwaysVisible,
    Home, Read, MarkUp, FillSign, Organize, Protect, Shrink, Ocr, Stamp, CheckExport,
    SettingsOverlay,
    // The page sidebar's Pages/Outlines tabs: only in the UIA tree while the sidebar is expanded.
    PageSidebar,
}

/// <param name="AutomationId">The control's UIA AutomationId.</param>
/// <param name="Surface">What must be on screen first (see <see cref="Surface"/>).</param>
/// <param name="AssertionKey">The UI-state check after the click (see <see cref="Assertions"/>), or null.</param>
/// <param name="Tool">
/// For a control inside a toolbox tool's panel content (Stage 2: Read's search buttons, its layout
/// cards): the AutomationId of the strip button that shows that content. The runner selects it
/// first when it is not selected already. Null for everything else.
/// </param>
public sealed record ControlSpec(
    string AutomationId,
    Surface Surface,
    string? AssertionKey,
    string? Tool = null);
