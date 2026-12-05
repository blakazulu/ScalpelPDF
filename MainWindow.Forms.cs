using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Docnet.Core;
using Docnet.Core.Models;
using Microsoft.Win32;
using PdfSharpCore.Drawing;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using Scalpel.Services;
using PdfPigDoc = UglyToad.PdfPig.PdfDocument;

namespace Scalpel
{
    public partial class MainWindow
    {
        // ============================================================
        // PDF Form Field Overlays
        // ============================================================

        private readonly record struct FormFieldInfo(
            int    ObjNum,        // widget annotation object number (used as key)
            string FieldType,     // /Tx, /Btn, /Ch
            bool   IsCheckBox,
            bool   IsRadio,
            bool   IsMultiLine,   // /Tx with Multiline flag (bit 12)
            bool   IsComb,        // /Tx with Comb flag (bit 25) and a /MaxLen
            int    MaxLen,        // /MaxLen: the number of comb cells

            string FieldName,
            string CurrentValue,
            string OnValue,       // radio/checkbox on-state value (e.g. "/Yes")
            bool   IsReadOnly,
            double Cx, double Cy, double Cw, double Ch,
            List<string> Options);

        /// <summary>
        /// The Tag of every form-field overlay control: marks it as a form overlay (see
        /// <see cref="IsFormOverlayTag"/>) and carries the widget's key - its object number, or the
        /// synthetic -(pageIndex * 10000 + indexInAnnots) for an inline widget, the same key
        /// FormFieldLocator returns - so the Fill and sign wizard can focus a field by it.
        /// </summary>
        private sealed class FormOverlayMark
        {
            public FormOverlayMark(int objNum) => ObjNum = objNum;
            public int ObjNum { get; }
            public override string ToString() => FormOverlayTag;
        }

        /// <summary>True for the Tag of a form-field overlay control.</summary>
        private static bool IsFormOverlayTag(object? tag) =>
            tag is FormOverlayMark || tag as string == FormOverlayTag;

        /// <summary>
        /// Shows page <paramref name="pageIndex"/> and puts the keyboard focus in the overlay control
        /// of the widget keyed <paramref name="objectNumber"/> (a <see cref="FormFieldLocator"/> key),
        /// scrolling it into view. The page's overlays are built when the page renders, so this
        /// waits for them (a few short tries) and gives up quietly if the page never shows them.
        /// </summary>
        private async void FocusFormField(int pageIndex, int objectNumber)
        {
            try
            {
                if (_doc is null || pageIndex < 0 || pageIndex >= _doc.PageCount) return;
                int gen = _sessionGeneration;
                if (PageList.SelectedIndex != pageIndex) PageList.SelectedIndex = pageIndex;

                for (int attempt = 0; attempt < 25; attempt++)
                {
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
                    if (IsStale(gen)) return;
                    if (FindFormOverlay(pageIndex, objectNumber) is { } el)
                    {
                        el.BringIntoView();
                        // A comb field takes its typing in the transparent TextBox on top of its cells.
                        UIElement target = el is Grid g && g.Children.OfType<TextBox>().LastOrDefault() is { } inner ? inner : el;
                        // A check box / radio overlay is a Border that is not focusable: it is made
                        // focusable just for this, and put back once the focus leaves it (or if it
                        // never arrives), so it does not join the tab order for good.
                        if (!target.Focusable && target is FrameworkElement tfe)
                        {
                            tfe.Focusable = true;
                            RoutedEventHandler? restore = null;
                            restore = (_, _) => { tfe.Focusable = false; tfe.LostFocus -= restore; };
                            tfe.LostFocus += restore;
                            if (!tfe.Focus()) restore(tfe, new RoutedEventArgs());
                            else Keyboard.Focus(tfe);
                            return;
                        }
                        target.Focus();
                        Keyboard.Focus(target);
                        return;
                    }
                    await Task.Delay(80);
                }
                Scalpel.Services.Logger.Debug("Forms", "form.focus.notfound", "Form field overlay not shown",
                    new { page = pageIndex + 1, obj = objectNumber });
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Warn("Forms", "form.focus.fail", "Could not focus a form field",
                    new { page = pageIndex + 1, error = ex.Message });
            }
        }

        /// <summary>The overlay control of widget <paramref name="objectNumber"/> on page <paramref name="pageIndex"/>, if drawn.</summary>
        private FrameworkElement? FindFormOverlay(int pageIndex, int objectNumber)
        {
            Canvas? canvas = _continuousCanvases.TryGetValue(pageIndex, out var pc) ? pc
                : PageList.SelectedIndex == pageIndex ? _annotationCanvas : null;
            if (canvas is null) return null;
            foreach (var child in canvas.Children)
                if (child is FrameworkElement fe && fe.Tag is FormOverlayMark m && m.ObjNum == objectNumber)
                    return fe;
            return null;
        }

        /// <summary>
        /// The fillable widgets of <paramref name="s"/>'s document (<see cref="FormFieldLocator"/>),
        /// from the session's cache when it was made for this same document object and page count.
        /// </summary>
        private static IReadOnlyList<FormFieldRef> LocateFormFields(DocumentSession s)
        {
            var doc = s.Doc;
            if (doc is null) return [];
            int pages;
            try { pages = doc.PageCount; } catch { pages = -1; }
            if (s.FormFields is not null && ReferenceEquals(s.FormFieldsDoc, doc) && s.FormFieldsPageCount == pages)
                return s.FormFields;
            var found = FormFieldLocator.Locate(doc);
            s.FormFields = found;
            s.FormFieldsDoc = doc;
            s.FormFieldsPageCount = pages;
            return found;
        }

        /// <summary>Drops <paramref name="s"/>'s cached field list (its document changed under it).</summary>
        private static void InvalidateFormFields(DocumentSession s)
        {
            s.FormFields = null;
            s.FormFieldsDoc = null;
        }

        /// <summary>How many fields the user has filled in this session (texts with a value, ticked
        /// check boxes, chosen radio groups), from the form value dictionaries. Values the document
        /// already held when it was opened are not counted: the Review line says "fields you filled".</summary>
        private static int CountFilledFormFields(DocumentSession s) =>
            s.FormText.Values.Count(v => !string.IsNullOrWhiteSpace(v))
            + s.FormCheck.Values.Count(v => v)
            + s.FormRadio.Values.Count(v => !string.IsNullOrEmpty(v));

