using System.Text.Json;
using System.Text.Json.Nodes;
using TiaMcpServer.Contracts.Safety;

namespace TiaMcpServer.Cli.Install;

/// <summary>
/// Says which AI apps are on this computer and how each one starts the server. It changes nothing.
/// The setup window shows this list, so the knowledge about the apps stays in one program.
/// </summary>
public static class ClientsCommand
{
    private const string ServerName = "tia-portal";

    private const string UsageText = """
        Usage: tia-mcp clients [--json] [--help]

        List the supported MCP clients, and whether the TIA Portal MCP server is registered with them.

        Options:
          --json    Emit JSON output.
          --help    Show this help message and exit.

        Exit codes:
          0  Success.
          2  Invalid arguments.
        """;

    private static readonly string[] ClientIds =
    [
        "claude-desktop",
        "copilot",
        "antigravity",
        "codex",
        "claude-code",
        "opencode",
        "mimocode",
    ];

    /// <param name="Registered">Null when the client has no way to tell, or when reading failed.</param>
    /// <param name="ServerPath">The program that the client starts, which may be another copy.</param>
    private sealed record ClientState(
        string Id,
        string Name,
        bool Found,
        bool? Registered,
        string? AccessMode = null,
        string? TiaProject = null,
        string? ServerPath = null,
        string? Error = null
    );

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
        if (args.Contains("--help", StringComparer.OrdinalIgnoreCase))
        {
            output.WriteLine(UsageText);
            return 0;
        }

        var unknown = args.FirstOrDefault(argument =>
            !argument.Equals("--json", StringComparison.OrdinalIgnoreCase)
        );
        if (unknown is not null)
        {
            error.WriteLine($"error: Unknown clients argument: '{unknown}'.");
            error.WriteLine(UsageText);
            return 2;
        }

        var states = new List<ClientState>();
        foreach (var id in ClientIds)
        {
            states.Add(await ReadStateAsync(id, runner, resolveClientExe, folders));
        }

        if (args.Length > 0)
        {
            output.WriteLine(
                JsonSerializer.Serialize(
                    new { serverName = ServerName, clients = states },
                    JsonSerializerOptions.Web
                )
            );
            return 0;
        }

        var idWidth = ClientIds.Max(id => id.Length);
        foreach (var state in states)
        {
            output.WriteLine($"{state.Id.PadRight(idWidth)}  {Describe(state)}");
        }

        return 0;
    }

    private static string Describe(ClientState state) =>
        state switch
        {
            { Found: false } => "client not found",
            { Registered: true } => $"registered ({state.AccessMode ?? "unknown access mode"})",
            { Registered: false } => "not registered",
            { Error: not null } => $"unknown: {state.Error}",
            _ => "unknown",
        };

    private static async Task<ClientState> ReadStateAsync(
        string id,
        INativeProcessRunner runner,
        Func<string, ExecutableResolutionResult> resolveClientExe,
        UserFolders folders
    )
    {
        var kind = ClientAliasResolver.MapToClientKind(id)!.Value;
        if (ConfigFileClients.Find(kind) is { } configFileClient)
        {
            var files = configFileClient.FindConfigFiles(folders);
            return files.Count == 0
                ? new ClientState(id, configFileClient.Name, Found: false, Registered: false)
                : ReadConfigFiles(id, configFileClient.Name, files);
        }

        var name = InstallCommand.FormatClientName(kind);
        var installer = ClientInstallerRegistry.GetInstaller(kind);
        var detection = await installer.DetectAsync(resolveClientExe, CancellationToken.None);
        if (!detection.Found)
        {
            return new ClientState(id, name, Found: false, Registered: false);
        }

        return kind switch
        {
            // `claude mcp get` starts the server to check it, which is too slow for a list.
            ClientKind.ClaudeCode => ReadConfigFiles(
                id,
                name,
                [Path.Combine(folders.ClaudeConfigDir ?? folders.UserProfile, ".claude.json")]
            ),
            ClientKind.Codex => await ReadCodexAsync(id, name, detection, runner),
            _ => new ClientState(id, name, Found: true, Registered: null),
        };
    }

    // An app that reads one of several files is registered only when all of them have the entry.
    private static ClientState ReadConfigFiles(string id, string name, IReadOnlyList<string> files)
    {
        try
        {
            var entries = files.Select(file => McpConfigFile.FindServer(file, ServerName)).ToList();
            return entries.Any(entry => entry is null)
                ? new ClientState(id, name, Found: true, Registered: false)
                : FromEntry(id, name, entries[0]!);
        }
        catch (McpConfigFileException ex)
        {
            return new ClientState(id, name, Found: true, Registered: null, Error: ex.Reason);
        }
    }

    // Codex keeps its servers in a TOML file, and its own command returns an entry as JSON.
    private static async Task<ClientState> ReadCodexAsync(
        string id,
        string name,
        ClientDetectionResult detection,
        INativeProcessRunner runner
    )
    {
        var command = new NativeCommand(
            "codex",
            ["mcp", "get", ServerName, "--json"],
            Interactive: false,
            detection.ExecutablePath,
            detection.Kind
        );
        var result = await runner.RunAsync(command, CancellationToken.None);
        if (result.ExitCode != 0)
        {
            return new ClientState(id, name, Found: true, Registered: false);
        }

        try
        {
            if (JsonNode.Parse(result.Stdout)?["transport"] is JsonObject entry)
            {
                return FromEntry(id, name, entry);
            }
        }
        catch (JsonException)
        {
            // Another version of Codex may answer differently; the state is unknown then.
        }

        return new ClientState(id, name, Found: true, Registered: null);
    }

    private static ClientState FromEntry(string id, string name, JsonObject entry)
    {
        var arguments = (entry["args"] as JsonArray ?? [])
            .Select(ReadString)
            .OfType<string>()
            .ToArray();
        var environment = entry["env"] as JsonObject;
        var accessMode = AccessModeParser.Parse(arguments, variable =>
            ReadString(environment?[variable])
        );
        var project = StartupOptionReader.ReadSingle(arguments, "--project").Value;
        return new ClientState(
            id,
            name,
            Found: true,
            Registered: true,
            accessMode.IsValid ? McpAccessModeNames.ToName(accessMode.Mode) : null,
            ConfiguredProjectPath.Validate(project) is null ? project : null,
            ReadString(entry["command"])
        );
    }

    private static string? ReadString(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
