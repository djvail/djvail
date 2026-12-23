using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace VailITVoice.Capture
{
    /// <summary>
    /// Full-screen overlay showing a frozen screenshot; drag a rectangle to clip it. Esc cancels.
    /// The screenshot is stretched over the window, so mouse positions map to pixels proportionally,
    /// which keeps it correct on mixed-DPI multi-monitor setups.
    /// </summary>
    public sealed class RegionSelectorWindow : Window
    {
        readonly BitmapSource _shot;
        readonly Int32Rect _virtual;
        readonly Canvas _canvas = new Canvas();
        readonly Rectangle _sel = new Rectangle { Stroke = Brushes.DeepSkyBlue, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(40, 0, 160, 255)), Visibility = Visibility.Collapsed };
        readonly TextBlock _hint = new TextBlock
        {
            Text = "Drag to select an area  ·  Esc to cancel", Foreground = Brushes.White, FontSize = 16,
            Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), Padding = new Thickness(10, 6, 10, 6)
        };
        Point _start; bool _dragging;
        public BitmapSource? Result { get; private set; }

        public RegionSelectorWindow(BitmapSource fullScreenshot, Int32Rect virtualScreen)
        {
            _shot = fullScreenshot; _virtual = virtualScreen;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
            AllowsTransparency = false; Cursor = Cursors.Cross;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = SystemParameters.VirtualScreenLeft; Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth; Height = SystemParameters.VirtualScreenHeight;

            var img = new Image { Source = _shot, Stretch = Stretch.Fill };
            var dim = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)) };
            var grid = new Grid();
            grid.Children.Add(img); grid.Children.Add(dim); grid.Children.Add(_canvas);
            _canvas.Children.Add(_sel);
            _canvas.Children.Add(_hint);
            Canvas.SetLeft(_hint, 20); Canvas.SetTop(_hint, 20);
            Content = grid;

            SourceInitialized += (s, e) =>
            {
                // Place the window exactly over all monitors in physical pixels.
                var h = new WindowInteropHelper(this).Handle;
                Native.SetWindowPos(h, new IntPtr(-1), _virtual.X, _virtual.Y, _virtual.Width, _virtual.Height, 0x0040);
            };
            KeyDown += (s, e) => { if (e.Key == Key.Escape) { DialogResult = false; } };
            MouseLeftButtonDown += OnDown; MouseMove += OnMove; MouseLeftButtonUp += OnUp;
        }

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            _start = e.GetPosition(_canvas); _dragging = true; _canvas.CaptureMouse();
            _sel.Visibility = Visibility.Visible; _hint.Visibility = Visibility.Collapsed;
            Update(_start);
        }

        void OnMove(object sender, MouseEventArgs e) { if (_dragging) Update(e.GetPosition(_canvas)); }

        void Update(Point p)
        {
            Canvas.SetLeft(_sel, Math.Min(p.X, _start.X)); Canvas.SetTop(_sel, Math.Min(p.Y, _start.Y));
            _sel.Width = Math.Abs(p.X - _start.X); _sel.Height = Math.Abs(p.Y - _start.Y);
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false; _canvas.ReleaseMouseCapture();
            var p = e.GetPosition(_canvas);
            double sx = _shot.PixelWidth / Math.Max(1, _canvas.ActualWidth), sy = _shot.PixelHeight / Math.Max(1, _canvas.ActualHeight);
            int x = (int)(Math.Min(p.X, _start.X) * sx), y = (int)(Math.Min(p.Y, _start.Y) * sy);
            int w = (int)(Math.Abs(p.X - _start.X) * sx), h = (int)(Math.Abs(p.Y - _start.Y) * sy);
            x = Math.Max(0, x); y = Math.Max(0, y);
            w = Math.Min(w, _shot.PixelWidth - x); h = Math.Min(h, _shot.PixelHeight - y);
            if (w < 8 || h < 8) { _sel.Visibility = Visibility.Collapsed; _hint.Visibility = Visibility.Visible; return; }
            var crop = new CroppedBitmap(_shot, new Int32Rect(x, y, w, h));
            crop.Freeze();
            Result = crop;
            DialogResult = true;
        }
    }
}
