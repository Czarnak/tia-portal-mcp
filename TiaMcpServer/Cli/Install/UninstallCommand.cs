using System.Text.Json;

namespace TiaMcpServer.Cli.Install;

/// <summary>Undoes what <see cref="InstallCommand"/> did: removes the server from an AI app.</summary>
public static class UninstallCommand
{
    private const string UsageText = """
        Usage: tia-mcp uninstall <client> [options]

        Remove the TIA Portal MCP server from an MCP client. The program itself stays on this computer.

        Supported clients:
          claude-desktop           Claude Desktop (Anthropic)
          copilot, github-copilot  GitHub Copilot in VS Code
          antigravity              Antigravity (Google)
          codex                    Codex (OpenAI)
          claude-code, claude      Claude Code (Anthropic)

        Options:
          --name <name>          Server registration name (default: tia-portal).
          --dry-run              Show what would be done without doing it.
          --json                 Emit JSON output.
          --help                 Show this help message and exit.

        Exit codes:
          0  Success. Also when a configuration file has no such server.
          2  Invalid arguments.
          3  Unsupported client.
          4  Client not found.
          6  Native command failed.
          8  The client has no command that removes a server.
          9  Client configuration file could not be changed.
        """;

    public static Task<int> RunAsync(string[] args) =>
        RunAsync(
            args,
            new NativeProcessRunner(),
            Console.Out,
            Console.Error,
            ExecutableResolver.ResolveClientExecutable,
            UserFolders.FromEnvironment()
        );

    internal static async Task<int> RunAsync(
        string[] args,
        INativeProcessRunner runner,
        TextWriter output,
        TextWriter error,
        Func<string, ExecutableResolutionResult> resolveClientExe,
        UserFolders folders
    )
    {
        var options = InstallCliParser.ParseUninstall(args);
        if (options.Help)
        {
            output.WriteLine(
                options.Json ? JsonSerializer.Serialize(new { usage = UsageText }) : UsageText
            );
            return 0;
        }

        if (!options.Valid)
        {
            if (options.Json)
            {
                output.WriteLine(
                    JsonSerializer.Serialize(new { success = false, error = options.ParseError })
                );
            }
            else
            {
                error.WriteLine($"error: {options.ParseError}");
                error.WriteLine(UsageText);
            }

            return options.ParseErrorExitCode;
        }

        var client = options.Client!.Value;
        if (ConfigFileClients.Find(client) is { } configFileClient)
        {
            return ConfigFileRegistration.Uninstall(
                configFileClient,
                options,
                folders,
                output,
                error
            );
        }

        var installer = ClientInstallerRegistry.GetInstaller(client);
        var clientName = InstallCommand.FormatClientName(client);
        var command = installer.BuildRemoveCommand(options.ServerName);
        if (command is null)
        {
            return Fail(
                8,
                "remove_not_supported",
                $"{clientName} has no command that removes an MCP server. Delete the '{options.ServerName}' entry from its configuration file."
            );
        }

        var detection = await installer.DetectAsync(resolveClientExe, CancellationToken.None);
        if (!detection.Found)
        {
            return Fail(4, "client_not_found", detection.Error!);
        }

        command = command with { ResolvedPath = detection.ExecutablePath, Kind = detection.Kind };
        var formattedCommand = InstallCommand.FormatCommand(command);
        if (options.DryRun)
        {
            if (options.Json)
            {
                WriteJson(
                    new
                    {
                        dryRun = true,
                        client = client.ToString(),
                        serverName = options.ServerName,
                        nativeCommand = formattedCommand,
                    }
                );
            }
            else
            {
                output.WriteLine("Dry run: no changes will be made.");
                output.WriteLine();
                output.WriteLine("Native command:");
                output.WriteLine($"  {string.Join(' ', formattedCommand)}");
            }

            return 0;
        }

        var result = await runner.RunAsync(command, CancellationToken.None);
        var clientOutput = string.IsNullOrWhiteSpace(result.Stdout)
            ? result.Stderr.Trim()
            : result.Stdout.Trim();
        if (result.ExitCode != 0)
        {
            return Fail(
                6,
                "client_command_failed",
                $"{clientName} did not remove '{options.ServerName}' (exit code {result.ExitCode}).\n{result.Stderr}{result.Stdout}".TrimEnd()
            );
        }

        // The client's own words are shown because some clients also succeed for an unknown name.
        if (options.Json)
        {
            WriteJson(
                new
                {
                    success = true,
                    client = client.ToString(),
                    serverName = options.ServerName,
                    removeCommand = formattedCommand,
                    clientOutput,
                }
            );
        }
        else
        {
            output.WriteLine($"{clientName}: {clientOutput}");
        }

        return 0;

        int Fail(int exitCode, string errorCode, string message)
        {
            if (options.Json)
            {
                WriteJson(
                    new
                    {
                        success = false,
                        client = client.ToString(),
                        errorCode,
                        message,
                    }
                );
            }
            else
            {
                error.WriteLine($"error: {message}");
            }

            return exitCode;
        }

        void WriteJson(object value) => output.WriteLine(JsonSerializer.Serialize(value));
    }
}
