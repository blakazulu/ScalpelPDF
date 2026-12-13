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
        // Sidebar outline/bookmark panel
        // ============================================================

        private void SidebarPagesTab_Click(object sender, RoutedEventArgs e) => SwitchSidebarToPagesTab();
        private void SidebarOutlinesTab_Click(object sender, RoutedEventArgs e) => SwitchSidebarToOutlinesTab();

        private const double SidebarMaxPages   = 260;
        private const double SidebarMaxOutlines = 480;

        private void SwitchSidebarToPagesTab()
        {
            _sidebarShowingOutlines = false;
            PageList.Visibility = Visibility.Visible;
            OutlineScrollViewer.Visibility = Visibility.Collapsed;
            PageControlsRow.Visibility = Visibility.Visible;
            SidebarPagesTab.SetResourceReference(Control.ForegroundProperty, "AccentText");
            SidebarOutlinesTab.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
            // Save current outlines width before snapping back to pages.
            if (!_sidebarCollapsed && _sidebarCol.ActualWidth > 0)
                _savedOutlinesWidth = Math.Min(_sidebarCol.ActualWidth, SidebarMaxOutlines);

            SidebarSplitter.IsEnabled = false;
            _sidebarCol.MaxWidth = SidebarMaxPages;
            if (!_sidebarCollapsed)
            {
                double target = _savedPagesWidth;
                Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Render,
                    (Action)(() => _sidebarCol.Width = new GridLength(target)));
            }
        }

        private void SwitchSidebarToOutlinesTab()
        {
            // Save current pages width, then restore (or auto-fit) the outlines width.
            if (!_sidebarCollapsed && _sidebarCol.ActualWidth > 0)
                _savedPagesWidth = Math.Min(_sidebarCol.ActualWidth, SidebarMaxPages);

            _sidebarShowingOutlines = true;
            PageList.Visibility = Visibility.Collapsed;
            OutlineScrollViewer.Visibility = Visibility.Visible;
            PageControlsRow.Visibility = Visibility.Collapsed;
            SidebarPagesTab.SetResourceReference(Control.ForegroundProperty, "TextSecondary");
            SidebarOutlinesTab.SetResourceReference(Control.ForegroundProperty, "AccentText");
            SidebarSplitter.IsEnabled = true;
            _sidebarCol.MaxWidth = SidebarMaxOutlines;
            if (!_sidebarCollapsed)
            {
                if (!_outlinesFitted)
                    Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Render,
                        (Action)AutoFitOutlineWidth);
                else
                {
                    double target = _savedOutlinesWidth;
                    Dispatcher.BeginInvoke(
                        System.Windows.Threading.DispatcherPriority.Render,
                        (Action)(() => _sidebarCol.Width = new GridLength(target)));
                }
            }
        }

        /// <summary>
        /// Sizes the sidebar to fit the widest outline item by measuring each item's
        /// text width via FormattedText plus its indentation depth.
        /// </summary>
        private void AutoFitOutlineWidth()
        {
            if (_sidebarCollapsed) return;

            var typeface = new Typeface(
                OutlineTree.FontFamily, OutlineTree.FontStyle,
                OutlineTree.FontWeight, OutlineTree.FontStretch);
            double em  = OutlineTree.FontSize;
            double max = 0;

            void Walk(ItemCollection items, int depth)
            {
                foreach (TreeViewItem node in items)
                {
                    var ft = new System.Windows.Media.FormattedText(
                        node.Header?.ToString() ?? string.Empty,
                        System.Globalization.CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight, typeface, em, Brushes.White,
                        /*pixelsPerDip*/ 1.0);
                    // 19 px indent per level + 19 px toggle + text + 12 px item padding
                    double w = depth * 19.0 + 19.0 + ft.Width + 12.0;
                    if (w > max) max = w;
                    if (node.Items.Count > 0)
                        Walk(node.Items, depth + 1);
                }
            }

            Walk(OutlineTree.Items, 0);

            // TreeView outer padding (8 px) + sidebar margins + scrollbar gutter (~36 px)
            double target = Math.Max(160.0, Math.Min(max + 44.0, SidebarMaxOutlines));
            _savedOutlinesWidth = target;
            _outlinesFitted     = true;
            _sidebarCol.Width   = new GridLength(target);
        }

        private void OutlineTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (e.NewValue is TreeViewItem item && item.Tag is int pageIdx && pageIdx >= 0 && _doc is not null)
            {
                if (pageIdx < _doc.PageCount)
                    PageList.SelectedIndex = pageIdx;
            }
        }

        /// <summary>One outline (bookmark) entry: its title, its page (-1: none) and its children.</summary>
        private sealed record OutlineNode(string Title, int PageIndex, List<OutlineNode> Children);

        /// <summary>
        /// The outline of <paramref name="doc"/> as a tree (empty when it has none or it cannot be
        /// read). Shared by the sidebar's Outlines tab and Read's Outline tool (MainWindow.ReadPanel.cs).
        /// </summary>
        private List<OutlineNode> ReadOutlineNodes(PdfDocument? doc)
        {
            var nodes = new List<OutlineNode>();
            if (doc is null) return nodes;
            try
            {
                // Only touch Outlines when the Catalog already has one. Reading doc.Outlines
                // on a bookmark-less PDF makes PdfSharpCore create an empty outline object it
                // then never serialises - the saved file gets a dangling xref entry and
                // PdfSharpCore cannot reopen its own output (see Services/PdfSaveGuard.cs).
                if (!doc.Internals.Catalog.Elements.ContainsKey("/Outlines")) return nodes;
                var outlines = doc.Outlines;
                if (outlines is null || outlines.Count == 0) return nodes;
                AddOutlineNodes(nodes, doc, outlines);
            }
            catch
            {
                // Malformed outline: show none rather than crash.
                nodes.Clear();
            }
            return nodes;
        }

        private void AddOutlineNodes(List<OutlineNode> target, PdfDocument doc, PdfSharpCore.Pdf.PdfOutlineCollection outlines)
        {
            foreach (PdfSharpCore.Pdf.PdfOutline outline in outlines)
            {
                var children = new List<OutlineNode>();
                if (outline.Outlines is not null && outline.Outlines.Count > 0)
                    AddOutlineNodes(children, doc, outline.Outlines);
                string title = string.IsNullOrEmpty(outline.Title) ? Loc("Str_Outline_Untitled") : outline.Title;
                target.Add(new OutlineNode(title, GetOutlinePageIndex(doc, outline), children));
            }
        }

        private void LoadOutlines()
        {
            _outlinesFitted = false;   // triggers auto-fit on next tab switch
            OutlineTree.Items.Clear();
            var nodes = ReadOutlineNodes(_doc);
            SidebarOutlinesTab.IsEnabled = nodes.Count > 0;
            AddOutlineItems(OutlineTree.Items, nodes, null);
        }

        /// <summary>Adds <paramref name="nodes"/> as TreeViewItems (Tag = page index), optionally recoloured.</summary>
        private void AddOutlineItems(ItemCollection target, List<OutlineNode> nodes, string? foregroundKey)
        {
            foreach (var node in nodes)
            {
                var item = new TreeViewItem
                {
                    Header = node.Title,
                    IsExpanded = true,
                    Tag = node.PageIndex,
                    ToolTip = node.PageIndex >= 0 ? string.Format(Loc("Str_PageN"), node.PageIndex + 1) : null,
                    Style = (Style)FindResource("OutlineItemStyle")
                };
                if (foregroundKey is not null) item.SetResourceReference(Control.ForegroundProperty, foregroundKey);
                if (node.Children.Count > 0) AddOutlineItems(item.Items, node.Children, foregroundKey);
                target.Add(item);
            }
        }

        private static int GetOutlinePageIndex(PdfDocument doc, PdfSharpCore.Pdf.PdfOutline outline)
        {
            if (outline.DestinationPage is PdfSharpCore.Pdf.PdfPage destPage)
            {
                for (int i = 0; i < doc.PageCount; i++)
                    if (ReferenceEquals(doc.Pages[i], destPage)) return i;
            }
            return -1;
        }

        private void ToolSelect_Click(object sender, RoutedEventArgs e) => SetTool(EditTool.Select);
        private void ToolText_Click(object sender, RoutedEventArgs e) => SetTool(EditTool.Text);
        private void ToolHighlight_Click(object sender, RoutedEventArgs e) => SetTool(EditTool.Highlight);
        private void ToolDraw_Click(object sender, RoutedEventArgs e) => SetTool(EditTool.Draw);
        private void ToolLine_Click(object sender, RoutedEventArgs e) => SetTool(EditTool.Line);
        private void ToolImage_Click(object sender, RoutedEventArgs e) => SetTool(EditTool.Image);
        private void ToolCrop_Click(object sender, RoutedEventArgs e) => SetTool(EditTool.Crop);
        private void ToolSignature_Click(object sender, RoutedEventArgs e)
        {
            if (_signaturePopup is not null)
            {
                HideSignaturePopup();
                if (_currentTool == EditTool.Signature && _pendingSignature is null)
                    SetTool(EditTool.Select);
                return;
            }
            SetTool(EditTool.Signature);
            if (_currentTool != EditTool.Signature) return;   // refused by the document's owner permissions
            ShowSignaturePopup();
        }

    }
}
