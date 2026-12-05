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
        // Text tool settings bar
        // ============================================================

        private static readonly double[] TextFontSizes = [8, 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 64, 72];

        private void ApplyTextStyleToActiveBox()
        {
            if (_activeTextBox is null || _activeTextBox.Tag is TextEditContext) return;
            _activeTextBox.Foreground = new SolidColorBrush(_textColor);
            int pg = _activeTextBox.Tag is int tp ? tp : PageList.SelectedIndex;
            double fontCanvas = _textFontSize;
            if (_doc is not null && pg >= 0 && _renderDims.TryGetValue(pg, out var rd) && rd.h > 0)
            {
                double sy = _doc.Pages[pg].Height.Point / rd.h;
                if (sy > 0) fontCanvas = _textFontSize / sy;
            }
            _activeTextBox.FontSize = fontCanvas;
        }

        // The Text tool's options (size + colour) are part of the tool options card in the task
        // panel (MainWindow.DrawBar.cs BuildToolOptionsCard); these only say they are shown.
        private void ShowTextSettings()
        {
            _toolOptionsKind = EditTool.Text;
            RefreshToolOptions();
        }

        private void HideTextSettings()
        {
            if (_toolOptionsKind == EditTool.Text)
            {
                _toolOptionsKind = null;
                RefreshToolOptions();
            }
        }

        /// <summary>The editable font-size box of the Text tool's options.</summary>
        private ComboBox BuildTextSizeBox()
        {
            var sizeBox = new ComboBox
            {
                Width = 84, Height = 28,
                HorizontalAlignment = HorizontalAlignment.Left,
                Style = (Style)FindResource("DarkComboBox"),
                IsEditable = true,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(sizeBox, "TextSizeBox");
            foreach (var size in TextFontSizes)
                sizeBox.Items.Add(size.ToString("0"));
            sizeBox.Text = _textFontSize.ToString("0");
            sizeBox.SelectionChanged += (_, _) =>
            {
                if (sizeBox.SelectedItem is string s && double.TryParse(s, out double v) && v > 0)
                {
                    _textFontSize = v;
                    ApplyTextStyleToActiveBox();
                }
            };
            void ApplyTyped()
            {
                if (double.TryParse(sizeBox.Text, out double v) && v > 0)
                {
                    _textFontSize = v;
                    ApplyTextStyleToActiveBox();
                }
            }
            sizeBox.LostFocus += (_, _) => ApplyTyped();
            // Enter applies the typed size and stops there. Unhandled, it would reach the task
            // panel's default button (the wizard's Next or Save) when this box sits in the panel.
            sizeBox.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Return)) return;
                ApplyTyped();
                e.Handled = true;
            };
            return sizeBox;
        }

    }
}
