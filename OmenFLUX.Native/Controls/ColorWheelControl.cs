using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using OmenFLUX.Models;

namespace OmenFLUX.Controls
{
    /// <summary>
    /// Native WPF circular HSV Color Wheel matching OmenFLUX Chroma Studio.
    /// Renders at 2x resolution via WriteableBitmap for crisp HiDPI edges.
    /// </summary>
    public sealed class ColorWheelControl : Grid
    {
        private const int LogicalSize = 126;
        private const int PixelSize = 252;

        private readonly Border _outerRing;
        private readonly Image _wheelImage;
        private readonly WriteableBitmap _bitmap;
        private readonly byte[] _pixelBuffer;
        private readonly Canvas _overlayCanvas;
        private readonly Ellipse _handleDot;

        private double _hue; // 0..360
        private double _saturation = 1.0; // 0..1
        private double _value = 1.0; // 0..1
        private double _lastRenderedValue = -1.0;
        private bool _isDragging;

        public event Action<RgbColor>? ColorChanged;

        public double CurrentValue => _value;

        public ColorWheelControl()
        {
            Width = LogicalSize;
            Height = LogicalSize;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            Cursor = Cursors.Cross;

            _bitmap = new WriteableBitmap(PixelSize, PixelSize, 96, 96, PixelFormats.Bgra32, null);
            _pixelBuffer = new byte[PixelSize * PixelSize * 4];

            _outerRing = new Border
            {
                Width = LogicalSize,
                Height = LogicalSize,
                CornerRadius = new CornerRadius(LogicalSize / 2.0),
                BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255)),
                Background = Brushes.Transparent,
                Effect = new DropShadowEffect
                {
                    Color = Color.FromRgb(0, 229, 255),
                    BlurRadius = 12,
                    ShadowDepth = 0,
                    Opacity = 0.25
                }
            };

            _wheelImage = new Image
            {
                Source = _bitmap,
                Stretch = Stretch.Fill,
                Clip = new EllipseGeometry(
                    new Point((LogicalSize - 4) / 2.0, (LogicalSize - 4) / 2.0),
                    (LogicalSize - 4) / 2.0,
                    (LogicalSize - 4) / 2.0)
            };
            RenderOptions.SetBitmapScalingMode(_wheelImage, BitmapScalingMode.HighQuality);

            _outerRing.Child = _wheelImage;
            Children.Add(_outerRing);

            _overlayCanvas = new Canvas
            {
                Width = LogicalSize,
                Height = LogicalSize,
                IsHitTestVisible = false
            };

