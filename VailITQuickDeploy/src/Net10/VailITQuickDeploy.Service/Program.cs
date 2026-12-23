using Microsoft.Extensions.Hosting.WindowsServices;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Service;

// Top-level statements: this file is the program's Main method.
// Started by the Service Control Manager -> run as a service. Started from a console -> command line.
if (args.Length == 0 && WindowsServiceHelpers.IsWindowsService())
{
    // CreateEmptyApplicationBuilder: no appsettings.json, no console/debug loggers - just what we need.
    var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { Args = args });
    builder.Services.AddWindowsService(o => o.ServiceName = AppInfo.ServiceName);   // also adds Event Log logging
    builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(45));
    builder.Services.AddHostedService<AgentWorker>();
    await builder.Build().RunAsync();
    return 0;
}

return await Cli.RunAsync(args);
