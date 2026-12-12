using System.Globalization;
using System.Net;
using System.Text;

namespace VailITTopUsage.Reporting;

/// <summary>An item in a treemap or bar chart.</summary>
public sealed record ChartItem(string Label, double Value, int ColorSlot, string ValueText, string Tooltip);

/// <summary>
/// Draws the report charts as SVG (plain text vector graphics). The same SVG goes into the HTML report
/// (where hovering shows tooltips) and into the PDF (QuestPDF draws SVG natively), so both look the same.
/// No chart library, no JavaScript, nothing downloaded.
///
/// Colours: the eight categorical colours are used in a fixed order and follow the app, not its rank.
/// Every element also carries a CSS class (c0..c7, cx, t1, t2, g, axis) so the HTML report can swap in
/// dark-mode colours; the PDF uses the light colours written as attributes.
/// </summary>
public static class SvgCharts
{
    /// <summary>Colour-blind-safe categorical palette (light mode), used in this order.</summary>
    public static readonly string[] Palette =
        ["#257de0", "#f47230", "#00b894", "#f2a600", "#ee7fac", "#008a17", "#6a4ce2", "#ec4647"];
    /// <summary>The same eight hues stepped for a dark background (used by the HTML report's dark mode).</summary>
    public static readonly string[] PaletteDark =
        ["#338ced", "#e76624", "#00a888", "#d28e05", "#e24d8b", "#0aac23", "#9887ef", "#eb6263"];

    public const string Grey = "#b4b4b4";
    public const string TextPrimary = "#191919";
    public const string TextSecondary = "#666666";
    public const string GridColor = "#e8e8e8";
    public const string Surface = "#ffffff";
    public const string FontFamily = "Segoe UI, Inter, Helvetica, Arial, sans-serif";

    public const int DefaultWidth = 960;
    /// <summary>Width for charts shown two side by side in the HTML report (keeps their text readable).</summary>
    public const int HalfWidth = 580;

    public static string Color(int slot) => slot is >= 0 and < 8 ? Palette[slot] : Grey;
    private static string ColorClass(int slot) => slot is >= 0 and < 8 ? $"c{slot}" : "cx";

    // ---------------------------------------------------------------------- treemap

