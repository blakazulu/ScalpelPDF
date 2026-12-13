using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Scalpel.Services;

namespace Scalpel
{
    /// <summary>
    /// The four-corner picker of Straighten, drawn over the canvas (Task Home stage 2, Task 6; it
    /// replaced the StraightenWindow dialog). Shows the rendered page fitted inside itself and four
    /// handles the user drags onto the corners of the paper in the photo, joined by an outline.
    /// <para><see cref="Corners"/> are fractions of the image (0..1), in the order top-left,
    /// top-right, bottom-right, bottom-left that <see cref="PerspectiveWarp.Apply"/> takes; the
    /// array is the caller's and is updated in place during a drag, with <see cref="CornersChanged"/>
    /// raised after every move. The maths (start inset, clamping, convexity, grabbing) is
    /// <see cref="CornerPickerMath"/>. Image coordinates never mirror: the host keeps this control
    /// left-to-right in a right-to-left window.</para>
    /// </summary>
    internal sealed class CornerPicker : FrameworkElement
    {
        /// <summary>Handle radius on screen, and how far from a handle a press still grabs it.</summary>
        private const double HandleRadius = 8;
        private const double GrabReach = 30;

        private readonly BitmapSource _image;
        private int _dragging = -1;

        /// <summary>The colour of the outline and the handles (a theme token, set by resource reference).</summary>
        public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
            nameof(AccentBrush), typeof(Brush), typeof(CornerPicker),
            new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>The ring around each handle, so it shows on light and dark photos alike.</summary>
        public static readonly DependencyProperty HandleRingBrushProperty = DependencyProperty.Register(
            nameof(HandleRingBrush), typeof(Brush), typeof(CornerPicker),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush AccentBrush
        {
            get => (Brush)GetValue(AccentBrushProperty);
            set => SetValue(AccentBrushProperty, value);
        }

        public Brush HandleRingBrush
        {
            get => (Brush)GetValue(HandleRingBrushProperty);
            set => SetValue(HandleRingBrushProperty, value);
        }

        /// <summary>The four corners as fractions of the image (top-left, top-right, bottom-right, bottom-left).</summary>
        public Point[] Corners { get; }

        /// <summary>Raised after a corner moved.</summary>
        public event EventHandler? CornersChanged;

        /// <param name="image">The rendered page (frozen).</param>
        /// <param name="corners">Four corners as fractions of the image; kept and updated in place.</param>
        public CornerPicker(BitmapSource image, Point[] corners)
        {
            if (corners is null || corners.Length != 4) throw new ArgumentException("Four corners are required.", nameof(corners));
            _image = image;
            Corners = corners;
            Focusable = false;
            ClipToBounds = true;
            // Image coordinates are never mirrored, whatever the window's direction.
            FlowDirection = FlowDirection.LeftToRight;
            AutomationProperties.SetAutomationId(this, "StraightenPicker");
            SetResourceReference(AccentBrushProperty, "Accent");
            SetResourceReference(HandleRingBrushProperty, "TextOnAccent");
        }

        /// <summary>Where the image is drawn: fitted (uniform) and centred in the control.</summary>
        private Rect ImageBounds()
        {
            double availW = ActualWidth, availH = ActualHeight;
            if (availW <= 0 || availH <= 0 || _image.PixelWidth <= 0 || _image.PixelHeight <= 0)
                return new Rect(0, 0, Math.Max(1, availW), Math.Max(1, availH));
            double scale = Math.Min(availW / _image.PixelWidth, availH / _image.PixelHeight);
            double w = _image.PixelWidth * scale, h = _image.PixelHeight * scale;
            return new Rect((availW - w) / 2, (availH - h) / 2, w, h);
        }

        /// <summary>The corners in control coordinates, for the image as it is drawn now.</summary>
        private Point[] ScreenCorners(Rect bounds)
        {
            var pts = new Point[4];
            for (int i = 0; i < 4; i++)
                pts[i] = new Point(bounds.X + Corners[i].X * bounds.Width, bounds.Y + Corners[i].Y * bounds.Height);
            return pts;
        }

        protected override void OnRender(DrawingContext dc)
        {
            // A transparent back so a press anywhere reaches the control (and grabs the nearest handle).
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            Rect bounds = ImageBounds();
            dc.DrawImage(_image, bounds);

            var pts = ScreenCorners(bounds);
            bool ok = CornerPickerMath.IsConvex(Corners);
            var accent = AccentBrush;
            var outlinePen = new Pen(accent, 2);
            if (!ok) outlinePen.DashStyle = DashStyles.Dash;   // crossed corners: Apply is off, the outline says so
            outlinePen.Freeze();

            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(pts[0], isFilled: true, isClosed: true);
                g.PolyLineTo(new[] { pts[1], pts[2], pts[3] }, isStroked: true, isSmoothJoin: false);
            }
            geometry.Freeze();
            // A light wash of the accent inside the outline, so the marked page reads at a glance.
            Color tint = accent is SolidColorBrush sb ? sb.Color : Colors.Transparent;
            var fill = new SolidColorBrush(Color.FromArgb(40, tint.R, tint.G, tint.B));
            fill.Freeze();
            dc.DrawGeometry(fill, outlinePen, geometry);

            var ringPen = new Pen(HandleRingBrush, 2);
            ringPen.Freeze();
            for (int i = 0; i < 4; i++)
                dc.DrawEllipse(accent, ringPen, pts[i], HandleRadius, HandleRadius);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            var pts = ScreenCorners(ImageBounds());
            int pick = CornerPickerMath.NearestCorner(pts, e.GetPosition(this), GrabReach);
            if (pick < 0) return;
            _dragging = pick;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point p = e.GetPosition(this);
            Rect bounds = ImageBounds();
            if (_dragging < 0 || e.LeftButton != MouseButtonState.Pressed)
            {
                // Hovering a handle shows it can be moved.
                Cursor = CornerPickerMath.NearestCorner(ScreenCorners(bounds), p, GrabReach) >= 0 ? Cursors.SizeAll : null;
                return;
            }
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            Point local = CornerPickerMath.Clamp(new Point(p.X - bounds.X, p.Y - bounds.Y), bounds.Width, bounds.Height);
            Corners[_dragging] = new Point(local.X / bounds.Width, local.Y / bounds.Height);
            InvalidateVisual();
            CornersChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_dragging < 0) return;
            _dragging = -1;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _dragging = -1;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            InvalidateVisual();
        }
    }
}
