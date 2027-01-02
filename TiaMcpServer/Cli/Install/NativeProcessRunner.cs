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

        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            // The clients write UTF-8 on every system. Windows would use a legacy code page.
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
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
