using System;
using System.ServiceProcess;
using System.Threading;
using System.Threading.Tasks;
using VailITQuickDeploy.Core;
using VailITQuickDeploy.Core.Agent;

namespace VailITQuickDeploy.Service
{
    /// <summary>
    /// The classic .NET Framework service: Windows calls OnStart and OnStop. OnStart must return quickly,
    /// so the agent runs on a background task until OnStop cancels it.
    /// (The .NET 10 edition uses the Generic Host and a BackgroundService instead.)
    /// </summary>
    internal sealed class AgentService : ServiceBase
    {
        private CancellationTokenSource _cts;
        private Task _agent;

        public AgentService()
        {
            ServiceName = AppInfo.ServiceName;
            CanStop = true;
            CanShutdown = true;
            AutoLog = true;   // start/stop entries in the Application event log
        }

        protected override void OnStart(string[] args)
        {
            _cts = new CancellationTokenSource();
            _agent = Task.Run(() => new AgentEngine(DataPaths.Local).RunAsync(_cts.Token));
            _agent.ContinueWith(t =>
            {
                EventLog.WriteEntry("The agent stopped because of an error: " + t.Exception, System.Diagnostics.EventLogEntryType.Error);
                ExitCode = 1;
                Stop();
            }, TaskContinuationOptions.OnlyOnFaulted);
        }

        protected override void OnStop()
        {
            RequestAdditionalTime(45000);
            _cts.Cancel();
            try { _agent.Wait(TimeSpan.FromSeconds(40)); }
            catch (AggregateException) { }
        }

        protected override void OnShutdown() { OnStop(); }
    }
}
