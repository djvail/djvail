using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VailITQuickDeploy.Core.Config;

namespace VailITQuickDeploy.Core.Execution
{
    /// <summary>
    /// Runs the SQL part of a job, batch by batch (batches are separated by GO lines, as in SSMS/sqlcmd).
    /// Uses System.Data.SqlClient, which is built into .NET Framework (the .NET 10 edition uses the
    /// Microsoft.Data.SqlClient NuGet package - same classes, different namespace).
    /// </summary>
    public static class SqlRunner
    {
        private const int MaxRowsShown = 20;

        // Regex compiled at run time (the .NET 10 edition uses [GeneratedRegex], compiled at build time).
        private static readonly Regex GoLine = new Regex(@"^\s*GO(?:\s+(?<count>\d+))?\s*(?:--.*)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static Task<StepResult> RunAsync(SqlStep sql, RunAsAccount runAs, Action<string> onLine, CancellationToken ct)
        {
            return Task.Run(() => Run(sql, runAs, onLine, ct));
        }

        private static StepResult Run(SqlStep sql, RunAsAccount runAs, Action<string> onLine, CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                if (sql.Authentication == SqlAuthMode.Windows && runAs.IsSet)
                {
                    using (var token = UserLogon.Logon(runAs))
                    {
                        onLine("Connecting with Windows authentication as " + runAs);
                        return WindowsIdentity.RunImpersonated(token, () => Execute(sql, onLine, sw, ct));
                    }
                }
                onLine(sql.Authentication == SqlAuthMode.SqlLogin
                    ? "Connecting with SQL login '" + sql.SqlUserName + "'"
                    : "Connecting with Windows authentication as " + WindowsIdentity.GetCurrent().Name);
                return Execute(sql, onLine, sw, ct);
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                onLine("ERROR: " + ex.GetType().Name + ": " + ex.Message);
                return new StepResult("SQL", false, null, ex.Message, sw.Elapsed);
            }
        }

        private static StepResult Execute(SqlStep sql, Action<string> onLine, Stopwatch sw, CancellationToken ct)
        {
            string text = string.IsNullOrWhiteSpace(sql.ScriptPath) ? sql.Inline : File.ReadAllText(sql.ScriptPath.Trim().Trim('"'));
            var batches = SplitBatches(text ?? "");
            if (batches.Count == 0) return new StepResult("SQL", true, 0, "the SQL script is empty", sw.Elapsed);

            using (var connection = new SqlConnection(BuildConnectionString(sql)))
            {
                connection.InfoMessage += (s, e) =>
                {
                    foreach (SqlError err in e.Errors) onLine("  [msg " + err.Number + "] " + err.Message);
                };
                connection.Open();
                onLine("Connected to " + connection.DataSource + ", database " + connection.Database + " (SQL Server " + connection.ServerVersion + ")");

                int failed = 0;
                for (int i = 0; i < batches.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    using (var command = new SqlCommand(batches[i], connection) { CommandTimeout = Math.Max(0, sql.CommandTimeoutSeconds) })
                    using (ct.Register(command.Cancel))
                    {
                        try
                        {
                            int rows = RunBatch(command, onLine);
                            onLine("Batch " + (i + 1) + "/" + batches.Count + " done" + (rows >= 0 ? ", " + rows + " row(s) affected" : ""));
                        }
                        catch (SqlException ex)
                        {
                            failed++;
                            onLine("Batch " + (i + 1) + "/" + batches.Count + " FAILED (line " + ex.LineNumber + ", error " + ex.Number + "): " + ex.Message);
                            if (sql.StopOnError) break;
                        }
                    }
                }

                bool ok = failed == 0;
                string message = ok ? batches.Count + " batch(es) succeeded" : failed + " of " + batches.Count + " batch(es) failed";
                return new StepResult("SQL", ok, failed, message, sw.Elapsed);
            }
        }

        private static int RunBatch(SqlCommand command, Action<string> onLine)
        {
            using (var reader = command.ExecuteReader())
            {
                do
                {
                    if (reader.FieldCount == 0) continue;
                    var header = new StringBuilder();
                    for (int c = 0; c < reader.FieldCount; c++) header.Append(c == 0 ? "" : " | ").Append(reader.GetName(c));
                    onLine("  " + header);
                    int shown = 0, total = 0;
                    while (reader.Read())
                    {
                        total++;
                        if (shown >= MaxRowsShown) continue;
                        var row = new StringBuilder();
                        for (int c = 0; c < reader.FieldCount; c++) row.Append(c == 0 ? "" : " | ").Append(reader.IsDBNull(c) ? "NULL" : Convert.ToString(reader.GetValue(c)));
                        onLine("  " + row);
                        shown++;
                    }
                    onLine(total > shown ? "  (" + total + " rows, first " + shown + " shown)" : "  (" + total + " row(s))");
                } while (reader.NextResult());
                reader.Close();
                return reader.RecordsAffected;
            }
        }

        public static string BuildConnectionString(SqlStep sql)
        {
            var csb = new SqlConnectionStringBuilder
            {
                DataSource = sql.Server.Trim(),
                InitialCatalog = string.IsNullOrWhiteSpace(sql.Database) ? "master" : sql.Database.Trim(),
                Encrypt = sql.Encrypt,                    // a bool here; an enum (Optional/Mandatory/Strict) in Microsoft.Data.SqlClient
                TrustServerCertificate = sql.TrustServerCertificate,
                ApplicationName = AppInfo.ProductName,
                ConnectTimeout = 30,
                Pooling = false,
            };
            if (sql.Authentication == SqlAuthMode.SqlLogin)
            {
                csb.UserID = sql.SqlUserName;
                csb.Password = sql.SqlPassword;
            }
            else
            {
                csb.IntegratedSecurity = true;
            }
            return csb.ConnectionString;
        }

        /// <summary>Splits a script on lines that contain only GO (optionally "GO 5" to repeat a batch 5 times).</summary>
        public static List<string> SplitBatches(string script)
        {
            var batches = new List<string>();
            var current = new StringBuilder();
            foreach (var line in script.Replace("\r\n", "\n").Split('\n'))
            {
                var match = GoLine.Match(line);
                if (!match.Success) { current.AppendLine(line); continue; }
                int repeat = match.Groups["count"].Success ? int.Parse(match.Groups["count"].Value) : 1;
                Flush(batches, current, repeat);
            }
            Flush(batches, current, 1);
            return batches;
        }

        private static void Flush(List<string> batches, StringBuilder current, int repeat)
        {
            string batch = current.ToString().Trim();
            current.Clear();
            if (batch.Length == 0) return;
            for (int i = 0; i < repeat; i++) batches.Add(batch);
        }
    }
}
