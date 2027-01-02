using System.Windows.Forms;

namespace TiaMcpServer.Setup;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var folder = AppDomain.CurrentDomain.BaseDirectory;
        Application.Run(
            new SetupWindow(new ServerProgram(Path.Combine(folder, ServerProgram.FileName)))
        );
    }
}
