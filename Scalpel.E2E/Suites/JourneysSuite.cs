namespace Scalpel.E2E;

public static class JourneysSuite
{
    public static void Run(AppDriver driver, ActionRunner runner, RunReport report)
    {
        // Journey 1: Read task, page-layout + zoom tour (the layout rows are plain Buttons).
        report.Results.Add(runner.RunRaw("journeys", "task:read",
            () => driver.Click("RailReadBtn"), "RailReadBtn", "task:Read"));
        foreach (var v in new[] { "ViewContinuousBtn", "ViewTwoPageBtn", "ViewGridBtn", "ViewSingleBtn", "ViewFitBtn" })
            report.Results.Add(runner.RunRaw("journeys", $"view:{v}", () => driver.Click(v), v, null));
        report.Results.Add(runner.RunRaw("journeys", "zoom:in",
            () => driver.Click("ZoomInBtn"), "ZoomInBtn", "zoomIncreased"));

        // Journey 2: Mark up tools tour.
        report.Results.Add(runner.RunRaw("journeys", "task:markup",
            () => driver.Click("RailMarkUpBtn"), "RailMarkUpBtn", "task:MarkUp"));
        foreach (var t in new[] { "ToolSelectBtn", "ToolTextBtn", "ToolHighlightBtn", "ToolDrawBtn", "ToolLineBtn" })
            report.Results.Add(runner.RunRaw("journeys", $"tool:{t}", () => driver.Click(t), t, null));
        report.Results.Add(runner.RunRaw("journeys", "tool:back-to-select",
            () => driver.Click("ToolSelectBtn"), "ToolSelectBtn", null));

        // Journey 3: Organize (Crop lives there now) and Fill and sign (its wizard opens).
        report.Results.Add(runner.RunRaw("journeys", "task:organize",
            () => driver.Click("RailOrganizeBtn"), "RailOrganizeBtn", "task:Organize"));
        report.Results.Add(runner.RunRaw("journeys", "tool:ToolCropBtn",
            () => driver.Click("ToolCropBtn"), "ToolCropBtn", null));
        report.Results.Add(runner.RunRaw("journeys", "task:fillsign",
            () => driver.Click("RailFillSignBtn"), "RailFillSignBtn", "task:FillSign"));
        report.Results.Add(runner.RunRaw("journeys", "fillsign:more",
            () => driver.ExpandWizardMore(), "WizMoreToggle", null));
        report.Results.Add(runner.RunRaw("journeys", "task:read-again",
            () => driver.Click("RailReadBtn"), "RailReadBtn", "task:Read"));

        // Journey 4: settings overlay round-trip (open + expand sections, toggle theme/accent).
        // EnsureSurface opens the overlay AND expands the collapsible accordion sections so the
        // radios are in the tree. Select a non-HC theme first, because High Contrast disables
        // the accent picker (a prior suite may have left the theme on HC).
        report.Results.Add(runner.RunRaw("journeys", "settings:open",
            () => driver.EnsureSurface(Surface.SettingsOverlay), "SettingsBtn", "settingsOverlayOpen"));
        report.Results.Add(runner.RunRaw("journeys", "settings:theme-light",
            () => driver.Click("ThemeLightRadio"), "ThemeLightRadio", null));
        report.Results.Add(runner.RunRaw("journeys", "settings:accent-red",
            () => driver.Click("AccentRedRadio"), "AccentRedRadio", null));
        report.Results.Add(runner.RunRaw("journeys", "settings:accent-amber",
            () => driver.Click("AccentAmberRadio"), "AccentAmberRadio", null));
        report.Results.Add(runner.RunRaw("journeys", "settings:close",
            () => driver.Click("SettingsBtn"), "SettingsBtn", null));

        // Journey 5: the rail footer's in-window overlays. These are excluded from the flat
        // singles scan (they cover later controls), so exercise them here with an explicit
        // open->dismiss pair. All Invoke-based, so no physical-click foreground dependency. The
        // close buttons only enter the UIA tree once their overlay is visible, hence
        // open-then-close ordering. The shortcut list's own close button has no AutomationId;
        // its rail button toggles it, so a second click closes it.
        report.Results.Add(runner.RunRaw("journeys", "whatsnew:open",
            () => driver.Click("ModeWhatsNewTab"), "ModeWhatsNewTab", null));
        report.Results.Add(runner.RunRaw("journeys", "whatsnew:close",
            () => driver.Click("WhatsNewOverlayCloseBtn"), "WhatsNewOverlayCloseBtn", null));
        report.Results.Add(runner.RunRaw("journeys", "about:open",
            () => driver.Click("ModeAboutTab"), "ModeAboutTab", null));
        report.Results.Add(runner.RunRaw("journeys", "about:close",
            () => driver.Click("AboutOverlayCloseBtn"), "AboutOverlayCloseBtn", null));
        report.Results.Add(runner.RunRaw("journeys", "shortcuts:open",
            () => driver.Click("RailShortcutsBtn"), "RailShortcutsBtn", null));
        report.Results.Add(runner.RunRaw("journeys", "shortcuts:close",
            () => driver.Click("RailShortcutsBtn"), "RailShortcutsBtn", null));
    }
}
