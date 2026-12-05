using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PdfSharpCore.Pdf.IO;
using Scalpel.Services;

namespace Scalpel
{
    /// <summary>
    /// "Tools" features: page/Bates numbering, password protection, metadata sanitize,
    /// compression, redaction, and OCR. Kept in a partial file so the monolith stays untouched.
    /// All operations are 100% local (no online services beyond optional OCR-data download).
    /// </summary>
    public partial class MainWindow
    {
        // ---- shared document lifecycle helpers --------------------------------------------------

        /// <summary>Burns pending annotations/form values into a temp file and returns its path,
        /// leaving the live <c>_doc</c> intact and editable (mirrors the SaveFlattened pattern).
        /// Acts on the active session - this is the shape every synchronous tool handler calls.</summary>
        private string BuildWorkingSourceFile() => BuildWorkingSourceFile(_s.Id);

        /// <summary>Same as <see cref="BuildWorkingSourceFile()"/>, but the temp files it creates
        /// are owned by <paramref name="owner"/> instead of whatever <c>_s</c> happens to be right
        /// now. A long operation that pinned <c>var session = _s;</c> before an await must pass
        /// <c>session.Id</c> here so the temp files are still cleaned up correctly even if a
        /// (normally refused) tab switch could ever happen mid-run.</summary>
        private string BuildWorkingSourceFile(Guid owner)
        {
            CommitActiveTextBox();
            WriteFormValuesToDocument();
            StripLinkAnnotationBorders(_doc!);

            bool hasAnnotations = _annotations.Values.Any(list => list.Count > 0);
            if (hasAnnotations)
            {
                var tempClean = App.MakeTempFile("clean", owner);
                var tempBurned = App.MakeTempFile("burned", owner);
                Scalpel.Services.PdfSaveGuard.Save(_doc!, tempClean);
                DrawAnnotationsOnDocument();
                Scalpel.Services.PdfSaveGuard.Save(_doc, tempBurned);
                _doc.Close();
                _doc = PdfReader.Open(tempClean, PdfDocumentOpenMode.Modify);
                _currentFile = tempClean;
                return tempBurned;
            }

            var temp = App.MakeTempFile("src", owner);
            Scalpel.Services.PdfSaveGuard.Save(_doc!, temp);
            return temp;
        }

        /// <summary>Swaps in a transformed file as the new working document and refreshes the view.
        /// Delegates to the <paramref name="target"/>-aware overload below, acting on the active
        /// session - this is the shape every synchronous tool handler still calls.</summary>
        private void AdoptTransformedFile(string transformedPath, string statusMsg) =>
            AdoptTransformedFile(_s, transformedPath, statusMsg);

        /// <summary>
        /// Swaps in a transformed file as the working document of <paramref name="target"/>. Long
        /// operations (compress, OCR, redact, straighten, form OCR) pin <c>var session = _s;</c>
        /// before their first await and pass it here as <paramref name="target"/>, so the result
        /// always lands in the document that started the operation even though tab switching is
        /// refused for the whole run (Task 7) and <c>_s</c> cannot actually have moved.
        /// <para>When <paramref name="target"/> is not the active session, no UI is touched (no
        /// bind, no status text, no dirty-colour repaint) - only the tab strip's dirty dot updates.</para>
        /// </summary>
        private void AdoptTransformedFile(DocumentSession target, string workingPath, string statusMsg)
        {
            bool wasProtected = target.OpenedProtected;   // a decrypted working copy either way; must survive the reset
            // The author's restrictions belong to the document, not to this particular working
            // copy: a tool's output must not quietly come back unrestricted.
            var permissions = target.Permissions;
            string? permissionSource = target.PermissionSource;
            // An untitled document (no real file yet) stays untitled: falling back to the temp
            // working path here renamed its tab to "scalpel_p..._sanitized_....pdf" and pointed
            // Save at that temp file, which is deleted when the app exits.
            string? display = target.OriginalPath;
            bool isActive = ReferenceEquals(target, _s);

            if (isActive)
            {
                // Same as OpenFile: tiles still streaming for the old pages must not paint over the new.
                try { _continuousRenderCts?.Cancel(); _secondaryRenderCts?.Cancel(); } catch { }
            }
            try { target.Doc?.Close(); } catch { }
            target.Doc = PdfReader.Open(workingPath, PdfDocumentOpenMode.Modify);
            // New content in the SAME session (and tab): no recent-list entry, no new tab.
            target.WorkingPath = workingPath;
            target.OriginalPath = display;
            ResetSessionContent(target);
            target.OpenedProtected = wasProtected;
            target.Permissions = permissions;
            target.PermissionSource = permissionSource;
            target.HasFormFields = DocumentHasFormFieldsIn(target.Doc);
            target.IsDirty = true;   // working copy lives in temp — user must Save As

            if (isActive)
            {
                BindSessionToUi(target, newContent: true);
                SetStatus(statusMsg);
            }
            RefreshTabStrip();

            Scalpel.Services.Logger.Info("File", "adopt.success", "Tool output adopted as the working copy",
                new { path = display ?? workingPath, pages = target.Doc.PageCount });
        }

        /// <summary>
        /// Puts text on the clipboard, riding out another process holding it open.
        /// <para>Clipboard.SetText already retries internally (WPF's OleSetClipboard loop sleeps the
        /// calling UI thread up to about a second), but clipboard history, a remote-desktop clipboard
        /// monitor or an automation tool can keep the clipboard longer than that; the OCR result was
        /// then lost behind an "OCR failed: OpenClipboard failed (CLIPBRD_E_CANT_OPEN)" dialog. One
        /// more attempt after a short delay; the last failure is rethrown so the caller still reports it.</para>
        /// </summary>
        private static async Task SetClipboardTextAsync(string text)
        {
            const int ClipboardCantOpen = unchecked((int)0x800401D0);   // CLIPBRD_E_CANT_OPEN
            for (int attempt = 1; ; attempt++)
            {
                try { Clipboard.SetText(text); return; }
                catch (System.Runtime.InteropServices.COMException ex)
                    when (ex.HResult == ClipboardCantOpen && attempt < 2)
                {
                    await Task.Delay(250);
                }
            }
        }

        private bool RequireOpenDoc()
        {
            if (_doc is null || _currentFile is null)
            {
                ScalpelDialog.Show(this, "Open a PDF first.");
                return false;
            }
            return true;
        }

