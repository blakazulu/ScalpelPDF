using PdfSharpCore.Pdf;

namespace Scalpel.Services
{
    /// <summary>
    /// Builds the form XObjects Scalpel writes as a filled field's appearance (/AP /N) and
    /// attaches them to the widget. WPF-free so the save round trip can be unit tested.
    /// </summary>
    public static class FormXObjectBuilder
    {
        /// <summary>
        /// A /Type /XObject /Subtype /Form of size <paramref name="w"/> x <paramref name="h"/> with
        /// <paramref name="content"/> as its stream and an inline Helvetica (or ZapfDingbats) font
        /// resource named <paramref name="fontName"/>, registered as an indirect object of
        /// <paramref name="doc"/>. Null when the stream cannot be attached.
        /// </summary>
        public static PdfDictionary? Build(PdfDocument doc, string fontName, double w, double h, string content, bool isZaDb = false)
        {
            byte[] bytes = System.Text.Encoding.GetEncoding("iso-8859-1").GetBytes(content);

            var xobj = new PdfDictionary(doc);
            xobj.Elements["/Type"]     = new PdfName("/XObject");
            xobj.Elements["/Subtype"]  = new PdfName("/Form");
            xobj.Elements["/FormType"] = new PdfInteger(1);

            var bbox = new PdfArray(doc);
            bbox.Elements.Add(new PdfReal(0));
            bbox.Elements.Add(new PdfReal(0));
            bbox.Elements.Add(new PdfReal(w));
            bbox.Elements.Add(new PdfReal(h));
            xobj.Elements["/BBox"] = bbox;

            // Inline font resource - avoids adding top-level objects for every field.
            var fontEntry = new PdfDictionary(doc);
            fontEntry.Elements["/Type"]     = new PdfName("/Font");
            fontEntry.Elements["/Subtype"]  = new PdfName("/Type1");
            fontEntry.Elements["/BaseFont"] = isZaDb ? new PdfName("/ZapfDingbats") : new PdfName("/Helvetica");
            if (!isZaDb)
                fontEntry.Elements["/Encoding"] = new PdfName("/WinAnsiEncoding");

            var fontDict = new PdfDictionary(doc);
            fontDict.Elements[fontName] = fontEntry;

            var res = new PdfDictionary(doc);
            res.Elements["/Font"] = fontDict;
            xobj.Elements["/Resources"] = res;

            if (!TryAttachStreamBytes(xobj, bytes)) return null;

            doc.Internals.AddObject(xobj);
            return xobj;
        }

        /// <summary>Sets /AP /N on a widget annotation to <paramref name="xobj"/> (indirect ref), replacing any /AP.</summary>
        public static void AttachAppearance(PdfDictionary widgetAnn, PdfDictionary xobj)
        {
            var apDict = new PdfDictionary();
            apDict.Elements["/N"] = xobj.Reference;
            widgetAnn.Elements["/AP"] = apDict;
        }

        /// <summary>
        /// Attaches raw content bytes to a PdfDictionary as a stream. Uses PdfDictionary.PdfStream
        /// through reflection because its constructor is internal; falls back to the backing
        /// field if the property setter is not public.
        /// </summary>
        public static bool TryAttachStreamBytes(PdfDictionary dict, byte[] bytes)
        {
            try
            {
                var dictType   = typeof(PdfDictionary);
                var streamType = dictType.GetNestedType("PdfStream",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (streamType is null) return false;

                // Try (byte[], PdfDictionary) ctor first, then (byte[]) only
                System.Reflection.ConstructorInfo? ctor =
                    streamType.GetConstructor(
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                        null, [typeof(byte[]), typeof(PdfDictionary)], null) ??
                    streamType.GetConstructor(
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
                        null, [typeof(byte[])], null);
                if (ctor is null) return false;

                object streamObj = ctor.GetParameters().Length == 2
                    ? ctor.Invoke([bytes, dict])
                    : ctor.Invoke([bytes]);

                // That constructor does not set /Length (only the Value setter does). Without it
                // PdfSharpCore cannot read the saved file back ("Cannot retrieve stream length"),
                // so the reload after saving a filled-in text field failed.
                dict.Elements["/Length"] = new PdfInteger(bytes.Length);

                // Try public Stream property setter first
                var prop = dictType.GetProperty("Stream",
                    System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (prop?.CanWrite == true)
                {
                    prop.SetValue(dict, streamObj);
                    return true;
                }

                // Fall back to the backing field
                var field = dictType.GetField("_stream",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (field is not null)
                {
                    field.SetValue(dict, streamObj);
                    return true;
                }

                return false;
            }
            catch { return false; }
        }
    }
}
