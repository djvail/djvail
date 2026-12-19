using System;
using System.IO;
using System.Linq;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Execution;
using VailITQuickDeploy.Core.Scheduling;

namespace SmokeTests
{
    // Usage: SmokeTests.Net48.exe <work folder>   (the same folder given to the .NET 10 smoke test)
    internal static class Program
    {
        private const string Password = "Correct-Horse-9";
        private static int _failures;

        private static void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine((ok ? "PASS" : "FAIL") + "  " + name + (detail.Length > 0 ? "  - " + detail : ""));
            if (!ok) _failures++;
        }

        private static int Main(string[] args)
        {
            string work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "vqd-smoke");
            Directory.CreateDirectory(work);

            var data = VaultCrypto.EncryptString("hello", Password);
            Check("encrypt/decrypt round trip", VaultCrypto.DecryptString(data, Password) == "hello");
            try { VaultCrypto.DecryptString(data, "wrong-password"); Check("wrong password rejected", false); }
            catch (WrongPasswordException) { Check("wrong password rejected", true); }

            var batches = SqlRunner.SplitBatches("SELECT 1\r\ngo\r\nPRINT 'x'\nGO 3\n  GO  -- comment\nSELECT 2");
            Check("GO splitting", batches.Count == 5 && batches[1] == "PRINT 'x'" && batches[4] == "SELECT 2", batches.Count + " batches");

            // Files from the .NET 10 edition
            string fromNet10 = Path.Combine(work, "from-net10.vqd");
            if (!File.Exists(fromNet10)) { Console.WriteLine("Run the .NET 10 smoke test first."); return 2; }
            var config = ConfigStore.Load(fromNet10, Password);
            var job = config.Jobs[0];
            Check(".NET 10 config opens in .NET 4.8",
                config.ConfigName == "Smoke" && job.RunAs.Password == "P@ss\\word\"1" && job.Schedule.Mode == ScheduleMode.Daily &&
                job.Sql.Authentication == SqlAuthMode.SqlLogin && job.Script.Inline.Contains("\r\n") && config.Description.Contains("✓"));
            var cmd = Directory.GetFiles(Path.Combine(work, "inbox"), "*.vqc").OrderBy(f => f).Last();
            Check(".NET 10 command opens in .NET 4.8", AgentCommand.Read(File.ReadAllBytes(cmd), Password).Job == job.Id);

            // Write files for the .NET 10 edition to read
            config.ConfigName = "Smoke (via 4.8)";
            ConfigStore.Save(config, Path.Combine(work, "from-net48.vqd"), Password);
            string inbox48 = Path.Combine(work, "inbox48");
            if (Directory.Exists(inbox48)) Directory.Delete(inbox48, true);
            var paths48 = new DataPaths(Path.Combine(work, "data48"));
            AgentCommand.Create(AgentCommand.NetInfo).WriteTo(paths48, Password);
            Directory.Move(paths48.InboxFolder, inbox48);

            var options = new ScheduledTaskOptions
            {
                ExePath = @"C:\Program Files\VailITQuickDeploy/VailITQuickDeploy.exe",   // same as Path.Combine gives on Linux in the .NET 10 test
                Arguments = "netinfo --quiet --out " + ScheduledTaskBuilder.QuoteArgument(@"\\fs01\it share\NetInfo"),
                Every = "weekly:mon,fri", StartTime = "2:05", RandomDelayMinutes = 30,
            };
            File.WriteAllText(Path.Combine(work, "schtasks-net48.txt"), ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.BuildCreateArguments(options)));
            Check("JSON pretty printer keeps strings intact", Json.Pretty("{\"a\":\"x,{y}:\\\"z\",\"b\":[],\"c\":[1,2]}").Contains("\"x,{y}:\\\"z\""));

            Console.WriteLine(_failures == 0 ? "All checks passed." : _failures + " check(s) FAILED.");
            return _failures == 0 ? 0 : 1;
        }
    }
}
