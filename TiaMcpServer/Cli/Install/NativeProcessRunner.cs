using System.Diagnostics;
using System.Text;

namespace TiaMcpServer.Cli.Install;

internal sealed class NativeProcessRunner : INativeProcessRunner
{
    public async Task<NativeCommandResult> RunAsync(
        NativeCommand command,
        CancellationToken cancellationToken
    )
    {
        var psi = BuildStartInfo(command);

        try
        {
            using var process = Process.Start(psi);
            if (process is null)
            {
                return new NativeCommandResult(-1, string.Empty, "Failed to start process.");
            }

            if (command.Interactive)
            {
                // Interactive mode: wait for exit without capturing streams
                await process.WaitForExitAsync(cancellationToken);
                return new NativeCommandResult(process.ExitCode, string.Empty, string.Empty);
            }

            // Non-interactive: capture output
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);

            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            return new NativeCommandResult(process.ExitCode, stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            return new NativeCommandResult(-1, string.Empty, "Operation was cancelled.");
        }
        catch (Exception ex)
        {
            return new NativeCommandResult(-1, string.Empty, ex.Message);
        }
    }

    internal static ProcessStartInfo BuildStartInfo(NativeCommand command)
    {
        var (fileName, arguments) = BuildProcessArgs(command);

        // The clients write UTF-8 on every system. Windows would decode it with a legacy code page.
        var encoding = command.Interactive ? null : Encoding.UTF8;
        return new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = !command.Interactive,
            RedirectStandardOutput = !command.Interactive,
            RedirectStandardError = !command.Interactive,
            RedirectStandardInput = !command.Interactive,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
    }

    internal static (string FileName, IReadOnlyList<string> Arguments) BuildProcessArgs(
        NativeCommand command
    )
    {
        var resolvedPath = command.ResolvedPath ?? command.Executable;

        if (
            command.Kind == ExecutableKind.CommandScript
            || command.Kind == ExecutableKind.BatchScript
        )
        {
            // .cmd and .bat must be executed through cmd.exe
            var cmdExe = Environment.GetEnvironmentVariable("COMSPEC")
                ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "cmd.exe"
                );

            var args = new List<string> { "/d", "/s", "/c", resolvedPath };
            args.AddRange(command.Arguments);
            return (cmdExe, args);
        }

        // Native .exe or bare command
        return (resolvedPath, command.Arguments);
    }
}