            _handleDot = new Ellipse
            {
                Width = 14,
                Height = 14,
                Stroke = Brushes.White,
                StrokeThickness = 2.5,
                Fill = new SolidColorBrush(Color.FromRgb(0, 229, 255)),
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 4,
                    ShadowDepth = 0,
                    Opacity = 0.85
                }
            };
            _overlayCanvas.Children.Add(_handleDot);
            Children.Add(_overlayCanvas);

            MouseEnter += (_, _) =>
            {
                _outerRing.BorderBrush = new SolidColorBrush(Color.FromArgb(130, 0, 229, 255));
                if (_outerRing.Effect is DropShadowEffect fx) fx.Opacity = 0.48;
            };
            MouseLeave += (_, _) =>
            {
                _outerRing.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
                if (_outerRing.Effect is DropShadowEffect fx) fx.Opacity = 0.25;
            };

            MouseLeftButtonDown += OnPointerDown;
            MouseMove += OnPointerMove;
            MouseLeftButtonUp += OnPointerUp;
            LostMouseCapture += (_, _) => _isDragging = false;

            RenderWheelBitmap();
            UpdateHandlePosition();
        }

        public RgbColor GetColorRgb() => RgbColor.FromHsvDegrees(_hue, _saturation, _value);

        public void SetValue(double val, bool raiseEvent = true)
        {
            _value = Math.Clamp(val, 0.0, 1.0);
            RenderWheelBitmap();
            UpdateHandlePosition();
            if (raiseEvent)
                ColorChanged?.Invoke(GetColorRgb());
        }

        public void SetColorRgb(RgbColor color)
        {
            var (hDeg, s, v) = color.ToHsvDegrees();
            _hue = hDeg;
            _saturation = s;
            _value = v;
            RenderWheelBitmap();
            UpdateHandlePosition();
        }

        private void OnPointerDown(object sender, MouseButtonEventArgs e)
        {
            _isDragging = true;
            CaptureMouse();
            UpdateFromPoint(e.GetPosition(this));
            e.Handled = true;
        }

        private void OnPointerMove(object sender, MouseEventArgs e)
        {
            if (!_isDragging) return;
            UpdateFromPoint(e.GetPosition(this));
        }

        private void OnPointerUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        private void UpdateFromPoint(Point pt)
        {
            double cx = LogicalSize / 2.0;
            double cy = LogicalSize / 2.0;
            double radius = (LogicalSize - 4.0) / 2.0;

            double dx = pt.X - cx;
            double dy = pt.Y - cy;
            double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
            if (angle < 0) angle += 360.0;

            double dist = Math.Sqrt(dx * dx + dy * dy);
            _hue = angle;
            _saturation = Math.Min(1.0, dist / radius);

            UpdateHandlePosition();
            ColorChanged?.Invoke(GetColorRgb());
        }

        private void RenderWheelBitmap()
        {
            if (Math.Abs(_value - _lastRenderedValue) < 0.004)
                return;
            _lastRenderedValue = _value;

            double cx = PixelSize / 2.0;
            double cy = PixelSize / 2.0;
            double radius = PixelSize / 2.0 - 1.0;

            for (int y = 0; y < PixelSize; y++)
            {
                double dy = y - cy;
                int rowOffset = y * PixelSize * 4;
                for (int x = 0; x < PixelSize; x++)
                {
                    double dx = x - cx;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    int idx = rowOffset + x * 4;

                    if (dist <= radius + 1.0)
                    {
                        double angle = Math.Atan2(dy, dx) * (180.0 / Math.PI);
                        if (angle < 0) angle += 360.0;

                        double sat = Math.Min(1.0, dist / radius);
                        RgbColor rgb = RgbColor.FromHsvDegrees(angle, sat, _value);

                        // Smooth 1px anti-aliased edge
                        double alphaFactor = dist > radius - 1.0 ? Math.Clamp(radius + 1.0 - dist, 0.0, 1.0) : 1.0;
                        byte a = (byte)(alphaFactor * 255.0);

                        _pixelBuffer[idx] = rgb.B;
                        _pixelBuffer[idx + 1] = rgb.G;
                        _pixelBuffer[idx + 2] = rgb.R;
                        _pixelBuffer[idx + 3] = a;
                    }
                    else
                    {
                        _pixelBuffer[idx] = 0;
                        _pixelBuffer[idx + 1] = 0;
                        _pixelBuffer[idx + 2] = 0;
                        _pixelBuffer[idx + 3] = 0;
                    }
                }
            }

            _bitmap.WritePixels(new Int32Rect(0, 0, PixelSize, PixelSize), _pixelBuffer, PixelSize * 4, 0);
        }

        private void UpdateHandlePosition()
        {
            double cx = LogicalSize / 2.0;
            double cy = LogicalSize / 2.0;
            double radius = (LogicalSize - 8.0) / 2.0;

            double rad = _hue * (Math.PI / 180.0);
            double hx = cx + Math.Cos(rad) * (_saturation * radius);
            double hy = cy + Math.Sin(rad) * (_saturation * radius);

            Canvas.SetLeft(_handleDot, hx - _handleDot.Width / 2.0);
            Canvas.SetTop(_handleDot, hy - _handleDot.Height / 2.0);

            RgbColor current = GetColorRgb();
            _handleDot.Fill = new SolidColorBrush(current.ToWpfColor());
        }
    }
}
