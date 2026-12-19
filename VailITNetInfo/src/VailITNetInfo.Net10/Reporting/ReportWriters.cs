using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VailITNetInfo.Collection;

namespace VailITNetInfo.Reporting;

public enum ReportFormat { Text, Json, Html }

public static class ReportWriters
{
    public static string Extension(ReportFormat format) => format switch
    {
        ReportFormat.Json => ".json",
        ReportFormat.Html => ".html",
        _ => ".txt",
    };

    public static string Write(ReportDocument document, ReportFormat format) => format switch
    {
        ReportFormat.Json => JsonReport.Write(document.Snapshot),
        ReportFormat.Html => HtmlReport.Write(document),
        _ => TextReport.Write(document),
    };
}

/// <summary>
/// The plain-text report, laid out like ipconfig /all. It is also read back (by
/// <see cref="ChangeTracker"/>) to list what changed since the last save, so keep
/// the "  Name ..... : value" layout if you edit it.
/// </summary>
public static class TextReport
{
    public const int NameWidth = 28;
    private static readonly string ContinuationIndent = new(' ', NameWidth + 6);

    public static string Write(ReportDocument document)
    {
        var s = document.Snapshot;
        var text = new StringBuilder();
        const string title = "VailITNetInfo network report";
        text.AppendLine(title).AppendLine(new string('=', title.Length));
        AppendField(text, "Computer", [s.ComputerName], false, 13);
        AppendField(text, "Collected", [s.CollectedAt.ToString("yyyy-MM-dd HH:mm:ss zzz")], false, 13);
        AppendField(text, "Tool", [s.Tool], false, 13);
        AppendField(text, "Fingerprint", [s.Fingerprint], false, 13);
        text.AppendLine("Values marked * change on their own and are ignored when looking for changes.");

        foreach (var section in document.Sections)
        {
            text.AppendLine().Append('[').Append(section.Title).AppendLine("]");
            foreach (var field in section.Fields)
                AppendField(text, field.Name, ReportDocument.ValuesOrNone(field), field.Volatile, NameWidth);
        }
        return text.ToString();
    }

    private static void AppendField(StringBuilder text, string name, IReadOnlyList<string> values, bool isVolatile, int width)
    {
        if (isVolatile)
            name += "*";
        var dots = new string('.', Math.Max(2, width - name.Length));
        text.Append("  ").Append(name).Append(' ').Append(dots).Append(" : ").AppendLine(values[0]);
        for (var i = 1; i < values.Count; i++)
            text.Append(ContinuationIndent).AppendLine(values[i]);
    }
}

/// <summary>A single self-contained HTML page (no scripts, no external files).</summary>
public static class HtmlReport
{
    public static string Write(ReportDocument document)
    {
        var s = document.Snapshot;
        static string E(string value) => WebUtility.HtmlEncode(value);

        var html = new StringBuilder();
        html.AppendLine("<!DOCTYPE html>")
            .AppendLine($"<!-- Fingerprint: {s.Fingerprint} -->")
            .AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\">")
            .AppendLine($"<title>{E(s.ComputerName)} - network settings</title>")
            .AppendLine("""
                <style>
                body{font:14px/1.45 "Segoe UI",system-ui,sans-serif;margin:24px;color:#1b1b1b;background:#fff}
                h1{font-size:22px;margin:0 0 4px}h2{font-size:16px;margin:24px 0 6px;padding-bottom:3px;border-bottom:2px solid #0067b8}
                .meta{color:#555;margin-bottom:8px}table{border-collapse:collapse;width:100%;max-width:1100px}
                td{padding:3px 8px;vertical-align:top;border-bottom:1px solid #e5e5e5}td.n{width:240px;color:#444;white-space:nowrap}
                td.v{font-family:Consolas,monospace;word-break:break-all}tr.vol td{color:#888}.note{color:#777;font-size:12px}
                @media (prefers-color-scheme:dark){body{background:#1e1e1e;color:#ddd}td.n,.meta{color:#aaa}td{border-color:#333}}
                </style>
                </head><body>
                """)
            .AppendLine($"<h1>{E(s.ComputerName)}: network settings</h1>")
            .AppendLine($"<div class=\"meta\">Collected {E(s.CollectedAt.ToString("yyyy-MM-dd HH:mm:ss zzz"))} by {E(s.Tool)}</div>")
            .AppendLine($"<div class=\"note\">Fingerprint {E(s.Fingerprint)}. Values marked * change on their own and are ignored when looking for changes.</div>");

        foreach (var section in document.Sections)
        {
            html.AppendLine($"<h2>{E(section.Title)}</h2><table>");
            foreach (var f in section.Fields)
            {
                var values = string.Join("<br>", ReportDocument.ValuesOrNone(f).Select(E));
                html.AppendLine($"<tr{(f.Volatile ? " class=\"vol\"" : "")}><td class=\"n\">{E(f.Name)}{(f.Volatile ? "*" : "")}</td><td class=\"v\">{values}</td></tr>");
            }
            html.AppendLine("</table>");
        }
        return html.AppendLine("</body></html>").ToString();
    }
}

/// <summary>
/// The JSON report is simply the collected records, serialised by System.Text.Json.
/// </summary>
/// <remarks>
/// [JsonSerializable] makes the compiler generate the serialisation code (a "source generator"),
/// so no reflection is needed at run time: faster start-up and less memory. The .NET Framework
/// edition uses DataContractJsonSerializer, the JSON serialiser built into the Framework.
/// </remarks>
public static class JsonReport
{
    public static string Write(NetworkSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot, Context.NetworkSnapshot);

    // Same generated code, but leave characters such as + and ' readable instead of \u002B.
    private static readonly SnapshotJsonContext Context = new(
        new JsonSerializerOptions(SnapshotJsonContext.Default.Options)
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(NetworkSnapshot))]
internal sealed partial class SnapshotJsonContext : JsonSerializerContext;
