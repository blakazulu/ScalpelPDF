using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;

namespace Scalpel.Services
{
    /// <summary>One fillable widget: the page it sits on, its overlay key and field name.</summary>
    public sealed record FormFieldRef(int PageIndex, int ObjectNumber, string Name);

    /// <summary>
    /// Lists the fillable widgets of a document (WPF-free, PdfSharpCore only) for the Fill and sign
    /// wizard's "N fields found" and Previous/Next field buttons. It enumerates each page's /Annots
    /// Widget entries exactly like the form overlay (MainWindow.GetPageFormFields) so the count
    /// matches what is drawn: a widget needs a usable /Rect (at least 2 points each way), /FT and
    /// /Ff are resolved up the parent chain (nearest /FT, first NON-ZERO /Ff), a choice field
    /// without /Opt is skipped (the overlay renders nothing for it), and widgets not reachable from
    /// /AcroForm /Fields still count. Push buttons and read-only fields are left out. The parent
    /// chain also gives the dotted full field name. A field with several widgets yields one entry
    /// per widget. ObjectNumber is the widget's object number, or for an inline (direct) widget
    /// dictionary the overlay's synthetic key -(pageIndex * 10000 + indexInAnnots). Never throws:
    /// malformed input returns whatever was found so far.
    /// </summary>
    public static class FormFieldLocator
    {
        private const int FlagReadOnly = 1;            // bit 1
        private const int FlagPushButton = 1 << 16;    // bit 17
        private const int MaxDepth = 32;
        private const double MinSidePoints = 2;

        public static IReadOnlyList<FormFieldRef> Locate(PdfDocument doc)
        {
            var result = new List<(int Page, double Top, double Left, FormFieldRef Ref)>();
            try
            {
                if (doc is null) return [];
                int pageCount = doc.PageCount;
                for (int p = 0; p < pageCount; p++)
                {
                    try
                    {
                        var annots = doc.Pages[p].Elements.GetArray("/Annots");
                        if (annots is null) continue;
                        for (int i = 0; i < annots.Elements.Count; i++)
                        {
                            try
                            {
                                var item = annots.Elements[i];
                                var w = AsDict(item);
                                if (w is null) continue;
                                if (!(w.Elements["/Subtype"]?.ToString() ?? "").Contains("Widget")) continue;
                                if (!TryRect(w, out double top, out double left)) continue;
                                if (!Resolve(w, out string ft, out int ff, out bool hasOpt, out string name)) continue;

                                if (ft == "/Ch" && !hasOpt) continue;
                                if (ft == "/Btn" && (ff & FlagPushButton) != 0) continue;
                                if ((ff & FlagReadOnly) != 0) continue;

                                int obj = item is PdfReference r ? r.ObjectNumber : -1;
                                if (obj < 0) obj = -(p * 10000 + i);
                                result.Add((p, top, left, new FormFieldRef(p, obj, name)));
                            }
                            catch { /* skip this widget */ }
                        }
                    }
                    catch { /* next page */ }
                }
            }
            catch { /* return what we have */ }

            return result.OrderBy(x => x.Page).ThenByDescending(x => x.Top).ThenBy(x => x.Left)
                         .Select(x => x.Ref).ToList();
        }

        private static PdfDictionary? AsDict(PdfItem? item)
            => item is PdfReference r ? r.Value as PdfDictionary : item as PdfDictionary;

        private static bool TryRect(PdfDictionary w, out double top, out double left)
        {
            top = left = 0;
            var r = w.Elements.GetArray("/Rect");
            if (r is null || r.Elements.Count < 4) return false;
            double x1 = r.Elements.GetReal(0), y1 = r.Elements.GetReal(1);
            double x2 = r.Elements.GetReal(2), y2 = r.Elements.GetReal(3);
            if (Math.Abs(x2 - x1) < MinSidePoints || Math.Abs(y2 - y1) < MinSidePoints) return false;
            top = Math.Max(y1, y2);
            left = Math.Min(x1, x2);
            return true;
        }

        /// <summary>Walks the parent chain the way the overlay does.</summary>
        private static bool Resolve(PdfDictionary widget, out string ft, out int ff, out bool hasOpt, out string name)
        {
            ft = ""; ff = 0; hasOpt = false; name = "";
            var parts = new List<string>();
            var node = widget;
            for (int depth = 0; node is not null && depth <= MaxDepth; depth++)
            {
                if (ft.Length == 0 && node.Elements["/FT"] is not null)
                    ft = node.Elements["/FT"]?.ToString() ?? "";
                if (ff == 0 && node.Elements["/Ff"] is PdfInteger fi) ff = fi.Value;
                if (!hasOpt && node.Elements.GetArray("/Opt") is { } opt && opt.Elements.Count > 0) hasOpt = true;
                if (node.Elements["/T"] is PdfString ts && ts.Value.Length > 0) parts.Add(ts.Value);

                var parent = node.Elements["/Parent"];
                if (parent is null) break;
                node = AsDict(parent);
            }
            if (ft.Length == 0) ft = "/Tx";   // overlay default
            parts.Reverse();
            name = string.Join(".", parts);
            return true;
        }
    }
}
