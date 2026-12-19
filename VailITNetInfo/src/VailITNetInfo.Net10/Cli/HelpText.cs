using VailITNetInfo.Collection;
using VailITNetInfo.Reporting;
using VailITNetInfo.Scheduling;

namespace VailITNetInfo.Cli;

public static class HelpText
{
    // A raw string literal (C# 11): no escaping, and the indentation of the closing """ is removed.
    public static string Text => $"""
        VailITNetInfo {NetworkCollector.Version} ({NetworkCollector.Edition} edition) - saves this computer's network settings.

          VailITNetInfo.exe                    Open the window.
          VailITNetInfo.exe /show              Print the report here (add /format:json or html for those).
          VailITNetInfo.exe /save [options]    Save the report.

        SAVE OPTIONS
          /path:<folder or file>  A folder (C:\..., D:\..., \\server\share\...) or a full file name
                                  ending in .txt, .json or .html.
                                  Default: C:\ProgramData\VailITNetInfo\Reports
          /name:<name>            File name without extension. Default: {SaveOptions.DefaultName}, this computer's
                                  name. May use {"{date}"} {"{time}"} {"{user}"} and %VARIABLES%.
          /format:<list>          txt, json, html or all, comma separated. Default: txt
          /changesonly            Only write when the settings changed since the file was last saved.
          /history                Before replacing a changed report, move the old one into History\.
          /keep:<n>               History copies kept per file. Default 30 (0 = keep all).
          /changelog              Append what changed to <name>.changes.log, next to the report.
          /retries:<n>            Tries again if the folder can't be reached, 15 s apart. Default 2.
          /quiet                  Print nothing. Results and errors still go to the log.
          /log:<file or none>     Run log. Default: C:\ProgramData\VailITNetInfo\VailITNetInfo.log

        SCHEDULED TASK  (the save options above are passed on to the task)
          /task:create            Create the task, or replace it if it exists.
          /task:delete            Remove the task.
          /task:query             Show the task's settings, last run time and last result.
          /task:run               Run the task now.
          /task:xml [/out:<file>] Write the task definition as XML (e.g. for Group Policy) instead.
          /taskname:<name>        Default: {TaskOptions.DefaultTaskName}
          /schedule:<list>        When to run, comma separated. Default: daily,startup,networkchange
                                    daily          every day at /time
                                    weekly         every week on /day at /time
                                    hourly         every hour (or every /every minutes)
                                    interval       every /every minutes
                                    startup        2 minutes after Windows starts
                                    logon          1 minute after signing in
                                    networkchange  30 s after a network connects or disconnects
          /time:<HH:mm>           Time of day for daily and weekly. Default 08:00
          /day:<Mon..Sun>         Day for weekly. Default Mon
          /every:<minutes>        Minutes between runs for hourly/interval. Default 60
          /runas:<account>        SYSTEM (default; needs an elevated prompt),
                                  user (you; runs only while you are signed in), or
                                  DOMAIN\name (a service account; you are asked for its password).

        NETWORK SHARES
          Use \\server\share paths for tasks: mapped drive letters are converted automatically.
          A task running as SYSTEM reaches the share as the computer account (DOMAIN\COMPUTER$),
          so give "Domain Computers" (or that computer) Modify rights, or use /runas:DOMAIN\name.

        EXIT CODES   0 OK   1 error   2 bad arguments   5 administrator rights needed

        EXAMPLES
          VailITNetInfo.exe /save
          VailITNetInfo.exe /save /path:\\fileserver\it\network /format:txt,html /changesonly /history /changelog
          VailITNetInfo.exe /task:create /path:\\fileserver\it\network /changesonly /history /changelog
          VailITNetInfo.exe /task:create /schedule:hourly,logon /runas:user /path:"%USERPROFILE%\Documents\Network"
          VailITNetInfo.exe /task:query
          VailITNetInfo.exe /task:delete
        """;
}
