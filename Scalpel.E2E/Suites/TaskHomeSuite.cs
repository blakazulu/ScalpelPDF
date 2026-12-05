using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Scalpel.E2E;

/// <summary>
/// End-to-end proof of the Task Home frame (docs/system-design.md, docs/UI-REFERENCE.md): the rail
/// switches tasks and each panel shows only its own rows, the rail and the task panel collapse and
/// come back, a tool key shows the task that holds the tool, Home opens files (Choose files and a
/// recent card), the Fill and sign wizard places a saved signature and saves it into the file, and
/// the Make it smaller wizard runs a level and never leaves a bigger file behind (ruling R15).
/// Outcomes that land on disk are checked on disk (PdfPig), not inferred from a click being logged.
///
/// Sequential only (like <c>tabs</c> and <c>fixes</c>): it relaunches the app per scenario, swaps
/// the user's saved signatures (<c>%LOCALAPPDATA%\Scalpel\signatures.json</c>, restored after) for
/// a test signature, and reads the recent-files list.
/// </summary>
public static class TaskHomeSuite
{
    private const string Suite = "taskhome";

    public static void Run(AppDriver driver, RunReport report, string openWithPath)
    {
        string dir = Path.Combine(Path.GetDirectoryName(openWithPath)!, "taskhome");
        try { Directory.CreateDirectory(dir); } catch { }

        Guard(report, "rail-switching", () => RailSwitching(driver, report, dir, openWithPath));
        Guard(report, "home-open", () => HomeOpen(driver, report, dir, openWithPath));
        Guard(report, "fill-and-sign", () => FillAndSign(driver, report, dir, openWithPath));
        Guard(report, "make-it-smaller", () => MakeItSmaller(driver, report, dir, openWithPath));

        // Leave a clean single-document baseline for whatever runs next.
        driver.Relaunch(openWithPath);
        System.Threading.Thread.Sleep(800);
    }

    // ---------------------------------------------------------------
    // 1. Rail task switching: a document opens on Read; each rail task shows its own panel (a
    //    wizard with its step counter, or its own command rows and not another task's); Home
    //    covers the document and leaves it again; the rail and the task panel collapse and
    //    expand (and the choice is persisted); the Crop key shows Organize pages (ruling R10).
    // ---------------------------------------------------------------
    private static void RailSwitching(AppDriver driver, RunReport report, string dir, string openWithPath)
    {
        string src = Path.Combine(dir, "rail.pdf");
        File.Copy(openWithPath, src, overwrite: true);
        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1200);

        report.Results.Add(Result("rail:opens-on-read", driver.IsSelected("RailReadBtn") && driver.Find("ViewSingleBtn") != null,
            $"RailReadBtn selected={driver.IsSelected("RailReadBtn")}, Read rows present={driver.Find("ViewSingleBtn") != null}"));

        // Command-list tasks: a row that only that task lists, and a row of the previous task that
        // must be gone. Wizard tasks: the step counter.
        var tasks = new (Surface Task, string? OwnRow, string? OtherRow)[]
        {
            (Surface.MarkUp, "ToolTextBtn", "ViewSingleBtn"),
            (Surface.Organize, "Cmd_Merge", "ToolTextBtn"),
            (Surface.Protect, "Cmd_ToolsRedact", "Cmd_Merge"),
            (Surface.Ocr, "Cmd_ToolsOcr", "Cmd_ToolsRedact"),
            (Surface.Stamp, "Cmd_ToolsNumbering", "Cmd_ToolsOcr"),
            (Surface.CheckExport, "Cmd_ToolsPreflight", "Cmd_ToolsNumbering"),
            (Surface.FillSign, null, "Cmd_ToolsPreflight"),
            (Surface.Shrink, null, null),
            (Surface.Read, "ViewGridBtn", "WizStepCounter"),
        };
        foreach (var (task, own, other) in tasks)
        {
            string rail = $"Rail{task}Btn";
            bool clicked = driver.Click(rail);
            bool selected = WaitFor(() => driver.IsSelected(rail), 2000);
            System.Threading.Thread.Sleep(300);
            string detail;
            bool ok;
            if (own is null)
            {
                string? counter = null;
                bool hasCounter = WaitFor(() => (counter = driver.ReadText("WizStepCounter")) != null, 2000);
                bool otherGone = other is null || driver.Find(other) == null;
                ok = clicked && selected && hasCounter && (counter ?? "").StartsWith("Step 1 of", StringComparison.Ordinal) && otherGone;
                detail = $"clicked={clicked}, selected={selected}, step counter='{counter}' (want 'Step 1 of N'), previous task's row gone={otherGone}";
            }
            else
            {
                bool ownThere = WaitFor(() => driver.Find(own) != null, 2000);
                bool otherGone = other is null || driver.Find(other) == null;
                ok = clicked && selected && ownThere && otherGone;
                detail = $"clicked={clicked}, selected={selected}, own row {own} present={ownThere}, {other} gone={otherGone}";
            }
            report.Results.Add(Result($"rail:{task}", ok, detail));
        }