        /// <summary>Builds a small themed modal form from <paramref name="fields"/>; on OK, writes the
        /// user's input back into each field and returns true. An optional <paramref name="note"/>
        /// renders as a wrapped hint above the fields.</summary>
        private bool ShowToolForm(string title, IReadOnlyList<ToolField> fields, string okText, string? note = null)
        {
            var fontUI = (FontFamily)Application.Current.FindResource("FontUI");
            var bgModal = (Brush)Application.Current.FindResource("BgModal");
            var bgCtrl = (Brush)Application.Current.FindResource("BgControl");
            var fgPri = (Brush)Application.Current.FindResource("TextPrimary");
            var fgSec = (Brush)Application.Current.FindResource("TextSecondary");
            var bdrDim = (Brush)Application.Current.FindResource("BorderDim");
            var accent = (Brush)Application.Current.FindResource("Accent");
            double fsBody = (double)Application.Current.FindResource("FsBody");

            var win = new Window
            {
                Title = title, Width = 380, SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this,
                ResizeMode = ResizeMode.NoResize, FontFamily = fontUI,
            };

            var outerBorder = new Border
            {
                Background = bgModal, BorderBrush = bdrDim, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                { Color = Colors.Black, BlurRadius = 24, ShadowDepth = 4, Opacity = 0.4, Direction = 270 },
            };

            var titleBar = new Border
            {
                Background = (Brush)Application.Current.FindResource("BgPanel"),
                Padding = new Thickness(16, 10, 8, 10), CornerRadius = new CornerRadius(11, 11, 0, 0),
            };
            titleBar.MouseLeftButtonDown += (_, ev) => { if (ev.ButtonState == MouseButtonState.Pressed) win.DragMove(); };
            var titleGrid = new Grid();
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleGrid.Children.Add(new TextBlock
            {
                Text = title, Foreground = fgPri, FontWeight = FontWeights.SemiBold,
                FontSize = (double)Application.Current.FindResource("FsDialogTitle"),
                FontFamily = fontUI, VerticalAlignment = VerticalAlignment.Center,
            });
            var closeBtn = new Button
            {
                Style = (Style)Application.Current.FindResource("StudioIconButton"),
                Content = Application.Current.FindResource("Ico_WinClose"),
            };
            closeBtn.Click += (_, __) => win.DialogResult = false;
            Grid.SetColumn(closeBtn, 1);
            titleGrid.Children.Add(closeBtn);
            titleBar.Child = titleGrid;

            var sp = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
            if (!string.IsNullOrEmpty(note))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = note, Foreground = fgSec, FontFamily = fontUI, FontSize = fsBody,
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14),
                });
            }
            var controls = new List<(ToolField field, FrameworkElement ctrl)>();
            foreach (var f in fields)
            {
                if (f.Kind == ToolFieldKind.Check)
                {
                    var cb = new CheckBox
                    {
                        Content = f.Label, IsChecked = f.Checked, Foreground = fgPri,
                        FontFamily = fontUI, FontSize = fsBody, Margin = new Thickness(0, 2, 0, 10),
                    };
                    sp.Children.Add(cb);
                    controls.Add((f, cb));
                    continue;
                }

                sp.Children.Add(new TextBlock
                {
                    Text = f.Label, Foreground = fgSec, FontFamily = fontUI,
                    FontSize = fsBody, Margin = new Thickness(0, 0, 0, 3),
                });

                FrameworkElement ctrl;
                if (f.Kind == ToolFieldKind.Combo)
                {
                    var combo = new ComboBox { Margin = new Thickness(0, 0, 0, 12), FontFamily = fontUI };
                    var opts = f.Options ?? Array.Empty<string>();
                    foreach (var o in opts) combo.Items.Add(o);
                    int idx = Array.IndexOf(opts, f.Value);
                    combo.SelectedIndex = idx >= 0 ? idx : 0;
                    ctrl = combo;
                }
                else if (f.Kind == ToolFieldKind.Password)
                {
                    ctrl = new PasswordBox
                    {
                        Margin = new Thickness(0, 0, 0, 12), Background = bgCtrl, Foreground = fgPri,
                        BorderBrush = bdrDim, CaretBrush = accent, Padding = new Thickness(8, 6, 8, 6),
                    };
                }
                else
                {
                    ctrl = new TextBox
                    {
                        Text = f.Value, Margin = new Thickness(0, 0, 0, 12), Background = bgCtrl,
                        Foreground = fgPri, BorderBrush = bdrDim, CaretBrush = accent,
                        Padding = new Thickness(8, 6, 8, 6), FontFamily = fontUI,
                    };
                }
                sp.Children.Add(ctrl);
                controls.Add((f, ctrl));
            }

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 4, 0, 0),
            };
            var cancelBtn = new Button
            {
                Content = "Cancel", Style = (Style)Application.Current.FindResource("StudioToolButton"),
                Width = 90, Margin = new Thickness(0, 0, 8, 0),
            };
            var okBtn = new Button
            {
                Content = okText, Style = (Style)Application.Current.FindResource("StudioPrimaryButton"), Width = 120,
            };
            cancelBtn.Click += (_, __) => win.DialogResult = false;
            okBtn.Click += (_, __) => win.DialogResult = true;
            btnRow.Children.Add(cancelBtn);
            btnRow.Children.Add(okBtn);
            sp.Children.Add(btnRow);

            var root = new StackPanel();
            root.Children.Add(titleBar);
            root.Children.Add(sp);
            outerBorder.Child = root;
            win.Content = outerBorder;

            if (win.ShowDialog() != true) return false;

            foreach (var (field, ctrl) in controls)
            {
                switch (ctrl)
                {
                    case CheckBox cb: field.Checked = cb.IsChecked == true; break;
                    case ComboBox combo: field.Value = combo.SelectedItem?.ToString() ?? ""; break;
                    case PasswordBox pb: field.Value = pb.Password; break;
                    case TextBox tb: field.Value = tb.Text; break;
                }
            }
            return true;
        }

        // ---- Tools menu handlers ----------------------------------------------------------------


        private static string TryInfo(Func<string?> get)
        {
            try { return get() ?? ""; } catch { return ""; }
        }

        private void ShowDocumentInfo()
        {
            if (!RequireOpenDoc()) return;

            string title    = TryInfo(() => _doc!.Info.Title);
            string author   = TryInfo(() => _doc!.Info.Author);
            string subject  = TryInfo(() => _doc!.Info.Subject);
            string keywords = TryInfo(() => _doc!.Info.Keywords);
            string creator  = TryInfo(() => _doc!.Info.Creator);

            // read-only summary
            var parts = new List<string>();
            string producer = TryInfo(() => _doc!.Info.Producer);
            if (producer.Length > 0) parts.Add($"{Loc("Str_DocInfo_Producer")}: {producer}");
            try { parts.Add($"{_doc!.PageCount} {Loc("Str_DocInfo_Pages")}  ·  PDF {_doc.Version / 10}.{_doc.Version % 10}"); } catch { }
            try { var d = _doc!.Info.CreationDate; if (d != default) parts.Add($"{Loc("Str_DocInfo_Created")} {d:yyyy-MM-dd HH:mm}"); } catch { }
            try { var p = _originalFile ?? _currentFile; if (!string.IsNullOrEmpty(p) && File.Exists(p)) parts.Add($"{new FileInfo(p).Length / 1024.0:N0} KB"); } catch { }
            string note = string.Join("\n", parts);

            var fTitle    = new ToolField(Loc("Str_DocInfo_FldTitle"),    ToolFieldKind.Text, value: title);
            var fAuthor   = new ToolField(Loc("Str_DocInfo_FldAuthor"),   ToolFieldKind.Text, value: author);
            var fSubject  = new ToolField(Loc("Str_DocInfo_FldSubject"),  ToolFieldKind.Text, value: subject);
            var fKeywords = new ToolField(Loc("Str_DocInfo_FldKeywords"), ToolFieldKind.Text, value: keywords);
            var fCreator  = new ToolField(Loc("Str_DocInfo_FldCreator"),  ToolFieldKind.Text, value: creator);

            if (!ShowToolForm(Loc("Str_Tool_DocInfo"), new[] { fTitle, fAuthor, fSubject, fKeywords, fCreator },
                              Loc("Str_DocInfo_Save"), string.IsNullOrEmpty(note) ? null : note))
                return;
            // Reading the properties is free; writing them back changes the document.
            if (!RequirePermission(PdfPermissionSet.Modify)) return;

            _doc!.Info.Title    = fTitle.Value;
            _doc.Info.Author    = fAuthor.Value;
            _doc.Info.Subject   = fSubject.Value;
            _doc.Info.Keywords  = fKeywords.Value;
            _doc.Info.Creator   = fCreator.Value;
            MarkDirty(true);
            SetStatus(Loc("Str_DocInfo_Updated"));
        }

        private void ToolsDocumentInfo_Click(object sender, RoutedEventArgs e) => ShowDocumentInfo();

        private void ToolsNumbering_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Modify)) return;

            var mode = new ToolField("Mode", ToolFieldKind.Combo,
                options: new[] { "Page X of N", "Bates number", "Custom header/footer" });
            var text = new ToolField("Text / prefix", ToolFieldKind.Text, value: "");
            var pos = new ToolField("Position", ToolFieldKind.Combo,
                options: Enum.GetNames(typeof(StampPosition)), value: nameof(StampPosition.BottomRight));
            var start = new ToolField("Start number", ToolFieldKind.Int, value: "1");
            var digits = new ToolField("Digits (0 = none)", ToolFieldKind.Int, value: "6");

            if (!ShowToolForm("Add Numbering / Bates / Header", new[] { mode, text, pos, start, digits }, "Apply"))
                return;

            string template = mode.Value switch
            {
                "Bates number" => (text.Value ?? "") + "{n}",
                "Custom header/footer" => text.Value ?? "",
                _ => "Page {page} of {total}",
            };
            var opts = new StampOptions
            {
                Template = template,
                Position = (StampPosition)Enum.Parse(typeof(StampPosition), pos.Value),
                StartNumber = ParseInt(start.Value, 1),
                DigitCount = Math.Max(0, ParseInt(digits.Value, 0)),
            };

            RunFileTransform("Applying numbering…", src =>
            {
                var outPath = App.MakeTempFile("numbered", _s.Id);
                BatesNumberingService.StampFile(src, outPath, opts);
                return outPath;
            }, "Numbering applied.");
        }

        private void ToolsWatermark_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Modify)) return;

            var text = new ToolField("Watermark text", ToolFieldKind.Text, value: "CONFIDENTIAL");
            var pos = new ToolField("Position", ToolFieldKind.Combo,
                options: Enum.GetNames(typeof(WatermarkPosition)), value: nameof(WatermarkPosition.Tiled));
            var opacity = new ToolField("Opacity (%)", ToolFieldKind.Int, value: "30");
            var fontSize = new ToolField("Font size", ToolFieldKind.Int, value: "48");
            var rotation = new ToolField("Rotation (°)", ToolFieldKind.Int, value: "45");
            var addImage = new ToolField("Also stamp an image / logo…", ToolFieldKind.Check, isChecked: false);

            if (!ShowToolForm("Watermark / Stamp", new[] { text, pos, opacity, fontSize, rotation, addImage }, "Apply",
                    note: "Stamps a semi-transparent text watermark across the pages. Optionally add an image " +
                          "or logo stamp too. Applies to the working copy — use Save As to write it out."))
                return;

            string? imagePath = null;
            if (addImage.Checked)
            {
                var ofd = new OpenFileDialog
                {
                    Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
                    Title = "Choose an image to stamp",
                };
                SeedPickerFolder(ofd, Scalpel.Services.LastFolders.Stamp);
                if (ofd.ShowDialog(this) == true)
                {
                    imagePath = ofd.FileName;
                    RememberPickerFolder(Scalpel.Services.LastFolders.Stamp, ofd.FileName);
                }
            }

            if (string.IsNullOrWhiteSpace(text.Value) && string.IsNullOrEmpty(imagePath))
            {
                ScalpelDialog.Show(this, "Enter watermark text or choose an image to stamp.");
                return;
            }

            var opts = new WatermarkOptions
            {
                Text = string.IsNullOrWhiteSpace(text.Value) ? null : text.Value,
                Position = (WatermarkPosition)Enum.Parse(typeof(WatermarkPosition), pos.Value),
                Opacity = Math.Max(0, Math.Min(100, ParseInt(opacity.Value, 30))) / 100.0,
                FontSize = Math.Max(1, ParseInt(fontSize.Value, 48)),
                RotationDegrees = ParseInt(rotation.Value, 45),
                ImagePath = imagePath,
            };

            RunFileTransform("Applying watermark…", src =>
            {
                var outPath = App.MakeTempFile("watermarked", _s.Id);
                WatermarkService.ApplyFile(src, outPath, opts);
                return outPath;
            }, "Watermark applied.");
        }

        private void ToolsTransform_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Modify)) return;

            var rotate = new ToolField(Loc("Str_Tf_Rotate"), ToolFieldKind.Combo,
                options: new[] { "0°", "90° CW", "180°", "270° CW" }, value: "0°");
            var fine = new ToolField(Loc("Str_Tf_FineAngle"), ToolFieldKind.Int, value: "0");
            var scale = new ToolField(Loc("Str_Tf_Scale"), ToolFieldKind.Int, value: "100");
            var flipH = new ToolField(Loc("Str_Tf_FlipH"), ToolFieldKind.Check, isChecked: false);
            var flipV = new ToolField(Loc("Str_Tf_FlipV"), ToolFieldKind.Check, isChecked: false);
            var resize = new ToolField(Loc("Str_Tf_ResizePage"), ToolFieldKind.Check, isChecked: true);
            var range = new ToolField(Loc("Str_Tf_Range"), ToolFieldKind.Text, value: "");

            if (!ShowToolForm(Loc("Str_Tool_Transform"),
                    new[] { rotate, fine, scale, flipH, flipV, resize, range }, Loc("Str_Tf_Apply"),
                    note: Loc("Str_Tf_Note")))
                return;

            int turns = rotate.Value switch
            {
                "90° CW" => 1,
                "180°" => 2,
                "270° CW" => 3,
                _ => 0,
            };
            double fineAngle = Math.Max(-45, Math.Min(45, ParseInt(fine.Value, 0)));
            double scaleFactor = Math.Max(10, Math.Min(400, ParseInt(scale.Value, 100))) / 100.0;
            var (fromPage, toPage) = ParsePageRange(range.Value);

            var opts = new TransformOptions
            {
                QuarterTurns = turns,
                FineAngleDegrees = fineAngle,
                Scale = scaleFactor,
                FlipHorizontal = flipH.Checked,
                FlipVertical = flipV.Checked,
                ResizePage = resize.Checked,
                FromPage = fromPage,
                ToPage = toPage,
            };

            if (turns == 0 && Math.Abs(fineAngle) < 0.001 && Math.Abs(scaleFactor - 1.0) < 0.001
                && !flipH.Checked && !flipV.Checked)
            {
                ScalpelDialog.Show(this, Loc("Str_Tf_NothingToDo"));
                return;
            }

            RunFileTransform(Loc("Str_Tf_Working"), src =>
            {
                var outPath = App.MakeTempFile("transformed", _s.Id);
                TransformService.ApplyFile(src, outPath, opts);
                return outPath;
            }, Loc("Str_Tf_Done"));
        }

        /// <summary>Parses a "from-to" / "from" page range string into 1-based inclusive bounds
        /// (null on either side = open-ended). Blank or unparseable = full document.</summary>
        private static (int? from, int? to) ParsePageRange(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return (null, null);
            var parts = s!.Split(new[] { '-', '–', ':' }, 2);
            int? from = int.TryParse(parts[0].Trim(), out int a) && a > 0 ? a : (int?)null;
            int? to = parts.Length > 1 && int.TryParse(parts[1].Trim(), out int b) && b > 0 ? b : (int?)null;
            return (from, to);
        }

        private void ToolsProtect_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            // Writes a copy with the reader's own permissions in place of the author's.
            if (!EnsureUnrestrictedForWriteOut()) return;

            var pw = new ToolField("Password", ToolFieldKind.Password);
            var confirm = new ToolField("Confirm password", ToolFieldKind.Password);
            var allowPrint = new ToolField("Allow printing", ToolFieldKind.Check, isChecked: true);
            var allowCopy = new ToolField("Allow copying text", ToolFieldKind.Check, isChecked: true);

            if (!ShowToolForm("Password Protect PDF", new[] { pw, confirm, allowPrint, allowCopy }, "Protect"))
                return;

            if (string.IsNullOrEmpty(pw.Value))
            {
                ScalpelDialog.Show(this, "Password cannot be empty.");
                return;
            }
            if (pw.Value != confirm.Value)
            {
                ScalpelDialog.Show(this, "Passwords do not match.");
                return;
            }

            var dlg = new SaveFileDialog { Filter = "PDF files|*.pdf", Title = "Save protected PDF as",
                                           CheckFileExists = false, CheckPathExists = true };
            if (!string.IsNullOrEmpty(_originalFile))
                dlg.FileName = System.IO.Path.GetFileNameWithoutExtension(_originalFile) + "-protected.pdf";
            if (dlg.ShowDialog(this) != true) return;
            // Guarantee the extension: these dialogs have no AddExtension, so a typed name
            // with no ".pdf" was saved without one and would not reopen in Scalpel.
            dlg.FileName = ChosenPath(dlg, "pdf");

            try
            {
                string src = BuildWorkingSourceFile();
                PdfEncryptionService.Protect(src, dlg.FileName, new EncryptionOptions
                {
                    UserPassword = pw.Value,
                    AllowPrint = allowPrint.Checked,
                    AllowCopy = allowCopy.Checked,
                });
                SetStatus($"Saved password-protected copy to {System.IO.Path.GetFileName(dlg.FileName)}");
                ScalpelDialog.Show(this, "Saved a password-protected copy. Keep your password safe — it cannot be recovered.");
            }
            catch (Exception ex)
            {
                ScalpelDialog.Show(this, $"Could not protect the PDF:\n{ex.Message}", "Scalpel",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void ToolsSign_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!EnsureUnrestrictedForWriteOut()) return;   // writes an unprotected signed copy

            // 1) Choose the certificate source: a .pfx/.p12 file, or the Windows certificate store
            //    (the latter only offered when the store is available — i.e. on Windows).
            bool storeAvailable = Scalpel.Services.Signing.WindowsCertificateStore.IsAvailable;
            string fileOpt = Loc("Str_Sign_SourceFile");
            string storeOpt = Loc("Str_Sign_SourceStore");
            var sourceField = new ToolField(Loc("Str_Sign_Source"), ToolFieldKind.Combo,
                value: fileOpt,
                options: storeAvailable ? new[] { fileOpt, storeOpt } : new[] { fileOpt });
            var timestampField = new ToolField(Loc("Str_Sign_Timestamp"), ToolFieldKind.Check, isChecked: false);
            string visOff = Loc("Str_Sign_VisOff");
            string visBR = Loc("Str_Sign_VisBR"), visBL = Loc("Str_Sign_VisBL"),
                   visTR = Loc("Str_Sign_VisTR"), visTL = Loc("Str_Sign_VisTL");
            var visibleField = new ToolField(Loc("Str_Sign_Visible"), ToolFieldKind.Combo, value: visOff,
                options: new[] { visOff, visBR, visBL, visTR, visTL });
            var reasonField = new ToolField(Loc("Str_Sign_Reason"), ToolFieldKind.Text);
            var ltvField = new ToolField(Loc("Str_Sign_Ltv"), ToolFieldKind.Check, isChecked: false);
            if (!ShowToolForm(Loc("Str_Tool_Sign"),
                    new[] { sourceField, timestampField, visibleField, reasonField, ltvField }, Loc("Str_Sign_Continue"),
                    note: Loc("Str_Sign_Note")))
                return;

            var opts = new Scalpel.Services.CertSignOptions
            {
                // Optional RFC-3161 trusted timestamp (PAdES-T). Uses the configured TSA URL or a default.
                Timestamp = timestampField.Checked,
                TimestampUrl = App.GetSetting("SignTimestampUrl"),
                // Optional visible signature: a captioned box in a chosen corner of the first page.
                Visible = visibleField.Value == visBR ? Scalpel.Services.CertVisiblePosition.BottomRight
                        : visibleField.Value == visBL ? Scalpel.Services.CertVisiblePosition.BottomLeft
                        : visibleField.Value == visTR ? Scalpel.Services.CertVisiblePosition.TopRight
                        : visibleField.Value == visTL ? Scalpel.Services.CertVisiblePosition.TopLeft
                        : Scalpel.Services.CertVisiblePosition.Off,
                Reason = reasonField.Value,
                Ltv = ltvField.Checked,
            };

            // 2) Acquire the signer — either a selected store certificate (+chain) or a .pfx path+password.
            if (storeAvailable && sourceField.Value == storeOpt)
            {
                var certs = Scalpel.Services.Signing.WindowsCertificateStore.ListSigningCertificates();
                if (certs.Count == 0) { ScalpelDialog.Show(this, Loc("Str_Sign_NoCerts")); return; }
                var labels = certs.Select(Scalpel.Services.Signing.WindowsCertificateStore.Describe).ToArray();
                var certField = new ToolField(Loc("Str_Sign_CertLabel"), ToolFieldKind.Combo,
                    value: labels[0], options: labels);
                if (!ShowToolForm(Loc("Str_Tool_Sign"), new[] { certField }, Loc("Str_Sign_Apply"))) return;
                int idx = Array.IndexOf(labels, certField.Value);
                if (idx < 0) idx = 0;
                opts.StoreSigner = certs[idx];
                opts.StoreChain = Scalpel.Services.Signing.WindowsCertificateStore.BuildChain(certs[idx]);
            }
            else
            {
                var ofd = new OpenFileDialog
                {
                    Filter = "Certificate files|*.pfx;*.p12|All files|*.*",
                    Title = Loc("Str_Sign_PickCert"),
                };
                SeedPickerFolder(ofd, Scalpel.Services.LastFolders.Certificate);
                if (ofd.ShowDialog(this) != true) return;
                RememberPickerFolder(Scalpel.Services.LastFolders.Certificate, ofd.FileName);
                var pw = new ToolField(Loc("Str_Sign_Password"), ToolFieldKind.Password);
                if (!ShowToolForm(Loc("Str_Tool_Sign"), new[] { pw }, Loc("Str_Sign_Apply"))) return;
                opts.PfxPath = ofd.FileName; opts.PfxPassword = pw.Value;
            }

            // 3) Choose where to write the signed copy.
            var dlg = new SaveFileDialog
            {
                Filter = "PDF files|*.pdf", Title = Loc("Str_Sign_SaveAs"),
                CheckFileExists = false, CheckPathExists = true,
            };
            if (!string.IsNullOrEmpty(_originalFile))
                dlg.FileName = System.IO.Path.GetFileNameWithoutExtension(_originalFile) + "-signed.pdf";
            if (dlg.ShowDialog(this) != true) return;
            // Guarantee the extension: these dialogs have no AddExtension, so a typed name
            // with no ".pdf" was saved without one and would not reopen in Scalpel.
            opts.OutputPath = ChosenPath(dlg, "pdf");

            // The "do" half is shared with the Fill and sign wizard's certificate path. Ruling R3:
            // the caller holds _longOps, never the do method.
            var session = _s;
            string? error;
            using (_longOps.Begin())
                error = await SignWithCertificateAsync(opts, session);

            if (error is null)
                ScalpelDialog.Show(this, Loc("Str_Sign_DoneMsg"));
            else
                ScalpelDialog.Show(this, $"{Loc("Str_Sign_Failed")}:\n{error}", "Scalpel",
                    MessageBoxButton.OK, MessageBoxImage.Error);
        }

        /// <summary>
        /// The "do" half of certificate signing (ToolsSign_Click and the Fill and sign wizard's
        /// certificate path): writes a digitally signed copy of <paramref name="s"/>'s document, with
        /// its pending marks and form values burned in, to <see cref="CertSignOptions.OutputPath"/>.
        /// Returns null on success, else the error to show. Shows no dialog and never takes
        /// <c>_longOps</c> (ruling R3: the caller does). <paramref name="s"/> must be the active
        /// session when this is called (the working copy is built from it before the first await).
        /// </summary>
        private async Task<string?> SignWithCertificateAsync(Scalpel.Services.CertSignOptions opts, DocumentSession s)
        {
            if (s.Doc is null || !ReferenceEquals(s, _s)) return Loc("Str_Dlg_OpenPdfFirst");
            // The signed copy is unprotected: a restricted document needs the owner password first
            // (the callers offer it; this only refuses).
            if (PdfPermissions.WriteOutNeedsUnlock(s.Permissions)) return Loc("Str_Perm_Restricted");
            if (string.IsNullOrWhiteSpace(opts.OutputPath)) return Loc("Str_Sign_Failed");
            if (opts.StoreSigner is null && string.IsNullOrEmpty(opts.PfxPath)) return Loc("Str_Sign_PickCert");

            string output = opts.OutputPath;
            string? src = null;
            try
            {
                SetStatus(Loc("Str_Sign_Working"));
                // Built on the UI thread from the live document, before the first await.
                src = BuildWorkingSourceFile(s.Id);
                string input = src;
                Scalpel.Services.SignatureAppearance? appearance = null;
                if (opts.Visible != Scalpel.Services.CertVisiblePosition.Off && s.Doc.PageCount > 0)
                {
                    var p0 = s.Doc.Pages[0];
                    appearance = Scalpel.Services.CertSignOptions.AppearanceFor(
                        opts.Visible, p0.Width.Point, p0.Height.Point, opts.Reason);
                }
                string ltvStatus = Loc("Str_Sign_LtvWorking");

                // Sign the already-saved bytes by appending an incremental update - the document is
                // NOT re-serialized, so the signed /ByteRange stays valid. Written straight to the
                // output path (never adopted as the working copy, which would re-save it).
                await Task.Run(() =>
                {
                    Scalpel.Services.ITimestampClient? timestamp = opts.Timestamp
                        ? new Scalpel.Services.Signing.HttpTimestampClient(opts.TimestampUrl)
                        : null;
                    if (opts.StoreSigner is not null)
                        PdfSigningService.SignFileWithCertificate(input, output, opts.StoreSigner, opts.StoreChain, timestamp, appearance);
                    else
                        PdfSigningService.SignFile(input, output, opts.PfxPath!, opts.PfxPassword, timestamp, appearance);

                    // Optional long-term validation: append a DSS with the chain + any reachable CRLs.
                    if (opts.Ltv)
                    {
                        Dispatcher.BeginInvoke(new Action(() => SetStatus(ltvStatus)));
                        var ltvCerts = opts.StoreSigner is not null
                            ? new[] { opts.StoreSigner }.Concat(opts.StoreChain
                                ?? Array.Empty<System.Security.Cryptography.X509Certificates.X509Certificate2>()).ToArray()
                            : PdfSigningService.LoadCertificates(opts.PfxPath!, opts.PfxPassword);
                        var crls = Scalpel.Services.Signing.RevocationCollector.CollectCrls(ltvCerts);
                        byte[] signedBytes = System.IO.File.ReadAllBytes(output);
                        byte[] withDss = PdfSigningService.AddDss(signedBytes, ltvCerts, crls);
                        System.IO.File.WriteAllBytes(output, withDss);
                    }
                });

                SetStatus(string.Format(Loc("Str_Sign_Done"), System.IO.Path.GetFileName(output)));
                Scalpel.Services.Logger.Info("Tools", "sign.cert.success", "Signed copy written",
                    new { file = System.IO.Path.GetFileName(output), visible = opts.Visible.ToString(), ltv = opts.Ltv, timestamp = opts.Timestamp });
                return null;
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "sign.fail", ex.Message, ex);
                SetStatus(Loc("Str_Sign_Failed"));
                return ex.Message;
            }
            finally
            {
                // The burned copy was only the signing input: gone once signing is over, success or
                // not (never the file the session works from).
                if (src is not null && !Scalpel.Services.DocumentPath.Same(src, s.WorkingPath)) App.ReleaseTempFile(src);
            }
        }

        private void ToolsSanitize_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Modify)) return;
            if (ScalpelDialog.Show(this,
                    "Remove document metadata (author, title, subject, keywords, and hidden XMP data)?\n\nThis applies to the working copy; use Save As to write it out.",
                    "Remove Metadata", MessageBoxButton.OKCancel, MessageBoxImage.None) != MessageBoxResult.OK)
                return;

            RunFileTransform("Removing metadata…", src =>
            {
                var outPath = App.MakeTempFile("sanitized", _s.Id);
                MetadataSanitizer.SanitizeFile(src, outPath);
                return outPath;
            }, "Metadata removed.");
        }

        private async void ToolsCompress_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Modify)) return;

            var quality = new ToolField("Strength", ToolFieldKind.Combo,
                options: new[] { "Low (best quality)", "Medium", "High (smallest file)" }, value: "Medium");
            if (!ShowToolForm("Compress PDF", new[] { quality }, "Compress",
                    note: "Best for scanned or photo-heavy PDFs. Each page becomes an image, so a mostly-text " +
                          "document may not shrink — and can even get larger."))
                return;

            CompressionOptions opts = quality.Value switch
            {
                "Low (best quality)" => CompressionOptions.Low,
                "High (smallest file)" => CompressionOptions.High,
                _ => CompressionOptions.Medium,
            };

            // Pinned before the first await: the result must land back in the document that
            // started the compression even though tab switching is refused for the whole run.
            // Ruling R3: the caller holds _longOps, never the do method.
            var session = _s;
            CompressResult result;
            using (_longOps.Begin())
                result = await CompressSessionAsync(session, opts);

            if (result.Outcome == CompressOutcome.Failed)
                ScalpelDialog.Show(this, $"{Loc("Str_Shrink_Status_Failed")}:\n{result.Error}", "Scalpel",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            else if (result.Outcome == CompressOutcome.NotSmaller)
                // Ruling R15: information, not a failure - the document was left as it was.
                ScalpelDialog.Show(this, string.Format(Loc("Str_Shrink_Grew"), FmtSize(result.Before), FmtSize(result.After)));
        }

        /// <summary>What a compression did (see <see cref="CompressSessionAsync"/>).</summary>
        private enum CompressOutcome
        {
            /// <summary>The result replaced the working copy.</summary>
            Applied,
            /// <summary>The result was larger than the document, so it was thrown away (ruling R15).</summary>
            NotSmaller,
            /// <summary>It did not work; <see cref="CompressResult.Error"/> says why.</summary>
            Failed,
        }

        /// <param name="Before">The document's working copy size when the compression started (what the user was shown).</param>
        /// <param name="After">The compressed size (0 when it failed).</param>
        private sealed record CompressResult(CompressOutcome Outcome, long Before, long After, string? Error = null);

        /// <summary>
        /// The "do" half of compression (ToolsCompress_Click and the Make it smaller wizard):
        /// rasterizes <paramref name="s"/>'s document (pending marks and form values burned in) at
        /// <paramref name="opts"/>. A result no larger than the document is adopted as its working
        /// copy (AdoptTransformedFile: the document changes, the user's file is untouched until
        /// Save, no undo); a larger one is thrown away and the document stays as it was, not dirty
        /// (ruling R15, <see cref="CompressionEstimate.Check"/>), and an empty one is a failure. "Before" is the working
        /// copy's size, the size the user is shown, in both paths. Shows no dialog and never takes
        /// <c>_longOps</c> (ruling R3: the caller does). <paramref name="s"/> must be the active
        /// session when this is called (the working copy is built from it before the first
        /// await). A cancelled <paramref name="ct"/> stops between pages, leaves the document
        /// unchanged and throws <see cref="OperationCanceledException"/>.
        /// </summary>
        private async Task<CompressResult> CompressSessionAsync(DocumentSession s, CompressionOptions opts,
            System.Threading.CancellationToken ct = default)
        {
            if (s.Doc is null || s.WorkingPath is null) return new(CompressOutcome.Failed, 0, 0, Loc("Str_Dlg_OpenPdfFirst"));
            if (!ReferenceEquals(s, _s)) return new(CompressOutcome.Failed, 0, 0, Loc("Str_Shrink_NotActive"));
            // The callers offer the owner password first (RequirePermission); this only refuses.
            if (!PdfPermissions.IsAllowed(s.Permissions, PdfPermissionSet.Modify))
                return new(CompressOutcome.Failed, 0, 0, Loc("Str_Perm_Restricted"));

            // Whole flow inside one try so any managed failure (building the working copy, the
            // native rasterization, or adopting the result) comes back as the error instead of crashing.
            long before = SafeLen(s.WorkingPath);
            string outPath = App.MakeTempFile("compressed", s.Id);
            string? src = null;
            SetStatus(Loc("Str_Shrink_Status_Working"));
            try
            {
                src = BuildWorkingSourceFile(s.Id);
                string source = src;
                await Task.Run(() =>
                {
                    using var rasterizer = new DocnetPageRasterizer(source, 2200);
                    IPageRasterizer pages = ct.CanBeCanceled ? new CancellablePageRasterizer(rasterizer, ct) : rasterizer;
                    PdfCompressionService.Compress(pages, opts, outPath);
                }, ct);
                // Finished: a Cancel that came after the last page is too late; the result stands.
                long after = SafeLen(outPath);
                var check = CompressionEstimate.Check(before, after);
                // An empty result is a broken run: the normal failure path below (temps released,
                // the document unchanged, the error shown).
                if (check == CompressionCheck.Empty)
                    throw new InvalidOperationException(Loc("Str_Shrink_EmptyOutput"));
                if (check == CompressionCheck.Larger)
                {
                    App.ReleaseTempFile(outPath);
                    App.ReleaseTempFile(src);
                    Scalpel.Services.Logger.Info("Tools", "compress.not_smaller", "Compression result was larger; the document is unchanged",
                        new { before, after });
                    if (ReferenceEquals(s, _s)) SetStatus(string.Format(Loc("Str_Shrink_Grew"), FmtSize(before), FmtSize(after)));
                    return new(CompressOutcome.NotSmaller, before, after);
                }
                AdoptTransformedFile(s, outPath,
                    string.Format(Loc("Str_Shrink_Status_Done"), FmtSize(before), FmtSize(after), Pct(before, after)));
                return new(CompressOutcome.Applied, before, after);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Scalpel.Services.Logger.Info("Tools", "compress.cancelled", "Compression cancelled; the document is unchanged");
                App.ReleaseTempFile(outPath);
                App.ReleaseTempFile(src);
                if (ReferenceEquals(s, _s)) SetStatus(Loc("Str_Shrink_Cancelled"));
                throw;
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "compress.fail", ex.Message, ex);
                // Never a file the session already works from (a failure late inside the adopt).
                foreach (var temp in new[] { outPath, src })
                    if (temp is not null && !Scalpel.Services.DocumentPath.Same(temp, s.WorkingPath)) App.ReleaseTempFile(temp);
                SetStatus(Loc("Str_Shrink_Status_Failed"));
                return new(CompressOutcome.Failed, before, 0, ex.Message);
            }
        }

        private async Task<(string exe, string tessdata, string lang)?> EnsureOcrReady()
        {
            string lang = App.GetSetting("OcrLanguage") ?? "eng";
            bool best = App.GetSetting("OcrHighQuality") == "1";

            string? exe = OcrAssets.FindTesseractExe();
            if (exe is null)
            {
                ScalpelDialog.Show(this,
                    "OCR needs the free Tesseract engine, which isn't installed.\n\nInstall it from https://github.com/UB-Mannheim/tesseract (or place tesseract.exe in %LOCALAPPDATA%\\Scalpel\\ocr) and try again.",
                    "OCR Engine Needed", MessageBoxButton.OK, MessageBoxImage.None);
                return null;
            }
            var codes = OcrAssets.SplitLanguages(lang);
            if (codes.Length == 0) codes = new[] { "eng" };
            var absent = codes.Where(c => !OcrAssets.HasLanguage(c, best)).ToList();
            if (absent.Count > 0)
            {
                string names = string.Join(", ", absent);
                if (ScalpelDialog.Show(this,
                        $"Download the '{names}' OCR language data{(best ? " (high quality)" : "")} once into %LOCALAPPDATA%\\Scalpel\\ocr?\n\nThis is a one-time local download; everything stays on your machine.",
                        "Download OCR Data", MessageBoxButton.OKCancel, MessageBoxImage.None) != MessageBoxResult.OK)
                    return null;
                SetStatus("Downloading OCR language data…");
                var failed = new List<string>();
                foreach (var c in absent)
                {
                    string code = c;
                    if (!await Task.Run(() => OcrAssets.DownloadLanguage(code, best))) failed.Add(code);
                }
                if (failed.Count > 0)
                {
                    ShowToast(string.Format(Loc("Str_Ocr_LangMissing"), string.Join(", ", failed)));
                    return null;
                }
            }
            string tessdata = OcrAssets.ResolveTessdataDirFor(codes, best);
            var missing = OcrAssets.MissingLanguages(tessdata, codes);
            if (missing.Count > 0)
            {
                ShowToast(string.Format(Loc("Str_Ocr_LangMissing"), string.Join(", ", missing)));
                return null;
            }
            return (exe, tessdata, string.Join("+", codes));
        }

        // Cancels the in-progress OCR run; null when none is running.
        private System.Threading.CancellationTokenSource? _ocrCts;

        // Cancel button on the OCR progress overlay (also reachable via Esc — see OnPreviewKeyDown).
        private void OcrProgressCancel_Click(object sender, RoutedEventArgs e) => _ocrCts?.Cancel();

        private async void ToolsOcr_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Modify)) return;

            // Pinned before the first await (including the OCR-data download EnsureOcrReady may
            // run): the result must land back in the document that started OCR even though tab
            // switching is refused for the whole run.
            var session = _s;
            using var op = _longOps.Begin();

            var r = await EnsureOcrReady(); if (r is null) return;

            // Whole flow inside one try so any managed failure (building the working copy, the
            // native rasterization/OCR, or adopting the result) shows a dialog instead of crashing.
            string outPath = App.MakeTempFile("ocr", session.Id);
            _ocrCts = new System.Threading.CancellationTokenSource();
            var token = _ocrCts.Token;
            OcrProgressText.Text = Loc("Str_Ocr_Progress_Starting");
            OcrProgressOverlay.Visibility = Visibility.Visible;
            SetStatus("Running OCR — making text searchable…");
            try
            {
                string src = BuildWorkingSourceFile(session.Id);
                await Task.Run(() =>
                {
                    using var rasterizer = new DocnetPageRasterizer(src, 2000);
                    var engine = new TesseractCliOcrEngine(r.Value.exe, r.Value.tessdata, r.Value.lang);
                    OcrService.MakeSearchable(rasterizer, engine, outPath,
                        onProgress: (cur, total) => Dispatcher.BeginInvoke((Action)(() =>
                            OcrProgressText.Text = string.Format(Loc("Str_Ocr_Progress_Page"), cur, total))),
                        cancel: token);
                }, token);
                OcrProgressOverlay.Visibility = Visibility.Collapsed;
                AdoptTransformedFile(session, outPath, "OCR complete — the document text is now selectable and searchable.");
            }
            catch (OperationCanceledException)
            {
                OcrProgressOverlay.Visibility = Visibility.Collapsed;
                SetStatus("OCR cancelled");
                try { System.IO.File.Delete(outPath); } catch { }
            }
            catch (Exception ex)
            {
                OcrProgressOverlay.Visibility = Visibility.Collapsed;
                Scalpel.Services.Logger.Error("Tools", "ocr.fail", ex.Message, ex);
                SetStatus("OCR failed");
                ScalpelDialog.Show(this, $"OCR failed:\n{ex.Message}", "Scalpel",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _ocrCts?.Dispose();
                _ocrCts = null;
            }
        }

        private void ToolsOcrLanguage_Click(object sender, RoutedEventArgs e)
        {
            string curLang = App.GetSetting("OcrLanguage") ?? "eng";
            bool curBest = App.GetSetting("OcrHighQuality") == "1";
            string curName = OcrAssets.Languages.FirstOrDefault(l => l.Code == curLang).Name ?? "English";

            var lang = new ToolField(Loc("Str_Ocr_LangLabel"), ToolFieldKind.Combo,
                value: curName, options: OcrAssets.Languages.Select(l => l.Name).ToArray());
            string fast = Loc("Str_Ocr_QualityFast"), bestL = Loc("Str_Ocr_QualityBest");
            var qual = new ToolField(Loc("Str_Ocr_QualityLabel"), ToolFieldKind.Combo,
                value: curBest ? bestL : fast, options: new[] { fast, bestL });

            if (!ShowToolForm(Loc("Str_Tool_OcrLanguage"), new[] { lang, qual }, Loc("Str_DocInfo_Save"))) return;

            string code = OcrAssets.Languages.FirstOrDefault(l => l.Name == lang.Value).Code ?? "eng";
            App.SetSetting("OcrLanguage", code);
            App.SetSetting("OcrHighQuality", qual.Value == bestL ? "1" : "0");
            SetStatus(Loc("Str_Ocr_LangSaved"));
        }

        private async void ToolsOcrPageToClipboard_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Extract)) return;

            // Every selected page, in page order - a multi-page selection in the Pages panel now
            // recognises the whole selection instead of only the page that happens to be current.
            // Captured, along with the session, before the first await: EnsureOcrReady can itself
            // await a tessdata download, during which a tab switch must not repoint this OCR run at
            // a different document or a stale selection.
            var session = _s;
            using var op = _longOps.Begin();
            var pages = PageList.SelectedItems.Count > 1
                ? [.. PageList.SelectedItems.Cast<object>()
                        .Select(o => PageList.Items.IndexOf(o))
                        .Where(i => i >= 0)
                        .OrderBy(i => i)]
                : new System.Collections.Generic.List<int> { System.Math.Max(0, PageList.SelectedIndex) };
            if (pages.Count == 0) return;

            var r = await EnsureOcrReady(); if (r is null) return;

            SetStatus("Running OCR…");
            try
            {
                var src = App.MakeTempFile("ocrclip", session.Id); Scalpel.Services.PdfSaveGuard.Save(session.Doc!, src);
                var progress = new Progress<int>(done =>
                    SetStatus(string.Format(Loc("Str_Ocr_Progress_Page"), done, pages.Count)));
                string text = await Task.Run(() =>
                {
                    using var rast = new DocnetPageRasterizer(src, 2000);
                    var engine = new TesseractCliOcrEngine(r.Value.exe, r.Value.tessdata, r.Value.lang);
                    var parts = new System.Collections.Generic.List<string>();
                    for (int i = 0; i < pages.Count; i++)
                    {
                        ((IProgress<int>)progress).Report(i + 1);
                        var raster = rast.RenderPage(pages[i]);
                        var (wPt, hPt) = rast.PageSizePt(pages[i]);
                        var ocr = engine.Recognize(raster.ImageBytes, wPt, hPt);
                        var pageText = OcrTextJoiner.Join(ocr.Words);
                        if (!string.IsNullOrWhiteSpace(pageText)) parts.Add(pageText);
                    }
                    return string.Join(Environment.NewLine + Environment.NewLine, parts);
                });
                if (string.IsNullOrWhiteSpace(text))
                {
                    SetStatus(pages.Count > 1 ? "No text recognized on those pages"
                                              : "No text recognized on this page");
                    return;
                }
                await SetClipboardTextAsync(text);
                SetStatus(Loc("Str_Ocr_Copied"));
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "ocr.clip.fail", ex.Message, ex);
                ScalpelDialog.Show(this, $"OCR failed:\n{ex.Message}", "Scalpel", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ── OCR region: drag a rectangle, OCR just that area to the clipboard ──────────────────
        private bool _ocrRegionArmed;
        private int _ocrRegionPage;

        private void ToolsOcrRegion_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Extract)) return;
            _ocrRegionArmed = true;
            Mouse.OverrideCursor = Cursors.Cross;
            SetStatus(Loc("Str_Ocr_RegionArmed"));
        }

        /// <summary>
        /// Mouse-up commit of an armed OCR-region drag. <paramref name="canvasRect"/> is in the page's
        /// canvas space; it is mapped to native page fractions (rotation-aware via <c>CanvasToPdfRect</c>)
        /// and OCR'd off-thread, with the recognized text placed on the clipboard.
        /// </summary>
        private async void FinishOcrRegion(int pageIdx, Rect canvasRect, double dragW, double dragH)
        {
            _ocrRegionArmed = false;
            Mouse.OverrideCursor = null;
            if (dragW < 8 || dragH < 8) { SetStatus(Loc("Str_Ocr_RegionTooSmall")); return; }
            if (!RequirePermission(PdfPermissionSet.Extract)) return;   // armed on another tab
            if (_doc is null || pageIdx < 0 || pageIdx >= _doc.PageCount) return;
            if (!_renderDims.TryGetValue(pageIdx, out var dims)) return;

            // Pinned before the first await: the region OCR must stay bound to the document (and
            // its rotation/page geometry) that was on screen when the drag was made, even though
            // EnsureOcrReady's possible tessdata download would otherwise let a tab switch happen.
            var session = _s;
            using var op = _longOps.Begin();

            var r = await EnsureOcrReady(); if (r is null) return;

            session.PageRotations.TryGetValue(pageIdx, out int rot);
            var page = session.Doc!.Pages[pageIdx];
            double pdfW = page.Width.Point, pdfH = page.Height.Point;
            var (x1, y1, x2, y2) = CanvasToPdfRect(canvasRect, pdfW, pdfH, dims.w, dims.h, rot);
            // Native top-left-origin fractions (PDF y is bottom-up; the raster is top-down).
            double fracX = x1 / pdfW;
            double fracW = (x2 - x1) / pdfW;
            double fracY = (pdfH - y2) / pdfH;
            double fracH = (y2 - y1) / pdfH;

            SetStatus("Running OCR…");
            try
            {
                var src = App.MakeTempFile("ocrregion", session.Id); Scalpel.Services.PdfSaveGuard.Save(session.Doc!, src);
                string text = await Task.Run(() =>
                {
                    using var rast = new DocnetPageRasterizer(src, 3000);
                    var engine = new TesseractCliOcrEngine(r.Value.exe, r.Value.tessdata, r.Value.lang);
                    return OcrService.RecognizeRegionText(rast, engine, pageIdx, fracX, fracY, fracW, fracH, rot);
                });
                if (string.IsNullOrWhiteSpace(text)) { SetStatus(Loc("Str_Ocr_RegionEmpty")); return; }
                await SetClipboardTextAsync(text);
                SetStatus(Loc("Str_Ocr_Copied"));
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "ocr.region.fail", ex.Message, ex);
                ScalpelDialog.Show(this, $"OCR failed:\n{ex.Message}", "Scalpel", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void ToolsOcrExtractText_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Extract)) return;

            // Pinned before the first await: extraction must read the document that was open when
            // the user invoked it, even though EnsureOcrReady's possible tessdata download would
            // otherwise let a tab switch happen first.
            var session = _s;
            using var op = _longOps.Begin();

            var r = await EnsureOcrReady(); if (r is null) return;
            var dlg = new SaveFileDialog { Filter = "Text|*.txt|Markdown|*.md", FileName = "extracted-text.txt" };
            if (dlg.ShowDialog() != true) return;
            // Two formats are on offer here, so the chosen filter decides the extension and a name
            // that already carries one is left alone - forcing .txt would rename "notes.md".
            string outPath = ChosenPath(dlg, dlg.FilterIndex == 2 ? "md" : "txt", requireExtension: false);
            bool md = outPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase);
            try
            {
                var src = App.MakeTempFile("ocrtxt", session.Id); Scalpel.Services.PdfSaveGuard.Save(session.Doc!, src);
                await Task.Run(() =>
                {
                    using var rast = new DocnetPageRasterizer(src, 2000);
                    var engine = new TesseractCliOcrEngine(r.Value.exe, r.Value.tessdata, r.Value.lang);
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < rast.PageCount; i++)
                    {
                        Dispatcher.Invoke(() => SetStatus($"OCR page {i + 1} of {rast.PageCount}…"));
                        var raster = rast.RenderPage(i);
                        var (wPt, hPt) = rast.PageSizePt(i);
                        var text = OcrTextJoiner.Join(engine.Recognize(raster.ImageBytes, wPt, hPt).Words);
                        if (md) sb.Append("## Page ").Append(i + 1).Append("\n\n");
                        sb.Append(text).Append("\n\n");
                    }
                    File.WriteAllText(outPath, sb.ToString().TrimEnd() + "\n");
                });
                SetStatus(Loc("Str_Ocr_ExtractDone"));
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "ocr.extract.fail", ex.Message, ex);
                ScalpelDialog.Show(this, $"OCR failed:\n{ex.Message}", "Scalpel", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// Tools > Comments: lists the notes a reviewer left in the PDF. Scalpel paints these
        /// annotations onto the page, but a sticky note only shows its icon, so the words
        /// themselves need somewhere to be read.
        /// </summary>
        private void ToolsComments_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            try
            {
                var comments = Scalpel.Services.PdfComments.Read(_doc!);
                if (comments.Count == 0)
                {
                    ScalpelDialog.Show(this, Loc("Str_Comments_None"), Loc("Str_Tool_Comments"));
                    return;
                }

                var editor = new CommentsWindow(this, comments, Loc);
                if (editor.ShowDialog() != true || editor.Result.Count == 0)
                {
                    SetStatus(string.Format(Loc("Str_Comments_Summary"), comments.Count));
                    return;
                }
                // Reading the notes is free; changing or deleting them is annotating.
                if (!RequirePermission(PdfPermissionSet.Annotate | PdfPermissionSet.Modify)) return;

                ApplyCommentEdits(editor.Result);
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "comments.fail", ex.Message, ex);
                ScalpelDialog.Show(this, ex.Message, Loc("Str_Tool_Comments"),
                                   MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// Writes accepted comment edits into the open document.
        /// <para>Deletions are handed to the service in one batch on purpose: removing an
        /// annotation shifts the index of every later one on that page, so applying them one call
        /// at a time would hit the wrong annotation after the first.</para>
        /// </summary>
        private void ApplyCommentEdits(
            IReadOnlyList<(Scalpel.Services.PdfComment Comment, string Text, string Author, bool Deleted)> edits)
        {
            PushDocUndo();

            int edited = 0;
            foreach (var change in edits.Where(c => !c.Deleted))
            {
                bool wrote = false;
                if (!string.Equals(change.Text, change.Comment.Contents, StringComparison.Ordinal))
                    wrote |= Scalpel.Services.PdfComments.UpdateContents(_doc!, change.Comment, change.Text);
                if (!string.Equals(change.Author, change.Comment.Author, StringComparison.Ordinal))
                    wrote |= Scalpel.Services.PdfComments.UpdateAuthor(_doc!, change.Comment, change.Author);
                if (wrote) edited++;
            }

            int removed = Scalpel.Services.PdfComments.Delete(
                _doc!, edits.Where(c => c.Deleted).Select(c => c.Comment));

            if (edited == 0 && removed == 0)
            {
                SetStatus(Loc("Str_Cmt_NoChange"));
                return;
            }

            MarkDirty(true);
            // The page raster carries the annotations, so it has to be redrawn for the edit to be
            // visible rather than only stored.
            SaveTempAndReload(keepAnnotations: true);
            SetStatus(string.Format(Loc("Str_Cmt_Applied"), edited, removed));
            Scalpel.Services.Logger.Info("Tools", "comments.edited", "Comments edited",
                                         new { edited, removed });
        }

        /// <summary>
        /// Tools > Preflight: checks the open document for the things that go wrong once it
        /// leaves this machine - pages other readers refuse, images that will print blurry,
        /// fonts the recipient does not have - and shows the findings.
        /// </summary>
        private void ToolsPreflight_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;

            // Preflight reads from disk, so make sure what is on disk matches what is on screen.
            CommitActiveTextBox();
            string target;
            try
            {
                target = App.MakeTempFile("preflight", _s.Id);
                WriteFormValuesToDocument();
                Scalpel.Services.PdfSaveGuard.Save(_doc!, target);
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "preflight.snapshot.fail", ex.Message, ex);
                ScalpelDialog.Show(this, string.Format(Loc("Str_Preflight_Failed"), ex.Message),
                                   Loc("Str_Tool_Preflight"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            Scalpel.Services.PreflightReport report;
            try
            {
                SetStatus(Loc("Str_Preflight_Running"));
                report = Scalpel.Services.PreflightService.Inspect(target);
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "preflight.fail", ex.Message, ex);
                ScalpelDialog.Show(this, string.Format(Loc("Str_Preflight_Failed"), ex.Message),
                                   Loc("Str_Tool_Preflight"), MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            SetStatus(string.Format(Loc("Str_Preflight_Done"), report.ProblemCount, report.WarningCount));
            ScalpelDialog.Show(this, FormatPreflight(report), Loc("Str_Tool_Preflight"),
                               MessageBoxButton.OK,
                               report.ProblemCount > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        /// <summary>Renders a preflight report as the plain text the dialog shows.</summary>
        private string FormatPreflight(Scalpel.Services.PreflightReport report)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(string.Format(Loc("Str_Preflight_Summary"),
                report.PageCount, report.ProblemCount, report.WarningCount));

            if (report.Findings.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine(Loc("Str_Preflight_Clean"));
                return sb.ToString();
            }

            // Worst first, so the things that actually break are read before the notes.
            foreach (var group in report.Findings
                         .OrderByDescending(f => (int)f.Severity)
                         .GroupBy(f => f.Severity))
            {
                sb.AppendLine();
                sb.AppendLine(group.Key switch
                {
                    Scalpel.Services.PreflightSeverity.Problem => Loc("Str_Preflight_Problems"),
                    Scalpel.Services.PreflightSeverity.Warning => Loc("Str_Preflight_Warnings"),
                    _ => Loc("Str_Preflight_Notes"),
                });
                foreach (var f in group)
                {
                    sb.Append("  - [").Append(f.Category).Append("] ").Append(f.Message);
                    if (f.Pages.Count > 0)
                    {
                        sb.Append("  (").Append(Loc("Str_Preflight_PagesLabel")).Append(' ');
                        sb.Append(string.Join(", ", f.Pages.Take(12)));
                        if (f.Pages.Count > 12) sb.Append(", ...");
                        sb.Append(')');
                    }
                    sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        private async void ToolsRedact_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireOpenDoc()) return;
            if (!RequirePermission(PdfPermissionSet.Modify)) return;

            // Use Highlight annotations as redaction regions, mapped from render pixels to PDF points.
            var rects = new List<RedactRect>();
            foreach (var kvp in _annotations)
            {
                int pageIdx = kvp.Key;
                if (pageIdx >= _doc!.PageCount) continue;
                // A marked page the user has not viewed since a reload must still be redacted.
                if (!kvp.Value.OfType<HighlightAnnotation>().Any()) continue;
                if (!TryGetCanvasDims(pageIdx, out var dims)) continue;
                // The marks are on the rotated canvas; RedactionService paints on the rotated view
                // of the page. Convert from the unrotated MediaBox size plus the page's rotation
                // instead of trusting PdfSharpCore's Width/Height to be rotation-aware.
                var mb = _doc.Pages[pageIdx].MediaBox;
                double mediaW = Math.Abs(mb.Width), mediaH = Math.Abs(mb.Height);
                if (mediaW <= 0 || mediaH <= 0)
                {
                    mediaW = _doc.Pages[pageIdx].Width.Point;
                    mediaH = _doc.Pages[pageIdx].Height.Point;
                }
                int rotation = RotationOf(pageIdx);
                foreach (var ann in kvp.Value)
                    if (ann is HighlightAnnotation ha)
                        rects.Add(Scalpel.Services.RedactionGeometry.FromCanvas(
                            pageIdx, ha.Bounds, dims.w, dims.h, mediaW, mediaH, rotation));
            }

            if (rects.Count == 0)
            {
                ScalpelDialog.Show(this,
                    "To redact, first mark the areas to remove with the Highlight tool (Edit mode), then run this again.\n\nEach marked area's page is permanently flattened to an image with a black box, so the hidden text cannot be recovered.",
                    "Redact", MessageBoxButton.OK, MessageBoxImage.None);
                return;
            }

            if (ScalpelDialog.Show(this,
                    $"Permanently redact {rects.Count} marked area(s)?\n\nThe affected pages become flattened images — the underlying text is removed and cannot be recovered.",
                    "Confirm Redaction", MessageBoxButton.OKCancel, MessageBoxImage.None) != MessageBoxResult.OK)
                return;

            // Consume the highlight markers so they don't also burn in as colored boxes.
            foreach (var list in _annotations.Values)
                list.RemoveAll(a => a is HighlightAnnotation);

            // Everything below — building the working copy, the native pdfium rasterization, and
            // adopting the result — is inside one try so ANY managed failure surfaces as a dialog
            // instead of an unhandled exception (which would crash the app). NOTE: a true native
            // AccessViolation inside pdfium still can't be caught here (see App.xaml.cs crash notes),
            // but capping the render size keeps memory bounded so we don't provoke one.
            // Pinned before the first await: the result must land back in the document that
            // started the redaction even though tab switching is refused for the whole run.
            var session = _s;
            using var op = _longOps.Begin();

            string outPath = App.MakeTempFile("redacted", session.Id);
            SetStatus("Redacting…");
            try
            {
                string src = BuildWorkingSourceFile(session.Id);
                await Task.Run(() =>
                {
                    using var rasterizer = new DocnetPageRasterizer(src, 2200);
                    RedactionService.Redact(src, rasterizer, rects, outPath);
                });
                AdoptTransformedFile(session, outPath,
                    $"Redacted {rects.Count} area(s) — affected pages are now flattened images.");
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Tools", "redact.fail", ex.Message, ex);
                SetStatus("Redaction failed");
                ScalpelDialog.Show(this, $"Redaction failed:\n{ex.Message}", "Scalpel",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // ---- generic run helper -----------------------------------------------------------------

        private void RunFileTransform(string busyStatus, Func<string, string> transform, string doneStatus)
        {
            try
            {
                SetStatus(busyStatus);
                string src = BuildWorkingSourceFile();
                string outPath = transform(src);
                AdoptTransformedFile(outPath, doneStatus);
            }
            catch (Exception ex)
            {
                ScalpelDialog.Show(this, $"Operation failed:\n{ex.Message}", "Scalpel",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static int ParseInt(string? s, int fallback)
            => int.TryParse(s, out int v) ? v : fallback;

        private static long SafeLen(string path)
        {
            try { return new FileInfo(path).Length; } catch { return 0; }
        }

        private static string FmtSize(long bytes)
        {
            if (bytes >= 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):0.0} MB";
            if (bytes >= 1024) return $"{bytes / 1024.0:0} KB";
            return $"{bytes} B";
        }

        private static string Pct(long before, long after)
        {
            if (before <= 0) return "";
            double saved = 100.0 * (before - after) / before;
            return saved >= 0 ? $"-{saved:0}%" : $"+{-saved:0}%";
        }
    }

    // ToolField / ToolFieldKind (the minimal themed form's field model) live in Services/ToolField.cs.
}
