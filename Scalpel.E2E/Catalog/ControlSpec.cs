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

public sealed record ControlSpec(
    string AutomationId,
    Surface Surface,
    string? AssertionKey);
