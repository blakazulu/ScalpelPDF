using PdfSharpCore.Pdf;
using PdfSharpCore.Pdf.Advanced;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class FormFieldLocatorTests
    {
        private static PdfDocument NewDoc(int pages)
        {
            var doc = new PdfDocument();
            for (int i = 0; i < pages; i++) doc.AddPage();
            return doc;
        }

        private static PdfArray Rect(double x1, double y1, double x2, double y2)
        {
            var a = new PdfArray();
            a.Elements.Add(new PdfReal(x1));
            a.Elements.Add(new PdfReal(y1));
            a.Elements.Add(new PdfReal(x2));
            a.Elements.Add(new PdfReal(y2));
            return a;
        }

        private static PdfDictionary NewObj(PdfDocument doc)
        {
            var d = new PdfDictionary(doc);
            doc.Internals.AddObject(d);
            return d;
        }

        /// <summary>Adds a merged field+widget dictionary to a page and returns it (not yet in /Fields).</summary>
        private static PdfDictionary Merged(PdfDocument doc, int page, string name, string ft,
                                            int ff = 0, double top = 700)
        {
            var d = NewObj(doc);
            d.Elements["/Type"] = new PdfName("/Annot");
            d.Elements["/Subtype"] = new PdfName("/Widget");
            d.Elements["/FT"] = new PdfName(ft);
            d.Elements["/T"] = new PdfString(name);
            if (ff != 0) d.Elements["/Ff"] = new PdfInteger(ff);
            d.Elements["/Rect"] = Rect(50, top - 20, 200, top);
            AddAnnot(doc.Pages[page], d);
            return d;
        }

        private static void AddAnnot(PdfPage page, PdfDictionary d)
        {
            var annots = page.Elements.GetArray("/Annots");
            if (annots is null)
            {
                annots = new PdfArray(page.Owner);
                page.Elements["/Annots"] = annots;
            }
            annots.Elements.Add(d.Reference!);
        }

        private static void SetFields(PdfDocument doc, params PdfDictionary[] fields)
        {
            var acro = new PdfDictionary(doc);
            var arr = new PdfArray(doc);
            foreach (var f in fields) arr.Elements.Add(f.Reference!);
            acro.Elements["/Fields"] = arr;
            doc.Internals.Catalog.Elements["/AcroForm"] = acro;
        }

        [Fact]
        public void Locate_CountsTextAndCheckboxFields()
        {
            var doc = NewDoc(2);
            var a = Merged(doc, 0, "a", "/Tx", top: 700);
            var b = Merged(doc, 0, "b", "/Tx", top: 600);
            var c = Merged(doc, 1, "c", "/Btn", top: 700);
            SetFields(doc, a, b, c);

            var found = FormFieldLocator.Locate(doc);

            Assert.Equal(3, found.Count);
            Assert.Equal(new[] { 0, 0, 1 }, found.Select(f => f.PageIndex).ToArray());
            Assert.Equal(new[] { "a", "b", "c" }, found.Select(f => f.Name).ToArray());
            Assert.Equal(a.Internals.ObjectNumber, found[0].ObjectNumber);
        }

        [Fact]
        public void Locate_OrdersTopToBottomWithinAPage()
        {
            var doc = NewDoc(1);
            var low = Merged(doc, 0, "low", "/Tx", top: 300);
            var high = Merged(doc, 0, "high", "/Tx", top: 700);
            SetFields(doc, low, high);

            var found = FormFieldLocator.Locate(doc);

            Assert.Equal(new[] { "high", "low" }, found.Select(f => f.Name).ToArray());
        }

        [Fact]
        public void Locate_SkipsPushButtonsAndReadOnly()
        {
            var doc = NewDoc(1);
            var text = Merged(doc, 0, "text", "/Tx");
            var push = Merged(doc, 0, "push", "/Btn", ff: 1 << 16);
            var ro = Merged(doc, 0, "ro", "/Tx", ff: 1);
            var check = Merged(doc, 0, "check", "/Btn");
            SetFields(doc, text, push, ro, check);

            var found = FormFieldLocator.Locate(doc);

            Assert.Equal(new[] { "text", "check" }.OrderBy(x => x), found.Select(f => f.Name).OrderBy(x => x));
        }

        [Fact]
        public void Locate_WalksKids()
        {
            var doc = NewDoc(2);
            // Parent field "grp" (/FT /Tx inherited) with two named children, one per page.
            var parent = NewObj(doc);
            parent.Elements["/T"] = new PdfString("grp");
            parent.Elements["/FT"] = new PdfName("/Tx");
            var kids = new PdfArray(doc);
            foreach (var (page, name) in new[] { (0, "x"), (1, "y") })
            {
                var kid = NewObj(doc);
                kid.Elements["/Subtype"] = new PdfName("/Widget");
                kid.Elements["/T"] = new PdfString(name);
                kid.Elements["/Parent"] = parent.Reference!;
                kid.Elements["/Rect"] = Rect(10, 10, 100, 30);
                AddAnnot(doc.Pages[page], kid);
                kids.Elements.Add(kid.Reference!);
            }
            parent.Elements["/Kids"] = kids;

            // Second field with two unnamed widgets (same field on two pages).
            var multi = NewObj(doc);
            multi.Elements["/T"] = new PdfString("multi");
            multi.Elements["/FT"] = new PdfName("/Tx");
            var mkids = new PdfArray(doc);
            for (int p = 0; p < 2; p++)
            {
                var w = NewObj(doc);
                w.Elements["/Subtype"] = new PdfName("/Widget");
                w.Elements["/Parent"] = multi.Reference!;
                w.Elements["/Rect"] = Rect(10, 400, 100, 420);
                AddAnnot(doc.Pages[p], w);
                mkids.Elements.Add(w.Reference!);
            }
            multi.Elements["/Kids"] = mkids;

            SetFields(doc, parent, multi);

            var found = FormFieldLocator.Locate(doc);

            Assert.Equal(4, found.Count);
            Assert.Contains(found, f => f.Name == "grp.x" && f.PageIndex == 0);
            Assert.Contains(found, f => f.Name == "grp.y" && f.PageIndex == 1);
            Assert.Equal(2, found.Count(f => f.Name == "multi"));
        }

        [Fact]
        public void Locate_InheritsReadOnlyFromParent()
        {
            var doc = NewDoc(1);
            var parent = NewObj(doc);
            parent.Elements["/T"] = new PdfString("p");
            parent.Elements["/FT"] = new PdfName("/Tx");
            parent.Elements["/Ff"] = new PdfInteger(1);
            var kid = NewObj(doc);
            kid.Elements["/Subtype"] = new PdfName("/Widget");
            kid.Elements["/Parent"] = parent.Reference!;
            kid.Elements["/Rect"] = Rect(10, 10, 100, 30);
            AddAnnot(doc.Pages[0], kid);
            var kids = new PdfArray(doc);
            kids.Elements.Add(kid.Reference!);
            parent.Elements["/Kids"] = kids;
            SetFields(doc, parent);

            Assert.Empty(FormFieldLocator.Locate(doc));
        }

        [Fact]
        public void Locate_NoAcroForm_ReturnsEmpty()
        {
            Assert.Empty(FormFieldLocator.Locate(NewDoc(1)));
        }

        [Fact]
        public void Locate_MalformedFieldsArray_DoesNotThrow()
        {
            var doc = NewDoc(1);
            var good = Merged(doc, 0, "good", "/Tx");
            var acro = new PdfDictionary(doc);
            var arr = new PdfArray(doc);
            arr.Elements.Add(new PdfInteger(7));
            arr.Elements.Add(new PdfString("junk"));
            arr.Elements.Add(new PdfDictionary(doc));
            arr.Elements.Add(good.Reference!);
            acro.Elements["/Fields"] = arr;
            doc.Internals.Catalog.Elements["/AcroForm"] = acro;

            var found = FormFieldLocator.Locate(doc);

            Assert.Single(found);

            // A wrong-typed /Fields no longer matters (widgets come from page /Annots), and a null
            // document must not throw.
            doc.Internals.Catalog.Elements["/AcroForm"] = new PdfDictionary(doc);
            ((PdfDictionary)doc.Internals.Catalog.Elements["/AcroForm"]!).Elements["/Fields"] = new PdfInteger(3);
            Assert.Single(FormFieldLocator.Locate(doc));
            Assert.Empty(FormFieldLocator.Locate(null!));
        }

        [Fact]
        public void Locate_SkipsChoiceWithoutOptions()
        {
            var doc = NewDoc(1);
            var noOpt = Merged(doc, 0, "noopt", "/Ch");
            var withOpt = Merged(doc, 0, "withopt", "/Ch", top: 500);
            var opts = new PdfArray(doc);
            opts.Elements.Add(new PdfString("one"));
            withOpt.Elements["/Opt"] = opts;
            SetFields(doc, noOpt, withOpt);

            Assert.Equal(new[] { "withopt" }, FormFieldLocator.Locate(doc).Select(f => f.Name).ToArray());
        }

        [Fact]
        public void Locate_SkipsZeroSizeRect()
        {
            var doc = NewDoc(1);
            var tiny = Merged(doc, 0, "tiny", "/Tx");
            tiny.Elements["/Rect"] = Rect(50, 50, 51, 80);
            var none = Merged(doc, 0, "none", "/Tx", top: 500);
            none.Elements.Remove("/Rect");
            var ok = Merged(doc, 0, "ok", "/Tx", top: 300);
            SetFields(doc, tiny, none, ok);

            Assert.Equal(new[] { "ok" }, FormFieldLocator.Locate(doc).Select(f => f.Name).ToArray());
        }

        [Fact]
        public void Locate_IncludesOrphanWidget()
        {
            var doc = NewDoc(1);
            Merged(doc, 0, "orphan", "/Tx");   // on the page, never added to /Fields (no AcroForm at all)

            var found = FormFieldLocator.Locate(doc);

            Assert.Single(found);
            Assert.Equal("orphan", found[0].Name);
        }

        [Fact]
        public void Locate_ReadOnlyParentWinsOverZeroFf()
        {
            var doc = NewDoc(1);
            var parent = NewObj(doc);
            parent.Elements["/T"] = new PdfString("p");
            parent.Elements["/FT"] = new PdfName("/Tx");
            parent.Elements["/Ff"] = new PdfInteger(1);
            var kid = NewObj(doc);
            kid.Elements["/Subtype"] = new PdfName("/Widget");
            kid.Elements["/Parent"] = parent.Reference!;
            kid.Elements["/Ff"] = new PdfInteger(0);
            kid.Elements["/Rect"] = Rect(10, 10, 100, 30);
            AddAnnot(doc.Pages[0], kid);

            Assert.Empty(FormFieldLocator.Locate(doc));
        }

        [Fact]
        public void Locate_InlineWidgetGetsSyntheticNegativeKey()
        {
            var doc = NewDoc(2);
            var annots = new PdfArray(doc);
            for (int i = 0; i < 2; i++)
            {
                var w = new PdfDictionary(doc);   // direct, not an indirect object
                w.Elements["/Subtype"] = new PdfName("/Widget");
                w.Elements["/FT"] = new PdfName("/Tx");
                w.Elements["/T"] = new PdfString("n" + i);
                w.Elements["/Rect"] = Rect(10, 700 - i * 100, 100, 720 - i * 100);
                annots.Elements.Add(w);
            }
            doc.Pages[1].Elements["/Annots"] = annots;

            var found = FormFieldLocator.Locate(doc);

            Assert.Equal(new[] { -(10000 + 0), -(10000 + 1) }, found.Select(f => f.ObjectNumber).ToArray());
        }
    }
}
