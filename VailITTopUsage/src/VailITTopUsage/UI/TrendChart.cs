using System.Drawing.Drawing2D;
using VailITTopUsage.Services;

namespace VailITTopUsage.UI;

/// <summary>
/// The live chart at the bottom of the window: either total CPU and memory, or the CPU of the busiest
/// apps, over the last few minutes. Hover to see the values at that moment.
/// </summary>
internal sealed class TrendChart : Control
{
    public enum ChartMode { Machine, TopApps }

    private TrendPoint[] _points = [];
    private readonly ColorSlots _slots = new();
    private readonly ToolTip _tip = new() { InitialDelay = 0, ReshowDelay = 0, AutoPopDelay = 10000 };
    private List<(string Label, int Slot, double[] Values)> _series = [];
    private Rectangle _plot;
    private int _hoverIndex = -1;

    public TrendChart()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
    }

    public ChartMode Mode { get; set; } = ChartMode.Machine;
    public int Minutes { get; set; } = 10;

    public void SetData(TrendPoint[] points)
    {
        _points = points;
        _series = Build();
        Invalidate();
    }

    private List<(string, int, double[])> Build()
    {
        if (Mode == ChartMode.Machine)
        {
            return
            [
                ("Total CPU %", 0, _points.Select(p => p.Cpu).ToArray()),
                ("Memory in use %", 1, _points.Select(p => p.MemoryPercent).ToArray()),
            ];
        }

        // The five apps with the most CPU over the time shown.
        var top = _points.SelectMany(p => p.TopApps)
            .GroupBy(a => a.Key)
            .Select(g => (Key: g.Key, Name: g.Last().Name, Total: g.Sum(a => a.Cpu)))
            .OrderByDescending(a => a.Total).Take(5).ToList();
        _slots.Assign(top.Select(t => t.Key).ToList());
        return top.Select(t => (t.Name, _slots[t.Key],
            _points.Select(p => p.TopApps.FirstOrDefault(a => a.Key == t.Key).Cpu).ToArray())).ToList();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        int left = (int)(44 * s), right = (int)(12 * s), top = (int)(26 * s), bottom = (int)(22 * s);
        _plot = new Rectangle(left, top, Math.Max(10, Width - left - right), Math.Max(10, Height - top - bottom));

        // Legend (one row, above the plot).
        int lx = left;
        foreach (var (label, slot, _) in _series)
        {
            using var b = new SolidBrush(Theme.SeriesColor(slot));
            g.FillRectangle(b, lx, (int)(10 * s), (int)(12 * s), (int)(4 * s));
            var size = TextRenderer.MeasureText(label, Theme.Small);
            TextRenderer.DrawText(g, label, Theme.Small, new Point(lx + (int)(16 * s), (int)(4 * s)), Theme.Text1);
            lx += size.Width + (int)(28 * s);
        }

        // Scale: 0-100 % for the machine view; for apps, a round number above the highest value.
        double max = Mode == ChartMode.Machine ? 100
            : SvgCharts.NiceMax(Math.Max(1, _series.SelectMany(x => x.Values).DefaultIfEmpty(1).Max()));
        using var grid = new Pen(Theme.Grid);
        for (int i = 0; i <= 4; i++)
        {
            int y = _plot.Bottom - _plot.Height * i / 4;
            g.DrawLine(grid, _plot.Left, y, _plot.Right, y);
            string t = Format.Percent(max * i / 4);
            var sz = TextRenderer.MeasureText(t, Theme.Small);
            TextRenderer.DrawText(g, t, Theme.Small, new Point(_plot.Left - sz.Width - 2, y - sz.Height / 2), Theme.Text2);
        }
        TextRenderer.DrawText(g, $"last {Minutes} min", Theme.Small, new Point(_plot.Left, _plot.Bottom + 4), Theme.Text2);
        TextRenderer.DrawText(g, "now", Theme.Small, new Rectangle(_plot.Right - 60, _plot.Bottom + 4, 60, 16), Theme.Text2, TextFormatFlags.Right);

        if (_points.Length < 2)
        {
            TextRenderer.DrawText(g, "Collecting…", Theme.Normal, _plot, Theme.Text2, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        var end = _points[^1].Time;
        var start = end.AddMinutes(-Minutes);
        float X(DateTime t) => _plot.Left + (float)((t - start).TotalSeconds / (Minutes * 60.0)) * _plot.Width;
        float Y(double v) => _plot.Bottom - (float)(Math.Clamp(v / max, 0, 1) * _plot.Height);

        g.SetClip(new Rectangle(_plot.Left, _plot.Top - 2, _plot.Width + 1, _plot.Height + 4));
        foreach (var (_, slot, values) in _series)
        {
            var pts = new PointF[values.Length];
            for (int i = 0; i < values.Length; i++) pts[i] = new PointF(X(_points[i].Time), Y(values[i]));
            using var pen = new Pen(Theme.SeriesColor(slot), 2 * s) { LineJoin = LineJoin.Round };
            g.DrawLines(pen, pts);
        }
        g.ResetClip();

        if (_hoverIndex >= 0 && _hoverIndex < _points.Length)
        {
            using var cross = new Pen(Theme.Text2) { DashStyle = DashStyle.Dot };
            float hx = X(_points[_hoverIndex].Time);
            g.DrawLine(cross, hx, _plot.Top, hx, _plot.Bottom);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_points.Length < 2 || !_plot.Contains(e.Location)) { ClearHover(); return; }
        var end = _points[^1].Time;
        var t = end.AddMinutes(-Minutes).AddSeconds((e.X - _plot.Left) / (double)_plot.Width * Minutes * 60);
        int best = 0;
        for (int i = 1; i < _points.Length; i++)
            if (Math.Abs((_points[i].Time - t).Ticks) < Math.Abs((_points[best].Time - t).Ticks)) best = i;
        if (best == _hoverIndex) return;
        _hoverIndex = best;
        var text = $"{_points[best].Time:T}\n" + string.Join("\n", _series.Select(x => $"{x.Label}: {Format.Percent(x.Values[best])}"));
        _tip.Show(text, this, e.X + 14, e.Y + 14);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        ClearHover();
    }

    private void ClearHover()
    {
        if (_hoverIndex < 0) return;
        _hoverIndex = -1;
        _tip.Hide(this);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