    /// <summary>
    /// Squarified treemap: each app is a box whose area is its share of the total.
    /// Labels go inside the box when there is room; every box has a hover tooltip.
    /// </summary>
    public static string Treemap(IReadOnlyList<ChartItem> items, int height = 380, int width = DefaultWidth)
    {
        var sb = Begin(width, height, "Treemap");
        var data = items.Where(i => i.Value > 0).OrderByDescending(i => i.Value).ToList();
        if (data.Count == 0) return Empty(sb, width, height);

        var rects = Squarify(data.Select(d => d.Value).ToList(), new Rect(0, 0, width, height));
        for (int i = 0; i < data.Count; i++)
        {
            var d = data[i];
            var r = rects[i];
            // A 2 px surface-coloured gap between boxes: inset each box by 1 px on every side.
            double x = r.X + 1, y = r.Y + 1, w = Math.Max(0, r.W - 2), h = Math.Max(0, r.H - 2);
            if (w < 1 || h < 1) continue;
            string fill = Color(d.ColorSlot);
            bool darkText = IsLight(fill);
            sb.Append(CultureInfo.InvariantCulture,
                $"<g class=\"tm\"><title>{Esc(d.Tooltip)}</title><rect class=\"{ColorClass(d.ColorSlot)}\" x=\"{x:0.#}\" y=\"{y:0.#}\" width=\"{w:0.#}\" height=\"{h:0.#}\" rx=\"3\" fill=\"{fill}\"/>");

            string textClass = darkText ? "tdark" : "tlight";
            string textFill = darkText ? TextPrimary : "#ffffff";
            if (w > 46 && h > 22)
            {
                double fs = Math.Clamp(Math.Min(w / 9, h / 3.2), 10, 15);
                string label = Fit(d.Label, w - 10, fs);
                sb.Append(CultureInfo.InvariantCulture,
                    $"<text class=\"{textClass}\" x=\"{x + 6:0.#}\" y=\"{y + fs + 4:0.#}\" font-size=\"{fs:0.#}\" font-weight=\"600\" fill=\"{textFill}\">{Esc(label)}</text>");
                if (h > fs * 2 + 14)
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<text class=\"{textClass}\" x=\"{x + 6:0.#}\" y=\"{y + fs * 2 + 8:0.#}\" font-size=\"{fs * 0.85:0.#}\" fill=\"{textFill}\">{Esc(Fit(d.ValueText, w - 10, fs * 0.85))}</text>");
            }
            sb.Append("</g>");
        }
        return End(sb);
    }

    internal readonly record struct Rect(double X, double Y, double W, double H);

    /// <summary>The squarified treemap layout (Bruls, Huizing, van Wijk). Values must be sorted largest first.</summary>
    internal static List<Rect> Squarify(IReadOnlyList<double> values, Rect bounds)
    {
        var result = new List<Rect>(values.Count);
        double sum = values.Sum();
        if (sum <= 0) return values.Select(_ => new Rect(bounds.X, bounds.Y, 0, 0)).ToList();
        double scale = bounds.W * bounds.H / sum;
        var areas = values.Select(v => v * scale).ToList();

        var free = bounds;
        int i = 0;
        while (i < areas.Count)
        {
            double side = Math.Min(free.W, free.H);
            int end = i + 1;
            double rowSum = areas[i];
            double worst = Worst(areas, i, end, rowSum, side);
            while (end < areas.Count)
            {
                double next = Worst(areas, i, end + 1, rowSum + areas[end], side);
                if (next > worst) break;
                rowSum += areas[end];
                worst = next;
                end++;
            }

            // Lay the row along the short side of the free space.
            bool horizontal = free.W >= free.H;   // row is a vertical strip at the left when the space is wide
            double thickness = side <= 0 ? 0 : rowSum / side;
            double offset = 0;
            for (int k = i; k < end; k++)
            {
                double len = thickness <= 0 ? 0 : areas[k] / thickness;
                result.Add(horizontal
                    ? new Rect(free.X, free.Y + offset, thickness, len)
                    : new Rect(free.X + offset, free.Y, len, thickness));
                offset += len;
            }
            free = horizontal
                ? new Rect(free.X + thickness, free.Y, Math.Max(0, free.W - thickness), free.H)
                : new Rect(free.X, free.Y + thickness, free.W, Math.Max(0, free.H - thickness));
            i = end;
        }
        return result;
    }

    private static double Worst(List<double> areas, int start, int end, double sum, double side)
    {
        if (sum <= 0 || side <= 0) return double.MaxValue;
        double max = 0, min = double.MaxValue;
        for (int k = start; k < end; k++) { max = Math.Max(max, areas[k]); min = Math.Min(min, areas[k]); }
        double s2 = side * side, sum2 = sum * sum;
        return Math.Max(s2 * max / sum2, sum2 / (s2 * Math.Max(min, 1e-9)));
    }

    // ---------------------------------------------------------------------- horizontal bars

    /// <summary>Ranked horizontal bars, biggest at the top, value written at the end of each bar.</summary>
    public static string Bars(IReadOnlyList<ChartItem> items, int width = DefaultWidth)
    {
        const int rowH = 24, top = 4;
        int labelW = width < 700 ? 175 : 220, valueW = width < 700 ? 80 : 110;
        int height = Math.Max(40, items.Count * rowH + top * 2);
        var sb = Begin(width, height, "Bar chart");
        if (items.Count == 0 || items.All(i => i.Value <= 0)) return Empty(sb, width, height);

        double max = items.Max(i => i.Value);
        double barMax = width - labelW - valueW - 12;
        for (int i = 0; i < items.Count; i++)
        {
            var d = items[i];
            double y = top + i * rowH;
            double w = max <= 0 ? 0 : Math.Max(2, d.Value / max * barMax);
            sb.Append(CultureInfo.InvariantCulture, $"<g class=\"bar\"><title>{Esc(d.Tooltip)}</title>");
            sb.Append(CultureInfo.InvariantCulture,
                $"<rect class=\"hit\" x=\"0\" y=\"{y:0.#}\" width=\"{width}\" height=\"{rowH}\" fill=\"transparent\"/>");
            sb.Append(CultureInfo.InvariantCulture,
                $"<text class=\"t1\" x=\"{labelW - 8}\" y=\"{y + 16:0.#}\" font-size=\"13\" text-anchor=\"end\" fill=\"{TextPrimary}\">{Esc(Fit(d.Label, labelW - 12, 13))}</text>");
            sb.Append(CultureInfo.InvariantCulture,
                $"<rect class=\"{ColorClass(d.ColorSlot)}\" x=\"{labelW}\" y=\"{y + 5:0.#}\" width=\"{w:0.#}\" height=\"{rowH - 10}\" rx=\"2\" fill=\"{Color(d.ColorSlot)}\"/>");
            sb.Append(CultureInfo.InvariantCulture,
                $"<text class=\"t2\" x=\"{labelW + w + 8:0.#}\" y=\"{y + 16:0.#}\" font-size=\"12\" fill=\"{TextSecondary}\">{Esc(d.ValueText)}</text></g>");
        }
        return End(sb);
    }

    // ---------------------------------------------------------------------- lines over time

    /// <summary>
    /// A time chart with up to eight lines and one y-axis. Hovering anywhere shows every line's value at that time.
    /// Lines break where there is no data (e.g. the PC was off).
    /// </summary>
    public static string Lines(IReadOnlyList<Series> series, DateTime from, DateTime to, TimeSpan bucket,
        Func<double, string> format, double? yMax = null, int height = 260, int width = DefaultWidth)
    {
        const int left = 64, right = 16, top = 12, bottomAxis = 26;
        int legendRows = series.Count > 1 ? 1 + LegendOverflow(series, width) : 0;
        int legendH = legendRows * 20;
        int plotH = height - top - bottomAxis - legendH;
        int plotW = width - left - right;
        var sb = Begin(width, height, "Line chart");
        var pts = series.SelectMany(s => s.Points).ToList();
        if (pts.Count == 0) return Empty(sb, width, height);

        double maxV = yMax ?? NiceMax(pts.Max(p => p.Value));
        if (maxV <= 0) maxV = 1;
        double X(DateTime t) => left + (t - from).TotalSeconds / Math.Max(1, (to - from).TotalSeconds) * plotW;
        double Y(double v) => top + plotH - Math.Clamp(v / maxV, 0, 1.05) * plotH;

        // Grid + y labels (recessive)
        for (int i = 0; i <= 4; i++)
        {
            double v = maxV * i / 4, y = Y(v);
            sb.Append(CultureInfo.InvariantCulture,
                $"<line class=\"g\" x1=\"{left}\" x2=\"{left + plotW}\" y1=\"{y:0.#}\" y2=\"{y:0.#}\" stroke=\"{GridColor}\" stroke-width=\"1\"/>");
            sb.Append(CultureInfo.InvariantCulture,
                $"<text class=\"t2\" x=\"{left - 8}\" y=\"{y + 4:0.#}\" font-size=\"11\" text-anchor=\"end\" fill=\"{TextSecondary}\">{Esc(format(v))}</text>");
        }

        // X labels: about 8, at round bucket boundaries.
        var range = to - from;
        var tickStep = ReportBuilder.PickBucket(range, 8, bucket.TotalMinutes);
        for (var t = ReportBuilder.Floor(from, tickStep); t <= to; t = t.Add(tickStep))
        {
            if (t < from) continue;
            double x = X(t);
            sb.Append(CultureInfo.InvariantCulture,
                $"<text class=\"t2\" x=\"{x:0.#}\" y=\"{top + plotH + 18}\" font-size=\"11\" text-anchor=\"middle\" fill=\"{TextSecondary}\">{Esc(Format.TimeLabel(t, tickStep, range))}</text>");
        }
        sb.Append(CultureInfo.InvariantCulture,
            $"<line class=\"axis\" x1=\"{left}\" x2=\"{left + plotW}\" y1=\"{top + plotH}\" y2=\"{top + plotH}\" stroke=\"{TextSecondary}\" stroke-width=\"1\"/>");

        // Lines (2 px), broken at gaps.
        double gap = bucket.TotalSeconds * 1.5;
        foreach (var s in series)
        {
            var path = new StringBuilder();
            TimePoint? prev = null;
            foreach (var p in s.Points.OrderBy(p => p.Time))
            {
                double xm = X(p.Time + bucket / 2);
                bool move = prev is null || (p.Time - prev.Value.Time).TotalSeconds > gap;
                path.Append(CultureInfo.InvariantCulture, $"{(move ? 'M' : 'L')}{xm:0.#},{Y(p.Value):0.#} ");
                prev = p;
            }
            sb.Append(CultureInfo.InvariantCulture,
                $"<path class=\"l{(s.ColorSlot is >= 0 and < 8 ? s.ColorSlot.ToString(CultureInfo.InvariantCulture) : "x")}\" d=\"{path}\" fill=\"none\" stroke=\"{Color(s.ColorSlot)}\" stroke-width=\"2\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>");
        }

        // Hover bands: one per time bucket, tooltip lists every line's value.
        var times = pts.Select(p => p.Time).Distinct().Order().ToList();
        double bandW = Math.Max(1, X(from + bucket) - X(from));
        foreach (var t in times)
        {
            var tip = new StringBuilder(Format.TimeLabel(t, bucket, range.TotalHours <= 26 ? range : TimeSpan.FromDays(30)));
            foreach (var s in series)
            {
                var hit = s.Points.FirstOrDefault(p => p.Time == t);
                tip.Append('\n').Append(s.Label).Append(": ").Append(hit.Time == t ? format(hit.Value) : "–");
            }
            sb.Append(CultureInfo.InvariantCulture,
                $"<rect class=\"band\" x=\"{X(t):0.#}\" y=\"{top}\" width=\"{bandW:0.#}\" height=\"{plotH}\" fill=\"transparent\"><title>{Esc(tip.ToString())}</title></rect>");
        }

        // Legend (only when there is more than one line).
        if (series.Count > 1)
        {
            double lx = left, ly = height - legendH + 6;
            foreach (var s in series)
            {
                string label = Fit(s.Label, 170, 12);
                double w = 22 + TextWidth(label, 12) + 18;
                if (lx + w > width) { lx = left; ly += 20; }
                sb.Append(CultureInfo.InvariantCulture,
                    $"<rect class=\"{ColorClass(s.ColorSlot)}\" x=\"{lx:0.#}\" y=\"{ly + 2:0.#}\" width=\"14\" height=\"4\" rx=\"2\" fill=\"{Color(s.ColorSlot)}\"/>");
                sb.Append(CultureInfo.InvariantCulture,
                    $"<text class=\"t1\" x=\"{lx + 20:0.#}\" y=\"{ly + 8:0.#}\" font-size=\"12\" fill=\"{TextPrimary}\">{Esc(label)}</text>");
                lx += w;
            }
        }
        return End(sb);
    }

    private static int LegendOverflow(IReadOnlyList<Series> series, int width)
    {
        double x = 64; int rows = 0;
        foreach (var s in series)
        {
            double w = 22 + TextWidth(Fit(s.Label, 170, 12), 12) + 18;
            if (x + w > width) { x = 64; rows++; }
            x += w;
        }
        return rows;
    }

    // ---------------------------------------------------------------------- heatmap

    /// <summary>
    /// Apps down the side, time along the bottom; the darker the cell, the higher the value.
    /// One hue (blue) at varying strength, so it reads the same on a light or dark page.
    /// Cells with no recording (PC off) are left empty.
    /// </summary>
    public static string HeatmapChart(Heatmap map, DateTime from, DateTime to, Func<double, string> format, int width = DefaultWidth)
    {
        const int labelW = 200, top = 6, cellH = 22, axisH = 24, legendH = 30;
        int cols = map.Columns.Count, rows = map.Rows.Count;
        int height = top + rows * cellH + axisH + legendH;
        var sb = Begin(width, height, "Heatmap");
        if (cols == 0 || rows == 0) return Empty(sb, width, height);

        double cellW = (width - labelW - 8.0) / cols;
        double max = 0;
        foreach (double v in map.Values) if (!double.IsNaN(v)) max = Math.Max(max, v);
        if (max <= 0) max = 1;
        var range = to - from;
        string blue = Palette[0];

        for (int r = 0; r < rows; r++)
        {
            double y = top + r * cellH;
            sb.Append(CultureInfo.InvariantCulture,
                $"<text class=\"t1\" x=\"{labelW - 8}\" y=\"{y + 15:0.#}\" font-size=\"12\" text-anchor=\"end\" fill=\"{TextPrimary}\">{Esc(Fit(map.Rows[r], labelW - 12, 12))}</text>");
            for (int c = 0; c < cols; c++)
            {
                double v = map.Values[r, c];
                double x = labelW + c * cellW;
                string tip = $"{map.Rows[r]}\n{Format.TimeLabel(map.Columns[c], map.Bucket, TimeSpan.FromDays(30))}: {(double.IsNaN(v) ? "not recorded" : format(v))}";
                if (double.IsNaN(v))
                {
                    sb.Append(CultureInfo.InvariantCulture,
                        $"<rect class=\"g\" x=\"{x + 1:0.#}\" y=\"{y + 1:0.#}\" width=\"{Math.Max(0.5, cellW - 2):0.#}\" height=\"{cellH - 2}\" rx=\"2\" fill=\"none\" stroke=\"{GridColor}\"><title>{Esc(tip)}</title></rect>");
                    continue;
                }
                double opacity = 0.06 + 0.94 * Math.Sqrt(Math.Clamp(v / max, 0, 1));   // square root: small values still visible
                sb.Append(CultureInfo.InvariantCulture,
                    $"<rect class=\"c0 cell\" x=\"{x + 1:0.#}\" y=\"{y + 1:0.#}\" width=\"{Math.Max(0.5, cellW - 2):0.#}\" height=\"{cellH - 2}\" rx=\"2\" fill=\"{blue}\" fill-opacity=\"{opacity:0.###}\"><title>{Esc(tip)}</title></rect>");
            }
        }

        // Column labels: about 8 of them.
        int every = Math.Max(1, (int)Math.Ceiling(cols / 8.0));
        double ay = top + rows * cellH + 16;
        for (int c = 0; c < cols; c += every)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"<text class=\"t2\" x=\"{labelW + c * cellW + 1:0.#}\" y=\"{ay:0.#}\" font-size=\"11\" fill=\"{TextSecondary}\">{Esc(Format.TimeLabel(map.Columns[c], map.Bucket, range))}</text>");
        }

        // Legend: low -> high
        double lyy = ay + 12;
        sb.Append(CultureInfo.InvariantCulture,
            $"<text class=\"t2\" x=\"{labelW}\" y=\"{lyy + 11:0.#}\" font-size=\"11\" fill=\"{TextSecondary}\">Low</text>");
        for (int i = 0; i < 6; i++)
        {
            double op = 0.06 + 0.94 * Math.Sqrt(i / 5.0);
            sb.Append(CultureInfo.InvariantCulture,
                $"<rect class=\"c0\" x=\"{labelW + 30 + i * 22}\" y=\"{lyy:0.#}\" width=\"20\" height=\"14\" rx=\"2\" fill=\"{blue}\" fill-opacity=\"{op:0.###}\"/>");
        }
        sb.Append(CultureInfo.InvariantCulture,
            $"<text class=\"t2\" x=\"{labelW + 30 + 6 * 22 + 6}\" y=\"{lyy + 11:0.#}\" font-size=\"11\" fill=\"{TextSecondary}\">{Esc(format(max))} (highest)</text>");
        return End(sb);
    }

    // ---------------------------------------------------------------------- helpers

    private static StringBuilder Begin(int w, int h, string label)
    {
        var sb = new StringBuilder(8192);
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"viz\" viewBox=\"0 0 {w} {h}\" width=\"{w}\" height=\"{h}\" role=\"img\" aria-label=\"{label}\" font-family=\"{FontFamily}\">");
        return sb;
    }

    private static string End(StringBuilder sb) => sb.Append("</svg>").ToString();

    private static string Empty(StringBuilder sb, int w, int h)
    {
        sb.Append(CultureInfo.InvariantCulture,
            $"<text class=\"t2\" x=\"{w / 2}\" y=\"{h / 2}\" font-size=\"13\" text-anchor=\"middle\" fill=\"{TextSecondary}\">No data for this period</text>");
        return End(sb);
    }

    private static string Esc(string s) => WebUtility.HtmlEncode(s);

    internal static double TextWidth(string s, double fontSize) => s.Length * fontSize * 0.56;

    /// <summary>Shortens text with "…" so it fits the given width.</summary>
    internal static string Fit(string s, double width, double fontSize)
    {
        int max = Math.Max(1, (int)(width / (fontSize * 0.56)));
        return s.Length <= max ? s : s[..Math.Max(1, max - 1)] + "…";
    }

    /// <summary>A round number just above <paramref name="v"/> for the top of an axis.</summary>
    public static double NiceMax(double v)
    {
        if (v <= 0) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (double m in new[] { 1, 1.2, 1.5, 2, 2.5, 3, 4, 5, 6, 8, 10 })
            if (m * mag >= v * 1.05) return m * mag;
        return 10 * mag;
    }

    private static bool IsLight(string hex)
    {
        int r = Convert.ToInt32(hex[1..3], 16), g = Convert.ToInt32(hex[3..5], 16), b = Convert.ToInt32(hex[5..7], 16);
        static double Lin(int c) { double s = c / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        double lum = 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
        // Pick whichever of white or near-black text has the better contrast.
        return (lum + 0.05) / (0.0119 + 0.05) > (1.05) / (lum + 0.05);
    }
}
