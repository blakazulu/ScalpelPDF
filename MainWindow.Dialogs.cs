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
    // ============================================================
    // Themed dialog — replaces MessageBox for dark-UI consistency
    // ============================================================
    internal static class ScalpelDialog
    {
        // Pulls the current theme brush at call time so dialogs respect light/dark/HC themes.
        private static SolidColorBrush R(string key)
            => (SolidColorBrush)Application.Current.Resources[key];

#pragma warning disable IDE0060 // image intentionally kept for API parity with MessageBox; not yet rendered
        public static MessageBoxResult Show(
            Window? owner,
            string message,
            string title = "Scalpel",
            MessageBoxButton buttons = MessageBoxButton.OK,
            MessageBoxImage image = MessageBoxImage.None,
            bool destructiveYes = false)
#pragma warning restore IDE0060
        {
            // Enter presses `enter`, Esc (and closing the window without a button: Alt+F4, the
            // taskbar, accessibility tools) gives `esc`, as with MessageBox. Defaulting a closed
            // "Remove metadata?" confirm to OK made it go ahead and strip the document.
            var (enter, esc) = DialogDefaults.For(buttons, destructiveYes);
            var result = esc;

            // Every user-visible error/warning dialog goes through here, so log it centrally:
            // a bug report of "I got an error saying X" must be findable in the session log
            // even when the call site forgot to emit its own *.fail event.
            try
            {
                if (image == MessageBoxImage.Error)
                    Scalpel.Services.Logger.Error("Dialog", "dialog.error", message, data: new { title });
                else if (image == MessageBoxImage.Warning)
                    Scalpel.Services.Logger.Warn("Dialog", "dialog.warning", message, new { title });
            }
            catch { }

            var win = new Window
            {
                Title = title,
                Width = 380,
                SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = System.Windows.Media.Brushes.Transparent,
                WindowStartupLocation = owner != null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ResizeMode = ResizeMode.NoResize
            };

            var fontUI = (FontFamily)Application.Current.FindResource("FontUI");
            win.FontFamily = fontUI;

            var outerBorder = new Border
            {
                Background      = R("BgModal"),
                BorderBrush     = R("BorderDim"),
                BorderThickness = new Thickness(1),
                CornerRadius    = new CornerRadius(12),
                Effect          = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, BlurRadius = 24, ShadowDepth = 4, Opacity = 0.4, Direction = 270
                }
            };

            var root = new StackPanel();

            // Title bar
            var titleBar = new Border
            {
                Background   = R("BgPanel"),
                Padding      = new Thickness(16, 10, 16, 10),
                CornerRadius = new CornerRadius(11, 11, 0, 0)
            };
            titleBar.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) win.DragMove(); };
            titleBar.Child = new TextBlock
            {
                Text       = title,
                Foreground = R("TextPrimary"),
                FontWeight = FontWeights.SemiBold,
                FontSize   = (double)Application.Current.FindResource("FsDialogTitle"),
                FontFamily = fontUI
            };
            root.Children.Add(titleBar);

            // Message
            var msgBorder = new Border
            {
                Padding = new Thickness(20, 16, 20, 8),
                Child = new TextBlock
                {
                    Text         = message,
                    Foreground   = R("TextPrimary"),
                    FontFamily   = fontUI,
                    FontSize     = (double)Application.Current.FindResource("FsBody"),
                    TextWrapping = TextWrapping.Wrap
                }
            };
            root.Children.Add(msgBorder);

            // Buttons - Studio styles. The button Enter presses is the primary one, so the
            // highlight always shows what a stray Enter will do. Labels are localized.
            var btnPanel = new StackPanel
            {
                Orientation         = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            static string Label(string key, string fallback)
                => Application.Current.TryFindResource(key) as string ?? fallback;

            Button MakeBtn(string label, MessageBoxResult res)
            {
                var isDefault = res == enter;
                var styleKey = isDefault ? "StudioPrimaryButton" : "StudioToolButton";
                var btn = new Button
                {
                    Content   = label,
                    // A language-independent id ("DlgBtnNo", ...) for UI automation: the label
                    // itself is localized.
                    Name      = "DlgBtn" + res,
                    Style     = (Style)Application.Current.FindResource(styleKey),
                    Width     = 80,
                    Margin    = new Thickness(8, 0, 0, 0),
                    // Enter activates the default choice, Esc the cancelling one. Without these the
                    // dialog swallowed both keys and could only be answered with the mouse.
                    IsDefault = isDefault,
                    IsCancel  = res == esc
                };
                btn.Click += (_, _2) => { result = res; win.Close(); };
                return btn;
            }

            switch (buttons)
            {
                case MessageBoxButton.OK:
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_OK", "OK"), MessageBoxResult.OK));
                    break;
                case MessageBoxButton.OKCancel:
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_Cancel", "Cancel"), MessageBoxResult.Cancel));
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_OK", "OK"), MessageBoxResult.OK));
                    break;
                case MessageBoxButton.YesNo:
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_No", "No"), MessageBoxResult.No));
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_Yes", "Yes"), MessageBoxResult.Yes));
                    break;
                case MessageBoxButton.YesNoCancel:
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_Cancel", "Cancel"), MessageBoxResult.Cancel));
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_No", "No"), MessageBoxResult.No));
                    btnPanel.Children.Add(MakeBtn(Label("Str_Btn_Yes", "Yes"), MessageBoxResult.Yes));
                    break;
            }

            root.Children.Add(new Border
            {
                Padding = new Thickness(16, 8, 16, 16),
                Child   = btnPanel
            });

            outerBorder.Child = root;

            win.Content = outerBorder;
            win.ShowDialog();
            return result;
        }
    }
}
