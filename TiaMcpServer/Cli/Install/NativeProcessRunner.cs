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
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = !command.Interactive,
            RedirectStandardOutput = !command.Interactive,
            RedirectStandardError = !command.Interactive,
            RedirectStandardInput = !command.Interactive,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        if (command.Kind == ExecutableKind.Native)
        {
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }
        else
        {
            // cmd.exe removes the first and the last quotation mark after /c, so the whole command
            // needs a pair of its own. ArgumentList would only quote the single parts.
            var parts = arguments.SkipWhile(argument => argument != "/c").Skip(1);
            startInfo.Arguments = $"/d /s /c \"{string.Join(' ', parts.Select(QuoteForCmd))}\"";
        }

        return startInfo;
    }

    // Quotation marks also keep characters such as & in a folder name from starting a new command.
    private static string QuoteForCmd(string argument) =>
        argument.All(character =>
            char.IsAsciiLetterOrDigit(character) || "-_./\\:".Contains(character)
        )
            ? argument
            : $"\"{argument.Replace("\"", "\"\"")}\"";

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
