using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf.Security;

namespace Scalpel.E2E;

/// <summary>
/// End-to-end proof, in the real app, of the upstream 1.9.8 fix round (docs/KILLERPDF-UPSTREAM-
/// 1.9.8-ANALYSIS.md): unsaved annotations survive a page delete and a merge, a restricted PDF
/// needs its owner password before Save / Print, mixed Hebrew + number + Latin text keeps its
/// logical order when burned in, Enter on the close prompt saves, a second launch forwards its
/// file to the running window, and a restored tab whose file went missing shows one toast and
/// no modal dialog. Every outcome that lands on disk is checked on disk (PdfPig / PdfSharpCore),
/// not inferred from a click being logged.
///
/// Sequential only (like <c>tabs</c>): it relaunches the app per scenario, and the forwarding
/// and restore scenarios need the single-instance mutex and the OpenTabs setting to themselves.
/// </summary>
public static class FixesSuite
{
    private const string Suite = "fixes";

    public static void Run(AppDriver driver, RunReport report, string openWithPath)
    {
        string dir = Path.Combine(Path.GetDirectoryName(openWithPath)!, "fixes");
        try { Directory.CreateDirectory(dir); } catch { }

        Guard(report, "annotations-survive-page-delete", () => AnnotationsSurvivePageDelete(driver, report, dir));
        Guard(report, "annotations-survive-merge", () => AnnotationsSurviveMerge(driver, report, dir));
        Guard(report, "restricted-pdf", () => RestrictedPdf(driver, report, dir));
        Guard(report, "hebrew-mixed-save", () => HebrewMixedSave(driver, report, dir));
        Guard(report, "enter-saves-on-close-prompt", () => EnterSavesOnClosePrompt(driver, report, dir, openWithPath));
        Guard(report, "single-instance-forward", () => SingleInstanceForward(driver, report, dir, openWithPath));
        Guard(report, "missing-restored-tab", () => MissingRestoredTab(driver, report, openWithPath));

        // Leave a clean single-document baseline for whatever runs next.
        driver.Relaunch(openWithPath);
        System.Threading.Thread.Sleep(800);
    }

    // ---------------------------------------------------------------
    // 1. Annotations on pages 2 and 3, delete page 1, Save As: the marks must land on the new
    //    pages 1 and 2, i.e. move with their pages instead of staying on their old indices.
    // ---------------------------------------------------------------
    private static void AnnotationsSurvivePageDelete(AppDriver driver, RunReport report, string dir)
    {
        const string Check = "annotations-survive-page-delete";
        string src = Path.Combine(dir, "fix-delete-3p.pdf");
        string outPath = Path.Combine(dir, "fix-delete-3p-saved.pdf");
        WriteNumberedPdf(src, 3);
        TryDelete(outPath);

        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1200);

        bool p2 = driver.SelectPage(1);
        System.Threading.Thread.Sleep(700);
        PlaceTextAnnotation(driver, "FIXMARKBB");
        bool p3 = driver.SelectPage(2);
        System.Threading.Thread.Sleep(700);
        PlaceTextAnnotation(driver, "FIXMARKCC");

        bool p1 = driver.SelectPage(0);
        System.Threading.Thread.Sleep(500);

        driver.EnsureSurface(Surface.PagesMode);
        bool del = driver.InvokeByHelpText("Delete Selected Pages");
        bool yes = del && driver.AnswerDialog("Yes");
        System.Threading.Thread.Sleep(1800);
        int listCount = driver.PageListCount();

        bool saved = SaveAsCopy(driver, outPath);
        var pages = PageTexts(outPath);

