using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;

namespace VailITQuickDeploy.Service;

/// <summary>
/// The Generic Host runs this when Windows starts the service. BackgroundService gives us a
/// CancellationToken that is cancelled when the service is stopped - compare with ServiceBase.OnStart /
/// OnStop in the .NET Framework edition.
/// </summary>
public sealed class AgentWorker(ILogger<AgentWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("{Product} {Version} ({Edition}) starting", AppInfo.ProductName, AppInfo.Version, AppInfo.Edition);
        try
        {
            await new AgentEngine(DataPaths.Local).RunAsync(stoppingToken);
        }
        catch (Exception ex)
        {
            // Goes to the Windows Application event log (AddWindowsService sets that up).
            logger.LogCritical(ex, "The agent stopped because of an error");
            throw;
        }
    }
}
