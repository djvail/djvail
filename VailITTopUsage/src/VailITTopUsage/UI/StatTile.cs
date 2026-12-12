using System.Drawing.Drawing2D;

namespace VailITTopUsage.UI;

/// <summary>A summary box: a label, a big number, a detail line and a small trend line underneath.</summary>
internal sealed class StatTile : Control
{
    private double[] _values = [];

    public StatTile()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Surface;
        Margin = new Padding(6);
    }

    public string Title { get; set; } = "";
    public string ValueText { get; set; } = "–";
    public string Detail { get; set; } = "";
    public int ColorSlot { get; set; }
    /// <summary>Top of the trend line's scale; null = the highest value shown.</summary>
    public double? Max { get; set; }

    public void SetValues(double[] values, string valueText, string detail)
    {
        _values = values;
        ValueText = valueText;
        Detail = detail;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = ClientRectangle;
        using (var border = new Pen(Theme.Border))
            g.DrawRectangle(border, 0, 0, r.Width - 1, r.Height - 1);

        int pad = (int)(10 * DeviceDpi / 96f);
        TextRenderer.DrawText(g, Title, Theme.Small, new Point(pad, pad - 2), Theme.Text2);
        var bigSize = TextRenderer.MeasureText(ValueText, Theme.Big);
        TextRenderer.DrawText(g, ValueText, Theme.Big, new Rectangle(pad - 2, pad + 12 * DeviceDpi / 96, r.Width - pad, bigSize.Height),
            Theme.Text1, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        int detailY = pad + 12 * DeviceDpi / 96 + bigSize.Height - 4;
        TextRenderer.DrawText(g, Detail, Theme.Small, new Rectangle(pad, detailY, r.Width - pad * 2, 16 * DeviceDpi / 96),
            Theme.Text2, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Trend line along the bottom.
        if (_values.Length < 2) return;
        int top = detailY + 18 * DeviceDpi / 96, bottom = r.Height - pad / 2;
        if (bottom - top < 8) return;
        double max = Max ?? Math.Max(1e-9, _values.Max());
        float w = r.Width - pad * 2f;
        var pts = new PointF[_values.Length];
        for (int i = 0; i < _values.Length; i++)
        {
            float x = pad + w * i / (_values.Length - 1);
            float y = bottom - (float)(Math.Clamp(_values[i] / max, 0, 1) * (bottom - top));
            pts[i] = new PointF(x, y);
        }
        var color = Theme.SeriesColor(ColorSlot);
        using var fill = new SolidBrush(Color.FromArgb(28, color));
        var area = new PointF[pts.Length + 2];
        pts.CopyTo(area, 0);
        area[^2] = new PointF(pts[^1].X, bottom);
        area[^1] = new PointF(pts[0].X, bottom);
        g.FillPolygon(fill, area);
        using var pen = new Pen(color, 1.5f * DeviceDpi / 96f) { LineJoin = LineJoin.Round };
        g.DrawLines(pen, pts);
    }
}