        // Home covers the document (its Choose files button enters the tree) and Read brings it back.
        driver.Click("RailHomeBtn");
        bool homeShown = WaitFor(() => driver.Find("HomeChooseBtn") != null, 2000);
        driver.Click("RailReadBtn");
        bool homeGone = WaitFor(() => driver.Find("HomeChooseBtn") == null, 2000);
        report.Results.Add(Result("rail:home-and-back", homeShown && homeGone && driver.IsSelected("RailReadBtn"),
            $"Home shown={homeShown}, Home gone after Read={homeGone}, Read selected={driver.IsSelected("RailReadBtn")}"));

        // Rail collapse: the task buttons shrink to icons and the setting is written; expand restores.
        double wide = Width(driver, "RailReadBtn");
        bool c1 = driver.Click("RailCollapseBtn");
        System.Threading.Thread.Sleep(500);
        double narrow = Width(driver, "RailReadBtn");
        string? railSetting = AppDriver.ReadAppSetting("RailCollapsed");
        bool c2 = driver.Click("RailCollapseBtn");
        System.Threading.Thread.Sleep(500);
        double back = Width(driver, "RailReadBtn");
        string? railSetting2 = AppDriver.ReadAppSetting("RailCollapsed");
        report.Results.Add(Result("rail:collapse-expand",
            c1 && c2 && wide > 0 && narrow > 0 && narrow < wide * 0.6 && Math.Abs(back - wide) < 4 && railSetting == "1" && railSetting2 == "0",
            $"rail button width {wide:0} -> {narrow:0} -> {back:0}; RailCollapsed setting '{railSetting}' then '{railSetting2}'"));

        // Task panel hide/show: the rows leave the tree (the panel column goes) and come back.
        bool p1 = driver.Click("PanelCollapseBtn");
        bool rowsGone = WaitFor(() => driver.Find("ViewSingleBtn") == null, 2000);
        string? panelSetting = AppDriver.ReadAppSetting("TaskPanelCollapsed");
        bool p2 = driver.Click("PanelCollapseBtn");
        bool rowsBack = WaitFor(() => driver.Find("ViewSingleBtn") != null, 2000);
        string? panelSetting2 = AppDriver.ReadAppSetting("TaskPanelCollapsed");
        report.Results.Add(Result("panel:hide-show",
            p1 && p2 && rowsGone && rowsBack && panelSetting == "1" && panelSetting2 == "0",
            $"hide clicked={p1}, rows gone={rowsGone}, setting '{panelSetting}'; show clicked={p2}, rows back={rowsBack}, setting '{panelSetting2}'"));

