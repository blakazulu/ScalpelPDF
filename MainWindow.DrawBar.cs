using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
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
        // Tool options (Draw / Highlight / Line / Text)
        //
        // The old floating settings bars over the canvas are gone (Task Home). The armed tool's
        // options are rebuilt as a card at the top of the task panel and, while the panel is
        // collapsed, as a swatch row in the floating tool pill (MainWindow.TaskRail.cs).
        // ShowDrawSettings / ShowTextSettings / Hide* keep their names: they now just say which
        // tool's options are shown.
        // ============================================================

        private static readonly Color[] SwatchColors =
        [
            Colors.Red, Colors.SaddleBrown, Colors.Orange, Colors.Gold,
            Colors.LimeGreen, Colors.DodgerBlue, Colors.MediumPurple,
            Colors.DeepPink, Colors.White, Colors.Black
        ];

        // Frozen cached brushes for hot-path UI construction
        private static readonly SolidColorBrush _swatchDimBorder   = Freeze(new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)));

        private static T Freeze<T>(T freezable) where T : System.Windows.Freezable
        {
            freezable.Freeze();
            return freezable;
        }

        /// <summary>The tool whose options are shown (Draw, Highlight, Line or Text), or null.</summary>
        private EditTool? _toolOptionsKind;

        private void ShowDrawSettings(EditTool tool)
        {
            _toolOptionsKind = tool;
            RefreshToolOptions();
        }

        private void HideDrawSettings()
        {
            if (_toolOptionsKind is EditTool.Draw or EditTool.Highlight or EditTool.Line)
            {
                _toolOptionsKind = null;
                RefreshToolOptions();
            }
        }

        private static bool IsStrokeTool(EditTool kind) => kind is EditTool.Draw or EditTool.Line;

        /// <summary>The colour the swatches mark as chosen for <paramref name="kind"/> (alpha dropped).</summary>
        private Color ActiveSwatchColor(EditTool kind) => kind switch
        {
            EditTool.Draw or EditTool.Line => Color.FromRgb(_drawColor.R, _drawColor.G, _drawColor.B),
            EditTool.Highlight => Color.FromRgb(_highlightColor.R, _highlightColor.G, _highlightColor.B),
            _ => Color.FromRgb(_textColor.R, _textColor.G, _textColor.B),
        };

        private void ApplySwatchColor(EditTool kind, Color c)
        {
            switch (kind)
            {
                case EditTool.Draw or EditTool.Line:
                    _drawColor = Color.FromArgb(_drawOpacity, c.R, c.G, c.B);
                    break;
                case EditTool.Highlight:
                    _highlightColor = Color.FromArgb(_highlightColor.A, c.R, c.G, c.B);
                    break;
                default:
                    _textColor = Color.FromRgb(c.R, c.G, c.B);
                    ApplyTextStyleToActiveBox();
                    break;
            }
            RefreshToolOptions(); // refresh the marked swatch
        }

        /// <summary>The colour swatches plus the "+" custom colour button.</summary>
        private WrapPanel BuildSwatchRow(EditTool kind, double size)
        {
            var row = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var active = ActiveSwatchColor(kind);
            foreach (var color in SwatchColors)
            {
                var c = color;
                bool isActive = c == active;
                var swatch = new Border
                {
                    Width = size, Height = size,
                    Background = Freeze(new SolidColorBrush(c)),
                    BorderThickness = new Thickness(isActive ? 2 : 1),
                    CornerRadius = new CornerRadius(size / 2),
                    Margin = new Thickness(2),
                    Cursor = Cursors.Hand,
                };
                swatch.SetResourceReference(Border.BorderBrushProperty, isActive ? "Accent" : "LineStrong");
                swatch.MouseLeftButtonDown += (_, e) => { ApplySwatchColor(kind, c); e.Handled = true; };
                row.Children.Add(swatch);
            }
            var plus = MakeCustomColorButton(active, picked => ApplySwatchColor(kind, picked));
            plus.Width = plus.Height = size;
            plus.CornerRadius = new CornerRadius(size / 2);
            plus.Margin = new Thickness(2);
            row.Children.Add(plus);
            return row;
        }

        private TextBlock ToolOptionLabel(string key)
        {
            var lbl = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"), FontSize = 12, FontWeight = FontWeights.Medium,
                Margin = new Thickness(0, 10, 0, 4),
            };
            lbl.SetResourceReference(TextBlock.TextProperty, key);
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextInk2");
            return lbl;
        }

        /// <summary>A labelled slider row with a live value read-out.</summary>
        private DockPanel ToolOptionSlider(double min, double max, double value, bool snap,
            Func<double, string> format, Action<double> onChange)
        {
            var readout = new TextBlock
            {
                Text = format(value), Width = 44, TextAlignment = TextAlignment.Right,
                FontFamily = (FontFamily)FindResource("FontUI"), FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };
            readout.SetResourceReference(TextBlock.ForegroundProperty, "TextInk2");
            DockPanel.SetDock(readout, Dock.Right);
            var slider = new Slider
            {
                Minimum = min, Maximum = max, Value = value, VerticalAlignment = VerticalAlignment.Center,
                TickFrequency = 1, IsSnapToTickEnabled = snap,
            };
            slider.ValueChanged += (_, e) => { readout.Text = format(e.NewValue); onChange(e.NewValue); };
            var row = new DockPanel { LastChildFill = true };
            row.Children.Add(readout);
            row.Children.Add(slider);
            return row;
        }

        /// <summary>
        /// The tool pill's one-line version of the options (shown while the task panel is collapsed):
        /// swatches, a size slider for Draw / Line / Text and an opacity slider for Draw / Line /
        /// Highlight, so collapsing the panel loses no option.
        /// </summary>
        private StackPanel BuildCompactToolOptions(EditTool kind)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(BuildSwatchRow(kind, 18));

            void AddSlider(string labelKey, DockPanel slider)
            {
                var sep = new Rectangle { Width = 1, Height = 20, Margin = new Thickness(10, 0, 10, 0) };
                sep.SetResourceReference(Shape.FillProperty, "LineSoft");
                row.Children.Add(sep);
                var lbl = new TextBlock
                {
                    FontFamily = (FontFamily)FindResource("FontUI"), FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0),
                };
                lbl.SetResourceReference(TextBlock.TextProperty, labelKey);
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextInk2");
                row.Children.Add(lbl);
                slider.Width = 130;
                slider.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(slider);
            }

            if (IsStrokeTool(kind))
                AddSlider("Str_ToolOpt_Size", ToolOptionSlider(1, 20, _drawWidth, snap: true,
                    v => $"{v:F0}px", v => _drawWidth = v));
            else if (kind == EditTool.Text)
                AddSlider("Str_ToolOpt_Size", ToolOptionSlider(8, 72, _textFontSize, snap: true,
                    v => $"{v:F0}", v => { _textFontSize = v; ApplyTextStyleToActiveBox(); }));

            if (kind != EditTool.Text)
                AddSlider("Str_ToolOpt_Opacity", ToolOptionSlider(10, 255, IsStrokeTool(kind) ? _drawOpacity : _highlightColor.A,
                    snap: false, v => $"{(int)(v / 255.0 * 100)}%", v => ApplyOpacity(kind, (byte)v)));
            return row;
        }

        private void ApplyOpacity(EditTool kind, byte a)
        {
            if (IsStrokeTool(kind))
            {
                _drawOpacity = a;
                _drawColor = Color.FromArgb(a, _drawColor.R, _drawColor.G, _drawColor.B);
            }
            else
            {
                _highlightColor = Color.FromArgb(a, _highlightColor.R, _highlightColor.G, _highlightColor.B);
            }
        }

        /// <summary>The options card for <paramref name="kind"/> at the top of the task panel.</summary>
        private Border BuildToolOptionsCard(EditTool kind)
        {
            var stack = new StackPanel();
            var (titleKey, _) = ToolLabel(kind);
            var head = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("FontUI"), FontSize = 13.5, FontWeight = FontWeights.SemiBold,
            };
            head.SetResourceReference(TextBlock.TextProperty, titleKey);
            head.SetResourceReference(TextBlock.ForegroundProperty, "TextInk");
            stack.Children.Add(head);
            stack.Children.Add(BuildToolOptionsContent(kind));

            var card = new Border
            {
                CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 12, 14, 14), Margin = new Thickness(0, 0, 0, 14),
                Child = stack,
            };
            card.SetResourceReference(Border.BackgroundProperty, "StepBg");
            card.SetResourceReference(Border.BorderBrushProperty, "StepActiveBorder");
            AutomationProperties.SetAutomationId(card, "ToolOptionsCard");
            return card;
        }

        /// <summary>
        /// The options of <paramref name="kind"/> without a heading or card: the Text size box,
        /// swatches, size and opacity. The toolbox puts this inside its own options surface, under
        /// the selected tool's title (MainWindow.Toolbox.cs).
        /// </summary>
        private StackPanel BuildToolOptionsContent(EditTool kind)
        {
            var stack = new StackPanel();
            if (kind == EditTool.Text)
            {
                stack.Children.Add(ToolOptionLabel("Str_ToolOpt_Size"));
                stack.Children.Add(BuildTextSizeBox());
            }

            stack.Children.Add(ToolOptionLabel("Str_ToolOpt_Color"));
            stack.Children.Add(BuildSwatchRow(kind, 22));

            if (IsStrokeTool(kind))
            {
                stack.Children.Add(ToolOptionLabel("Str_ToolOpt_Size"));
                stack.Children.Add(ToolOptionSlider(1, 20, _drawWidth, snap: true,
                    v => $"{v:F0}px", v => _drawWidth = v));
            }

            if (kind != EditTool.Text)
            {
                byte currentOpacity = IsStrokeTool(kind) ? _drawOpacity : _highlightColor.A;
                stack.Children.Add(ToolOptionLabel("Str_ToolOpt_Opacity"));
                stack.Children.Add(ToolOptionSlider(10, 255, currentOpacity, snap: false,
                    v => $"{(int)(v / 255.0 * 100)}%", v => ApplyOpacity(kind, (byte)v)));
            }
            return stack;
        }

        /// <summary>
        /// Builds the "+" custom-color affordance shown at the end of a swatch row. Opens the
        /// <see cref="ColorPickerDialog"/> seeded with <paramref name="seed"/> (alpha dropped);
        /// on OK, invokes <paramref name="onPicked"/> with the chosen opaque color.
        /// </summary>
        private Border MakeCustomColorButton(Color seed, Action<Color> onPicked)
        {
            var plus = new TextBlock
            {
                Text = "+",
                FontFamily = (FontFamily)FindResource("FontUI"), FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            plus.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");

            var btn = new Border
            {
                Width = 18, Height = 18,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Margin = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = plus,
                ToolTip = Loc("Str_ColorPicker_Custom")
            };
            btn.SetResourceReference(Border.BorderBrushProperty, "BorderDim");
            btn.MouseLeftButtonDown += (_, _) =>
            {
                var dlg = new ColorPickerDialog(this, Color.FromRgb(seed.R, seed.G, seed.B));
                if (dlg.ShowDialog() == true)
                    onPicked(dlg.SelectedColor);
            };
            return btn;
        }

    }
}
