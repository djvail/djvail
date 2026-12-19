using System;
using System.Collections.Generic;
using System.Linq;
using VailITNetInfo.Reporting;
using VailITNetInfo.Scheduling;

namespace VailITNetInfo.Cli
{
    public enum TaskAction { None, Create, Delete, Query, Run, Xml }

    /// <summary>Everything the command line can ask for.</summary>
    public sealed class Options
    {
        public Options()
        {
            LogPath = Log.DefaultPath;
            SaveOptions = new SaveOptions();
            TaskOptions = new TaskOptions();
            Errors = new List<string>();
        }

        public bool Help { get; set; }
        public bool Version { get; set; }
        public bool Show { get; set; }
        public bool Save { get; set; }
        public bool Quiet { get; set; }
        public TaskAction Task { get; set; }
        public string LogPath { get; set; }
        public SaveOptions SaveOptions { get; private set; }
        public TaskOptions TaskOptions { get; private set; }
        public List<string> Errors { get; private set; }

        /// <summary>No arguments at all: open the window.</summary>
        public bool OpenWindow
        {
            get { return !Help && !Version && !Show && !Save && Task == TaskAction.None && Errors.Count == 0; }
        }
    }

    /// <summary>
    /// Reads arguments such as  /save /path:"\\server\share\net" /format:txt,json  .
    /// Options may start with / - or --, and take a value after : or = .
    /// </summary>
    public static class CommandLine
    {
        public static Options Parse(IList<string> args)
        {
            var o = new Options();
            foreach (var raw in args)
            {
                var arg = raw.Trim();
                if (arg.Length == 0)
                    continue;
                if (!(arg.StartsWith("/") || arg.StartsWith("-")))
                {
                    o.Errors.Add("Unexpected argument '" + raw + "'. Options start with / (for example /save).");
                    continue;
                }

                arg = arg.TrimStart('-', '/');
                var split = arg.IndexOfAny(new[] { ':', '=' });
                var key = (split < 0 ? arg : arg.Substring(0, split)).ToLowerInvariant();
                var value = split < 0 ? null : arg.Substring(split + 1).Trim().Trim('"');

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

        private static void Apply(Options o, string key, string value, string raw)
        {
            var s = o.SaveOptions;
            var t = o.TaskOptions;
            switch (key)
            {
                case "?": case "h": case "help": o.Help = true; break;
                case "version": case "v": o.Version = true; break;
                case "show": case "print": o.Show = true; break;
                case "save": o.Save = true; break;
                case "quiet": case "q": o.Quiet = true; break;

                case "path": case "folder": s.Path = Required(key, value); break;
                case "out": t.XmlOutput = Required(key, value); break;
                case "name": s.Name = Required(key, value); break;
                case "format": s.Formats = ParseFormats(Required(key, value)); break;
                case "changesonly": case "onlyifchanged": s.ChangesOnly = true; break;
                case "history": s.History = true; break;
                case "changelog": s.ChangeLog = true; break;
                case "keep": s.Keep = Number(key, value, 0, 100000); break;
                case "retries": s.Retries = Number(key, value, 0, 20); break;
                case "log":
                    var log = Required(key, value);
                    o.LogPath = log.Equals("none", StringComparison.OrdinalIgnoreCase) ? null : log;
                    break;

                case "task":
                    switch (Required(key, value).ToLowerInvariant())
                    {
                        case "create": case "add": case "install": o.Task = TaskAction.Create; break;
                        case "delete": case "remove": case "uninstall": o.Task = TaskAction.Delete; break;
                        case "query": case "show": case "status": o.Task = TaskAction.Query; break;
                        case "run": case "start": o.Task = TaskAction.Run; break;
                        case "xml": case "export": o.Task = TaskAction.Xml; break;
                        default: throw new FormatException("/task:" + value + " is not known. Use create, delete, query, run or xml.");
                    }
                    break;
                case "taskname": t.TaskName = Required(key, value); break;
                case "schedule": case "trigger":
                    t.Triggers = TaskOptions.ParseTriggers(Required(key, value));
                    t.ScheduleGiven = true;
                    break;
                case "time":
                    t.Time = TaskOptions.ParseTime(Required(key, value));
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
                case "runas": case "user":
                    t.RunAs = Required(key, value);
                    t.RunAsGiven = true;
                    break;

                default:
                    throw new FormatException("Unknown option '" + raw + "'. Use /? to list the options.");
            }
        }

        public static List<ReportFormat> ParseFormats(string text)
        {
            var formats = new List<ReportFormat>();
            foreach (var part in text.Split(new[] { ',', ';', '+' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()))
            {
                switch (part.ToLowerInvariant())
                {
                    case "txt": case "text": formats.Add(ReportFormat.Text); break;
                    case "json": formats.Add(ReportFormat.Json); break;
                    case "html": case "htm": formats.Add(ReportFormat.Html); break;
                    case "all": formats.AddRange((ReportFormat[])Enum.GetValues(typeof(ReportFormat))); break;
                    case "": break;
                    default: throw new FormatException("Format '" + part + "' is not known. Use txt, json, html or all.");
                }
            }
            if (formats.Count == 0)
                throw new FormatException("/format needs at least one format.");
            return formats.Distinct().ToList();
        }

        public static string FormatList(IEnumerable<ReportFormat> formats)
        {
            return string.Join(",", formats.Select(f => f == ReportFormat.Json ? "json" : f == ReportFormat.Html ? "html" : "txt"));
        }

        private static string Required(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new FormatException("/" + key + " needs a value, for example /" + key + ":something.");
            return value;
        }

        private static int Number(string key, string value, int min, int max)
        {
            int n;
            if (int.TryParse(value, out n) && n >= min && n <= max)
                return n;
            throw new FormatException("/" + key + " needs a whole number from " + min + " to " + max + ".");
        }
    }
}
