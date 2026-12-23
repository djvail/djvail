# 5. .NET Framework 4.8 vs modern .NET 10: a guided comparison

Both editions do exactly the same thing and read and write the same files. Every file in `src/Net10` has a
partner with the same name in `src/Net48`, so open the two side by side (in VS Code:
*right-click > Select for Compare*, then *Compare with Selected*). This page tells you what to look for.

## 5.1 At a glance

| Topic | .NET Framework 4.8 | .NET 10 | Where to look |
|---|---|---|---|
| Runtime | Part of Windows, Windows only, no new features since 2019 | Installed separately or bundled into the app; cross-platform; a new version every year (10 is LTS until Nov 2028) | — |
| Project file | SDK-style here; classic projects list every file and use `packages.config` | SDK-style; every `.cs` file in the folder is included | `*.csproj` |
| Reference assemblies | `Microsoft.NETFramework.ReferenceAssemblies` (so no Developer Pack is needed) | Come with the SDK | `*.Net48.csproj` |
| C# version | 7.3 (the Framework default) | 14 | everywhere |
| Settings for the runtime | `App.config` → `VailITQuickDeploy.exe.config` (`gcConcurrent`, `supportedRuntime`) | `.csproj` properties → `runtimeconfig.json` (`ServerGarbageCollection`, `ConserveMemory`) | `App.config`, `Service/*.csproj` |
| Size of the service | 3 files, 144 KB (everything else is in Windows) | 55 files, 6.7 MB framework-dependent; ~70 MB self-contained | `publish\` |

## 5.2 The Windows service

| | .NET Framework | .NET 10 |
|---|---|---|
| Class | `AgentService : ServiceBase`, overriding `OnStart`/`OnStop` | `AgentWorker : BackgroundService`, one `ExecuteAsync(CancellationToken)` |
| Hosting | `ServiceBase.Run(new AgentService())` in `Main` | `Host.CreateEmptyApplicationBuilder` + `AddWindowsService()` + `AddHostedService<AgentWorker>()` |
| Service or console? | `Environment.UserInteractive` | `WindowsServiceHelpers.IsWindowsService()` |
| Stopping | `OnStop` cancels a `CancellationTokenSource` and waits (`RequestAdditionalTime`) | The host cancels `stoppingToken`; `HostOptions.ShutdownTimeout` sets the wait |
| Event log | `AutoLog = true`, `EventLog.WriteEntry` | `ILogger<T>` (the EventLog provider is added by `AddWindowsService`) |
| Dependency injection | Objects created by hand | `ILogger<AgentWorker>` injected through a primary constructor |

Files: `Service/AgentService.cs` vs `Service/AgentWorker.cs`, and `Service/Program.cs` (classic `Main`
vs top-level statements). The agent itself (`Core/Agent/AgentEngine.cs`) is the same in both.

## 5.3 Language features you will see (C# 7.3 → 14)

| Feature | .NET Framework edition | .NET 10 edition | Example file |
|---|---|---|---|
| File-scoped namespace | `namespace X { ... }` | `namespace X;` | all |
| Implicit usings | every `using System...` written out | `<ImplicitUsings>` adds the common ones | all |
| Nullable reference types | none: `string` may be null | `string?` vs `string`, compiler warnings | `DeployConfig.cs` |
| Default values | set in a constructor | property initialisers `= "02:00";` (C# 6 has them too, but Framework code often uses ctors) | `DeployConfig.cs` |
| Primary constructors | field + constructor | `class MachineSecrets(DataPaths paths)` | `MachineSecrets.cs` |
| Records | immutable class with a constructor | `record StepResult(string Step, bool Success, ...)` | `StepResult.cs` |
| Collection expressions | `new List<string> { "a" }`, `new[] { ... }` | `["a", "b"]`, `[]` | `ServiceControl.cs`, `ScheduledTaskBuilder.cs` |
| Switch expressions & patterns | `switch` statements, `as` + null check | `x switch { ... }`, `is { IsSet: true }`, `is not null`, `or` | `Cli.cs`, `ProcessLauncher.cs` |
| `using` declarations | `using (var x = ...) { }` | `using var x = ...;` | `SqlRunner.cs` |
| Ranges / indexes | `Substring`, `arr[arr.Length - 1]` | `s[..12]`, `data[^40]` | `VaultCrypto.cs` |
| Raw string literals | verbatim `@"..."` with `""` | `"""..."""` | `Cli.cs` (help text) |
| UTF-8 literals | `Encoding.ASCII.GetBytes("VQD1")` | `"VQD1"u8` | `VaultCrypto.cs` |
| Tuples | `out` parameters, `Tuple<int,string>` | `(string? Domain, string User)` | `RunAsAccount.Resolve`, `ServiceControl.Run` |
| `Lock` type | `lock (new object())` | `private readonly Lock _gate = new();` | `Log.cs` |
| Exception filters | `catch (Exception ex) { if (!(...)) throw; }` (C# 6 filters also exist; both styles shown) | `catch (Exception ex) when (ex is A or B)` | `MachineSecrets.cs` |

## 5.4 Libraries that changed

| Task | .NET Framework | .NET 10 | Notes |
|---|---|---|---|
| JSON | `JavaScriptSerializer` (System.Web.Extensions) + a small pretty-printer (`Json.cs`) | `System.Text.Json` | Same property names and enum numbers, so the files are shared. Newtonsoft.Json is the other classic choice. |
| SQL Server | `System.Data.SqlClient` (built in) | `Microsoft.Data.SqlClient` (NuGet) | Same classes; `Encrypt` is a `bool` vs `SqlConnectionEncryptOption`. |
| DPAPI | `ProtectedData` in System.Security (built in) | `System.Security.Cryptography.ProtectedData` package | — |
| PBKDF2 | `new Rfc2898DeriveBytes(pw, salt, n, HashAlgorithmName.SHA256).GetBytes(64)` (4.7.2+) | `Rfc2898DeriveBytes.Pbkdf2(...)` one-shot | `VaultCrypto.cs` |
| AES / HMAC | `CreateEncryptor().TransformFinalBlock`, `new HMACSHA256(key).ComputeHash` | `aes.EncryptCbc(...)`, `HMACSHA256.HashData(...)` | — |
| Constant-time compare | hand-written loop | `CryptographicOperations.FixedTimeEquals` | — |
| Random bytes | `RandomNumberGenerator.Create().GetBytes(buf)` | `RandomNumberGenerator.GetBytes(16)` / `Fill(span)` | — |
| RSA-OAEP-SHA256 | must use `RSACng` (the old `RSACryptoServiceProvider` only does SHA-1 OAEP) | `RSA.Create()` | `MachineSecrets.cs` |
| Code pages (OEM 437/850) | built in | `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` first | `ProcessLauncher.cs` |
| Regex | `new Regex(..., RegexOptions.Compiled)` (compiled at run time) | `[GeneratedRegex]` (generated at build time) | `SqlRunner.cs` |
| P/Invoke | `[DllImport]` (marshalling stubs made at run time) | `[LibraryImport]` (source-generated; needs blittable structs) | `NativeMethods.cs` |
| Last Win32 error | `Marshal.GetLastWin32Error()` | `Marshal.GetLastPInvokeError()` | `UserLogon.cs` |

## 5.5 APIs the Framework doesn't have (and the work-around used)

| Modern API | .NET Framework replacement in this project |
|---|---|
| `Process.WaitForExitAsync` | `TaskCompletionSource` completed by the `Exited` event (`ProcessLauncher.WaitForExitAsync`) |
| `Process.Kill(entireProcessTree: true)` | `taskkill /PID n /T /F` |
| `ProcessStartInfo.PasswordInClearText` | `ProcessStartInfo.Password` as a `SecureString` |
| `ProcessStartInfo.ArgumentList` (automatic quoting) | `ScheduledTaskBuilder.QuoteArgument` + `JoinArguments` |
| `Environment.ProcessPath` | `Process.GetCurrentProcess().MainModule.FileName` |
| `File.Move(src, dst, overwrite: true)` | `MoveFileEx(..., MOVEFILE_REPLACE_EXISTING)` via P/Invoke (`ConfigStore.WriteAtomic`) |
| `FileInfo.GetAccessControl()` extension | `File.GetAccessControl(path)` / `Directory.SetAccessControl` |
| `Path.GetRelativePath` | `Substring` of the root length (`RemoteServer.CopyFolder`) |
| `TimeOnly` | `TimeSpan.TryParseExact("hh\\:mm")` |
| `Math.Clamp` | `Math.Max(min, Math.Min(max, n))` |
| `Enumerable.TakeLast`, `Order()` | `Skip(count - n)`, `OrderBy(x => x)` |
| `string.ReplaceLineEndings`, `Replace(..., StringComparison)` | `Replace("\r\n", "\n")`, a small case-insensitive replace helper |
| `ApplicationConfiguration.Initialize()` (WinForms) | `EnableVisualStyles()` + `SetCompatibleTextRenderingDefault(false)`; DPI awareness in `app.manifest` / `App.config` |
| `BeginInvoke(() => ...)` | `BeginInvoke((MethodInvoker)(() => ...))` |

## 5.6 Interoperability: the parts that must match exactly

These are deliberately identical, and the smoke tests check them:

* The encrypted file layout (`VaultCrypto`): magic, iteration count, salt, IV, ciphertext, HMAC.
* JSON property names and enum numbers (`DeployConfig`, `AgentCommand`, `AgentStatus`, `NetworkSnapshot`).
* The DPAPI entropy and RSA key format (XML) in `MachineSecrets`.
* The network text layout, so change tracking works whichever edition wrote the previous file.
* The `schtasks.exe` command lines (`ScheduledTaskBuilder`).

So you can run a .NET 10 manager against .NET Framework services, or mix both editions across your servers.

## 5.7 Which should you use?

* **.NET Framework 4.8**: no runtime to install, tiny, and it works on every supported Windows Server
  today. Microsoft fixes security problems but adds no features. It will be supported for as long as the
  Windows versions that include it.
* **.NET 10**: faster, with modern C#, modern APIs, source generators, and trimming/AOT options. You must
  install the .NET 10 Runtime (or ship a self-contained build), and plan to move to the next LTS version
  every few years.
