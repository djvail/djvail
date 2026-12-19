using System;
using System.ServiceProcess;

namespace VailITQuickDeploy.Service
{
    internal static class Program
    {
        // A classic Main method (the .NET 10 edition uses top-level statements).
        private static int Main(string[] args)
        {
            // Services run without a desktop: Environment.UserInteractive is false.
            if (args.Length == 0 && !Environment.UserInteractive)
            {
                ServiceBase.Run(new AgentService());
                return 0;
            }
            return Cli.Run(args);
        }
    }
}
