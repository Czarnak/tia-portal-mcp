using System.Windows.Forms;

namespace TiaMcpServer.Setup;

internal static class Program
{
    [STAThread]
    private static void Main(string[] arguments)
    {
        var folder = AppDomain.CurrentDomain.BaseDirectory;
        var server = new ServerProgram(Path.Combine(folder, ServerProgram.FileName));

        // The installer puts the updater next to this folder.
        var isInstalled = File.Exists(Path.Combine(folder, "..", "Update.exe"));
        var installed = isInstalled ? InstalledProgram.Start(server) : null;

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new SetupWindow(server, installed, arguments));
    }
}