        // A tool key arms the tool and shows the task that lists it: C (Crop) -> Organize pages.
        driver.WithForeground(() =>
        {
            System.Threading.Thread.Sleep(150);
            Keyboard.Press(VirtualKeyShort.KEY_C);
        });
        bool organize = WaitFor(() => driver.IsSelected("RailOrganizeBtn"), 2000);
        report.Results.Add(Result("rail:crop-key-shows-organize", organize,
            $"after C: RailOrganizeBtn selected={organize}, RailReadBtn selected={driver.IsSelected("RailReadBtn")}"));
        driver.EnsureSurface(Surface.MarkUp);
        driver.Click("ToolSelectBtn");   // disarm Crop before the next scenario relaunches
        System.Threading.Thread.Sleep(300);
    }

    // ---------------------------------------------------------------
    // 2. Home: Choose files opens a file (and leaves Home); closing every tab returns to Home,
    //    where the recent card of that file opens it again.
    // ---------------------------------------------------------------
    private static void HomeOpen(AppDriver driver, RunReport report, string dir, string openWithPath)
    {
        string a = Path.Combine(dir, "home-a.pdf");
        string b = Path.Combine(dir, "home-b.pdf");
        File.Copy(openWithPath, a, overwrite: true);
        File.Copy(openWithPath, b, overwrite: true);
        string nameA = Path.GetFileName(a), nameB = Path.GetFileName(b);

        driver.Relaunch(a);
        System.Threading.Thread.Sleep(1200);

        driver.Click("RailHomeBtn");
        bool home = WaitFor(() => driver.Find("HomeChooseBtn") != null, 2000);
        bool chose = driver.Click("HomeChooseBtn");
        bool picked = chose && driver.DriveOpenDialog(b);
        bool opened = WaitFor(() => driver.ReadText("FileNameLabel") == nameB, 5000);
        bool left = WaitFor(() => driver.Find("HomeChooseBtn") == null, 2000);
        report.Results.Add(Result("home:choose-files-opens", home && picked && opened && left,
            $"Home shown={home}, Choose files clicked={chose}, dialog driven={picked}, showing '{driver.ReadText("FileNameLabel")}' (want '{nameB}'), Home left={left}"));

        // Close both tabs (neither is edited, so no prompt): with no document Home shows by itself.
        PressCtrl(driver, VirtualKeyShort.KEY_W);
        System.Threading.Thread.Sleep(700);
        PressCtrl(driver, VirtualKeyShort.KEY_W);
        bool homeAgain = WaitFor(() => driver.Find("HomeChooseBtn") != null, 3000);
        System.Threading.Thread.Sleep(500);

        // The recent cards carry the file name as their UIA Name; open home-a's.
        string? card = null;
        for (int i = 0; i < 10 && card == null; i++)
        {
            string id = "HomeRecent_" + i;
            if (driver.ReadText(id) == nameA) card = id;
        }
        bool clicked = card != null && driver.Click(card);
        bool reopened = WaitFor(() => driver.ReadText("FileNameLabel") == nameA, 5000);
        bool leftHome = WaitFor(() => driver.Find("HomeChooseBtn") == null, 2000);
        report.Results.Add(Result("home:recent-card-opens", homeAgain && clicked && reopened && leftHome,
            $"Home after closing every tab={homeAgain}, card for '{nameA}'={card ?? "(none)"}, clicked={clicked}, " +
            $"showing '{driver.ReadText("FileNameLabel")}', Home left={leftHome}"));
    }

    // ---------------------------------------------------------------
    // 3. Fill and sign: with one saved signature, a document without fields starts on the
    //    signature step; the primary waits for a placed signature; pick the signature, click the
    //    page, Next, Next, Save: the wizard reaches Done and the file on disk carries the strokes.
    // ---------------------------------------------------------------
    private static void FillAndSign(AppDriver driver, RunReport report, string dir, string openWithPath)
    {
        string src = Path.Combine(dir, "fillsign.pdf");
        File.Copy(openWithPath, src, overwrite: true);
        int pathsBefore = PathCount(src);

        string sigDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Scalpel");
        string sigFile = Path.Combine(sigDir, "signatures.json");
        byte[]? original = null;
        try { if (File.Exists(sigFile)) original = File.ReadAllBytes(sigFile); } catch { }
        try
        {
            Directory.CreateDirectory(sigDir);
            File.WriteAllText(sigFile,
                "[{\"Id\":\"e2etaskhome\",\"Name\":\"E2E\",\"Strokes\":[[{\"X\":20,\"Y\":110},{\"X\":110,\"Y\":40}," +
                "{\"X\":200,\"Y\":115},{\"X\":290,\"Y\":45},{\"X\":380,\"Y\":105}]],\"CanvasWidth\":400,\"CanvasHeight\":150,\"ImageData\":null}]");

            driver.Relaunch(src);   // the store is read at startup
            System.Threading.Thread.Sleep(1200);
            var log = Log(driver);

            driver.Click("RailFillSignBtn");
            WaitFor(() => driver.IsSelected("RailFillSignBtn"), 2000);
            System.Threading.Thread.Sleep(500);
            string? counter = driver.ReadText("WizStepCounter");
            // The list itself is a StackPanel (not in the UIA tree); its saved item's delete button is.
            bool onSignature = driver.Find("SavedSignatureDelete_0") != null;
            // Ruling R16: the signature is optional, so the primary is enabled and reads "Skip"
            // (en-US Str_Wiz_Skip) until a signature is placed, then "Next".
            string? primaryBefore = driver.ReadText("WizPrimaryBtn");
            bool skips = primaryBefore == "Skip" && !driver.IsDisabled("WizPrimaryBtn");
            report.Results.Add(Result("fill-sign:starts-on-signature-step",
                onSignature && (counter ?? "").StartsWith("Step 1 of", StringComparison.Ordinal) && skips,
                $"step counter '{counter}', signature list present={onSignature}, primary reads '{primaryBefore}' (expected enabled 'Skip')={skips}"));

            // Pick the saved signature: the item is a Border (not in the UIA tree), so click it
            // physically, located from its delete button (top-right corner of the same 228 x 64
            // DIP cell: the item's centre is 112 DIP left of the button's right edge, 32 below its top).
            int snap = log?.Snapshot() ?? 0;
            bool picked = false;
            var del = driver.Find("SavedSignatureDelete_0");
            if (del != null)
            {
                var r = del.BoundingRectangle;
                double scale = r.Width > 0 ? r.Width / 18.0 : 1.0;
                int x = (int)(r.Right - 112 * scale), y = (int)(r.Top + 32 * scale);
                driver.WithForeground(() =>
                {
                    Mouse.MoveTo(x, y);
                    System.Threading.Thread.Sleep(120);
                    Mouse.Click(MouseButton.Left);
                    System.Threading.Thread.Sleep(300);
                });
                picked = true;
            }
            // Place it on the page.
            driver.WithForeground(() => driver.ClickCanvas());
            bool placedLogged = log != null && WaitForLog(log, snap, "Sign", "sign.success", 4000) != null;
            bool saysNext = WaitFor(() => driver.ReadText("WizPrimaryBtn") == "Next" && !driver.IsDisabled("WizPrimaryBtn"), 3000);
            report.Results.Add(Result("fill-sign:signature-placed", picked && placedLogged && saysNext,
                $"signature picked={picked}, Sign/sign.success logged={placedLogged}, primary turned from Skip to Next={saysNext} (reads '{driver.ReadText("WizPrimaryBtn")}', '{driver.ReadText("FillSignPlaced")}')"));

            // Next (to the date step), Next (to review), Save.
            bool n1 = ClickPrimary(driver);
            bool onDate = WaitFor(() => driver.Find("FillSignPlaceDate") != null, 3000);
            bool n2 = ClickPrimary(driver);
            bool onReview = WaitFor(() => driver.Find("FillSignSummarySignatures") != null, 3000);
            int saveSnap = log?.Snapshot() ?? 0;
            bool n3 = ClickPrimary(driver);
            bool saveLogged = log != null && WaitForLog(log, saveSnap, "Wizard", "fillsign.save.success", 8000) != null;
            bool done = WaitFor(() => driver.Find("FillSignSavedTo") != null, 4000);
            System.Threading.Thread.Sleep(800);
            int pathsAfter = PathCount(src);
            report.Results.Add(Result("fill-sign:save-reaches-done", n1 && onDate && n2 && onReview && n3 && saveLogged && done,
                $"Next={n1} -> date step={onDate}, Next={n2} -> review={onReview}, Save={n3}, Wizard/fillsign.save.success logged={saveLogged}, Done ('Saved to')={done}"));
            report.Results.Add(Result("fill-sign:signature-in-saved-file", pathsAfter > pathsBefore,
                $"vector paths on page 1 of {Path.GetFileName(src)}: before {pathsBefore}, after save {pathsAfter} (the signature strokes must add some)"));
        }
        finally
        {
            try
            {
                if (original != null) File.WriteAllBytes(sigFile, original);
                else if (File.Exists(sigFile)) File.Delete(sigFile);
            }
            catch { }
        }
    }

    // ---------------------------------------------------------------
    // 4. Make it smaller: pick Balanced, review, run. The run finishes (logged with its sizes);
    //    an applied result is never bigger (R15) and Save writes it; a result that would have
    //    grown is thrown away and the file is left untouched, with no Save offered.
    // ---------------------------------------------------------------
    private static void MakeItSmaller(AppDriver driver, RunReport report, string dir, string openWithPath)
    {
        string src = Path.Combine(dir, "shrink.pdf");
        File.Copy(openWithPath, src, overwrite: true);
        byte[] before = File.ReadAllBytes(src);

        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1200);
        var log = Log(driver);

        driver.Click("RailShrinkBtn");
        WaitFor(() => driver.IsSelected("RailShrinkBtn"), 2000);
        bool cards = WaitFor(() => driver.Find("WizChoice_Balanced") != null, 3000);
        bool waits = driver.IsDisabled("WizPrimaryBtn");
        bool chose = driver.Click("WizChoice_Balanced");
        bool enabled = WaitFor(() => !driver.IsDisabled("WizPrimaryBtn"), 2000);
        report.Results.Add(Result("shrink:choose-level", cards && waits && chose && enabled,
            $"level cards present={cards}, primary disabled before a choice={waits}, Balanced chosen={chose}, primary enabled after={enabled}"));

        bool toReview = ClickPrimary(driver);
        bool onReview = WaitFor(() => driver.Find("ShrinkSummaryLevel") != null, 3000);
        int snap = log?.Snapshot() ?? 0;
        bool run = ClickPrimary(driver);
        var doneEntry = log == null ? null : WaitForLog(log, snap, "Wizard", "shrink.run.done", 60000);
        bool doneStep = WaitFor(() => driver.Find("ShrinkResult") != null || driver.Find("ShrinkNotSmaller") != null, 5000);

        string outcome = Prop(doneEntry, "outcome") ?? "";
        long sizeBefore = long.TryParse(Prop(doneEntry, "before"), out var vb) ? vb : -1;
        long sizeAfter = long.TryParse(Prop(doneEntry, "after"), out var va) ? va : -1;
        report.Results.Add(Result("shrink:run-finishes", toReview && onReview && run && doneEntry != null && doneStep,
            $"review={toReview}/{onReview}, run started={run}, Wizard/shrink.run.done logged={doneEntry != null} (outcome '{outcome}', {sizeBefore} -> {sizeAfter} bytes), done step shown={doneStep}"));

        if (outcome == "Applied")
        {
            bool notBigger = sizeAfter > 0 && sizeAfter <= sizeBefore;
            int saveSnap = log?.Snapshot() ?? 0;
            bool save = driver.Click("ShrinkSave");
            bool saved = log != null && WaitForLog(log, saveSnap, "File", "save.success", 8000) != null;
            System.Threading.Thread.Sleep(800);
            long onDisk = new FileInfo(src).Length;
            report.Results.Add(Result("shrink:never-bigger", notBigger && save && saved && onDisk < before.Length,
                $"applied {sizeBefore} -> {sizeAfter} bytes (must not grow), Save clicked={save}, File/save.success logged={saved}, file on disk {before.Length} -> {onDisk} bytes"));
        }
        else
        {
            bool grewLine = driver.Find("ShrinkNotSmaller") != null;
            bool noSave = driver.Find("ShrinkSave") == null;
            bool untouched = File.ReadAllBytes(src).SequenceEqual(before);
            report.Results.Add(Result("shrink:never-bigger", outcome == "NotSmaller" && grewLine && noSave && untouched,
                $"outcome '{outcome}' ({sizeBefore} -> {sizeAfter} bytes): 'nothing was changed' shown={grewLine}, no Save offered={noSave}, file untouched={untouched}"));
        }
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    /// <summary>Invokes the wizard's primary button (rebuilt on every render, so found afresh).</summary>
    private static bool ClickPrimary(AppDriver driver)
    {
        if (!WaitFor(() => driver.Find("WizPrimaryBtn") != null && !driver.IsDisabled("WizPrimaryBtn"), 3000)) return false;
        bool ok = driver.Click("WizPrimaryBtn");
        System.Threading.Thread.Sleep(500);
        return ok;
    }

    private static double Width(AppDriver driver, string automationId)
    {
        try { return driver.Find(automationId)?.BoundingRectangle.Width ?? 0; }
        catch { return 0; }
    }

    /// <summary>The vector paths on page 1 (PdfPig); -1 when the file cannot be read.</summary>
    private static int PathCount(string pdf)
    {
        try
        {
            using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
            return doc.GetPage(1).Paths.Count;
        }
        catch { return -1; }
    }

    /// <summary>A reader on the running instance's session log (a relaunch starts a new one).</summary>
    private static LogReader? Log(AppDriver driver)
    {
        string? path = driver.ResolveLogPath();
        return path == null ? null : new LogReader(path);
    }

    private static LogEntry? WaitForLog(LogReader log, int snapshot, string cat, string evt, int timeoutMs)
    {
        LogEntry? hit = null;
        WaitFor(() => (hit = log.NewSince(snapshot).FirstOrDefault(e => e.Cat == cat && e.Event == evt)) != null, timeoutMs, 250);
        return hit;
    }

    private static string? Prop(LogEntry? entry, string name)
    {
        try
        {
            if (entry?.Data is { } d && d.ValueKind == System.Text.Json.JsonValueKind.Object && d.TryGetProperty(name, out var v))
                return v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : v.GetRawText();
        }
        catch { }
        return null;
    }

    private static bool WaitFor(Func<bool> condition, int timeoutMs, int stepMs = 200)
    {
        for (int waited = 0; ; waited += stepMs)
        {
            try { if (condition()) return true; } catch { }
            if (waited >= timeoutMs) return false;
            System.Threading.Thread.Sleep(stepMs);
        }
    }

    private static void PressCtrl(AppDriver driver, VirtualKeyShort key) =>
        driver.WithForeground(() =>
        {
            System.Threading.Thread.Sleep(150);
            using (Keyboard.Pressing(VirtualKeyShort.CONTROL)) Keyboard.Press(key);
        });

    private static void Guard(RunReport report, string check, Action body)
    {
        try { body(); }
        catch (Exception ex)
        {
            report.Results.Add(new ActionResult(Suite, check, Outcome.Fail, $"scenario threw: {ex.GetType().Name}: {ex.Message}", Array.Empty<LogEntry>()));
        }
    }

    // The detail is the evidence either way: printed for every check (the report only carries
    // failure reasons), and kept as the reason when the check fails.
    private static ActionResult Result(string action, bool ok, string detail)
    {
        Console.WriteLine($"[{Suite}] {(ok ? "PASS" : "FAIL")} {action}: {detail}");
        return new(Suite, action, ok ? Outcome.Pass : Outcome.Fail, ok ? null : detail, Array.Empty<LogEntry>());
    }
}
