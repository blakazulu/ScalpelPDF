#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        private const int ShotW = 1920, ShotH = 1080;

        private sealed record Shot(
            string FileName, TaskId Task, Theme Theme, Accent Accent,
            int Page, EditTool? Tool, bool Seed, ViewMode? View = null, Locale? Locale = null,
            bool PanelCollapsed = false, int? Recents = null);

        // NOTE: the LAST shot must have Seed:false (and use no annotating tool). Seeding sets
        // _isDirty; OpenFile resets it each iteration, so only the final shot's dirty state
        // survives to Application.Shutdown(). A dirty final shot would trip OnClosing's modal
        // "unsaved changes" dialog and hang this headless run.
        private static readonly IReadOnlyList<Shot> ShotRecipe =
        [
            new Shot("01-read-light.png",     TaskId.Read,     Theme.Light,        Accent.Red,   0, null,               false),
            new Shot("02-markup-light.png",   TaskId.MarkUp,   Theme.Light,        Accent.Red,   1, EditTool.Highlight, true),
            new Shot("03-organize-dark.png",  TaskId.Organize, Theme.Dark,         Accent.Cyan,  0, null,               false),
            new Shot("04-fillsign-dark.png",  TaskId.FillSign, Theme.Dark,         Accent.Amber, 2, null,               true),
            new Shot("05-highcontrast.png",   TaskId.Read,     Theme.HighContrast, Accent.Amber, 3, null,               false),
            // Merge/split shot: the Organize task over a Grid layout that tiles all 4 pages.
            new Shot("06-organize-grid-green.png", TaskId.Organize, Theme.Dark,   Accent.Green, 0, null,               false, ViewMode.Grid),
            // Right-to-left frame (the user's locale is restored afterwards).
            new Shot("07-markup-hebrew-light.png", TaskId.MarkUp, Theme.Light,     Accent.Red,   0, EditTool.Draw,      false, null, Locale.He),
            // Task panel collapsed with a tool armed: the floating tool pill takes over.
            new Shot("08-markup-pill-dark.png", TaskId.MarkUp,  Theme.Dark,        Accent.Amber, 0, EditTool.Highlight, false, PanelCollapsed: true),
            // Last: Home, no tool armed, nothing seeded (see the note above). Home shows made-up
            // recent files (never the user's): 10 entries, one of them a damaged PDF (plain card)
            // and one a missing file (filtered out); then none.
            new Shot("09-home-dark.png",      TaskId.Home,     Theme.Dark,         Accent.Amber, 0, null,               false, Recents: 10),
            new Shot("10-home-empty-light.png", TaskId.Home,   Theme.Light,        Accent.Green, 0, null,               false, Recents: 0),
        ];

        /// <summary>Made-up recent files for the Home shots: name and how long ago it was opened.</summary>
        private static readonly (string Name, double HoursAgo)[] ShotRecents =
        [
            ("Lease agreement 2027.pdf", 2), ("Invoice_0412.pdf", 7), ("School permission form.pdf", 30),
            ("Tax return 2025 scan.pdf", 24 * 7), ("Car insurance policy.pdf", 24 * 14), ("Damaged download.pdf", 24 * 15),
            ("Moved away.pdf", 24 * 16), ("Meeting notes.pdf", 24 * 20), ("Quarterly report.pdf", 24 * 31),
            ("Warranty card.pdf", 24 * 40), ("Old contract.pdf", 24 * 400),
        ];

        /// <summary>
        /// Dev-only: renders the store screenshot set, then exits. Triggered by `/shoot`.
        /// Never compiled into release builds (whole file is #if DEBUG).
        /// </summary>
        internal async void RunScreenshotHarness()
        {
            bool origPanelCollapsed = _taskPanelCollapsed;
            // The harness switches theme, accent and language, which persist; put the user's back.
            var origTheme = ThemeManager.CurrentTheme;
            var origAccent = ThemeManager.CurrentAccent;
            var origLocale = LocaleManager.Current;
            // Home shots replace the recent list; the user's list (and the sample opens, which add
            // to it) are put back at the end.
            string? origRecents = App.GetSetting("RecentFiles");
            string? origNoRecents = App.GetSetting(App.NoRecentFilesSetting);
            string recentsDir = Path.Combine(Path.GetTempPath(), "scalpel_shot_recents");
            try
            {
                string outDir = LocateScreenshotsDir();
                Directory.CreateDirectory(outDir);
                string sample = SampleDocument.Generate(
                    Path.Combine(Path.GetTempPath(), "scalpel_sample_shot.pdf"));

                // Render off-screen at a fixed size -- monitor size / DPI are irrelevant.
                // Do NOT set ShowInTaskbar = false after the window is shown -- WPF forces a
                // native HWND recreation which can disrupt rendering and the dispatcher pump.
                WindowState = WindowState.Normal;
                Left = -10000; Top = -10000;
                Width = ShotW; Height = ShotH;

                foreach (var shot in ShotRecipe)
                {
                    var wantLocale = shot.Locale ?? origLocale;
                    if (LocaleManager.Current != wantLocale) ApplyLocale(wantLocale);
                    ThemeManager.ApplyTheme(shot.Theme);
                    ThemeManager.ApplyAccent(shot.Accent);
                    OpenFile(sample);
                    _taskPanelCollapsed = shot.PanelCollapsed;   // not persisted: the user's setting is restored below
                    if (shot.Recents is int recents) SeedShotRecents(recentsDir, sample, recents);
                    SetTask(shot.Task);
                    // Set the view mode for EVERY shot (default Continuous) so the layout is
                    // deterministic — a prior run can persist ViewMode (e.g. Grid) to the registry,
                    // which the app loads at construction and /shoot does not reset.
                    SetViewMode(shot.View ?? ViewMode.Continuous); UpdateViewModeButtons();
                    // Let OpenFile's deferred Background callbacks (FitToWidth, page-0 reset) drain
                    // before we navigate to the target page — otherwise FinishOpenFile resets to 0.
                    await SettleAsync();
                    if (shot.Page > 0 && _doc is not null && shot.Page < _doc.PageCount)
                        PageList.SelectedIndex = shot.Page;
                    // Every shot sets its tool (Select when none) so a previous shot's armed tool and
                    // its options card do not carry over.
                    SetTool(shot.Tool ?? EditTool.Select);
                    if (shot.Seed)
                        SeedShotAnnotations(shot.Task, shot.Page);
                    // Short extra settle so the page-navigation render completes.
                    await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                    await Task.Delay(800);
                    CaptureContent(Path.Combine(outDir, shot.FileName));
                }

                try { File.Delete(sample); } catch { }
            }
            catch (Exception ex)
            {
                try { Console.Error.WriteLine("screenshot harness failed: " + ex); } catch { }
            }
            finally
            {
                try
                {
                    if (LocaleManager.Current != origLocale) ApplyLocale(origLocale);
                    RestoreShotSetting("RecentFiles", origRecents);
                    RestoreShotSetting(App.NoRecentFilesSetting, origNoRecents);
                    try { if (Directory.Exists(recentsDir)) Directory.Delete(recentsDir, true); } catch { }
                    _taskPanelCollapsed = origPanelCollapsed;
                    ThemeManager.ApplyTheme(origTheme);
                    ThemeManager.ApplyAccent(origAccent);
                }
                catch { }
                Application.Current.Shutdown();
            }
        }

        partial void SeedShotAnnotations(TaskId task, int page);

        /// <summary>
        /// Replaces the recent list with <paramref name="count"/> made-up files in <paramref name="dir"/>:
        /// copies of the sample, one damaged PDF and one entry whose file does not exist.
        /// </summary>
        private static void SeedShotRecents(string dir, string sample, int count)
        {
            App.SetSetting(App.NoRecentFilesSetting, "0");
            var entries = new List<RecentEntry>();
            if (count > 0)
            {
                Directory.CreateDirectory(dir);
                var now = DateTime.UtcNow;
                int existing = 0;
                foreach (var (name, hoursAgo) in ShotRecents)
                {
                    if (existing >= count) break;
                    string path = Path.Combine(dir, name);
                    if (!name.StartsWith("Moved")) existing++;   // the missing file is filtered out on Home
                    if (name.StartsWith("Damaged")) File.WriteAllText(path, "%PDF-1.4\nthis is not a real PDF\n");
                    else if (!name.StartsWith("Moved")) File.Copy(sample, path, overwrite: true);
                    entries.Add(new RecentEntry(path, now.AddHours(-hoursAgo)));
                }
            }
            App.SetSetting("RecentFiles", RecentFiles.SerializeEntries(entries));
        }

        /// <summary>Puts a setting back as it was, deleting it when it did not exist.</summary>
        private static void RestoreShotSetting(string name, string? value)
        {
            if (value is not null) { App.SetSetting(name, value); return; }
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Scalpel\Settings", writable: true);
                key?.DeleteValue(name, throwOnMissingValue: false);
            }
            catch { }
        }

        private async Task SettleAsync()
        {
            UpdateLayout();
            // Fix: avoid ContextIdle/ApplicationIdle -- the DispatcherTimer (_rerenderTimer)
            // and other Background-priority work keeps the queue busy, so idle-priority
            // continuations can starve forever. Instead:
            //   1. Drain through Background priority (fires after all pending renders,
            //      matching FinishOpenFile's own scheduling priority).
            //   2. Yield for 600 ms so async page-bitmap decode/display completes.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            await Task.Delay(600);
            // One more background drain to pick up any layout triggered by the bitmaps arriving.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            await Task.Delay(200);
        }

        private void CaptureContent(string path)
        {
            var root = (FrameworkElement)Content;
            root.Measure(new Size(ShotW, ShotH));
            root.Arrange(new Rect(0, 0, ShotW, ShotH));
            root.UpdateLayout();

            var rtb = new RenderTargetBitmap(ShotW, ShotH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(root);
            // A right-to-left window's content renders mirrored into a bitmap (the mirroring
            // transform belongs to the window), so flip it back to what the screen shows.
            BitmapSource frame = FlowDirection == FlowDirection.RightToLeft
                ? new TransformedBitmap(rtb, new ScaleTransform(-1, 1))
                : rtb;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(frame));
            using var fs = File.Create(path);
            encoder.Save(fs);
        }

        private static string LocateScreenshotsDir()
        {
            // Walk up from the exe dir (bin\Debug\net48) to the repo root that holds 'screenshots'.
            string? dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6 && dir is not null; i++)
            {
                string candidate = Path.Combine(dir, "screenshots");
                if (Directory.Exists(candidate)) return candidate;
                dir = Directory.GetParent(dir)?.FullName;
            }
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "screenshots");
        }
    }
}
#endif
