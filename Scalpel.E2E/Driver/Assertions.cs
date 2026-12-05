using FlaUI.Core.AutomationElements;

namespace Scalpel.E2E;

public static class Assertions
{
    public static (bool ok, string? reason) Check(
        string? assertionKey, AppDriver driver, IReadOnlyList<LogEntry> newLogs)
    {
        if (string.IsNullOrEmpty(assertionKey)) return (true, null);

        // Task Home: a rail task is verified by its rail RadioButton's selected state (the panel
        // and Home are Grids/Borders, which WPF does NOT surface in the UIA tree, so the radio's
        // SelectionItem state is the reliable signal that the task switched).
        if (assertionKey!.StartsWith("task:", StringComparison.Ordinal))
            return RailSelected(driver, $"Rail{assertionKey.Substring(5)}Btn");

        switch (assertionKey)
        {
            case "settingsOverlayOpen":
                // The overlay container isn't in the UIA tree either; assert a control that
                // only lives inside the open Settings overlay. Use the Theme section header
                // toggle, which is present whenever the overlay is open — unlike the theme
                // radios, which collapse out of the tree when their accordion section is
                // closed (the default state on open).
                return ControlOnscreen(driver, "ThemeHeaderToggle",
                    "Settings overlay did not open (ThemeHeaderToggle not visible)");
            case "zoomIncreased":
            case "zoomDecreased":
                // Value-delta comparison is performed by ActionRunner; here we only
                // confirm the zoom controls are still present and reachable.
                return driver.Find("ZoomBox") != null
                    ? (true, null)
                    : (false, "ZoomBox not found after zoom action");
            default:
                return (true, null);
        }
    }

    private static (bool ok, string? reason) RailSelected(AppDriver driver, string railId) =>
        driver.IsSelected(railId)
            ? (true, null)
            : (false, $"{railId} is not selected after click");

    private static (bool ok, string? reason) ControlOnscreen(
        AppDriver driver, string automationId, string failReason)
    {
        var el = driver.Find(automationId);
        if (el == null) return (false, failReason);
        try
        {
            bool offscreen = el.Properties.IsOffscreen.ValueOrDefault;
            return offscreen ? (false, failReason) : (true, null);
        }
        catch { return (false, $"{automationId} visibility unreadable"); }
    }
}
