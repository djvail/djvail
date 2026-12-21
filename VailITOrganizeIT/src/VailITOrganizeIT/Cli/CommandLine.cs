using VailITOrganizeIT.Core;

namespace VailITOrganizeIT.Cli;

public enum CliCommand { None, Organize, Duplicates, Suggest, Help }

/// <summary>The parsed command line. Options look like /name or /name:value (a leading - also works).</summary>
public sealed class CliOptions
{
    public CliCommand Command { get; set; }
    public string? Folder { get; set; }
    public bool Apply { get; set; }
    public bool Recurse { get; set; }
    public Grouping? Grouping { get; set; }
    public string? Error { get; set; }

    public bool OpenWindow => Command == CliCommand.None && Error is null;
}

public static class CommandLine
{
    public static CliOptions Parse(string[] args)
    {
        var options = new CliOptions();
        foreach (var arg in args)
        {
            if (!(arg.StartsWith('/') || arg.StartsWith('-')))
            {
                // A bare path: open the window on it (Explorer "Send to", or dropped on the .exe).
                options.Folder ??= arg.Trim('"');
                continue;
            }
            var body = arg.TrimStart('/', '-');
            var colon = body.IndexOf(':');
            var name = (colon < 0 ? body : body[..colon]).ToLowerInvariant();
            var value = colon < 0 ? null : body[(colon + 1)..].Trim('"');

            switch (name)
            {
                case "?" or "h" or "help":
                    options.Command = CliCommand.Help;
                    break;
                case "organize" or "o":
                    SetCommand(options, CliCommand.Organize, value);
                    break;
                case "duplicates" or "d":
                    SetCommand(options, CliCommand.Duplicates, value);
                    break;
                case "suggest" or "s":
                    SetCommand(options, CliCommand.Suggest, value);
                    break;
                case "apply":
                    options.Apply = true;
                    break;
                case "recurse" or "r":
                    options.Recurse = true;
                    break;
                case "group" or "g":
                    options.Grouping = value?.ToLowerInvariant() switch
                    {
                        "type" or "category" => Core.Grouping.Category,
                        "year" => Core.Grouping.CategoryYear,
                        "month" => Core.Grouping.CategoryYearMonth,
                        "extension" or "ext" => Core.Grouping.Extension,
                        _ => null,
                    };
                    if (options.Grouping is null)
                        options.Error = $"/group:{value} is not known. Use type, year, month or extension.";
                    break;
                default:
                    options.Error = $"Unknown option {arg}. Run VailITOrganizeIT /? for the list.";
                    break;
            }
        }
        if (options.Command is CliCommand.Organize or CliCommand.Duplicates or CliCommand.Suggest && string.IsNullOrWhiteSpace(options.Folder))
            options.Error ??= "Give the folder, e.g. /organize:\"%USERPROFILE%\\Downloads\"";
        if (options.Error is null && options.Command == CliCommand.None && (options.Apply || options.Recurse || options.Grouping is not null))
            options.Error = "/apply, /recurse and /group go with /organize, /duplicates or /suggest.";
        return options;
    }

    private static void SetCommand(CliOptions options, CliCommand command, string? folder)
    {
        if (options.Command != CliCommand.None && options.Command != command)
            options.Error = "Use one of /organize, /duplicates or /suggest at a time.";
        options.Command = command;
        if (!string.IsNullOrWhiteSpace(folder))
            options.Folder = Environment.ExpandEnvironmentVariables(folder);
    }

    public const string HelpText = """
        VailITOrganizeIT 1.0 - organizes a folder by file type and finds duplicate files.

          VailITOrganizeIT                          open the window
          VailITOrganizeIT "D:\Inbox"               open the window on a folder

          VailITOrganizeIT /organize:<folder> [/apply] [/group:<how>] [/recurse]
              Sorts the files into subfolders by type (Images, PDFs, Installers...).
              Without /apply it only shows what it would do.
              /group:type       Images\photo.jpg            (default)
              /group:year       Images\2026\photo.jpg
              /group:month      Images\2026\12\photo.jpg
              /group:extension  JPG\photo.jpg
              /recurse          also the files in subfolders (they are moved up into the type folders)
              Every run can be undone in the window (History tab).

          VailITOrganizeIT /duplicates:<folder> [/recurse]
              Lists files with identical contents. Reports only: delete them in the window.

          VailITOrganizeIT /suggest:<folder> [/recurse]
              Lists clean-up suggestions (old installers, unfinished downloads...). Reports only.

        Nothing is ever overwritten, and the command line never deletes anything.
        The categories are the ones set in the window (Categories...), stored in
        %LOCALAPPDATA%\VailITOrganizeIT\settings.json.

        Exit codes: 0 done, 1 some files could not be moved, 2 bad command line or folder.

        Examples:
          VailITOrganizeIT /organize:"%USERPROFILE%\Downloads"
          VailITOrganizeIT /organize:"%USERPROFILE%\Downloads" /group:month /apply
          VailITOrganizeIT /duplicates:"%USERPROFILE%\Documents" /recurse
        """;
}
