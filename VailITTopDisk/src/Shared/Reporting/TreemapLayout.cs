using System;
using System.Collections.Generic;

namespace VailITTopDisk.Reporting
{
    public struct RectD
    {
        public double X, Y, W, H;
        public RectD(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
        public double Right { get { return X + W; } }
        public double Bottom { get { return Y + H; } }
        public bool Contains(double px, double py) { return px >= X && py >= Y && px < X + W && py < Y + H; }
        public RectD Inset(double d) { return new RectD(X + d, Y + d, Math.Max(0, W - 2 * d), Math.Max(0, H - 2 * d)); }
    }

    /// <summary>A box placed by <see cref="TreemapLayout"/>.</summary>
    public sealed class PlacedBox
    {
        public MapNode Node;
        public RectD Rect;
        public int Depth;
        /// <summary>True when a strip at the top of the box was kept for the folder's name.</summary>
        public bool HasHeader;
        /// <summary>True when the box has children drawn inside it.</summary>
        public bool HasChildren;
    }

    /// <summary>
    /// "Squarified" treemap layout (Bruls, Huizing and van Wijk): boxes are kept as close to square as
    /// possible, so they are easy to compare and to label. Used by the app's map view and the PDF report.
    /// </summary>
    public static class TreemapLayout
    {
        /// <summary>Lays out <paramref name="root"/>'s descendants. Boxes are listed parents before children.</summary>
        /// <param name="header">Height of the name strip at the top of a folder box.</param>
        /// <param name="pad">Gap around and between nested boxes.</param>
        /// <param name="minNest">Folders smaller than this (width or height) are drawn as one box.</param>
        public static List<PlacedBox> Layout(MapNode root, RectD area, double header, double pad, double minNest, int maxDepth)
        {
            var list = new List<PlacedBox>();
            var stack = new Stack<PlacedBox>();
            var top = new PlacedBox { Node = root, Rect = area, Depth = 0 };
            list.Add(top);
            stack.Push(top);
            while (stack.Count > 0)
            {
                var box = stack.Pop();
                var kids = box.Node.Children;
                if (kids.Count == 0 || box.Depth >= maxDepth) continue;

                RectD inner = box.Rect;
                if (box.Depth > 0)
                {
                    if (inner.W < minNest || inner.H < minNest + header) continue;
                    inner = new RectD(inner.X + pad, inner.Y + header, inner.W - 2 * pad, inner.H - header - pad);
                    box.HasHeader = true;
                }
                if (inner.W < 2 || inner.H < 2) continue;
                box.HasChildren = true;

                var rects = new RectD[kids.Count];
                Squarify(kids, inner, rects);
                for (int i = 0; i < kids.Count; i++)
                {
                    var r = rects[i];
                    // A small gap between neighbours, so boxes read as separate.
                    var g = new RectD(r.X + pad / 2, r.Y + pad / 2, r.W - pad, r.H - pad);
                    if (g.W < 1 || g.H < 1) continue;
                    var pb = new PlacedBox { Node = kids[i], Rect = g, Depth = box.Depth + 1 };
                    list.Add(pb);
                    stack.Push(pb);
                }
            }
            return list;
        }

        /// <summary>Places items (largest first) into <paramref name="r"/>; <paramref name="output"/>[i] is item i's box.</summary>
        public static void Squarify(IList<MapNode> items, RectD r, RectD[] output)
        {
            double sum = 0;
            for (int i = 0; i < items.Count; i++) sum += Math.Max(0, items[i].Size);
            if (sum <= 0 || r.W <= 0 || r.H <= 0) return;
            double scale = r.W * r.H / sum;
            var area = new double[items.Count];
            for (int i = 0; i < items.Count; i++) area[i] = Math.Max(0, items[i].Size) * scale;

            var rect = r;
            int start = 0;
            while (start < items.Count)
            {
                if (area[start] <= 0) { output[start] = new RectD(rect.X, rect.Y, 0, 0); start++; continue; }
                double side = Math.Min(rect.W, rect.H);
                int end = start + 1;
                double rowSum = area[start];
                double worst = Worst(area, start, end, rowSum, side);
                while (end < items.Count && area[end] > 0)
                {
                    double ns = rowSum + area[end];
                    double nw = Worst(area, start, end + 1, ns, side);
                    if (nw > worst) break;
                    worst = nw; rowSum = ns; end++;
                }

                bool wide = rect.W >= rect.H;
                if (wide)
                {
                    double colW = rowSum / rect.H;
                    double y = rect.Y;
                    for (int i = start; i < end; i++)
                    {
                        double h = area[i] / colW;
                        output[i] = new RectD(rect.X, y, colW, h);
                        y += h;
                    }
                    rect = new RectD(rect.X + colW, rect.Y, Math.Max(0, rect.W - colW), rect.H);
                }
                else
                {
                    double rowH = rowSum / rect.W;
                    double x = rect.X;
                    for (int i = start; i < end; i++)
                    {
                        double w = area[i] / rowH;
                        output[i] = new RectD(x, rect.Y, w, rowH);
                        x += w;
                    }
                    rect = new RectD(rect.X, rect.Y + rowH, rect.W, Math.Max(0, rect.H - rowH));
                }
                start = end;
            }
        }

        private static double Worst(double[] a, int start, int end, double sum, double side)
        {
            double max = 0, min = double.MaxValue;
            for (int i = start; i < end; i++) { if (a[i] > max) max = a[i]; if (a[i] < min) min = a[i]; }
            double s2 = sum * sum, w2 = side * side;
            return Math.Max(w2 * max / s2, s2 / (w2 * min));
        }
    }
}
