using VailITNetInfo.Reporting;
using VailITNetInfo.Scheduling;

namespace VailITNetInfo.Cli;

public enum TaskAction { None, Create, Delete, Query, Run, Xml }

/// <summary>Everything the command line can ask for.</summary>
public sealed class Options
{
    public bool Help { get; set; }
    public bool Version { get; set; }
    public bool Show { get; set; }
    public bool Save { get; set; }
    public bool Quiet { get; set; }
    public TaskAction Task { get; set; }
    public string? LogPath { get; set; } = Log.DefaultPath;
    public SaveOptions SaveOptions { get; } = new();
    public TaskOptions TaskOptions { get; } = new();
    public List<string> Errors { get; } = [];

    /// <summary>No arguments at all: open the window.</summary>
    public bool OpenWindow => !Help && !Version && !Show && !Save && Task == TaskAction.None && Errors.Count == 0;
}

/// <summary>
/// Reads arguments such as  /save /path:"\\server\share\net" /format:txt,json  .
/// Options may start with / - or --, and take a value after : or = .
/// </summary>
public static class CommandLine
{
    public static Options Parse(IReadOnlyList<string> args)
    {
        var o = new Options();
        foreach (var raw in args)
        {
            var arg = raw.Trim();
            if (arg.Length == 0)
                continue;
            if (!(arg.StartsWith('/') || arg.StartsWith('-')))
            {
                o.Errors.Add($"Unexpected argument '{raw}'. Options start with / (for example /save).");
                continue;
            }

            arg = arg.TrimStart('-', '/');
            var split = arg.IndexOfAny([':', '=']);
            var key = (split < 0 ? arg : arg[..split]).ToLowerInvariant();
            var value = split < 0 ? null : arg[(split + 1)..].Trim().Trim('"');

            try
            {
                Apply(o, key, value, raw);
            }
            catch (FormatException ex)
            {
                o.Errors.Add(ex.Message);
            }
        }

        if (o.Task == TaskAction.None && (o.TaskOptions.ScheduleGiven || o.TaskOptions.RunAsGiven))
            o.Errors.Add("/schedule, /time, /every, /day and /runas are used with /task:create or /task:xml.");
        return o;
    }

    private static void Apply(Options o, string key, string? value, string raw)
    {
        var s = o.SaveOptions;
        var t = o.TaskOptions;
        switch (key)
        {
            case "?" or "h" or "help": o.Help = true; break;
            case "version" or "v": o.Version = true; break;
            case "show" or "print": o.Show = true; break;
            case "save": o.Save = true; break;
            case "quiet" or "q": o.Quiet = true; break;

            case "path" or "folder":
                s.Path = Required(key, value); break;
            case "out":
                t.XmlOutput = Required(key, value); break;
            case "name": s.Name = Required(key, value); break;
            case "format": s.Formats = ParseFormats(Required(key, value)); break;
            case "changesonly" or "onlyifchanged": s.ChangesOnly = true; break;
            case "history": s.History = true; break;
            case "changelog": s.ChangeLog = true; break;
            case "keep": s.Keep = Number(key, value, 0, 100_000); break;
            case "retries": s.Retries = Number(key, value, 0, 20); break;
            case "log":
                var log = Required(key, value);
                o.LogPath = log.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : log;
                break;

            case "task":
                o.Task = Required(key, value).ToLowerInvariant() switch
                {
                    "create" or "add" or "install" => TaskAction.Create,
                    "delete" or "remove" or "uninstall" => TaskAction.Delete,
                    "query" or "show" or "status" => TaskAction.Query,
                    "run" or "start" => TaskAction.Run,
                    "xml" or "export" => TaskAction.Xml,
                    _ => throw new FormatException($"/task:{value} is not known. Use create, delete, query, run or xml."),
                };
                break;
            case "taskname": t.TaskName = Required(key, value); break;
            case "schedule" or "trigger":
                t.Triggers = TaskOptions.ParseTriggers(Required(key, value));
                t.ScheduleGiven = true;
                break;
            case "time":
                t.Time = TimeOnly.TryParse(Required(key, value), out var time)
                    ? time
                    : throw new FormatException($"/time:{value} is not a time. Use 24-hour HH:mm, for example /time:07:30.");
                t.ScheduleGiven = true;
                break;
            case "every":
                t.EveryMinutes = Number(key, value, 1, 31 * 24 * 60);
                t.ScheduleGiven = true;
                break;
            case "day":
                t.Day = TaskOptions.ParseDay(Required(key, value));
                t.ScheduleGiven = true;
                break;
            case "runas" or "user":
                t.RunAs = Required(key, value);
                t.RunAsGiven = true;
                break;

            default:
                throw new FormatException($"Unknown option '{raw}'. Use /? to list the options.");
        }
    }

    public static List<ReportFormat> ParseFormats(string text)
    {
        var formats = new List<ReportFormat>();
        foreach (var part in text.Split([',', ';', '+'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "txt" or "text": formats.Add(ReportFormat.Text); break;
                case "json": formats.Add(ReportFormat.Json); break;
                case "html" or "htm": formats.Add(ReportFormat.Html); break;
                case "all": formats.AddRange(Enum.GetValues<ReportFormat>()); break;
                default: throw new FormatException($"Format '{part}' is not known. Use txt, json, html or all.");
            }
        }
        return formats.Count > 0 ? formats.Distinct().ToList() : throw new FormatException("/format needs at least one format.");
    }

    public static string FormatList(IEnumerable<ReportFormat> formats) =>
        string.Join(",", formats.Select(f => f switch { ReportFormat.Json => "json", ReportFormat.Html => "html", _ => "txt" }));

    private static string Required(string key, string? value) =>
        string.IsNullOrWhiteSpace(value) ? throw new FormatException($"/{key} needs a value, for example /{key}:something.") : value;

    private static int Number(string key, string? value, int min, int max) =>
        int.TryParse(value, out var n) && n >= min && n <= max
            ? n
            : throw new FormatException($"/{key} needs a whole number from {min} to {max}.");
}
