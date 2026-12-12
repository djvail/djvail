using System.Globalization;
using System.Net;
using System.Text;

namespace VailITTopUsage.Reporting;

/// <summary>
/// Writes the report as ONE self-contained .html file: charts are inline SVG, styles are inline,
/// nothing is downloaded, so it opens offline and can be emailed as a single attachment.
/// Hover any box, bar, cell or chart for exact figures. Follows the browser's light/dark setting,
/// with a button to switch. Every chart is backed by the table at the bottom.
/// </summary>
public static class HtmlReport
{
    public static void Write(ReportData d, string path) => File.WriteAllText(path, Render(d), Encoding.UTF8);

    public static string Render(ReportData d)
    {
        var sb = new StringBuilder(256 * 1024);
        sb.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        sb.Append(CultureInfo.InvariantCulture, $"<title>{E(d.Title)} – {E(d.MachineName)}</title>");
        sb.Append("<style>").Append(Css()).Append("</style></head><body><div class=\"viz-root\"><main>");

        // ---- Header
        sb.Append("<header><div><div class=\"eyebrow\">").Append(E(d.CompanyName)).Append(" · VailITTopUsage</div>");
        sb.Append("<h1>").Append(E(d.Title)).Append("</h1>");
        sb.Append("<p class=\"sub\">").Append(E(d.MachineName)).Append(" · ").Append(E(Format.Range(d.From, d.To)))
          .Append(" · ").Append(E(Format.Duration(d.MinutesRecorded))).Append(" recorded (").Append(E(d.Resolution)).Append(" data)</p></div>");
        sb.Append("<button id=\"theme\" type=\"button\" title=\"Switch light/dark\">◐ Theme</button></header>");

        if (d.IsEmpty)
        {
            sb.Append("<section class=\"card\"><p>No usage was recorded in this period. Is VailITTopUsage running, with History turned on?</p></section>");
            return Close(sb);
        }

        // ---- Headline numbers
        sb.Append("<section class=\"tiles\">");
        Tile(sb, "Average CPU", Format.Percent(d.CpuAvg), $"peak {Format.Percent(d.CpuPeak)} at {d.CpuPeakTime:g}");
        Tile(sb, "Average memory in use", Format.Percent(d.MemAvgPercent), $"peak {Format.Percent(d.MemPeakPercent)} of {Format.Bytes(d.MemTotalBytes)}");
        Tile(sb, "Disk read / written", $"{Format.Bytes(d.DiskReadBytes)} / {Format.Bytes(d.DiskWriteBytes)}", "physical disks, whole machine");
        Tile(sb, "Network received / sent", $"{Format.Bytes(d.NetRecvBytes)} / {Format.Bytes(d.NetSendBytes)}", "all adapters");
        Tile(sb, "Busiest app (CPU)", d.TopByCpu.Count > 0 ? d.TopByCpu[0].Name : "–",
            d.TopByCpu.Count > 0 ? $"{Format.Percent(d.TopByCpu[0].CpuAvg)} average" : "");
        Tile(sb, "Biggest app (memory)", d.TopByMemory.Count > 0 ? d.TopByMemory[0].Name : "–",
            d.TopByMemory.Count > 0 ? $"{Format.Bytes(d.TopByMemory[0].MemAvg)} average" : "");
        Tile(sb, "VailITTopUsage itself", Format.Percent(d.SelfCpuAvg) + " CPU", $"{Format.Bytes(d.SelfMemAvg)} memory");
        sb.Append("</section>");

        // ---- Maps of who used what
        sb.Append("<div class=\"grid2\">");
        Card(sb, "Share of CPU by app", "Box size = share of all CPU used in the period. Hover for details.",
            SvgCharts.Treemap(ReportCharts.CpuTreemap(d), 400, SvgCharts.HalfWidth));
        Card(sb, "Share of memory by app", "Box size = average memory while running.",
            SvgCharts.Treemap(ReportCharts.MemoryTreemap(d), 400, SvgCharts.HalfWidth));
        sb.Append("</div>");

        // ---- Rankings
        sb.Append("<div class=\"grid2\">");
        Card(sb, "Top apps by CPU", "Average % of the whole machine over the period (all cores = 100 %).", SvgCharts.Bars(ReportCharts.CpuBars(d), SvgCharts.HalfWidth));
        Card(sb, "Top apps by memory", "Average while running; hover for the peak.", SvgCharts.Bars(ReportCharts.MemoryBars(d), SvgCharts.HalfWidth));
        Card(sb, "Top apps by disk & file I/O", "Total read + written by each app (includes cached file and network-share I/O).", SvgCharts.Bars(ReportCharts.IoBars(d), SvgCharts.HalfWidth));
        if (d.TopByNetwork.Count > 0)
            Card(sb, "Top apps by network", "Total received + sent.", SvgCharts.Bars(ReportCharts.NetworkBars(d), SvgCharts.HalfWidth));
        sb.Append("</div>");

        // ---- Over time
        Card(sb, "Top apps' CPU over time", $"Average per {Format.Duration(d.Bucket.TotalMinutes)}. Hover for every app's value.",
            SvgCharts.Lines(d.AppCpu, d.From, d.To, d.Bucket, Format.Percent));
        Card(sb, "Top apps' memory over time", "", SvgCharts.Lines(d.AppMemory, d.From, d.To, d.Bucket, Format.Bytes));

        if (d.CpuHeatmap is not null)
            Card(sb, "CPU heatmap", "When each app was busy. Darker = more CPU. Empty = not recorded (PC off or app closed).",
                SvgCharts.HeatmapChart(d.CpuHeatmap, d.From, d.To, Format.Percent));
        if (d.MemoryHeatmap is not null)
            Card(sb, "Memory heatmap", "Darker = more memory.", SvgCharts.HeatmapChart(d.MemoryHeatmap, d.From, d.To, Format.Bytes));

        // ---- Whole machine
        sb.Append("<h2>Whole machine</h2><div class=\"grid2\">");
        Card(sb, "Total CPU", "", SvgCharts.Lines(d.SystemCpu, d.From, d.To, d.Bucket, Format.Percent, 100, 240, SvgCharts.HalfWidth));
        Card(sb, "Memory in use", "", SvgCharts.Lines(d.SystemMemory, d.From, d.To, d.Bucket, Format.Percent, 100, 240, SvgCharts.HalfWidth));
        Card(sb, "Disk", "", SvgCharts.Lines(d.SystemDisk, d.From, d.To, d.Bucket, Format.Rate, null, 240, SvgCharts.HalfWidth));
        Card(sb, "Network", "", SvgCharts.Lines(d.SystemNetwork, d.From, d.To, d.Bucket, Format.Rate, null, 240, SvgCharts.HalfWidth));
        sb.Append("</div>");

        // ---- Table (the accessible view of every chart)
        sb.Append("<section class=\"card\"><h3>All apps</h3><p class=\"note\">Click a heading to sort.</p><div class=\"scroll\"><table id=\"apps\"><thead><tr>");
        foreach (var h in new[] { "App", "Avg CPU", "Peak CPU", "CPU time", "Avg memory", "Peak memory", "Disk/file read", "Disk/file write", "Net received", "Net sent", "Time seen", "Processes" })
            sb.Append("<th>").Append(h).Append("</th>");
        sb.Append("</tr></thead><tbody>");
        foreach (var a in d.Apps)
        {
            sb.Append("<tr>");
            Cell(sb, a.Name, a.Name, left: true);
            Cell(sb, Format.Percent(a.CpuAvg), a.CpuAvg);
            Cell(sb, Format.Percent(a.CpuPeak), a.CpuPeak);
            Cell(sb, Format.Duration(a.CpuSeconds / 60), a.CpuSeconds);
            Cell(sb, Format.Bytes(a.MemAvg), a.MemAvg);
            Cell(sb, Format.Bytes(a.MemPeak), a.MemPeak);
            Cell(sb, Format.Bytes(a.IoRead), a.IoRead);
            Cell(sb, Format.Bytes(a.IoWrite), a.IoWrite);
            Cell(sb, d.HasNetworkPerApp ? Format.Bytes(a.NetRecv) : "–", a.NetRecv);
            Cell(sb, d.HasNetworkPerApp ? Format.Bytes(a.NetSend) : "–", a.NetSend);
            Cell(sb, Format.Duration(a.MinutesSeen), a.MinutesSeen);
            Cell(sb, a.MaxInstances.ToString(CultureInfo.CurrentCulture), a.MaxInstances);
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table></div>");
        sb.Append("<p class=\"note\">CPU time is in CPU-core time (2 h on a 4-core PC can mean one core flat out for 2 hours). ");
        sb.Append("\"(other apps)\" adds together the apps too small to store individually each minute.");
        if (!d.HasNetworkPerApp) sb.Append(" Per-app network was off for this period (Settings › Network › PerAppNetwork, needs administrator rights).");
        sb.Append("</p></section>");

        if (d.Alerts.Count > 0)
        {
            sb.Append("<section class=\"card\"><h3>Alerts</h3><div class=\"scroll\"><table><thead><tr><th>Time</th><th>Rule</th><th>App</th><th>Measure</th><th>Value</th><th>Limit</th></tr></thead><tbody>");
            foreach (var a in d.Alerts)
                sb.Append(CultureInfo.CurrentCulture,
                    $"<tr><td class=\"l\">{a.Time:g}</td><td class=\"l\">{E(a.Rule)}</td><td class=\"l\">{E(a.App)}</td><td class=\"l\">{E(a.Metric)}</td><td>{a.Value:N1}</td><td>{a.Threshold:N1}</td></tr>");
            sb.Append("</tbody></table></div></section>");
        }

        return Close(sb, d);
    }

    private static string Close(StringBuilder sb, ReportData? d = null)
    {
        sb.Append("<footer>Created by VailITTopUsage");
        if (d is not null) sb.Append(CultureInfo.CurrentCulture, $" on {d.GeneratedAt:f}");
        sb.Append("</footer></main></div><script>").Append(Script()).Append("</script></body></html>");
        return sb.ToString();
    }

    private static void Tile(StringBuilder sb, string label, string value, string detail) =>
        sb.Append("<div class=\"tile\"><div class=\"tl\">").Append(E(label)).Append("</div><div class=\"tv\">")
          .Append(E(value)).Append("</div><div class=\"td\">").Append(E(detail)).Append("</div></div>");

    private static void Card(StringBuilder sb, string title, string note, string svg)
    {
        sb.Append("<section class=\"card\"><h3>").Append(E(title)).Append("</h3>");
        if (note.Length > 0) sb.Append("<p class=\"note\">").Append(E(note)).Append("</p>");
        sb.Append(svg).Append("</section>");
    }

    private static void Cell(StringBuilder sb, string text, object sortValue, bool left = false) =>
        sb.Append("<td").Append(left ? " class=\"l\"" : "").Append(" data-v=\"")
          .Append(E(Convert.ToString(sortValue, CultureInfo.InvariantCulture) ?? "")).Append("\">").Append(E(text)).Append("</td>");

    private static string E(string s) => WebUtility.HtmlEncode(s);

    private static string Css()
    {
        var light = new StringBuilder();
        var dark = new StringBuilder();
        for (int i = 0; i < 8; i++)
        {
            light.Append(CultureInfo.InvariantCulture, $"--s{i}:{SvgCharts.Palette[i]};");
            dark.Append(CultureInfo.InvariantCulture, $"--s{i}:{SvgCharts.PaletteDark[i]};");
        }
        var series = new StringBuilder();
        for (int i = 0; i < 8; i++)
            series.Append(CultureInfo.InvariantCulture, $".viz .c{i}{{fill:var(--s{i})}}.viz .l{i}{{stroke:var(--s{i})}}");

        string darkVars = "color-scheme:dark;--surface:#191919;--page:#111111;--t1:#efefef;--t2:#9c9c9c;--grid:#333333;--border:#2b2b2b;--grey:#5e5e5e;" + dark;
        string darkRules = "@media (prefers-color-scheme:dark){:root:where(:not([data-theme=\"light\"])) .viz-root{" + darkVars + "}}"
            + ":root[data-theme=\"dark\"] .viz-root{" + darkVars + "}";
        return $$"""
            .viz-root{color-scheme:light;--surface:#ffffff;--page:#f6f6f4;--t1:#191919;--t2:#666666;--grid:#e8e8e8;--border:#e6e6e6;--grey:{{SvgCharts.Grey}};{{light}}}
            {{darkRules}}
            *{box-sizing:border-box}
            body{margin:0}
            .viz-root{background:var(--page);color:var(--t1);font:14px/1.45 "Segoe UI",Inter,Helvetica,Arial,sans-serif;min-height:100vh}
            main{max-width:1240px;margin:0 auto;padding:28px 24px 40px}
            header{display:flex;justify-content:space-between;align-items:flex-start;gap:16px;margin-bottom:18px}
            .eyebrow{color:var(--t2);font-size:12px;letter-spacing:.04em;text-transform:uppercase}
            h1{margin:2px 0 4px;font-size:26px;font-weight:650}
            h2{font-size:18px;margin:26px 0 10px}
            h3{margin:0 0 2px;font-size:15px;font-weight:600}
            .sub,.note{color:var(--t2);margin:0 0 8px}
            .note{font-size:12.5px}
            #theme{background:var(--surface);color:var(--t1);border:1px solid var(--border);border-radius:8px;padding:6px 12px;cursor:pointer;font:inherit}
            .tiles{display:grid;grid-template-columns:repeat(auto-fill,minmax(210px,1fr));gap:12px;margin-bottom:12px}
            .tile,.card{background:var(--surface);border:1px solid var(--border);border-radius:12px}
            .tile{padding:12px 14px}
            .tl{color:var(--t2);font-size:12.5px}
            .tv{font-size:20px;font-weight:650;margin:2px 0;overflow-wrap:anywhere}
            .td{color:var(--t2);font-size:12px}
            .card{padding:14px 16px 12px;margin-bottom:12px;overflow:hidden}
            .grid2{display:grid;grid-template-columns:repeat(auto-fit,minmax(520px,1fr));gap:12px}
            .grid2 .card{margin-bottom:0}
            .grid2+*{margin-top:12px}
            svg.viz{width:100%;height:auto;display:block;margin-top:6px}
            .viz .t1{fill:var(--t1)}.viz .t2{fill:var(--t2)}.viz .g{stroke:var(--grid)}.viz .axis{stroke:var(--t2)}.viz .cx{fill:var(--grey)}.viz .lx{stroke:var(--grey)}
            {{series}}
            .viz .tm:hover rect{opacity:.82}
            .viz .bar:hover .hit,.viz .band:hover{fill:rgba(127,127,127,.12)}
            .viz .cell:hover{stroke:var(--t1);stroke-width:1.5}
            .scroll{overflow-x:auto}
            table{border-collapse:collapse;width:100%;font-size:13px;font-variant-numeric:tabular-nums}
            th,td{padding:6px 10px;border-bottom:1px solid var(--border);text-align:right;white-space:nowrap}
            th{color:var(--t2);font-weight:600;cursor:pointer;user-select:none;position:sticky;top:0;background:var(--surface)}
            th:first-child,td.l{text-align:left}
            tbody tr:hover{background:rgba(127,127,127,.08)}
            footer{color:var(--t2);font-size:12px;margin-top:20px;text-align:center}
            @media print{#theme{display:none} .viz-root{background:#fff} .card,.tile{break-inside:avoid} }
            """;
    }

    private static string Script() => """
        (function(){
          var root=document.documentElement,btn=document.getElementById('theme');
          var saved=localStorage.getItem('vailit-theme'); if(saved) root.setAttribute('data-theme',saved);
          btn&&btn.addEventListener('click',function(){
            var dark=root.getAttribute('data-theme')==='dark'||(!root.getAttribute('data-theme')&&matchMedia('(prefers-color-scheme: dark)').matches);
            var next=dark?'light':'dark'; root.setAttribute('data-theme',next); localStorage.setItem('vailit-theme',next);});
          var t=document.getElementById('apps'); if(!t) return;
          t.querySelectorAll('th').forEach(function(th,i){var asc=false;th.addEventListener('click',function(){
            asc=!asc;var rows=[].slice.call(t.tBodies[0].rows);
            rows.sort(function(a,b){var x=a.cells[i].dataset.v,y=b.cells[i].dataset.v,nx=parseFloat(x),ny=parseFloat(y);
              var c=(isNaN(nx)||isNaN(ny))?x.localeCompare(y):nx-ny;return asc?c:-c;});
            rows.forEach(function(r){t.tBodies[0].appendChild(r);});});});
        })();
        """;
}