        /// <summary>
        /// Scans the current page's /Annots for Widget subtypes and overlays interactive
        /// WPF controls on the annotation canvas so the user can fill in form fields.
        /// </summary>
        private void RenderFormFields(int pageIndex, int canvasW, int canvasH)
        {
            if (_doc is null || _currentFile is null) return;
            if (pageIndex >= _doc.PageCount) return;

            // Draw onto the page's active surface. RenderAllAnnotations (our only caller) resolves
            // _activeCanvas to this page's per-page overlay in Continuous/Two-Page/Grid views and to
            // the single-page _annotationCanvas in Single view, so form overlays now follow the page
            // in every view mode. In Single view _activeCanvas == _annotationCanvas (unchanged).
            var canvas = _activeCanvas;

            // Remove stale overlays without wiping the entire canvas.
            for (int i = canvas.Children.Count - 1; i >= 0; i--)
                if (canvas.Children[i] is FrameworkElement fe && IsFormOverlayTag(fe.Tag))
                    canvas.Children.RemoveAt(i);

            var fields = GetPageFormFields(pageIndex, canvasW, canvasH);
            if (fields.Count == 0) return;

            var green      = Color.FromRgb(0x4a, 0xde, 0x80);
            var greenBrush = new SolidColorBrush(green);
            var darkBrush  = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22));
            var fieldBg    = new SolidColorBrush(Color.FromArgb(200, 255, 253, 231));

            // Collect radio buttons per group so we can wire mutual exclusion after the loop.
            var radioGroups = new Dictionary<string, List<(Ellipse dot, string onVal)>>();

            // The author may forbid filling the form (owner permissions): the fields are then drawn
            // read-only, and a click on one offers the owner password. After an unlock the
            // overlays are rebuilt (ApplyPermissionUi) and become editable.
            bool formsLocked = !HasPermission(PdfPermissionSet.FillForms);

