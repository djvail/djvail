namespace VailITQuickDeploy.Manager;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // .NET 6+: one call sets high-DPI mode, visual styles and the default font (from the .csproj).
        ApplicationConfiguration.Initialize();

        // Show unexpected errors instead of closing the window.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "VailITQuickDeploy Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);

        Application.Run(new MainForm());
    }
}
