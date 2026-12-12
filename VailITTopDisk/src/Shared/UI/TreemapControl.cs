using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using VailITTopDisk.Core;
using VailITTopDisk.Reporting;

namespace VailITTopDisk.UI
{
    /// <summary>
    /// The map view: a squarified treemap drawn with GDI+. Click a folder to zoom in, right-click for
    /// actions, Backspace or the Up button to zoom out. The same drawing code makes the pictures in the
    /// Excel report.
    /// </summary>
    public sealed class TreemapControl : Control
    {
        private MapNode _root, _current;
        private List<PlacedBox> _boxes;
        private PlacedBox _hover;
        private readonly ToolTip _tip = new ToolTip { InitialDelay = 300, ReshowDelay = 100, AutoPopDelay = 20000 };
        private long _total;

        public event EventHandler NavigationChanged;
        /// <summary>Right-click on a box. The MainForm shows the context menu.</summary>
        public event EventHandler<MapNodeEventArgs> NodeContextMenu;

        public TreemapControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(0xF4, 0xF4, 0xF4);
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public MapNode Root
        {
            get { return _root; }
            set { _root = value; _current = value; _boxes = null; _hover = null; _total = value != null ? value.Size : 0; Invalidate(true); OnNav(); }
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public MapNode Current
        {
            get { return _current; }
            set { _current = value; _boxes = null; _hover = null; Invalidate(); OnNav(); }
        }

        public bool CanGoUp { get { return _current != null && _current.Parent != null; } }

        public void GoUp() { if (CanGoUp) Current = _current.Parent; }

        private void OnNav()
        {
            _boxes = null;
            var h = NavigationChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        /// <summary>"C:\ › Users › Demo" for the label above the map.</summary>
        public string Breadcrumb
        {
            get
            {
                if (_current == null) return "";
                var parts = new List<string>();
                for (var n = _current; n != null; n = n.Parent) parts.Insert(0, n.Label);
                return string.Join("  \u203a  ", parts.ToArray()) + "   (" + Fmt.Size(_current.Size) + ")";
            }
        }

        protected override void OnResize(EventArgs e) { _boxes = null; base.OnResize(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            if (_current == null || _current.Size <= 0)
            {
                TextRenderer.DrawText(g, _root == null ? "Run a scan to see the map." : "Nothing to show.", Font, ClientRectangle, Color.DimGray,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            float scale = DeviceDpi / 96f;
            if (_boxes == null)
                _boxes = TreemapLayout.Layout(_current, new RectD(0, 0, ClientSize.Width, ClientSize.Height), 17 * scale, 3 * scale, 40 * scale, 10);
            Draw(g, _boxes, Font, scale);
            if (_hover != null)
            {
                var r = _hover.Rect;
                using (var pen = new Pen(Color.FromArgb(0x19, 0x19, 0x19), 2 * scale))
                    g.DrawRectangle(pen, (float)r.X + scale, (float)r.Y + scale, (float)r.W - 2 * scale, (float)r.H - 2 * scale);
            }
        }

        private static readonly Dictionary<string, Color> ColorCache = new Dictionary<string, Color>();

        public static Color Hex(string hex)
        {
            Color c;
            if (!ColorCache.TryGetValue(hex, out c))
            {
                c = ColorTranslator.FromHtml(hex);
                ColorCache[hex] = c;
            }
            return c;
        }

        private static readonly Color FolderFill = Color.FromArgb(0xB6, 0xD5, 0xF8);
        private static readonly Color FolderInk = Color.FromArgb(0x0E, 0x3D, 0x7E);
        private static readonly Color OtherFill = Color.FromArgb(0xDC, 0xDC, 0xDC);
        private static readonly Color Header1 = Color.FromArgb(0xE6, 0xE6, 0xE6);
        private static readonly Color Header2 = Color.FromArgb(0xF6, 0xF6, 0xF6);
        private static readonly Color Ink = Color.FromArgb(0x19, 0x19, 0x19);
        private static readonly Color Ink2 = Color.FromArgb(0x55, 0x55, 0x55);

        /// <summary>Draws placed boxes. Shared by the control and <see cref="RenderPng"/>.</summary>
        private static void Draw(Graphics g, List<PlacedBox> boxes, Font font, float scale)
        {
            using (var bold = new Font(font, FontStyle.Bold))
            using (var small = new Font(font.FontFamily, font.SizeInPoints * 0.92f, FontStyle.Regular, GraphicsUnit.Point))
            {
                var brushes = new Dictionary<Color, SolidBrush>();
                try
                {
                    foreach (var b in boxes)
                    {
                        if (b.Depth == 0) continue;
                        Color fill, ink;
                        Colors(b, out fill, out ink);
                        SolidBrush br;
                        if (!brushes.TryGetValue(fill, out br)) brushes[fill] = br = new SolidBrush(fill);
                        var r = b.Rect;
                        var rect = new RectangleF((float)r.X, (float)r.Y, (float)r.W, (float)r.H);
                        g.FillRectangle(br, rect);

                        var ri = Rectangle.Round(rect);
                        if (b.HasHeader)
                        {
                            if (ri.Width > 30 * scale)
                            {
                                var hr = new Rectangle(ri.X + (int)(3 * scale), ri.Y + (int)scale, ri.Width - (int)(6 * scale), (int)(16 * scale));
                                TextRenderer.DrawText(g, b.Node.Label + "   " + Fmt.Size(b.Node.Size), bold, hr, Ink,
                                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                            }
                            continue;
                        }
                        if (ri.Width < 34 * scale || ri.Height < 15 * scale) continue;
                        int line = (int)(15 * scale);
                        var t1 = new Rectangle(ri.X + (int)(4 * scale), ri.Y + (int)(2 * scale), ri.Width - (int)(8 * scale), line);
                        TextRenderer.DrawText(g, b.Node.Label, b.Node.Kind == MapNodeKind.OtherFiles ? font : bold, t1, ink,
                            TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                        if (ri.Height > 2 * line + 4)
                        {
                            var t2 = new Rectangle(t1.X, t1.Bottom, t1.Width, line);
                            TextRenderer.DrawText(g, Fmt.Size(b.Node.Size), small, t2, ink,
                                TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                        }
                    }
                }
                finally
                {
                    foreach (var br in brushes.Values) br.Dispose();
                }
            }
        }

        private static void Colors(PlacedBox b, out Color fill, out Color ink)
        {
            var n = b.Node;
            switch (n.Kind)
            {
                case MapNodeKind.File:
                    var info = FileCategories.Info(n.Category);
                    fill = Hex(info.LightHex); ink = Hex(info.InkHex); return;
                case MapNodeKind.OtherFiles:
                    fill = OtherFill; ink = Ink2; return;
                case MapNodeKind.Group:
                    if (b.HasChildren) { fill = b.Depth % 2 == 1 ? Header1 : Header2; ink = Ink; }
                    else { var gi = FileCategories.Info(n.Category); fill = Hex(gi.LightHex); ink = Hex(gi.InkHex); }
                    return;
                default:
                    if (b.HasChildren) { fill = b.Depth % 2 == 1 ? Header1 : Header2; ink = Ink; }
                    else { fill = FolderFill; ink = FolderInk; }
                    return;
            }
        }

        /// <summary>Draws a whole map to a PNG (for the Excel report). Safe to call off the UI thread.</summary>
        public static byte[] RenderPng(MapNode root, int width, int height)
        {
            using (var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(bmp))
            using (var font = new Font("Segoe UI", 8.25f))
            {
                g.Clear(Color.FromArgb(0xF4, 0xF4, 0xF4));
                var boxes = TreemapLayout.Layout(root, new RectD(0, 0, width, height), 17, 3, 40, 10);
                Draw(g, boxes, font, 1f);
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }

        private PlacedBox HitTest(Point p)
        {
            if (_boxes == null) return null;
            for (int i = _boxes.Count - 1; i >= 0; i--)   // children are listed after parents
            {
                var b = _boxes[i];
                if (b.Depth > 0 && b.Rect.Contains(p.X, p.Y)) return b;
            }
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var b = HitTest(e.Location);
            if (b == _hover) return;
            _hover = b;
            Invalidate();
            if (b == null) { _tip.SetToolTip(this, null); Cursor = Cursors.Default; return; }
            var n = b.Node;
            string kind = n.Kind == MapNodeKind.File ? FileCategories.Info(n.Category).Name
                : n.Kind == MapNodeKind.Group ? "File type" : n.Kind == MapNodeKind.OtherFiles ? "Smaller files in this folder" : "Folder";
            string text = n.Label + "\n" + Fmt.Size(n.Size) + "  \u00b7  " + Fmt.Percent(_total > 0 ? (double)n.Size / _total : 0) + " of everything\n" + kind;
            if (n.Kind != MapNodeKind.File && n.FileCount > 0) text += "  \u00b7  " + Fmt.Count(n.FileCount) + " files";
            if (!string.IsNullOrEmpty(n.Path)) text += "\n" + n.Path;
            if (n.File != null && n.File.Modified != DateTime.MinValue) text += "\nModified " + Fmt.Date(n.File.Modified);
            if (n.Children.Count > 0) text += "\n\nClick to zoom in";
            _tip.SetToolTip(this, text);
            Cursor = n.Children.Count > 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != null) { _hover = null; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            Focus();
            var b = HitTest(e.Location);
            if (e.Button == MouseButtons.Left)
            {
                if (b != null && b.Node.Children.Count > 0) Current = b.Node;
            }
            else if (e.Button == MouseButtons.Right)
            {
                var h = NodeContextMenu;
                if (h != null) h(this, new MapNodeEventArgs(b != null ? b.Node : null, e.Location));
            }
            else if (e.Button == MouseButtons.XButton1) GoUp();
        }

        protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Back || base.IsInputKey(keyData); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Back || (e.KeyCode == Keys.Up && e.Alt)) { GoUp(); e.Handled = true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }
    }

    public sealed class MapNodeEventArgs : EventArgs
    {
        public MapNodeEventArgs(MapNode node, Point location) { Node = node; Location = location; }
        public MapNode Node { get; private set; }
        public Point Location { get; private set; }
    }
}
