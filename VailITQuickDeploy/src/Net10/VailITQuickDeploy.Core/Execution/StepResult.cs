namespace VailITQuickDeploy.Core.Execution;

/// <summary>The outcome of one part of a job (the script or the SQL).</summary>
public sealed record StepResult(string Step, bool Success, int? ExitCode, string Message, TimeSpan Duration);

/// <summary>The outcome of a whole job.</summary>
public sealed record JobRunResult(
    string JobId, string JobName, bool Success, string Summary,
    DateTime StartedUtc, TimeSpan Duration, string? LogFile, IReadOnlyList<StepResult> Steps);
