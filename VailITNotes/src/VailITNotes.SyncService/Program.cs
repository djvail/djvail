using VailITNotes.SyncService;

// VailITNotes Sync Service
//
//   VailITNotes.SyncService.exe              run (as a Windows service, or in this window)
//   VailITNotes.SyncService.exe setup-code   show the code the first PC needs
//   VailITNotes.SyncService.exe fingerprint  show the certificate fingerprint PCs should see
//   VailITNotes.SyncService.exe devices      list the PCs that have joined
//   VailITNotes.SyncService.exe revoke <id>  remove a PC (for a lost or sold PC)
//   VailITNotes.SyncService.exe reset        delete everything on the service and start again

string command = args.Length > 0 ? args[0].ToLowerInvariant() : "";
if (command is not ("setup-code" or "fingerprint" or "devices" or "revoke" or "reset" or "help" or "-h" or "--help" or "/?"))
{
    SyncServer.Build(args).Run();
    return 0;
}
return Commands.Run(args);

internal static class Commands
{
    public static int Run(string[] args)
    {
        IConfiguration config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
        var options = config.GetSection("Sync").Get<SyncServiceOptions>() ?? new SyncServiceOptions();

        switch (args[0].ToLowerInvariant())
        {
            case "setup-code":
            {
                using var store = new SyncStore(options.DatabasePath);
                string? code = store.GetOrCreateSetupCode();
                Console.WriteLine(code is null
                    ? "This sync service is already set up. Other PCs join with the sync passphrase."
                    : $"Setup code: {code}\n\nOn the first PC: VailITNotes > Tools > Sync, choose \"Create\", and enter this code.");
                return 0;
            }
            case "fingerprint":
            {
                using var cert = CertificateManager.LoadOrCreate(options, forTls: false);
                Console.WriteLine($"Certificate fingerprint (SHA-256):\n{CertificateManager.Fingerprint(cert)}\n\n" +
                                  "When a PC first connects, VailITNotes shows a fingerprint: it must match this one.");
                return 0;
            }
            case "devices":
            {
                using var store = new SyncStore(options.DatabasePath);
                var devices = store.ListDevices();
                if (devices.Count == 0)
                    Console.WriteLine("No PCs have joined yet.");
                foreach (var d in devices)
                    Console.WriteLine($"{d.Id}  {d.Name,-30} joined {d.CreatedUtc.ToLocalTime():g}   last seen {(d.LastSeenUtc?.ToLocalTime().ToString("g") ?? "never")}");
                return 0;
            }
            case "revoke" when args.Length > 1:
            {
                using var store = new SyncStore(options.DatabasePath);
                bool ok = store.RevokeDevice(args[1]);
                Console.WriteLine(ok ? "Removed. That PC can no longer sync (restart the service to drop its open connection)." : "No PC with that id.");
                return ok ? 0 : 1;
            }
            case "reset":
            {
                Console.WriteLine($"This deletes every synced note on this service, and all PCs must connect again.\n" +
                                  $"(Each PC keeps its own copy of its notes.)\nData folder: {options.ResolvedDataFolder}\n");
                if (!args.Contains("--yes"))
                {
                    Console.Write("Stop the service first. Type RESET to continue: ");
                    if (Console.ReadLine()?.Trim() != "RESET")
                    {
                        Console.WriteLine("Nothing changed.");
                        return 1;
                    }
                }
                foreach (string f in new[] { "sync.db", "sync.db-wal", "sync.db-shm" })
                {
                    string path = Path.Combine(options.ResolvedDataFolder, f);
                    if (File.Exists(path))
                        File.Delete(path);
                }
                using (var store = new SyncStore(options.DatabasePath))
                    Console.WriteLine($"Done. New setup code: {store.GetOrCreateSetupCode()}");
                return 0;
            }
            default:
                Console.WriteLine("""
                    VailITNotes Sync Service

                      VailITNotes.SyncService.exe              run (as a Windows service, or in this window)
                      VailITNotes.SyncService.exe setup-code   show the code the first PC needs
                      VailITNotes.SyncService.exe fingerprint  show the certificate fingerprint PCs should see
                      VailITNotes.SyncService.exe devices      list the PCs that have joined
                      VailITNotes.SyncService.exe revoke <id>  remove a PC (for a lost or sold PC)
                      VailITNotes.SyncService.exe reset        delete everything on the service and start again

                    Settings are in appsettings.json next to the .exe.
                    """);
                return 0;
        }
    }
}
