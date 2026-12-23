using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;
using VailITQuickDeploy.Core.Config;
using VailITQuickDeploy.Core.Crypto;
using VailITQuickDeploy.Core.Execution;
using VailITQuickDeploy.Core.Network;
using VailITQuickDeploy.Core.Scheduling;

// Usage: SmokeTests.Net10 <work folder>
// Writes files the .NET Framework smoke test reads (and reads the ones it writes), to prove both
// editions share the same encrypted formats.
string work = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "vqd-smoke");
Directory.CreateDirectory(work);
const string Password = "Correct-Horse-9";
int failures = 0;

void Check(string name, bool ok, string detail = "")
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  - " + detail : "")}");
    if (!ok) failures++;
}

// 1. Encryption round trip and wrong-password detection
var data = VaultCrypto.EncryptString("hello", Password);
Check("encrypt/decrypt round trip", VaultCrypto.DecryptString(data, Password) == "hello");
try { VaultCrypto.DecryptString(data, "wrong-password"); Check("wrong password rejected", false); }
catch (WrongPasswordException) { Check("wrong password rejected", true); }
data[^40] ^= 1;
try { VaultCrypto.DecryptString(data, Password); Check("tampering detected", false); }
catch (WrongPasswordException) { Check("tampering detected", true); }

// 2. Config: save encrypted, load back
var config = new DeployConfig { ConfigName = "Smoke", Description = "Ünïcode ✓ <tag> & \"quotes\"" };
config.Jobs.Add(new DeployJob
{
    Name = "Patch servers",
    Mode = ExecutionMode.Parallel,
    TargetComputers = "SRV01, SRV02",
    Schedule = new JobSchedule { Mode = ScheduleMode.Daily, DailyTime = "03:30" },
    RunAs = new RunAsAccount { Domain = "CONTOSO", UserName = "svc_deploy", Password = "P@ss\\word\"1" },
    Script = new ScriptStep { Type = ScriptType.PowerShell, Inline = "Write-Output 'hi'\r\nexit 0" },
    Sql = new SqlStep { Enabled = true, Server = @".\SQLEXPRESS", Authentication = SqlAuthMode.SqlLogin, SqlUserName = "sa", SqlPassword = "x", Inline = "SELECT 1\nGO\nSELECT 2" },
});
string vqd = Path.Combine(work, "from-net10.vqd");
ConfigStore.Save(config, vqd, Password);
var loaded = ConfigStore.Load(vqd, Password);
Check("config round trip", ConfigStore.ToJson(loaded) == ConfigStore.ToJson(config));
Check("job targeting", loaded.Jobs[0].AppliesTo("srv02") && !loaded.Jobs[0].AppliesTo("SRV03"));
Check("DOMAIN\\user split", new RunAsAccount { UserName = @"CONTOSO\bob" }.Resolve() == ("CONTOSO", "bob"));
Check("UPN split", new RunAsAccount { UserName = "bob@contoso.com" }.Resolve() == (null, "bob@contoso.com"));

// 3. Commands
var command = AgentCommand.Create(AgentCommand.RunJob, loaded.Jobs[0].Id);
command.WriteTo(new DataPaths(work), Password);
var commandFile = Directory.GetFiles(Path.Combine(work, "inbox"), "*.vqc").OrderBy(f => f).Last();
Check("command round trip", AgentCommand.Read(File.ReadAllBytes(commandFile), Password).Job == loaded.Jobs[0].Id);

// 4. SQL batch splitting
var batches = SqlRunner.SplitBatches("SELECT 1\r\ngo\r\nPRINT 'x'\nGO 3\n  GO  -- comment\nSELECT 2");
Check("GO splitting", batches.Count == 5 && batches[1] == "PRINT 'x'" && batches[4] == "SELECT 2", $"{batches.Count} batches");

