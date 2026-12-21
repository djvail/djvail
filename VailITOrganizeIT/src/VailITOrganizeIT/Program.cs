using System.Runtime.CompilerServices;
using VailITOrganizeIT.Cli;
using VailITOrganizeIT.Gui;

namespace VailITOrganizeIT;

/// <summary>
/// VailITOrganizeIT: organizes a folder by file type, finds duplicates and suggests clean-ups.
///
///   no arguments          -> opens the window
///   a folder path only    -> opens the window on that folder (e.g. from Explorer's "Send to")
///   /organize, /duplicates, /suggest ... -> command-line mode; see /?
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var options = CommandLine.Parse(args);
        if (options.OpenWindow)
            return RunWindow(options.Folder);

        // A windowed program (no console flash when double-clicked). From a command prompt,
        // borrow that prompt's console for the output.
        var attached = TryAttachConsole();
        if (attached)
            Console.WriteLine();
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
        catch (EntryPointNotFoundException) { return false; }
    }

    // Its own method, so command-line runs never load Windows Forms.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunWindow(string? folder)
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(folder));
        return 0;
    }
}
