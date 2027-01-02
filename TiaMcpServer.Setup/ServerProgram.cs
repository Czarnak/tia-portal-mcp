using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace TiaMcpServer.Setup;

internal sealed class ServerAnswer(int exitCode, string output, string error)
{
    public int ExitCode => exitCode;
    public string Output => output;
    public string Error => error;
}

/// <summary>
/// Runs TiaMcpServer.exe. All knowledge about TIA Portal and the AI apps stays in that program, so
/// the window and the command line cannot behave differently.
/// </summary>
internal sealed class ServerProgram(string path)
{
    public const string FileName = "TiaMcpServer.exe";

    public string FilePath => path;
    public string Folder => Path.GetDirectoryName(path)!;

    public Task<ServerAnswer> RunAsync(params string[] arguments) => Task.Run(() => Run(arguments));

    private ServerAnswer Run(string[] arguments)
    {
        if (!File.Exists(path))
        {
            return NotStarted(
                "It is not in the folder of this program. Extract all files of the release into one folder, and start the setup from there."
            );
        }

        try
        {
            return Start(arguments);
        }
        catch (Win32Exception ex)
        {
            // For example when Windows or a virus scanner blocks the program.
            return NotStarted(ex.Message);
        }
    }

    private static ServerAnswer NotStarted(string reason) => new(-1, "", reason);

    private ServerAnswer Start(string[] arguments)
    {
        using var process = Process.Start(
            new ProcessStartInfo(path, JoinArguments(arguments))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            }
        )!;

        // Both streams are read at once: a full pipe that nobody reads would stop the program.
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return new ServerAnswer(process.ExitCode, output, error.Result);
    }

    // The arguments are fixed words and the path of a project file. Windows allows no quotation mark
    // in a path, so quotation marks around it are enough.
    internal static string JoinArguments(string[] arguments) =>
        string.Join(
            " ",
            arguments.Select(argument => argument.Contains(' ') ? $"\"{argument}\"" : argument)
        );
}