// 5. Scheduled task command line
var options = new ScheduledTaskOptions { Arguments = @"netinfo --quiet --out \\fs01\it share\NetInfo".Replace(@"\\fs01\it share\NetInfo", ScheduledTaskBuilder.QuoteArgument(@"\\fs01\it share\NetInfo")), Every = "weekly:mon,fri", StartTime = "2:05", RandomDelayMinutes = 30 };
string line = ScheduledTaskBuilder.ToCommandLine(ScheduledTaskBuilder.BuildCreateArguments(options));
File.WriteAllText(Path.Combine(work, "schtasks-net10.txt"), line);
Console.WriteLine("      " + line);
Check("schtasks line", line.Contains("/SC WEEKLY /D MON,FRI /ST 02:05 /DELAY 0000:30 /RU SYSTEM /RL HIGHEST") && line.Contains(@"\""\\fs01\it share\NetInfo\"""));

// 5b. Service registration keeps the quotes inside binPath (no "unquoted service path")
var create = ServiceControl.InstallCommands(@"C:\Program Files\VailITQuickDeploy\VailITQuickDeploy.exe", "SRV01")[0];
Check("sc create line", string.Join(" ", create).StartsWith(@"\\SRV01 create VailITQuickDeploy binPath= ""\""C:\Program Files\VailITQuickDeploy\VailITQuickDeploy.exe\"""" start= delayed-auto"), string.Join(" ", create));

// 6. Network settings: collect, save, detect a change
var settings = new NetworkInfoSettings { OutputFolder = Path.Combine(work, "NetInfo"), IncludeIpconfigAll = false };
if (Directory.Exists(settings.OutputFolder)) Directory.Delete(settings.OutputFolder, true);
var snap = NetworkInfoCollector.Collect(includeAllAdapters: true, includeIpconfig: false);
var first = NetworkInfoWriter.Save(snap, settings, work);
Check("netinfo saved as <ComputerName>.txt/.json", first.FirstCollection && first.Files.All(f => Path.GetFileNameWithoutExtension(f) == Environment.MachineName), string.Join(", ", first.Files.Select(Path.GetFileName)));
var second = NetworkInfoWriter.Save(snap, settings, work);
Check("no false changes", !second.FirstCollection && second.Changes.Count == 0, $"{second.Changes.Count} changes");
snap.Adapters.Add(new AdapterInfo { Name = "Test adapter", Status = "Up", IPv4Addresses = ["10.9.8.7/24"] });
snap.Adapters[0].SpeedMbps += 1000;   // speed is deliberately not compared
var third = NetworkInfoWriter.Save(snap, settings, work);
Check("added adapter detected", third.Changes.Count > 0 && third.Changes.All(c => c.StartsWith("+ [Adapter: Test adapter]")), string.Join(" | ", third.Changes));
Check("changes log written", third.ChangeLogFile is not null && File.Exists(third.ChangeLogFile));
Console.WriteLine(NetworkInfoWriter.RenderSettings(snap).Split('\n').Take(12).Aggregate("", (a, b) => a + "      " + b + "\n"));

// 7. Files written by the .NET Framework edition (if its smoke test has run)
string fromNet48 = Path.Combine(work, "from-net48.vqd");
if (File.Exists(fromNet48))
{
    var c48 = ConfigStore.Load(fromNet48, Password);
    Check(".NET 4.8 config opens in .NET 10", c48.ConfigName == "Smoke (via 4.8)" && c48.Jobs[0].RunAs.Password == "P@ss\\word\"1" && c48.Description == config.Description);
    string sched48 = File.ReadAllText(Path.Combine(work, "schtasks-net48.txt"));
    Check("identical schtasks lines", sched48 == line);
    var cmd48 = Directory.GetFiles(Path.Combine(work, "inbox48"), "*.vqc").Single();
    Check(".NET 4.8 command opens in .NET 10", AgentCommand.Read(File.ReadAllBytes(cmd48), Password).Action == AgentCommand.NetInfo);
}
else Console.WriteLine("SKIP  cross-edition checks (run the .NET 4.8 smoke test, then this again)");

Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) FAILED.");
return failures == 0 ? 0 : 1;