        bool ok = pages != null && pages.Count == 2
                  && pages[0].Contains("FIXMARKBB") && !pages[0].Contains("FIXMARKCC")
                  && pages[1].Contains("FIXMARKCC") && !pages[1].Contains("FIXMARKBB")
                  && pages[0].Contains("Page2of3") && pages[1].Contains("Page3of3");
        report.Results.Add(Result(Check, ok,
            $"selected p2={p2} p3={p3} p1={p1}, delete invoked={del}, confirm Yes={yes}, page list after delete={listCount}, " +
            $"Save As={saved}; saved pages: {Describe(pages)}"));
    }

    // ---------------------------------------------------------------
    // 2. An unsaved annotation on page 1, merge a second PDF in, Save As: the mark is still on
    //    page 1 and the merged pages follow it.
    // ---------------------------------------------------------------
    private static void AnnotationsSurviveMerge(AppDriver driver, RunReport report, string dir)
    {
        const string Check = "annotations-survive-merge";
        string src = Path.Combine(dir, "fix-merge-base.pdf");
        string other = Path.Combine(dir, "fix-merge-other.pdf");
        string outPath = Path.Combine(dir, "fix-merge-saved.pdf");
        WriteNumberedPdf(src, 1);
        WriteNumberedPdf(other, 2, "Other");
        TryDelete(outPath);

        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1200);
        PlaceTextAnnotation(driver, "FIXMERGEMK");

        driver.EnsureSurface(Surface.PagesMode);
        bool merge = driver.InvokeByHelpText("Merge PDFs");
        bool picked = merge && driver.DriveOpenDialog(other);
        System.Threading.Thread.Sleep(2000);
        int listCount = driver.PageListCount();

        bool saved = SaveAsCopy(driver, outPath);
        var pages = PageTexts(outPath);
        bool ok = pages != null && pages.Count == 3
                  && pages[0].Contains("FIXMERGEMK") && pages[0].Contains("Page1of1")
                  && !pages[1].Contains("FIXMERGEMK") && !pages[2].Contains("FIXMERGEMK")
                  && pages[1].Contains("OtherPage1of2") && pages[2].Contains("OtherPage2of2");
        report.Results.Add(Result(Check, ok,
            $"merge invoked={merge}, file picked={picked}, page list after merge={listCount}, Save As={saved}; saved pages: {Describe(pages)}"));
    }

    // ---------------------------------------------------------------
    // 3. A PDF with owner password "own", empty user password, no print / no modify. Save and
    //    Print raise the owner-password prompt instead of acting; Cancel writes nothing and opens
    //    no print window; a wrong password keeps it locked; "own" unlocks and Save As writes.
    // ---------------------------------------------------------------
    private static void RestrictedPdf(AppDriver driver, RunReport report, string dir)
    {
        string src = Path.Combine(dir, "fix-restricted.pdf");
        string outPath = Path.Combine(dir, "fix-restricted-unlocked.pdf");
        WriteRestrictedPdf(src);
        TryDelete(outPath);
        byte[] before = File.ReadAllBytes(src);
        DateTime mtime = File.GetLastWriteTimeUtc(src);

        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1500);
        bool loaded = HasPages(driver);

        // Save (QAT Save button = in-place save, same handler as Ctrl+S).
        bool saveClicked = driver.Click("SaveAsBtn");
        bool savePrompt = WaitForPasswordPrompt(driver, out string saveText);
        bool saveCancelled = savePrompt && driver.AnswerDialog("Cancel");
        System.Threading.Thread.Sleep(800);
        bool unchanged = File.GetLastWriteTimeUtc(src) == mtime && File.ReadAllBytes(src).SequenceEqual(before);
        bool noDialogAfterSave = !driver.HasOpenModal();
        report.Results.Add(Result("restricted-pdf:save-asks-owner-password",
            loaded && saveClicked && savePrompt && saveText.Contains("owner password"),
            $"doc loaded={loaded}, Save invoked={saveClicked}, password prompt={savePrompt} ('{saveText}')"));
        report.Results.Add(Result("restricted-pdf:save-cancel-writes-nothing",
            saveCancelled && unchanged && noDialogAfterSave,
            $"Cancel answered={saveCancelled}, original unchanged={unchanged}, no dialog left={noDialogAfterSave}"));

        // Print (QAT button, no x:Name: found by its tooltip).
        bool printClicked = driver.InvokeByHelpText("Print (Ctrl+P)");
        bool printPrompt = WaitForPasswordPrompt(driver, out string printText);
        bool printCancelled = printPrompt && driver.AnswerDialog("Cancel");
        System.Threading.Thread.Sleep(1500);
        var leftover = driver.OpenDialogDescriptions();
        bool noPrintWindow = leftover.Count == 0 && !driver.HasOpenModal();
        report.Results.Add(Result("restricted-pdf:print-asks-owner-password",
            printClicked && printPrompt && printText.Contains("owner password"),
            $"Print invoked={printClicked}, password prompt={printPrompt} ('{printText}')"));
        report.Results.Add(Result("restricted-pdf:print-cancel-opens-nothing",
            printCancelled && noPrintWindow,
            $"Cancel answered={printCancelled}, windows left: [{string.Join(" ; ", leftover)}]"));

        // Wrong password, then the right one, through Save As (writes a copy).
        PressCtrlShift(driver, VirtualKeyShort.KEY_S);
        bool prompt3 = WaitForPasswordPrompt(driver, out _);
        bool typedWrong = prompt3 && driver.SetDialogPassword("wrong-pw");
        bool unlockWrong = typedWrong && driver.AnswerDialog("Unlock");
        System.Threading.Thread.Sleep(1200);
        bool reprompt = WaitForPasswordPrompt(driver, out string wrongText);
        bool stillLocked = reprompt && wrongText.Contains("not the owner password");
        report.Results.Add(Result("restricted-pdf:wrong-password-stays-locked", unlockWrong && stillLocked && !File.Exists(outPath),
            $"Save As prompt={prompt3}, wrong typed={typedWrong}, Unlock={unlockWrong}, re-prompt={reprompt} ('{wrongText}'), copy exists={File.Exists(outPath)}"));

        bool typedRight = reprompt && driver.SetDialogPassword("own");
        bool unlockRight = typedRight && driver.AnswerDialog("Unlock");
        System.Threading.Thread.Sleep(800);
        bool savedCopy = unlockRight && driver.DriveSaveDialog(outPath);
        System.Threading.Thread.Sleep(2000);
        var pages = PageTexts(outPath);
        bool copyOk = pages != null && pages.Count == 1 && pages[0].Contains("RESTRICTEDDOC");
        report.Results.Add(Result("restricted-pdf:owner-password-unlocks-save", unlockRight && savedCopy && copyOk && !driver.HasOpenModal(),
            $"right typed={typedRight}, Unlock={unlockRight}, Save dialog driven={savedCopy}, copy: {Describe(pages)}, dialogs left: [{string.Join(" ; ", driver.OpenDialogDescriptions())}]"));
    }

    // ---------------------------------------------------------------
    // 4. "שלום 123 abc" as one text annotation, saved: the words land on the page in visual
    //    order abc, 123, Hebrew (left to right). The logical read-back (BidiReorder and the
    //    in-app re-edit box) is recorded as a warning: that visual line is ambiguous.
    // ---------------------------------------------------------------
    private static void HebrewMixedSave(AppDriver driver, RunReport report, string dir)
    {
        const string Check = "hebrew-mixed-save";
        const string Shalom = "שלום";
        string logical = Shalom + " 123 abc";
        string src = Path.Combine(dir, "fix-hebrew-blank.pdf");
        WriteBlankPdf(src);

        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1200);
        PlaceTextAnnotation(driver, logical);
        PressCtrl(driver, VirtualKeyShort.KEY_S);
        System.Threading.Thread.Sleep(2500);

        string detail;
        bool visualOk = false, rebuildOk = false;
        string rebuilt = "";
        double fracX = 0.5, fracY = 0.45;
        try
        {
            using var doc = UglyToad.PdfPig.PdfDocument.Open(src);
            var page = doc.GetPage(1);
            var words = page.GetWords().OrderBy(w => w.BoundingBox.Left).ToList();
            var visual = words.Select(w => w.Text).ToList();
            rebuilt = Scalpel.Services.BidiReorder.JoinWordsLogical(
                words.Select(w => (w.Text, w.BoundingBox.Left)).ToList());
            // Per UAX #9 an RTL line "שלום 123 abc" is laid out, left to right: abc, 123, שלום.
            visualOk = visual.Count == 3 && visual[0] == "abc" && visual[1] == "123"
                       && (visual[2] == Shalom || new string(visual[2].Reverse().ToArray()) == Shalom);
            rebuildOk = rebuilt == logical;
            detail = $"visual words L->R: [{string.Join(" | ", visual.Select(Esc))}], BidiReorder.JoinWordsLogical: '{Esc(rebuilt)}' (want '{Esc(logical)}')";
            if (words.Count > 0)
            {
                // Where the line sits, as page fractions, for the in-app re-edit below.
                double l = words.Min(w => w.BoundingBox.Left), r = words.Max(w => w.BoundingBox.Right);
                double b = words.Min(w => w.BoundingBox.Bottom), t = words.Max(w => w.BoundingBox.Top);
                fracX = ((l + r) / 2) / page.Width;
                fracY = 1 - ((b + t) / 2) / page.Height;
            }
        }
        catch (Exception ex) { detail = $"could not read the saved PDF: {ex.Message}"; }
        report.Results.Add(Result(Check + ":visual-order", visualOk, detail));
        // Not a pass/fail check: "שלום 123 abc" and "שלום abc 123" are laid out identically
        // (abc 123 שלום - in the second, W7 makes 123 Latin and the pair one run), so no reader
        // of the glyph order alone can tell them apart. Recorded as a warning with the evidence.
        if (!rebuildOk)
            report.Warnings.Add($"[{Suite}] KNOWN LIMITATION {Check}:logical-readback: {detail}");

        // The user-visible side of the read-back: reopen the saved file and double-click the
        // line with the Select tool; the inline edit box shows the line as Scalpel reads it back.
        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1500);
        driver.EnsureSurface(Surface.EditMode);
        driver.Click("ToolSelectBtn");
        System.Threading.Thread.Sleep(300);
        string? box = null;
        driver.WithForeground(() => driver.DoubleClickCanvas(fracX, fracY));
        WaitFor(() => !string.IsNullOrEmpty(box = driver.ReadActiveTextBox()), 3000);
        string boxDetail = $"double-click at page fraction ({fracX:0.000}, {fracY:0.000}) opened an edit box reading '{Esc(box ?? "(none)")}' (want '{Esc(logical)}')";
        Console.WriteLine($"[fixes] INFO {Check}:edit-box-reads-logical: {boxDetail}");
        if (box != logical)
            report.Warnings.Add($"[{Suite}] KNOWN LIMITATION {Check}:edit-box-reads-logical: {boxDetail}");
    }

    // ---------------------------------------------------------------
    // 5. Dirty document, close its tab, press Enter on the save prompt: Enter must choose Save.
    // ---------------------------------------------------------------
    private static void EnterSavesOnClosePrompt(AppDriver driver, RunReport report, string dir, string openWithPath)
    {
        const string Check = "enter-saves-on-close-prompt";
        string src = Path.Combine(dir, "fix-enter-save.pdf");
        File.Copy(openWithPath, src, overwrite: true);

        driver.Relaunch(src);
        System.Threading.Thread.Sleep(1200);
        PlaceTextAnnotation(driver, "FIXENTERSAVE");

        PressCtrl(driver, VirtualKeyShort.KEY_W);
        System.Threading.Thread.Sleep(800);
        var prompt = driver.OpenDialogDescriptions();
        bool isSavePrompt = prompt.Any(p => p.Contains("Save changes to") && p.Contains("fix-enter-save.pdf"));
        bool entered = isSavePrompt && driver.PressKeyInDialog(VirtualKeyShort.RETURN);
        System.Threading.Thread.Sleep(2500);
        var after = driver.OpenDialogDescriptions();
        var pages = PageTexts(src);
        bool onDisk = pages != null && pages.Count == 1 && pages[0].Contains("FIXENTERSAVE");
        report.Results.Add(Result(Check, isSavePrompt && entered && onDisk && after.Count == 0,
            $"prompt: [{string.Join(" ; ", prompt)}], Enter sent to dialog={entered}, dialogs after: [{string.Join(" ; ", after)}], file on disk: {Describe(pages)}"));
    }

    // ---------------------------------------------------------------
    // 6. A second launch (no SCALPEL_MULTI_INSTANCE) hands its file to the running window and exits.
    // ---------------------------------------------------------------
    private static void SingleInstanceForward(AppDriver driver, RunReport report, string dir, string openWithPath)
    {
        const string Check = "single-instance-forward";
        string a = Path.Combine(dir, "fix-forward-a.pdf");
        string b = Path.Combine(dir, "fix-forward-b.pdf");
        File.Copy(openWithPath, a, overwrite: true);
        File.Copy(openWithPath, b, overwrite: true);

        // A prior relaunch may still be letting its process go; never mistake that for a foreign primary.
        driver.Relaunch(a);
        System.Threading.Thread.Sleep(800);
        if (TabsSuite.SingleInstanceMutexExists())
        {
            report.Warnings.Add($"[{Suite}] SKIPPED {Check}: another Scalpel process owns the single-instance mutex " +
                                "(is Scalpel open outside the harness?), so a second launch would forward there.");
            return;
        }

        driver.Relaunch(a, multiInstance: false);
        System.Threading.Thread.Sleep(1500);
        bool primary = TabsSuite.SingleInstanceMutexExists();

        bool exited = false;
        int exitCode = -1;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(driver.ExePath, $"\"{b}\"") { UseShellExecute = false };
            psi.Environment.Remove("SCALPEL_MULTI_INSTANCE");
            using var second = System.Diagnostics.Process.Start(psi);
            if (second != null)
            {
                exited = second.WaitForExit(8000);
                if (exited) exitCode = second.ExitCode;
                else { try { second.Kill(); second.WaitForExit(2000); } catch { } }
            }
        }
        catch { }
        long ms = sw.ElapsedMilliseconds;

        var chips = WaitForChips(driver, 2, 8000);
        bool onB = WaitFor(() => driver.ReadText("FileNameLabel") == Path.GetFileName(b), 4000);
        bool ok = primary && exited && exitCode == 0 && chips.Count == 2
                  && chips[0] == Path.GetFileName(a) && chips[1] == Path.GetFileName(b) && onB;
        report.Results.Add(Result(Check, ok,
            $"primary owns mutex={primary}, second exited={exited} (code {exitCode}) after {ms} ms, tabs [{string.Join(", ", chips)}], active '{driver.ReadText("FileNameLabel")}'"));
    }

    // ---------------------------------------------------------------
    // 7. Two tabs, close normally (OpenTabs saved), rename the inactive file, relaunch with no
    //    argument, activate its tab: one toast, no modal dialog, and the dead tab is removed.
    // ---------------------------------------------------------------
    private static void MissingRestoredTab(AppDriver driver, RunReport report, string openWithPath)
    {
        const string Check = "missing-restored-tab";
        // OpenTabs never remembers files under %TEMP% (IsTransientPath), so use a durable folder.
        string rdir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScalpelE2E-fixes");
        string a = Path.Combine(rdir, "restore-missing-a.pdf");
        string b = Path.Combine(rdir, "restore-missing-b.pdf");
        string moved = a + ".moved";
        try
        {
            Directory.CreateDirectory(rdir);
            File.Copy(openWithPath, a, overwrite: true);
            File.Copy(openWithPath, b, overwrite: true);
            TryDelete(moved);

            string na = Path.GetFileName(a), nb = Path.GetFileName(b);
            driver.Relaunch(a);
            System.Threading.Thread.Sleep(1000);
            PressCtrl(driver, VirtualKeyShort.KEY_O);
            driver.DriveOpenDialog(b);
            var setup = WaitForChips(driver, 2, 5000);
            bool setupOk = setup.Count == 2 && WaitFor(() => driver.ReadText("FileNameLabel") == nb, 3000);

            // Graceful close persists OpenTabs [a, b] with b active; a no-argument relaunch
            // restores both, a as a deferred tab. a goes missing AFTER the restore: a file that is
            // already gone at startup is silently left out of the restore, never becoming a tab.
            driver.Relaunch(null);
            var restored = WaitForChips(driver, 2, 8000);
            bool onB = WaitFor(() => driver.ReadText("FileNameLabel") == nb, 6000);
            System.Threading.Thread.Sleep(800);
            bool renamed = false;
            try { File.Move(a, moved); renamed = true; } catch { }

            string? logPath = driver.ResolveLogPath();
            var log = logPath != null ? new LogReader(logPath) : null;
            int snap = log?.Snapshot() ?? 0;

            PressCtrl(driver, VirtualKeyShort.KEY_1);
            // Watch for any modal for a few seconds: the fix is "toast only, no dialog".
            bool sawModal = false;
            string? toast = null;
            var modals = new List<string>();
            for (int i = 0; i < 15; i++)
            {
                System.Threading.Thread.Sleep(200);
                var d = driver.OpenDialogDescriptions();
                if (d.Count > 0) { sawModal = true; modals.AddRange(d); driver.DismissModals(); }
                var t = driver.ReadText("ToastText");
                if (!string.IsNullOrEmpty(t)) toast ??= t;
            }
            var chips = ChipLabels(driver);
            var entries = log?.NewSince(snap) ?? [];
            int missingEvents = entries.Count(e => e.Event == "tab.deferred_missing");
            var failures = entries.Where(e => e.IsFailure).Select(e => $"{e.Level} {e.Event}: {e.Msg}").ToList();

            bool ok = setupOk && restored.Count == 2 && onB && renamed
                      && !sawModal && toast != null && toast.Contains("Could not reopen") && toast.Contains(na)
                      && missingEvents == 1 && failures.Count == 0
                      && chips.Count == 1 && chips[0] == nb && driver.ReadText("FileNameLabel") == nb;
            report.Results.Add(Result(Check, ok,
                $"setup={setupOk} [{string.Join(", ", setup)}], restored [{string.Join(", ", restored)}] on b={onB}, a renamed={renamed}; after Ctrl+1: " +
                $"modal seen={sawModal} [{string.Join(" ; ", modals)}], toast='{toast}', tab.deferred_missing events={missingEvents}, " +
                $"failure log lines=[{string.Join(" ; ", failures)}], tabs now [{string.Join(", ", chips)}], active '{driver.ReadText("FileNameLabel")}'"));
        }
        finally
        {
            // Release the files before deleting them; the guard restores the user's OpenTabs at exit.
            driver.Relaunch(openWithPath);
            System.Threading.Thread.Sleep(600);
            try { Directory.Delete(rdir, recursive: true); } catch { }
        }
    }

    // ---------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------

    private static void Guard(RunReport report, string check, Action body)
    {
        try { body(); }
        catch (Exception ex)
        {
            report.Results.Add(new ActionResult(Suite, check, Outcome.Fail, $"scenario threw: {ex.GetType().Name}: {ex.Message}", Array.Empty<LogEntry>()));
        }
    }

    /// <summary>Edit mode, Text tool, place a box on the canvas, set its text, commit.</summary>
    private static void PlaceTextAnnotation(AppDriver driver, string text)
    {
        driver.EnsureSurface(Surface.EditMode);
        System.Threading.Thread.Sleep(200);
        driver.Click("ToolTextBtn");
        System.Threading.Thread.Sleep(200);
        driver.WithForeground(() =>
        {
            driver.PlaceAndSetAnnotationText(text);
            System.Threading.Thread.Sleep(200);
            driver.Click("ToolTextBtn"); // re-click commits the active TextBox
            System.Threading.Thread.Sleep(300);
        });
        System.Threading.Thread.Sleep(400);
    }

    /// <summary>Ctrl+Shift+S, then drive the Save dialog to <paramref name="path"/>.</summary>
    private static bool SaveAsCopy(AppDriver driver, string path)
    {
        TryDelete(path);
        PressCtrlShift(driver, VirtualKeyShort.KEY_S);
        bool ok = driver.DriveSaveDialog(path);
        WaitFor(() => File.Exists(path), 5000);
        System.Threading.Thread.Sleep(800);
        return ok && File.Exists(path);
    }

    private static bool WaitForPasswordPrompt(AppDriver driver, out string text)
    {
        string found = "";
        bool ok = WaitFor(() =>
        {
            var d = driver.OpenDialogDescriptions().FirstOrDefault(x => x.Contains("Password Required"));
            if (d == null) return false;
            found = d;
            return true;
        }, 5000);
        text = found;
        return ok;
    }

    /// <summary>Each page's text with whitespace removed, or null if the file can't be read.</summary>
    private static List<string>? PageTexts(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = UglyToad.PdfPig.PdfDocument.Open(path);
            return doc.GetPages()
                .Select(p => new string((p.Text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray()))
                .ToList();
        }
        catch { return null; }
    }

    private static string Describe(List<string>? pages) =>
        pages == null ? "(no readable file)"
        : $"{pages.Count} page(s): " + string.Join(" | ", pages.Select((t, i) => $"p{i + 1}='{(t.Length > 80 ? t.Substring(0, 80) : t)}'"));

    private static string Esc(string s) =>
        string.Concat(s.Select(c => c > 127 ? $"\\u{(int)c:X4}" : c.ToString()));

    private static void WriteNumberedPdf(string path, int pages, string prefix = "")
    {
        using var doc = new PdfSharpCore.Pdf.PdfDocument();
        var font = new XFont("Arial", 18);
        for (int i = 1; i <= pages; i++)
        {
            var page = doc.AddPage();
            using var gfx = XGraphics.FromPdfPage(page);
            // Near the top, away from the 45% point where the harness places annotations.
            gfx.DrawString($"{prefix}Page {i} of {pages}", font, XBrushes.Black, 60, 80);
        }
        doc.Save(path);
    }

    private static void WriteBlankPdf(string path)
    {
        using var doc = new PdfSharpCore.Pdf.PdfDocument();
        doc.AddPage();
        doc.Save(path);
    }

    /// <summary>Owner password "own", empty user password, printing and modifying forbidden.</summary>
    private static void WriteRestrictedPdf(string path)
    {
        using var doc = new PdfSharpCore.Pdf.PdfDocument();
        var page = doc.AddPage();
        using (var gfx = XGraphics.FromPdfPage(page))
            gfx.DrawString("RESTRICTEDDOC", new XFont("Arial", 20), XBrushes.Black, 60, 80);
        var sec = doc.SecuritySettings;
        sec.DocumentSecurityLevel = PdfDocumentSecurityLevel.Encrypted128Bit;
        sec.OwnerPassword = "own";
        sec.UserPassword = "";
        sec.PermitPrint = false;
        sec.PermitFullQualityPrint = false;
        sec.PermitModifyDocument = false;
        doc.Save(path);
    }

    private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }

    private static bool HasPages(AppDriver driver)
    {
        string? total = driver.ReadText("PageTotalLabel");
        string digits = new((total ?? "").Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out int n) && n >= 1;
    }

    private static List<string> ChipLabels(AppDriver driver)
    {
        try
        {
            return driver.MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabChipLabel"))
                .Select(e => { try { return e.Name ?? ""; } catch { return ""; } })
                .ToList();
        }
        catch { return []; }
    }

    private static List<string> WaitForChips(AppDriver driver, int count, int timeoutMs)
    {
        List<string> last = [];
        WaitFor(() => (last = ChipLabels(driver)).Count == count, timeoutMs);
        return last;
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

    private static void PressCtrlShift(AppDriver driver, VirtualKeyShort key) =>
        driver.WithForeground(() =>
        {
            System.Threading.Thread.Sleep(150);
            using (Keyboard.Pressing(VirtualKeyShort.CONTROL))
            using (Keyboard.Pressing(VirtualKeyShort.SHIFT))
                Keyboard.Press(key);
        });

    // The detail is the evidence either way: printed for every check (the report only carries
    // failure reasons), and kept as the reason when the check fails.
    private static ActionResult Result(string action, bool ok, string detail)
    {
        Console.WriteLine($"[fixes] {(ok ? "PASS" : "FAIL")} {action}: {detail}");
        return new(Suite, action, ok ? Outcome.Pass : Outcome.Fail, ok ? null : detail, Array.Empty<LogEntry>());
    }
}