            bool anyField = false;
            foreach (var field in fields)
            {
                bool lockedByAuthor = formsLocked && !field.IsReadOnly;
                var f = lockedByAuthor ? field with { IsReadOnly = true } : field;
                UIElement? ctrl = null;

                // ── Comb text field ───────────────────────────────────────────────
                // Handled before the generic text field so a comb keeps its printed cells.
                if (ctrl is null && !f.IsCheckBox && !f.IsRadio && f.FieldType != "/Ch" && f.IsComb)
                {
                    ctrl = BuildCombField(f, greenBrush, fieldBg);
                }

                // ── Text field ────────────────────────────────────────────────────
                if (ctrl is null && !f.IsCheckBox && !f.IsRadio && f.FieldType != "/Ch" && !f.IsComb)
                {
                    string cur     = _formTextValues.TryGetValue(f.ObjNum, out var tv) ? tv : f.CurrentValue;
                    // Use the shorter canvas dimension as the font size reference so that
                    // rotated fields (where Cw and Ch are swapped vs. portrait) don't blow up.
                    double fieldShort = Math.Min(f.Cw, f.Ch);
                    double fontSize = f.IsMultiLine
                        ? fieldShort * 0.18
                        : fieldShort * 0.65;
                    fontSize = Math.Max(10, fontSize);
                    var tb = new TextBox
                    {
                        Tag              = new FormOverlayMark(f.ObjNum),
                        Width            = SafeSize(f.Cw, 100),
                        Height           = SafeSize(f.Ch, 20),
                        Text             = cur,
                        IsReadOnly       = f.IsReadOnly,
                        AcceptsReturn    = f.IsMultiLine,
                        TextWrapping     = f.IsMultiLine ? TextWrapping.Wrap : TextWrapping.NoWrap,
                        VerticalScrollBarVisibility = f.IsMultiLine
                            ? ScrollBarVisibility.Auto : ScrollBarVisibility.Hidden,
                        Background       = fieldBg,
                        Foreground       = Brushes.Black,
                        CaretBrush       = Brushes.Black,
                        BorderBrush      = greenBrush,
                        BorderThickness  = new Thickness(1),
                        FontSize         = fontSize,
                        Padding          = new Thickness(3, 0, 3, 0),
                        VerticalContentAlignment = f.IsMultiLine
                            ? VerticalAlignment.Top : VerticalAlignment.Center,
                        ToolTip          = string.IsNullOrEmpty(f.FieldName) ? null : f.FieldName,
                        // Cursor is an inherited property and the active tool sets it on the
                        // canvas, so without ForceCursor a fillable field shows the pen or
                        // crosshair instead of an I-beam and reads as not editable.
                        Cursor           = Cursors.IBeam,
                        ForceCursor      = true,
                    };
                    // Highlight border on focus so users can see which field is active.
                    tb.GotFocus  += (_, _) => tb.BorderBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xc5, 0x5e));
                    tb.LostFocus += (_, _) => tb.BorderBrush = greenBrush;
                    int capturedKey = f.ObjNum;
                    tb.TextChanged += (_, _) => { _formTextValues[capturedKey] = tb.Text; MarkDirty(true); };
                    ctrl = tb;
                }

                // ── Dropdown / choice ─────────────────────────────────────────────
                else if (f.FieldType == "/Ch" && f.Options.Count > 0)
                {
                    string cur = _formTextValues.TryGetValue(f.ObjNum, out var tv) ? tv : f.CurrentValue;
                    var combo = new ComboBox
                    {
                        Tag       = new FormOverlayMark(f.ObjNum),
                        Width     = f.Cw,
                        Height    = f.Ch,
                        IsEnabled = !f.IsReadOnly,
                        Foreground = Brushes.Black,
                        FontSize  = Math.Max(10, Math.Min(f.Cw, f.Ch) * 0.65),
                        ToolTip   = string.IsNullOrEmpty(f.FieldName) ? null : f.FieldName,
                    };
                    foreach (var opt in f.Options) combo.Items.Add(opt);
                    combo.SelectedItem = cur;
                    int capturedKey = f.ObjNum;
                    combo.SelectionChanged += (_, _) =>
                    {
                        if (combo.SelectedItem is string s) { _formTextValues[capturedKey] = s; MarkDirty(true); }
                    };
                    ctrl = combo;
                }

                // ── Checkbox ──────────────────────────────────────────────────────
                else if (f.IsCheckBox)
                {
                    bool isChecked = _formCheckValues.TryGetValue(f.ObjNum, out var cv) ? cv
                        : !string.IsNullOrEmpty(f.CurrentValue)
                          && f.CurrentValue != "/Off" && f.CurrentValue != "Off";

                    // Custom border-based checkbox — WPF's built-in CheckBox indicator
                    // doesn't scale with Width/Height, so we draw it ourselves.
                    double checkFs = Math.Min(f.Cw, f.Ch) * 0.72;
                    var checkMark = new TextBlock
                    {
                        Text       = "✓",
                        FontSize   = checkFs,
                        FontWeight = FontWeights.Bold,
                        Foreground = darkBrush,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment   = VerticalAlignment.Center,
                        Visibility = isChecked ? Visibility.Visible : Visibility.Collapsed,
                    };
                    var box = new Border
                    {
                        Tag             = new FormOverlayMark(f.ObjNum),
                        Width           = f.Cw,
                        Height          = f.Ch,
                        Background      = fieldBg,
                        BorderBrush     = greenBrush,
                        BorderThickness = new Thickness(1.5),
                        CornerRadius    = new CornerRadius(2),
                        Cursor          = f.IsReadOnly ? Cursors.Arrow : Cursors.Hand,
                        Child           = checkMark,
                        ToolTip         = string.IsNullOrEmpty(f.FieldName) ? null : f.FieldName,
                    };
                    if (!f.IsReadOnly)
                    {
                        int capturedKey = f.ObjNum;
                        box.MouseLeftButtonDown += (_, e) =>
                        {
                            bool now = !(_formCheckValues.TryGetValue(capturedKey, out var v) ? v : isChecked);
                            _formCheckValues[capturedKey] = now;
                            checkMark.Visibility = now ? Visibility.Visible : Visibility.Collapsed;
                            MarkDirty(true);
                            e.Handled = true;
                        };
                    }
                    ctrl = box;
                }

                // ── Radio button ──────────────────────────────────────────────────
                else if (f.IsRadio)
                {
                    string groupSelected = _formRadioValues.TryGetValue(f.FieldName, out var rv) ? rv
                        : f.CurrentValue; // CurrentValue = parent /V = currently selected on-value
                    bool isSelected = groupSelected == f.OnValue;

                    double size  = Math.Min(f.Cw, f.Ch) * 0.88;
                    double inner = size * 0.52;

                    var dot = new Ellipse
                    {
                        Width      = inner,
                        Height     = inner,
                        Fill       = darkBrush,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment   = VerticalAlignment.Center,
                        Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed,
                    };
                    var ring = new Ellipse
                    {
                        Width           = size,
                        Height          = size,
                        Stroke          = greenBrush,
                        StrokeThickness = 1.5,
                        Fill            = fieldBg,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment   = VerticalAlignment.Center,
                    };
                    var grid = new Grid { Width = f.Cw, Height = f.Ch };
                    grid.Children.Add(ring);
                    grid.Children.Add(dot);

                    var radioBorder = new Border
                    {
                        Tag    = new FormOverlayMark(f.ObjNum),
                        Width  = f.Cw,
                        Height = f.Ch,
                        Background = Brushes.Transparent,
                        Cursor = f.IsReadOnly ? Cursors.Arrow : Cursors.Hand,
                        Child  = grid,
                        ToolTip = string.IsNullOrEmpty(f.FieldName) ? null : f.FieldName,
                    };

                    // Register dot for mutual-exclusion wiring after the loop.
                    if (!radioGroups.TryGetValue(f.FieldName, out var groupList))
                        radioGroups[f.FieldName] = groupList = [];
                    groupList.Add((dot, f.OnValue));

                    if (!f.IsReadOnly)
                    {
                        string capturedGroup = f.FieldName;
                        string capturedOn    = f.OnValue;
                        radioBorder.MouseLeftButtonDown += (_, e) =>
                        {
                            _formRadioValues[capturedGroup] = capturedOn;
                            // Deselect all in group, then select this one.
                            if (radioGroups.TryGetValue(capturedGroup, out var gl))
                                foreach (var (d, ov) in gl)
                                    d.Visibility = ov == capturedOn ? Visibility.Visible : Visibility.Collapsed;
                            MarkDirty(true);
                            e.Handled = true;
                        };
                    }
                    ctrl = radioBorder;
                }

                if (ctrl is null) continue;
                if (lockedByAuthor)
                {
                    ctrl.PreviewMouseLeftButtonDown += (_, e) =>
                    {
                        e.Handled = true;
                        // After the click, not inside it: a modal opened mid-click loses the mouse.
                        Dispatcher.BeginInvoke(new Action(() => RequirePermission(PdfPermissionSet.FillForms)));
                    };
                    if (ctrl is FrameworkElement lockedFe) lockedFe.Cursor = Cursors.Arrow;
                }
                Canvas.SetLeft(ctrl, f.Cx);
                Canvas.SetTop(ctrl, f.Cy);
                // Field overlays are re-added after the annotation layer is rebuilt, so without an
                // explicit z-order a signature, stamp or image dropped onto a field would be hidden
                // behind the field's own box. They stay fully clickable underneath.
                Panel.SetZIndex(ctrl, FormOverlayZIndex);
                canvas.Children.Add(ctrl);
                anyField = true;
            }

            if (anyField)
                SetStatus(string.Format(Loc("Str_PageFormFields"), pageIndex + 1, _doc.PageCount));
        }

        /// <summary>
        /// Parses Widget annotations from the given page into field descriptors with canvas coordinates.
        /// Walks the parent chain for each widget to resolve inherited /FT, /T, /V, and /Ff.
        /// </summary>
        private List<FormFieldInfo> GetPageFormFields(int pageIndex, int canvasW, int canvasH)
        {
            var result = new List<FormFieldInfo>();
            if (_doc is null || pageIndex >= _doc.PageCount) return result;

            var page = _doc.Pages[pageIndex];
            // Use the MediaBox directly — PdfSharpCore swaps page.Width/Height for 90°/270°
            // rotated pages to return visual dimensions, but field /Rect coords are always
            // in the unrotated MediaBox coordinate space.
            var mediaBox = page.MediaBox;
            double pageW = mediaBox.Width  > 0 ? mediaBox.Width  : 595.28;
            double pageH = mediaBox.Height > 0 ? mediaBox.Height : 841.89;

            // CropBox-origin alignment: when a page declares a /CropBox that differs from its
            // /MediaBox, PDFium renders only the CropBox region, so widget /Rect coords (which
            // live in default-user/MediaBox space) are offset by the crop origin and scaled to
            // the crop size on the rendered bitmap. Shift each rect by the crop lower-left and
            // scale against the crop dimensions. When CropBox == MediaBox (the common case, or
            // when CropBox is absent/unreadable) the offsets are 0 and pageW/pageH are left at
            // the MediaBox values, so the mapping below is byte-identical to before.
            double cropOffsetX = 0, cropOffsetY = 0;
            try
            {
                // Read /CropBox through Elements, NOT the page.CropBox property: PdfSharpCore's
                // getter creates the entry it reads, so merely inspecting a page here used to
                // plant /CropBox [0 0 0 0] on it, which Acrobat then rejects as "page dimensions
                // out of range" once the document is saved.
                var cropArr = page.Elements.GetArray("/CropBox");
                if (cropArr is not null && cropArr.Elements.Count >= 4)
                {
                    double cx1 = cropArr.Elements.GetReal(0), cy1 = cropArr.Elements.GetReal(1);
                    double cx2 = cropArr.Elements.GetReal(2), cy2 = cropArr.Elements.GetReal(3);
                    double cropX = Math.Min(cx1, cx2), cropY = Math.Min(cy1, cy2);
                    double cropW = Math.Abs(cx2 - cx1), cropH = Math.Abs(cy2 - cy1);

                    if (cropW > 0 && cropH > 0
                        && (Math.Abs(cropX - mediaBox.X1) > 0.01
                            || Math.Abs(cropY - mediaBox.Y1) > 0.01
                            || Math.Abs(cropW - pageW) > 0.01
                            || Math.Abs(cropH - pageH) > 0.01))
                    {
                        cropOffsetX = cropX - mediaBox.X1;
                        cropOffsetY = cropY - mediaBox.Y1;
                        pageW = cropW;
                        pageH = cropH;
                    }
                }
            }
            catch { /* unreadable CropBox -> fall back to MediaBox-only mapping */ }

            int rotation = ((page.Rotate % 360) + 360) % 360;

            try
            {
                var annotsArr = page.Elements.GetArray("/Annots");
                if (annotsArr is null || annotsArr.Elements.Count == 0) return result;

                for (int i = 0; i < annotsArr.Elements.Count; i++)
                {
                    PdfItem? elem   = annotsArr.Elements[i];
                    PdfDictionary? ann = elem as PdfDictionary ?? DerefItem(elem) as PdfDictionary;
                    if (ann is null) continue;

                    var subtype = ann.Elements["/Subtype"]?.ToString() ?? "";
                    if (!subtype.Contains("Widget")) continue;

                    // Get rect
                    var rectArr = ann.Elements.GetArray("/Rect");
                    if (rectArr is null || rectArr.Elements.Count < 4) continue;
                    double rx1 = rectArr.Elements.GetReal(0) - cropOffsetX;
                    double ry1 = rectArr.Elements.GetReal(1) - cropOffsetY;
                    double rx2 = rectArr.Elements.GetReal(2) - cropOffsetX;
                    double ry2 = rectArr.Elements.GetReal(3) - cropOffsetY;
                    if (rx1 > rx2) (rx1, rx2) = (rx2, rx1);
                    if (ry1 > ry2) (ry1, ry2) = (ry2, ry1);

                    // Map the PDF rect (bottom-left origin, unrotated) onto the canvas, which
                    // already shows the page rotated. Shared with the crop box - see
                    // Services/PageSpaceMap.cs.
                    var wr = Scalpel.Services.PageSpaceMap.ToCanvas(
                                 rx1, ry1, rx2, ry2, pageW, pageH, canvasW, canvasH, rotation);
                    double cx = wr.X, cy = wr.Y, cw = wr.W, ch = wr.H;
                    if (cw < 2 || ch < 2) continue;

                    // Walk the parent chain to resolve inherited attributes
                    string ft     = "";
                    string name   = "";
                    string curVal = "";
                    int    flags  = 0;
                    var    options = new List<string>();

                    PdfDictionary? node = ann;
                    while (node is not null)
                    {
                        if (string.IsNullOrEmpty(ft)   && node.Elements["/FT"] is not null)
                            ft = node.Elements["/FT"]?.ToString() ?? "";
                        if (string.IsNullOrEmpty(name) && node.Elements["/T"] is PdfString ts)
                            name = ts.Value;
                        if (string.IsNullOrEmpty(curVal) && node.Elements["/V"] is not null)
                        {
                            var vElem = node.Elements["/V"];
                            curVal = vElem is PdfString vs ? vs.Value : vElem?.ToString() ?? "";
                        }
                        if (flags == 0 && node.Elements["/Ff"] is PdfInteger fi)
                            flags = fi.Value;
                        if (options.Count == 0 && node.Elements.GetArray("/Opt") is PdfArray optArr)
                        {
                            for (int j = 0; j < optArr.Elements.Count; j++)
                            {
                                var o = optArr.Elements[j];
                                if (o is PdfString ps2) options.Add(ps2.Value);
                                else if (o is PdfArray pa2 && pa2.Elements.Count >= 2)
                                    options.Add((pa2.Elements[1] as PdfString)?.Value ?? "");
                            }
                        }

                        // Move to parent
                        var parentItem = node.Elements["/Parent"];
                        if (parentItem is null) break;
                        node = parentItem as PdfDictionary ?? DerefItem(parentItem) as PdfDictionary;
                    }

                    if (string.IsNullOrEmpty(ft)) ft = "/Tx";

                    bool isReadOnly  = (flags & 1) != 0;
                    bool isMultiLine = ft.Contains("Tx") && (flags & 4096) != 0;
                    // A comb field divides its box into /MaxLen equal cells, one character each
                    // (ID numbers, dates, postcodes). Bit 25 only means comb when /MaxLen is set,
                    // and it is mutually exclusive with multiline in every real form.
                    int maxLen = 0;
                    try { maxLen = ReadInheritedInt(ann, "/MaxLen"); } catch { }
                    bool isComb = ft.Contains("Tx") && !isMultiLine
                                  && (flags & (1 << 24)) != 0 && maxLen > 0;
                    bool isPushBtn   = ft.Contains("Btn") && (flags & (1 << 16)) != 0;
                    bool isRadio     = ft.Contains("Btn") && !isPushBtn && (flags & (1 << 15)) != 0;
                    bool isCheckBox  = ft.Contains("Btn") && !isPushBtn && !isRadio;

                    // Extract the "on" value for this widget (radio/checkbox selected state).
                    // Found in /AP /N as the key that is NOT /Off.
                    string onValue = "/Yes";
                    try
                    {
                        var apDict = ann.Elements.GetDictionary("/AP");
                        var nDict  = apDict?.Elements.GetDictionary("/N");
                        if (nDict is not null)
                            foreach (var k in nDict.Elements.Keys)
                                if (k != "/Off") { onValue = k; break; }
                    }
                    catch { }

                    int objNum = GetObjectNumber(elem);
                    if (objNum < 0)
                        objNum = -(pageIndex * 10000 + i); // synthetic key for inline dicts

                    result.Add(new FormFieldInfo(objNum, ft, isCheckBox, isRadio, isMultiLine,
                        isComb, maxLen,
                        name, curVal, onValue, isReadOnly, cx, cy, cw, ch, options));
                }
            }
            catch (Exception ex) { Scalpel.Services.Logger.Error("Error", "GetPageFormFields", "GetPageFormFields failed", ex); }

            return result;
        }

        /// <summary>
        /// Writes all filled form values back into the PDF document's AcroForm field dictionaries.
        /// Called just before saving so values are persisted in the output file.
        /// </summary>
        private void WriteFormValuesToDocument()
        {
            if (_doc is null) return;
            if (_formTextValues.Count == 0 && _formCheckValues.Count == 0 && _formRadioValues.Count == 0) return;

            try
            {
                _formAppearanceFailed = false;
                for (int p = 0; p < _doc.PageCount; p++)
                {
                    var page = _doc.Pages[p];
                    var annotsArr = page.Elements.GetArray("/Annots");
                    if (annotsArr is null) continue;

                    for (int i = 0; i < annotsArr.Elements.Count; i++)
                    {
                        PdfItem? elem = annotsArr.Elements[i];
                        PdfDictionary? ann = elem as PdfDictionary ?? DerefItem(elem) as PdfDictionary;
                        if (ann is null) continue;

                        var subtype = ann.Elements["/Subtype"]?.ToString() ?? "";
                        if (!subtype.Contains("Widget")) continue;

                        int objNum = GetObjectNumber(elem);
                        if (objNum < 0) objNum = -(p * 10000 + i);

                        // Walk parent chain to find the canonical field dict (owns /FT)
                        PdfDictionary? fieldDict = ann;
                        PdfDictionary? node = ann;
                        while (node is not null)
                        {
                            if (node.Elements["/FT"] is not null) { fieldDict = node; break; }
                            var pi = node.Elements["/Parent"];
                            if (pi is null) break;
                            node = pi as PdfDictionary ?? DerefItem(pi) as PdfDictionary;
                        }

                        // Gather field rect for AP stream sizing
                        var rectArr = ann.Elements.GetArray("/Rect");
                        double fieldW = 100, fieldH = 20;
                        if (rectArr?.Elements.Count >= 4)
                        {
                            double rx1 = rectArr.Elements.GetReal(0), ry1 = rectArr.Elements.GetReal(1);
                            double rx2 = rectArr.Elements.GetReal(2), ry2 = rectArr.Elements.GetReal(3);
                            fieldW = Math.Abs(rx2 - rx1);
                            fieldH = Math.Abs(ry2 - ry1);
                        }

                        // Resolve /DA for font name/size (walk parent chain)
                        string? daStr = null;
                        node = ann;
                        while (node is not null && daStr is null)
                        {
                            if (node.Elements["/DA"] is PdfString ds) daStr = ds.Value;
                            var pi = node.Elements["/Parent"];
                            if (pi is null) break;
                            node = pi as PdfDictionary ?? DerefItem(pi) as PdfDictionary;
                        }

                        if (_formTextValues.TryGetValue(objNum, out var textVal) && fieldDict is not null)
                        {
                            fieldDict.Elements["/V"] = new PdfString(textVal);
                            // Multiline is /Ff bit 13 (value 4096) and is inheritable, so it is read
                            // from the canonical field dict rather than the widget.
                            int fieldFlags = ReadFieldFlags(fieldDict);
                            bool multiline = (fieldFlags & 4096) != 0;
                            // Comb (bit 25) only counts with a /MaxLen, and never with multiline.
                            int combMax = ReadInheritedInt(fieldDict, "/MaxLen");
                            int combCells = !multiline && (fieldFlags & (1 << 24)) != 0 && combMax > 0
                                            ? combMax : 0;
                            if (!GenerateTextFieldAppearance(ann, textVal, daStr, fieldW, fieldH, multiline, combCells))
                                _formAppearanceFailed = true;
                        }
                        else if (_formCheckValues.TryGetValue(objNum, out var checkVal) && fieldDict is not null)
                        {
                            string onVal = "/Yes";
                            try
                            {
                                var apDict = ann.Elements.GetDictionary("/AP");
                                var nDict  = apDict?.Elements.GetDictionary("/N");
                                if (nDict is not null)
                                    foreach (var k in nDict.Elements.Keys)
                                        if (k != "/Off") { onVal = k; break; }
                            }
                            catch { }

                            fieldDict.Elements["/V"]  = new PdfName(checkVal ? onVal : "/Off");
                            fieldDict.Elements["/AS"] = new PdfName(checkVal ? onVal : "/Off");
                            ann.Elements["/AS"]        = new PdfName(checkVal ? onVal : "/Off");
                            GenerateCheckBoxAppearance(ann, checkVal, onVal, fieldW, fieldH);
                        }
                        else if (_formRadioValues.Count > 0 && fieldDict is not null)
                        {
                            // Radio button: look up by field name (shared across all widgets in the group)
                            string ft2 = fieldDict.Elements["/FT"]?.ToString() ?? "";
                            if (ft2.Contains("Btn"))
                            {
                                // Walk to find /T on the parent field node
                                string fieldName2 = "";
                                var n2 = fieldDict;
                                while (n2 is not null && string.IsNullOrEmpty(fieldName2))
                                {
                                    if (n2.Elements["/T"] is PdfString ts2) fieldName2 = ts2.Value;
                                    var pi2 = n2.Elements["/Parent"];
                                    if (pi2 is null) break;
                                    n2 = pi2 as PdfDictionary ?? DerefItem(pi2) as PdfDictionary;
                                }
                                if (_formRadioValues.TryGetValue(fieldName2, out var radioSel))
                                {
                                    // Set /V on the parent field
                                    fieldDict.Elements["/V"] = new PdfName(radioSel);
                                    // Set /AS on this widget to show selected or off
                                    string onVal2 = "/Yes";
                                    try
                                    {
                                        var apD = ann.Elements.GetDictionary("/AP");
                                        var nD  = apD?.Elements.GetDictionary("/N");
                                        if (nD is not null)
                                            foreach (var k in nD.Elements.Keys)
                                                if (k != "/Off") { onVal2 = k; break; }
                                    }
                                    catch { }
                                    ann.Elements["/AS"] = new PdfName(onVal2 == radioSel ? onVal2 : "/Off");
                                }
                            }
                        }
                    }
                }

                // Only ask the viewer to rebuild appearances when Scalpel could not write one
                // itself. Setting it unconditionally makes conforming viewers regenerate (and in
                // some cases double-draw) fields whose appearance was already correct.
                try
                {
                    var acroForm = _doc.Internals.Catalog.Elements.GetDictionary("/AcroForm");
                    if (acroForm is not null)
                    {
                        if (_formAppearanceFailed)
                            acroForm.Elements["/NeedAppearances"] = new PdfBoolean(true);
                        else if (acroForm.Elements.ContainsKey("/NeedAppearances"))
                            acroForm.Elements.Remove("/NeedAppearances");
                    }
                }
                catch { }
            }
            catch (Exception ex) { Scalpel.Services.Logger.Error("Error", "WriteFormValuesToDocument", "WriteFormValuesToDocument failed", ex); }
        }

        /// <summary>
        /// Generates a /AP /N form XObject appearance stream for a text field and sets it
        /// on the widget annotation. Uses reflection to access PdfSharpCore's internal
        /// PdfDictionary.PdfStream constructor since there is no public factory method.
        /// </summary>

        /// <summary>
        /// Builds the overlay for a comb text field: a fixed number of equal cells, one character
        /// each, the way the printed form is ruled.
        /// <para>A plain TextBox cannot do this - WPF has no per-character cell layout - so the
        /// characters are drawn into their own cells and a transparent TextBox sits on top to take
        /// the typing, keeping normal caret, selection and clipboard behaviour. The geometry (and
        /// working out which cell a click landed in) comes from
        /// <see cref="Scalpel.Services.CombFieldLayout"/>.</para>
        /// </summary>
        private UIElement BuildCombField(FormFieldInfo f, Brush borderBrush, Brush fieldBg)
        {
            double w = SafeSize(f.Cw, 100), h = SafeSize(f.Ch, 20);
            int cells = Math.Max(1, f.MaxLen);
            string cur = _formTextValues.TryGetValue(f.ObjNum, out var tv) ? tv : f.CurrentValue;
            if (cur.Length > cells) cur = cur.Substring(0, cells);

            var grid = new Grid { Tag = new FormOverlayMark(f.ObjNum), Width = w, Height = h };

            grid.Children.Add(new Border
            {
                Background = fieldBg,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(1),
                ToolTip = string.IsNullOrEmpty(f.FieldName) ? null : f.FieldName,
            });

            // The cell rules and the characters share one canvas so they stay aligned.
            var cellCanvas = new Canvas { IsHitTestVisible = false };
            grid.Children.Add(cellCanvas);

            var ruleBrush = new SolidColorBrush(Color.FromArgb(110, 0x22, 0x22, 0x22));
            for (int i = 1; i < cells; i++)
            {
                double x = Scalpel.Services.CombFieldLayout.CellLeft(w, cells, i);
                var rule = new System.Windows.Shapes.Line
                {
                    X1 = x, X2 = x, Y1 = h * 0.15, Y2 = h * 0.85,
                    Stroke = ruleBrush, StrokeThickness = 1,
                };
                cellCanvas.Children.Add(rule);
            }

            double cellWidth = w / cells;
            double fontSize = Math.Max(8, Math.Min(h * 0.62, cellWidth * 1.1));
            var glyphs = new TextBlock[cells];
            for (int i = 0; i < cells; i++)
            {
                var glyph = new TextBlock
                {
                    Width = cellWidth, Height = h,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brushes.Black,
                    FontSize = fontSize,
                    FontFamily = new FontFamily("Consolas, Courier New, monospace"),
                    LineHeight = h, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    Text = i < cur.Length ? cur[i].ToString() : "",
                };
                Canvas.SetLeft(glyph, Scalpel.Services.CombFieldLayout.CellLeft(w, cells, i));
                Canvas.SetTop(glyph, 0);
                cellCanvas.Children.Add(glyph);
                glyphs[i] = glyph;
            }

            // The real input surface. Invisible, but fully functional: the caret is drawn, so the
            // user still sees where they are.
            var input = new TextBox
            {
                Width = w, Height = h,
                Text = cur,
                MaxLength = cells,
                IsReadOnly = f.IsReadOnly,
                Background = Brushes.Transparent,
                Foreground = Brushes.Transparent,
                CaretBrush = Brushes.Black,
                SelectionOpacity = 0.25,
                BorderThickness = new Thickness(0),
                FontSize = fontSize,
                FontFamily = new FontFamily("Consolas, Courier New, monospace"),
                Cursor = Cursors.IBeam,
                ForceCursor = true,
                ToolTip = string.IsNullOrEmpty(f.FieldName) ? null : f.FieldName,
            };

            int capturedKey = f.ObjNum;
            input.TextChanged += (_, _) =>
            {
                string text = input.Text;
                for (int i = 0; i < cells; i++)
                    glyphs[i].Text = i < text.Length ? text[i].ToString() : "";
                _formTextValues[capturedKey] = text;
                MarkDirty(true);
            };

            // Clicking a cell puts the caret in that cell rather than wherever the invisible
            // text happens to measure to.
            input.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (f.IsReadOnly) return;
                double x = e.GetPosition(input).X;
                int cell = Scalpel.Services.CombFieldLayout.CellIndexAt(x, w, cells);
                input.Focus();
                input.CaretIndex = Math.Min(cell, input.Text.Length);
                e.Handled = true;
            };

            grid.Children.Add(input);
            return grid;
        }

        /// <summary>Reads an inheritable integer entry, walking up the /Parent chain like /Ff.</summary>
        private int ReadInheritedInt(PdfDictionary? field, string key)
        {
            var node = field;
            int guard = 0;
            while (node is not null && guard++ < 32)
            {
                if (node.Elements[key] is PdfInteger vi) return vi.Value;
                var pi = node.Elements["/Parent"];
                if (pi is null) break;
                node = pi as PdfDictionary ?? DerefItem(pi) as PdfDictionary;
            }
            return 0;
        }

        /// <summary>Reads the inheritable /Ff field-flag bits, walking up the /Parent chain.</summary>
        private int ReadFieldFlags(PdfDictionary? field)
        {
            var node = field;
            int guard = 0;
            while (node is not null && guard++ < 32)
            {
                if (node.Elements["/Ff"] is PdfInteger fi) return fi.Value;
                var pi = node.Elements["/Parent"];
                if (pi is null) break;
                node = pi as PdfDictionary ?? DerefItem(pi) as PdfDictionary;
            }
            return 0;
        }

        private bool GenerateTextFieldAppearance(PdfDictionary widgetAnn, string text, string? da, double fieldW, double fieldH, bool multiline, int combCells = 0)
        {
            try
            {
                var (fontName, fontSize) = ParseDaString(da);
                if (fontSize <= 0) fontSize = Math.Max(6, Math.Min(fieldH * 0.65, 12));
                fontSize = Math.Max(6, Math.Min(fontSize, multiline ? fieldH : fieldH * 0.85));

                // The content stream is built by Scalpel.Services.FormAppearance so numbers are
                // always invariant-formatted (a comma decimal separator produces a structurally
                // invalid stream on European locales) and a multiline value is laid out as real
                // lines instead of a single run.
                string content = Scalpel.Services.FormAppearance.BuildTextFieldContent(
                    text, fontName, fontSize, fieldW, fieldH, multiline, combCells);

                var xobj = BuildFormXObject(fontName, fieldW, fieldH, content);
                if (xobj is null) return false;

                AttachAppearance(widgetAnn, xobj);
                return true;
            }
            catch (Exception ex)
            {
                Scalpel.Services.Logger.Error("Error", "GenerateTextFieldAppearance", "GenerateTextFieldAppearance failed", ex);
                return false;
            }
        }

        /// <summary>
        /// Generates /AP /N (checked) and /AP /Off (unchecked) appearance streams for a
        /// checkbox widget and sets them on the annotation.
        /// </summary>
