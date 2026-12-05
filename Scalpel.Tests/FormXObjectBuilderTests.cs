using System.IO;
using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.IO;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class FormXObjectBuilderTests
    {
        /// <summary>A one-page document with a merged text field + widget named "Name".</summary>
        private static (PdfDocument Doc, PdfDictionary Widget) FormDoc()
        {
            var doc = new PdfDocument();
            var page = doc.AddPage();

            var widget = new PdfDictionary(doc);
            doc.Internals.AddObject(widget);
            widget.Elements["/Type"] = new PdfName("/Annot");
            widget.Elements["/Subtype"] = new PdfName("/Widget");
            widget.Elements["/FT"] = new PdfName("/Tx");
            widget.Elements["/T"] = new PdfString("Name");
            var rect = new PdfArray(doc);
            foreach (var v in new[] { 100.0, 600, 360, 620 }) rect.Elements.Add(new PdfReal(v));
            widget.Elements["/Rect"] = rect;

            var annots = new PdfArray(doc);
            annots.Elements.Add(widget.Reference!);
            page.Elements["/Annots"] = annots;

            var acro = new PdfDictionary(doc);
            var fields = new PdfArray(doc);
            fields.Elements.Add(widget.Reference!);
            acro.Elements["/Fields"] = fields;
            doc.Internals.Catalog.Elements["/AcroForm"] = acro;
            return (doc, widget);
        }

        private static byte[] SaveToBytes(PdfDocument doc)
        {
            using var ms = new MemoryStream();
            doc.Save(ms, false);
            return ms.ToArray();
        }

        [Fact]
        public void FilledTextField_SavedWithItsAppearance_ReopensForModify()
        {
            var (doc, widget) = FormDoc();
            widget.Elements["/V"] = new PdfString("Jane Doe");
            string content = FormAppearance.BuildTextFieldContent("Jane Doe", "/Helv", 11, 260, 20, multiline: false);

            var xobj = FormXObjectBuilder.Build(doc, "/Helv", 260, 20, content);
            Assert.NotNull(xobj);
            FormXObjectBuilder.AttachAppearance(widget, xobj!);
            byte[] saved = SaveToBytes(doc);

            // The reload after a save opens the file again for modification; it used to fail with
            // "Cannot retrieve stream length" because the appearance stream had no /Length.
            using var reopened = PdfReader.Open(new MemoryStream(saved), PdfDocumentOpenMode.Modify);
            var annots = reopened.Pages[0].Elements.GetArray("/Annots")!;
            var w = (PdfDictionary)((PdfSharpCore.Pdf.Advanced.PdfReference)annots.Elements[0]).Value;
            var ap = w.Elements.GetDictionary("/AP")!;
            var n = (PdfDictionary)((PdfSharpCore.Pdf.Advanced.PdfReference)ap.Elements["/N"]!).Value;
            Assert.Equal("Jane Doe", w.Elements.GetString("/V"));
            Assert.Contains("(Jane Doe) Tj", System.Text.Encoding.GetEncoding("iso-8859-1").GetString(n.Stream.Value));
        }

        [Fact]
        public void Build_WritesTheStreamLength()
        {
            var (doc, _) = FormDoc();
            const string content = "/Tx BMC\nEMC";

            var xobj = FormXObjectBuilder.Build(doc, "/Helv", 100, 20, content);

            Assert.NotNull(xobj);
            Assert.Equal(content.Length, xobj!.Elements.GetInteger("/Length"));
        }

        [Fact]
        public void CheckBoxAppearance_UsesZapfDingbatsWithoutEncoding()
        {
            var (doc, _) = FormDoc();

            var xobj = FormXObjectBuilder.Build(doc, "/ZaDb", 18, 18, "q Q", isZaDb: true);

            var font = xobj!.Elements.GetDictionary("/Resources")!.Elements.GetDictionary("/Font")!.Elements.GetDictionary("/ZaDb")!;
            Assert.Equal("/ZapfDingbats", font.Elements.GetName("/BaseFont"));
            Assert.False(font.Elements.ContainsKey("/Encoding"));
        }
    }
}
