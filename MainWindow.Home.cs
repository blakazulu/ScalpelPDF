using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Docnet.Core.Models;
using Microsoft.Win32;
using Scalpel.Services;
using Scalpel.Services.Wizards;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // Home: greeting, drop zone, quick tasks, recent files with first-page thumbnails.
        // Spec: docs/superpowers/specs/2026-12-04-task-home-redesign-design.md section 8 (Home).
        // Shown when Home is selected and whenever no document is open (RefreshTaskView).
        // ============================================================

        private const int HomeRecentMax = 10;
        /// <summary>Thumbnail render size: the page's smaller side, in pixels.</summary>
        private const int HomeThumbPx = 200;

        /// <summary>First-page thumbnails by path (case-insensitive), valid while the file's last-write time matches. Memory only.</summary>
        private readonly Dictionary<string, (DateTime Stamp, BitmapSource? Thumb)> _homeThumbs = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Bumped on every rebuild of the recent grid; a thumbnail for an older grid is dropped.</summary>
        private int _homeThumbGen;
        /// <summary>The shown grid's cards still to get a thumbnail (null once all are done or there are none).</summary>
        private List<(string Path, Image Image, UIElement Placeholder)>? _homeThumbQueue;
        /// <summary>Bumped to start a loader and to stop the one running (Home hidden, grid rebuilt).</summary>
        private int _homeThumbRun;

        // ------------------------------------------------------------
        // Greeting + recent files
        // ------------------------------------------------------------

        /// <summary>The culture of the UI language (dates and times on Home follow it).</summary>
        private static CultureInfo UiCulture()
        {
            string name = LocaleManager.Current switch
            {
                Locale.Es => "es-ES",
                Locale.ZhTW => "zh-TW",
                Locale.ZhCN => "zh-CN",
                Locale.Bn => "bn-BD",
                Locale.TrTR => "tr-TR",
                Locale.He => "he-IL",
                Locale.Ar => "ar-EG",   // Gregorian calendar (ar-SA defaults to Hijri)
                Locale.Ru => "ru-RU",
                _ => "en-US",
            };
            try { return CultureInfo.GetCultureInfo(name); }
            catch { return CultureInfo.CurrentCulture; }
        }

        private void UpdateHomeGreeting()
        {
            int hour = DateTime.Now.Hour;
            HomeGreeting.SetResourceReference(TextBlock.TextProperty,
                hour is >= 5 and < 12 ? "Str_Home_GoodMorning" : hour is >= 12 and < 18 ? "Str_Home_GoodAfternoon" : "Str_Home_GoodEvening");
        }

        /// <summary>
        /// Rebuilds Home's recent grid (up to 10 files that still exist, most recent first) and
        /// starts loading their thumbnails. Hidden entirely when recent files are switched off.
        /// </summary>
        private void PopulateRecentList()
        {
            if (RecentGrid is null || RecentHeader is null) return;
            UpdateHomeGreeting();
            _homeThumbGen++;
            RecentGrid.Children.Clear();

            // A rebuild stops any loader for the old grid; the new grid queues its own.
            _homeThumbQueue = null;
            System.Threading.Interlocked.Increment(ref _homeThumbRun);

            bool off = App.RecentFilesDisabled;
            var entries = off ? [] : ExistingRecentEntries().Take(HomeRecentMax).ToList();
            PruneHomeThumbs(entries.Select(e => e.Path));
            RecentHeader.Visibility = off ? Visibility.Collapsed : Visibility.Visible;
            HomeNoRecentText.Visibility = !off && entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RecentGrid.Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (entries.Count == 0) return;

            var culture = UiCulture();
            string today = Loc("Str_Home_Today"), yesterday = Loc("Str_Home_Yesterday");
            var now = DateTime.Now;
            var pending = new List<(string Path, Image Image, UIElement Placeholder)>();
            int n = 0;
            foreach (var entry in entries)
            {
                string when = RecentTimeLabel.Format(entry.OpenedUtc, now, culture, today, yesterday);
                RecentGrid.Children.Add(BuildRecentCard(entry.Path, when, n++, pending));
            }
            LayoutHomeGrids();
            _homeThumbQueue = pending;
            StartHomeThumbnails();
        }

        /// <summary>
        /// Keeps the thumbnail memory to the files the grid shows now (at most HomeRecentMax), so
        /// files that dropped off the list do not hold their bitmaps for the whole session.
        /// </summary>
        private void PruneHomeThumbs(IEnumerable<string> keep)
        {
            var wanted = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
            lock (_homeThumbs)
                foreach (var key in _homeThumbs.Keys.Where(k => !wanted.Contains(k)).ToList())
                    _homeThumbs.Remove(key);
        }

        /// <summary>
        /// Starts (or resumes) loading the grid's thumbnails, only while Home is on screen: a
        /// grid rebuilt in the background (a file opened, the language switched) waits until
        /// Home is shown again. Files already done come straight from memory.
        /// </summary>
        private void StartHomeThumbnails()
        {
            if (_homeThumbQueue is null || HomeView is null || !HomeView.IsVisible) return;
            int run = System.Threading.Interlocked.Increment(ref _homeThumbRun);
            LoadHomeThumbnails(_homeThumbQueue, _homeThumbGen, run);
        }

        private void HomeView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true) StartHomeThumbnails();
            else System.Threading.Interlocked.Increment(ref _homeThumbRun);   // stops the loader; the queue stays
        }

        private Button BuildRecentCard(string path, string when, int index, List<(string, Image, UIElement)> pending)
        {
            // The page card: placeholder text lines until (unless) the thumbnail arrives.
            var placeholder = BuildPagePlaceholder();
            var img = new Image
            {
                Stretch = Stretch.UniformToFill, VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center, Visibility = Visibility.Collapsed,
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var thumb = new Grid();
            thumb.Children.Add(placeholder);
            thumb.Children.Add(img);
            // Round the image's corners to sit inside the card's 10 px corners.
            thumb.SizeChanged += (_, e) => thumb.Clip = new RectangleGeometry(new Rect(e.NewSize), 9, 9);

            (DateTime Stamp, BitmapSource? Thumb) known;
            bool hasKnown;
            lock (_homeThumbs) hasKnown = _homeThumbs.TryGetValue(path, out known);
            if (hasKnown && known.Thumb is not null)
            {
                // Shown at once from memory; the loader re-checks the file's last-write time.
                img.Source = known.Thumb;
                img.Visibility = Visibility.Visible;
                placeholder.Visibility = Visibility.Collapsed;
            }
            pending.Add((path, img, placeholder));

            string fileName = System.IO.Path.GetFileName(path);
            var name = new TextBlock
            {
                Text = fileName, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            string folder = TrimDir(System.IO.Path.GetDirectoryName(path) ?? "");
            var sub = new TextBlock
            {
                Text = when.Length > 0 && folder.Length > 0 ? when + "  ·  " + folder : when + folder,
                FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis,
            };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "TextInk3");
            var texts = new StackPanel();
            texts.Children.Add(name);
            texts.Children.Add(sub);

            var card = new Button
            {
                Style = (Style)FindResource("HomeRecentCard"),
                Tag = thumb,
                Content = texts,
                ToolTip = path,
                Margin = new Thickness(0, 0, 14, 14),
            };
            AutomationProperties.SetAutomationId(card, "HomeRecent_" + index);
            AutomationProperties.SetName(card, fileName);
            card.Click += (_, _) => OpenRecent(path);

            var remove = new MenuItem();
            remove.SetResourceReference(HeaderedItemsControl.HeaderProperty, "Str_Recent_Remove");
            remove.Click += (_, _) => RemoveRecent(path);
            var clear = new MenuItem();
            clear.SetResourceReference(HeaderedItemsControl.HeaderProperty, "Str_Recent_Clear");
            clear.Click += (_, _) => { App.ClearRecentFiles(); PopulateRecentList(); };
            card.ContextMenu = new ContextMenu { Items = { remove, clear } };
            return card;
        }

        /// <summary>A plain page: a few text lines, as the card shows before (or without) a thumbnail.</summary>
        private static UIElement BuildPagePlaceholder()
        {
            var lines = new StackPanel { Margin = new Thickness(14, 16, 14, 0) };
            for (int i = 0; i < 6; i++)
            {
                var line = new Border
                {
                    Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 0, 7),
                    HorizontalAlignment = i % 3 == 2 ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
                };
                if (i % 3 == 2) line.Width = 60;
                line.SetResourceReference(Border.BackgroundProperty, "RailBg");
                lines.Children.Add(line);
            }
            return lines;
        }

        /// <summary>
        /// Renders (or takes from memory) each recent file's first page off the UI thread. Every
        /// PDFium call runs on PdfiumGate's thread, one short call per file (open, render page 1,
        /// close); the PNG encode runs on this worker. A file that cannot be read keeps its plain
        /// page card: no dialog, no error.
        /// </summary>
        private void LoadHomeThumbnails(List<(string Path, Image Image, UIElement Placeholder)> items, int gen, int run)
        {
            _ = System.Threading.Tasks.Task.Run(() =>
            {
                foreach (var (path, image, placeholder) in items)
                {
                    // Stopped: Home was hidden (the queue resumes when it is shown) or the grid was rebuilt.
                    if (System.Threading.Volatile.Read(ref _homeThumbRun) != run) return;
                    try
                    {
                        DateTime stamp = File.GetLastWriteTimeUtc(path);
                        BitmapSource? thumb;
                        bool known;
                        lock (_homeThumbs)
                            known = _homeThumbs.TryGetValue(path, out var hit) && hit.Stamp == stamp;
                        if (known)
                        {
                            lock (_homeThumbs) thumb = _homeThumbs[path].Thumb;
                        }
                        else
                        {
                            thumb = RenderFirstPageThumb(path);
                            lock (_homeThumbs) _homeThumbs[path] = (stamp, thumb);
                        }
                        var shown = thumb;
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (_homeThumbGen != gen) return;
                            if (shown is null)
                            {
                                image.Source = null;
                                image.Visibility = Visibility.Collapsed;
                                placeholder.Visibility = Visibility.Visible;
                                return;
                            }
                            if (ReferenceEquals(image.Source, shown)) return;
                            image.Source = shown;
                            image.Visibility = Visibility.Visible;
                            placeholder.Visibility = Visibility.Collapsed;
                            SlideIn(image, 0);
                        }));
                    }
                    catch { /* unreadable file: the plain page card stays */ }
                }
                // All done: nothing to resume the next time Home is shown.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_homeThumbRun == run && _homeThumbGen == gen) _homeThumbQueue = null;
                }));
            });
        }

        /// <summary>Page 1 of <paramref name="path"/> as a small frozen bitmap, or null if it cannot be rendered.</summary>
        private static BitmapSource? RenderFirstPageThumb(string path)
        {
            try
            {
                var (raw, w, h) = PdfiumGate.Run(() =>
                {
                    using var reader = PinnedDocReader.Open(path, new PageDimensions(HomeThumbPx, HomeThumbPx * 2));
                    if (reader.GetPageCount() < 1) return ((byte[]?)null, 0, 0);
                    using var page = reader.GetPageReader(0);
                    return ((byte[]?)page.GetImage(new Docnet.Core.Converters.NaiveTransparencyRemover(),
                                                   AnnotationRenderPolicy.ForOutput()),
                            page.GetPageWidth(), page.GetPageHeight());
                });
                if (raw is null || w <= 0 || h <= 0 || raw.Length < w * h * 4) return null;
                return PageThumbnailVm.BuildThumbFromRaw(raw, w, h);
            }
            catch { return null; }
        }

        // ------------------------------------------------------------
        // Layout: fewer columns on a narrow window
        // ------------------------------------------------------------

        private void HomeContent_SizeChanged(object sender, SizeChangedEventArgs e) => LayoutHomeGrids();

        private void LayoutHomeGrids()
        {
            double w = HomeContent.ActualWidth;
            if (w <= 0) return;
            HomeQuickGrid.Columns = w < 620 ? 2 : 4;
            int cols = Math.Max(2, Math.Min(5, (int)(w / 170)));
            // Fewer files than columns leave the extra cells empty, so a card keeps its width.
            RecentGrid.Columns = cols;
        }

        // ------------------------------------------------------------
        // Drop zone feedback
        // ------------------------------------------------------------

        // DragLeave bubbles up from every child the cursor crosses, and on Esc or a drag back onto
        // an overlapping window it can arrive with the cursor still inside Home, so its position
        // proves nothing. Instead every DragEnter / DragOver over Home marks the drag as live and
        // (re)lights the outline; DragLeave only schedules the reset, which is skipped if a
        // DragOver arrived in between (the cursor just moved to another child of Home).
        private bool _homeDragSeen;
        private bool _homeDragResetQueued;

        private void HomeView_DragEnter(object sender, DragEventArgs e) => MarkHomeDrag(e);

        // Preview (tunnelling): DropZone_DragOver marks the bubbling DragOver handled.
        private void HomeView_PreviewDragOver(object sender, DragEventArgs e) => MarkHomeDrag(e);

        private void MarkHomeDrag(DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            _homeDragSeen = true;
            HomeDropOutline.SetResourceReference(Shape.StrokeProperty, "Accent");
        }

        private void HomeView_DragLeave(object sender, DragEventArgs e)
        {
            _homeDragSeen = false;
            if (_homeDragResetQueued) return;
            _homeDragResetQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _homeDragResetQueued = false;
                if (!_homeDragSeen) ResetHomeDropOutline();
                _homeDragSeen = false;
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void ResetHomeDropOutline() =>
            HomeDropOutline.SetResourceReference(Shape.StrokeProperty, "LineStrong");

        private void HomeView_PreviewDrop(object sender, DragEventArgs e)
        {
            _homeDragSeen = false;
            ResetHomeDropOutline();
        }

        // ------------------------------------------------------------
        // Quick tasks
        // ------------------------------------------------------------

        /// <summary>
        /// Shows the PDF picker and opens the (first) picked file in its own tab. Returns the
        /// picked files when the first one is now the shown document, else null.
        /// </summary>
        private string[]? PickAndOpenForQuickTask(bool multi)
        {
            if (_longOps.IsBusy) { ShowToast(Loc("Str_Op_Busy")); return null; }
            var dlg = new OpenFileDialog { Filter = "PDF files|*.pdf", Title = Loc("Str_Home_PickerTitle"), Multiselect = multi };
            bool? ok;
            // Same as Open_Click: no tab switch while the dialog is up.
            BeginTabOp();
            try { ok = dlg.ShowDialog(this); }
            finally { EndTabOp(); }
            if (ok != true || dlg.FileNames.Length == 0) return null;

            string first = dlg.FileNames[0];
            OpenInTab(first);
            return _doc is not null && DocumentPath.Same(_originalFile, first) ? dlg.FileNames : null;
        }

        private void HomeQuickSign_Click(object sender, RoutedEventArgs e)
        {
            if (PickAndOpenForQuickTask(multi: false) is null) return;
            SetTask(TaskId.FillSign);
        }

        private void HomeQuickShrink_Click(object sender, RoutedEventArgs e)
        {
            if (PickAndOpenForQuickTask(multi: false) is null) return;
            SetTask(TaskId.Shrink);
        }

        private void HomeQuickProtect_Click(object sender, RoutedEventArgs e)
        {
            if (PickAndOpenForQuickTask(multi: false) is null) return;
            SetTask(TaskId.Protect);
            ToolsProtect_Click(this, new RoutedEventArgs());
        }

        /// <summary>
        /// Combine files: the first picked file opens, the rest are merged into it. With only one
        /// picked, the usual Merge picker asks for the files to add.
        /// </summary>
        private void HomeQuickMerge_Click(object sender, RoutedEventArgs e)
        {
            var files = PickAndOpenForQuickTask(multi: true);
            if (files is null) return;
            SetTask(TaskId.Organize);
            if (files.Length > 1) MergeFiles(files.Skip(1).ToArray());
            else Merge_Click(this, new RoutedEventArgs());
        }
    }
}