#pragma warning disable IDE0060 // isChecked unused — both AP states are always generated; /AS selects the active one
        private void GenerateCheckBoxAppearance(PdfDictionary widgetAnn, bool isChecked, string onVal, double fieldW, double fieldH)
#pragma warning restore IDE0060
        {
            try
            {
                double m = Math.Min(fieldW, fieldH) * 0.1; // margin
                double iw = fieldW - m * 2;
                double ih = fieldH - m * 2;

                // Checked: ZapfDingbats "4" = ✔, centred in the field
                double fs = Math.Min(iw, ih) * 0.85;
                double tx = (fieldW - fs * 0.6) / 2;
                double ty = (fieldH - fs) / 2 + fs * 0.15;

                string checkedContent =
                    $"q\nBT\n/ZaDb {fs:F2} Tf\n0 g\n{tx:F2} {ty:F2} Td\n(4) Tj\nET\nQ";

                string offContent = "q\nQ"; // empty — just clears

                // /Resources needs ZapfDingbats font for the checked state
                var checkedXobj = BuildFormXObject("/ZaDb", fieldW, fieldH, checkedContent, isZaDb: true);
                var offXobj     = BuildFormXObject("/ZaDb", fieldW, fieldH, offContent,     isZaDb: true);
                if (checkedXobj is null || offXobj is null) return;

                // /AP dictionary with /N being a sub-dict keyed by state name
                var nDict = new PdfDictionary(_doc);
                nDict.Elements[onVal]  = checkedXobj.Reference;
                nDict.Elements["/Off"] = offXobj.Reference;

                var apDict = new PdfDictionary(_doc);
                apDict.Elements["/N"] = nDict;

                widgetAnn.Elements["/AP"] = apDict;
            }
            catch (Exception ex) { Scalpel.Services.Logger.Error("Error", "GenerateCheckBoxAppearance", "GenerateCheckBoxAppearance failed", ex); }
        }

        /// <summary>A form XObject for a field appearance in the current document (Services/FormXObjectBuilder.cs).</summary>
        private PdfDictionary? BuildFormXObject(string fontName, double w, double h, string content, bool isZaDb = false) =>
            _doc is null ? null : Scalpel.Services.FormXObjectBuilder.Build(_doc, fontName, w, h, content, isZaDb);

        /// <summary>Sets /AP /N on a widget annotation to the given form XObject (Services/FormXObjectBuilder.cs).</summary>
        private static void AttachAppearance(PdfDictionary widgetAnn, PdfDictionary xobj) =>
            Scalpel.Services.FormXObjectBuilder.AttachAppearance(widgetAnn, xobj);

        /// <summary>
        /// Parses a PDF Default Appearance string ("/Helv 12 Tf 0 g") to extract
        /// the font resource name and point size.
        /// </summary>
        private static (string fontName, double fontSize) ParseDaString(string? da)
        {
            string fontName = "/Helv";
            double fontSize = 0;
            if (string.IsNullOrWhiteSpace(da)) return (fontName, fontSize);

            var tokens = da!.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i + 2 < tokens.Length; i++)
            {
                if (tokens[i + 2] == "Tf" &&
                    double.TryParse(tokens[i + 1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out double fs))
                {
                    fontName = tokens[i]; // e.g. "/Helv"
                    fontSize = fs;
                    break;
                }
            }
            return (fontName, fontSize);
        }

        /// <summary>
        /// Escapes a string for use in a PDF literal string (parentheses syntax).
        /// </summary>
        private static string EscapePdfString(string s)
        {
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '(':  sb.Append("\\(");  break;
                    case ')':  sb.Append("\\)");  break;
                    case '\r': sb.Append("\\r");  break;
                    case '\n': sb.Append("\\n");  break;
                    default:
                        // Keep Latin-1 range; replace anything outside with '?'
                        sb.Append(c < 256 ? c : '?');
                        break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// The container uses Background=null so non-link areas are hit-test-transparent
        /// and clicks fall through to the full-page nav overlay beneath it.  Link
        /// overlays inside the container use Background=Transparent so they ARE hit-
        /// testable and receive clicks.  The container is added last → topmost z-order.
        /// </summary>
        private void AddSecondaryPageLinks(int pageIndex, Grid pageGrid, int bitmapW, int bitmapH)
        {
            var links = GetPageLinks(pageIndex, bitmapW, bitmapH);
            if (links.Count == 0) return;

            // Container: not hit-testable itself (Background=null), but its children are.
            var linkCanvas = new Canvas { Width = bitmapW, Height = bitmapH, Background = null };

            foreach (var lnk in links)
            {
                var lo = new Canvas
                {
                    Width            = lnk.Cw,
                    Height           = lnk.Ch,
                    Background       = Brushes.Transparent,   // must be non-null to be hittable
                    Cursor           = Cursors.Hand,
                    ToolTip          = lnk.Tip,
                    IsHitTestVisible = true,
                };
                Canvas.SetLeft(lo, lnk.Cx);   // works because parent IS a Canvas
                Canvas.SetTop(lo, lnk.Cy);

                var capturedTag = lnk.Tag;
                lo.PreviewMouseLeftButtonDown += (_, args) =>
                {
                    if (capturedTag is int tp)
                        PageList.SelectedIndex = tp;
                    else if (capturedTag is string u)
                        try { Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); } catch { }
                    args.Handled = true;
                };

                linkCanvas.Children.Add(lo);
            }

            // Add container last so it is topmost in z-order; non-link areas fall through.
            pageGrid.Children.Add(linkCanvas);
        }

        /// <summary>
        /// Resolves a /Dest value (PdfArray, PdfString, or PdfName) to a 0-based page index.
        /// Returns null if the destination cannot be resolved.
        /// Note: PdfReference is internal to PdfSharpCore so we use reflection for ObjectNumber
        /// and var-inferred types instead of the type name.
        /// </summary>
        private int? ResolveDest(PdfItem? destItem)
        {
            if (destItem is null || _doc is null) return null;

            // Dereference indirect object if needed (PdfReference is internal, use duck-typing).
            destItem = DerefItem(destItem);

            PdfArray? arr = null;

            if (destItem is PdfArray a)
            {
                arr = a;
            }
            else if (destItem is PdfString || destItem is PdfName)
            {
                // Named destination — look up in the document catalog
                arr = ResolveNamedDest(destItem);
            }

            if (arr is null || arr.Elements.Count == 0) return null;

            // First element of the destination array is an indirect page reference.
            // PdfReference.ObjectNumber is public but its type is internal; use reflection.
            var pageRefItem = arr.Elements[0];
            int elemObjNum = GetObjectNumber(pageRefItem);
            if (elemObjNum > 0)
            {
                for (int i = 0; i < _doc.PageCount; i++)
                {
                    // PdfPage.Reference (public) gives us access to ObjectNumber
                    var pgRef = _doc.Pages[i].Reference;
                    if (pgRef != null && pgRef.ObjectNumber == elemObjNum)
                        return i;
                }
            }
            else if (pageRefItem is PdfInteger pageInt)
            {
                int pn = pageInt.Value;
                if (pn >= 0 && pn < _doc.PageCount) return pn;
            }

            return null;
        }

        /// <summary>
        /// Dereferences a PdfItem if it is an indirect reference (PdfReference is internal;
        /// we detect it by looking for a public "Value" property returning PdfObject).
        /// </summary>
        private static PdfItem DerefItem(PdfItem item)
        {
            var valueProp = item.GetType().GetProperty("Value",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            if (valueProp?.GetValue(item) is PdfObject resolved)
                return resolved;
            return item;
        }

        /// <summary>
        /// Returns the PDF object number of a PdfItem that is an indirect reference, or -1.
        /// Handles the internal PdfReference type via reflection.
        /// </summary>
        private static int GetObjectNumber(PdfItem? item)
        {
            if (item is null) return -1;
            var prop = item.GetType().GetProperty("ObjectNumber",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
            return prop?.GetValue(item) is int n ? n : -1;
        }

        /// <summary>
        /// Resolves a named destination (string or name) to a destination array using the
        /// catalog's /Dests dictionary or /Names /Dests name tree.
        /// </summary>
        private PdfArray? ResolveNamedDest(PdfItem nameItem)
        {
            if (_doc is null) return null;
            string name = nameItem switch
            {
                PdfString s => s.Value,
                PdfName   n => n.Value.TrimStart('/'),
                _           => ""
            };
            if (string.IsNullOrEmpty(name)) return null;

            var catalog = _doc.Internals.Catalog;

            // Legacy /Dests dictionary (direct mapping)
            var dests = catalog.Elements.GetDictionary("/Dests");
            if (dests != null)
            {
                PdfItem? val = DerefItem(dests.Elements[name] ?? dests.Elements["/" + name] ?? new PdfInteger(-1));
                if (val is PdfArray da) return da;
                if (val is PdfDictionary dd) return dd.Elements.GetArray("/D");
            }

            // Modern /Names /Dests name tree
            var names = catalog.Elements.GetDictionary("/Names");
            var destTree = names?.Elements.GetDictionary("/Dests");
            if (destTree != null)
                return ResolveNameTree(destTree, name);

            return null;
        }

        /// <summary>
        /// Walks a PDF name tree to find the destination array for the given name.
        /// </summary>
        private static PdfArray? ResolveNameTree(PdfDictionary node, string name)
        {
            // Leaf node: flat /Names array [key val key val ...]
            var namesArr = node.Elements.GetArray("/Names");
            if (namesArr != null)
            {
                for (int i = 0; i + 1 < namesArr.Elements.Count; i += 2)
                {
                    var key = namesArr.Elements[i];
                    string keyStr = key is PdfString ks ? ks.Value : key?.ToString() ?? "";
                    if (keyStr == name)
                    {
                        PdfItem? val = DerefItem(namesArr.Elements[i + 1]);
                        if (val is PdfArray va) return va;
                        if (val is PdfDictionary vd) return vd.Elements.GetArray("/D");
                    }
                }
            }

            // Intermediate node: recurse into /Kids
            var kids = node.Elements.GetArray("/Kids");
            if (kids != null)
            {
                for (int i = 0; i < kids.Elements.Count; i++)
                {
                    PdfItem? kid = DerefItem(kids.Elements[i]);
                    if (kid is PdfDictionary kd)
                    {
                        var result = ResolveNameTree(kd, name);
                        if (result != null) return result;
                    }
                }
            }

            return null;
        }

    }
}
