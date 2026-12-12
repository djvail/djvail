using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace VailITVoice.Capture
{
    public sealed class WindowInfo
    {
        public IntPtr Handle { get; set; }
        public string Title { get; set; } = "";
        public override string ToString() => Title;
    }

    /// <summary>GDI-based screen capture. Coordinates are physical pixels (the app is per-monitor DPI aware).</summary>
    public static class ScreenCapture
    {
        public static Int32Rect VirtualScreen() => new Int32Rect(
            Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN),
            Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN));

        /// <summary>Copies a rectangle of the desktop (all monitors) into a bitmap.</summary>
        public static BitmapSource CaptureRect(Int32Rect r)
        {
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr mem = Native.CreateCompatibleDC(screen);
            IntPtr bmp = Native.CreateCompatibleBitmap(screen, r.Width, r.Height);
            IntPtr old = Native.SelectObject(mem, bmp);
            try
            {
                Native.BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.X, r.Y, Native.SRCCOPY | Native.CAPTUREBLT);
                Native.SelectObject(mem, old);
                var src = Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                Native.DeleteObject(bmp); Native.DeleteDC(mem); Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        public static BitmapSource CaptureFullScreen() => CaptureRect(VirtualScreen());

        /// <summary>Captures one window, even if partly covered (PrintWindow with full-content rendering).</summary>
        public static BitmapSource? CaptureWindow(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero) return null;
            Native.RECT rc;
            if (Native.DwmGetWindowAttribute(hWnd, Native.DWMWA_EXTENDED_FRAME_BOUNDS, out rc, 16) != 0)
                Native.GetWindowRect(hWnd, out rc);
            Native.GetWindowRect(hWnd, out var wr);
            int w = wr.Right - wr.Left, h = wr.Bottom - wr.Top;
            if (w <= 0 || h <= 0) return null;

            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr mem = Native.CreateCompatibleDC(screen);
            IntPtr bmp = Native.CreateCompatibleBitmap(screen, w, h);
            IntPtr old = Native.SelectObject(mem, bmp);
            try
            {
                bool ok = Native.PrintWindow(hWnd, mem, Native.PW_RENDERFULLCONTENT);
                Native.SelectObject(mem, old);
                BitmapSource full = ok
                    ? Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions())
                    : CaptureRect(new Int32Rect(rc.Left, rc.Top, rc.Right - rc.Left, rc.Bottom - rc.Top));
                if (!ok) return full;
                // trim the invisible resize borders Windows 10/11 adds around windows
                int cx = Math.Max(0, rc.Left - wr.Left), cy = Math.Max(0, rc.Top - wr.Top);
                int cw = Math.Min(w - cx, rc.Right - rc.Left), ch = Math.Min(h - cy, rc.Bottom - rc.Top);
                BitmapSource result = (cw > 0 && ch > 0 && (cw < w || ch < h)) ? new CroppedBitmap(full, new Int32Rect(cx, cy, cw, ch)) : full;
                result.Freeze();
                return result;
            }
            finally
            {
                Native.DeleteObject(bmp); Native.DeleteDC(mem); Native.ReleaseDC(IntPtr.Zero, screen);
            }
        }

        public static IntPtr ForegroundWindow() => Native.GetForegroundWindow();

        public static string TitleOf(IntPtr hWnd)
        {
            int len = Native.GetWindowTextLength(hWnd);
            if (len <= 0) return "";
            var sb = new StringBuilder(len + 1);
            Native.GetWindowText(hWnd, sb, sb.Capacity);
            return sb.ToString();
        }

        /// <summary>Visible, titled, top-level application windows (what Alt+Tab shows).</summary>
        public static List<WindowInfo> ListWindows(IntPtr exclude)
        {
            var list = new List<WindowInfo>();
            IntPtr shell = Native.GetShellWindow();
            Native.EnumWindows((h, _) =>
            {
                if (h == shell || h == exclude || !Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                if ((Native.GetWindowLong(h, Native.GWL_EXSTYLE) & Native.WS_EX_TOOLWINDOW) != 0) return true;
                if (Native.DwmGetWindowAttribute(h, Native.DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true;
                string t = TitleOf(h);
                if (t.Length > 0) list.Add(new WindowInfo { Handle = h, Title = t });
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public static byte[] ToPng(BitmapSource src)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        }

        public static BitmapImage FromPng(byte[] png, int decodeWidth = 0)
        {
            var img = new BitmapImage();
            using (var ms = new MemoryStream(png))
            {
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                if (decodeWidth > 0) img.DecodePixelWidth = decodeWidth;
                img.StreamSource = ms;
                img.EndInit();
            }
            img.Freeze();
            return img;
        }
    }
}
