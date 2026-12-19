using System.Diagnostics;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Execution;

/// <summary>Runs a whole job - the script and the SQL script at the same time (or one after the other) - and writes a run log.</summary>
public static class JobRunner
{
    public static async Task<JobRunResult> RunAsync(DeployJob job, DataPaths paths, string reason, CancellationToken ct)
    {
        var started = DateTime.UtcNow;
        var sw = Stopwatch.StartNew();
        Directory.CreateDirectory(paths.RunLogFolder);
        string logFile = Path.Combine(paths.RunLogFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}_{SafeFileName(job.Name)}.log");

        using var log = new RunLog(logFile);
        log.Write("JOB", $"'{job.Name}' on {Environment.MachineName} - {reason}");
        log.Write("JOB", $"Run as {job.RunAs}; mode {job.Mode}; {AppInfo.ProductName} {AppInfo.Version} ({AppInfo.Edition})");

        bool hasScript = job.Script.IsSet, hasSql = job.Sql.IsSet;
        var steps = new List<StepResult>();
        if (!hasScript && !hasSql)
        {
            log.Write("JOB", "Nothing to do: no script and no SQL script are configured.");
        }
        else if (job.Mode == ExecutionMode.Parallel)
        {
            // Start both at once and wait for both to finish.
            var tasks = new List<Task<StepResult>>();
            if (hasScript) tasks.Add(ScriptRunner.RunAsync(job.Script, job.RunAs, paths.WorkFolder, l => log.Write("SCRIPT", l), ct));
            if (hasSql) tasks.Add(SqlRunner.RunAsync(job.Sql, job.RunAs, l => log.Write("SQL", l), ct));
            steps.AddRange(await Task.WhenAll(tasks));
        }
        else
        {
            if (hasScript) steps.Add(await ScriptRunner.RunAsync(job.Script, job.RunAs, paths.WorkFolder, l => log.Write("SCRIPT", l), ct));
            if (hasSql)
            {
                if (steps.All(s => s.Success)) steps.Add(await SqlRunner.RunAsync(job.Sql, job.RunAs, l => log.Write("SQL", l), ct));
                else log.Write("SQL", "Skipped because the script failed (mode ScriptThenSql).");
            }
        }

        bool success = steps.All(s => s.Success);
        string summary = steps.Count == 0 ? "nothing to run" : string.Join("; ", steps.Select(s => $"{s.Step}: {(s.Success ? "OK" : "FAILED")} ({s.Message})"));
        log.Write("JOB", $"{(success ? "SUCCEEDED" : "FAILED")} in {sw.Elapsed.TotalSeconds:0.0}s - {summary}");
        return new JobRunResult(job.Id, job.Name, success, summary, started, sw.Elapsed, logFile, steps);
    }

    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
        return clean.Length > 60 ? clean[..60] : clean;
    }

    /// <summary>A run log that several threads (script and SQL) can write to at once.</summary>
    private sealed class RunLog(string path) : IDisposable
    {
        private readonly Lock _gate = new();
        private readonly StreamWriter _writer = new(path, append: false) { AutoFlush = true };

        public void Write(string source, string text)
        {
            string line = $"{DateTime.Now:HH:mm:ss.fff} [{source,-6}] {text}";
            lock (_gate)
            {
                _writer.WriteLine(line);
                if (Log.EchoToConsole) Console.WriteLine(line);
            }
        }

        public void Dispose() { lock (_gate) _writer.Dispose(); }
    }
}
