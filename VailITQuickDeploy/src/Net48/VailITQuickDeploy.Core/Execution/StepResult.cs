using System;
using System.Collections.Generic;

namespace VailITQuickDeploy.Core.Execution
{
    // C# 9 'record' types don't exist in C# 7.3: a small immutable class with a constructor instead.

    /// <summary>The outcome of one part of a job (the script or the SQL).</summary>
    public sealed class StepResult
    {
        public StepResult(string step, bool success, int? exitCode, string message, TimeSpan duration)
        {
            Step = step; Success = success; ExitCode = exitCode; Message = message; Duration = duration;
        }

        public string Step { get; }
        public bool Success { get; }
        public int? ExitCode { get; }
        public string Message { get; }
        public TimeSpan Duration { get; }
    }

    /// <summary>The outcome of a whole job.</summary>
    public sealed class JobRunResult
    {
        public JobRunResult(string jobId, string jobName, bool success, string summary, DateTime startedUtc, TimeSpan duration,
            string logFile, IReadOnlyList<StepResult> steps)
        {
            JobId = jobId; JobName = jobName; Success = success; Summary = summary;
            StartedUtc = startedUtc; Duration = duration; LogFile = logFile; Steps = steps;
        }

        public string JobId { get; }
        public string JobName { get; }
        public bool Success { get; }
        public string Summary { get; }
        public DateTime StartedUtc { get; }
        public TimeSpan Duration { get; }
        public string LogFile { get; }
        public IReadOnlyList<StepResult> Steps { get; }
    }

    public sealed class ProcessOutcome
    {
        public ProcessOutcome(int exitCode, bool timedOut) { ExitCode = exitCode; TimedOut = timedOut; }
        public int ExitCode { get; }
        public bool TimedOut { get; }
    }
}
