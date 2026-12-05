namespace Scalpel.E2E;

public static class PairwiseSuite
{
    public static void Run(AppDriver driver, ActionRunner runner, RunReport report)
    {
        // All ordered pairs of the Mark up tool rows (state-leak detection between tools).
        var tools = Catalog.MarkUpTools;
        driver.FocusMainWindow();
        foreach (var a in tools)
            foreach (var b in tools)
            {
                if (a.AutomationId == b.AutomationId) continue;
                // Re-assert the Mark up task before each pair (outside the log snapshot).
                // Asserting it only once is fragile: if that single rail click races a
                // post-launch foreground change, or a tool's dialog switches the task, the
                // whole suite runs with another task's panel and every tool row off-tree.
                driver.EnsureSurface(Surface.MarkUp);
                string label = $"{a.AutomationId}->{b.AutomationId}";
                report.Results.Add(runner.RunRaw("pairwise", label, () =>
                {
                    driver.Click(a.AutomationId);
                    driver.Click(b.AutomationId);
                }, b.AutomationId, null));
            }
    }
}
