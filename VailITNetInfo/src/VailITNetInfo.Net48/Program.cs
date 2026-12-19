using System;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using VailITNetInfo.Cli;
using VailITNetInfo.Collection;
using VailITNetInfo.Gui;

namespace VailITNetInfo
{
    /// <summary>
    /// VailITNetInfo: collects the computer's network settings and saves them.
    ///
    ///   no arguments   -> opens the window
    ///   any arguments  -> command-line mode (for scripts and scheduled tasks); see /?
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            var options = CommandLine.Parse(args);
            if (options.OpenWindow)
                return RunWindow();

            // This is a windowed program (so scheduled runs never flash a console window).
            // When started from a command prompt, borrow that prompt's console for our output.
            var attached = TryAttachConsole();
            if (attached)
                Console.WriteLine();   // start below the prompt the console already printed
            try
            {
                return CliRunner.Run(options);
            }
            finally
            {
                if (attached)
                {
                    Console.Out.Flush();
                    NativeMethods.FreeConsole();
                }
            }
        }

        private static bool TryAttachConsole()
        {
            try { return NativeMethods.AttachConsole(NativeMethods.AttachParentProcess); }
            catch (EntryPointNotFoundException) { return false; }   // not running on Windows
        }

        // Kept in its own method so command-line runs never load the Windows Forms libraries.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int RunWindow()
        {
            // .NET 10 generates these calls from the .csproj (ApplicationConfiguration.Initialize());
            // in .NET Framework you write them yourself. High DPI is set in App.config.
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }
    }
}
