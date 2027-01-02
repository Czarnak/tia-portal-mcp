using System.Text.Json;
using TiaMcpServer.Contracts.Safety;

namespace TiaMcpServer.Cli.Install;

/// <summary>
/// Says which AI apps are on this computer and how each one starts the server. It changes nothing.
/// The setup window shows this list, so the knowledge about the apps stays in one program.
/// </summary>
public static class ClientsCommand
{
    private const string InSomeFiles = "some-files";
    private const string InOneFolder = "one-folder";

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

    /// <param name="Found">
    /// False when the client is not installed, or when the command that changes it is missing.
    /// </param>
    /// <param name="Registered">Null when the settings cannot be read.</param>
    /// <param name="ServerPath">The program that the client starts, which may be another copy.</param>
    /// <param name="Limit">Where the entry applies, or null when it applies everywhere.</param>
    private sealed record ClientState(
        string Id,
        string Name,
        bool Found,
        bool? Registered,
        string? AccessMode = null,
        string? TiaProject = null,
        string? ServerPath = null,
        string? Error = null,
        string? ServerName = null,
        string? Limit = null
    );

    public static Task<int> RunAsync(string[] args) =>
        RunAsync(
            args,
            Console.Out,
            Console.Error,
            ExecutableResolver.ResolveClientExecutable,
            UserFolders.FromEnvironment()
        );

    internal static async Task<int> RunAsync(
        string[] args,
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
            states.Add(await ReadStateAsync(id, resolveClientExe, folders));
        }

        if (args.Length > 0)
        {
            output.WriteLine(
                JsonSerializer.Serialize(
                    new { serverName = McpServerEntry.UsualName, clients = states },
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
            { Registered: true } => DescribeRegistration(state),
            { Found: false } => "client not found",
            { Registered: false } => "not registered",
            _ => $"unknown: {state.Error}",
        };

    private static string DescribeRegistration(ClientState state)
    {
        var name = state.ServerName == McpServerEntry.UsualName ? "" : $" as '{state.ServerName}'";
        var limit = state.Limit switch
        {
            InSomeFiles => ", only in some of its files",
            InOneFolder => ", only for single folders",
            _ => "",
        };
        return $"registered{name} ({state.AccessMode ?? "unknown access mode"}){limit}";
    }

    private static async Task<ClientState> ReadStateAsync(
        string id,
        Func<string, ExecutableResolutionResult> resolveClientExe,
        UserFolders folders
    )
    {
        var kind = ClientAliasResolver.MapToClientKind(id)!.Value;
        if (ConfigFileClients.Find(kind) is { } client)
        {
            var files = client.FindConfigFiles(folders);
            var found = client.HasAddCommand ? await IsInstalledAsync() : files.Count > 0;
            return Read(new ClientState(id, client.Name, found, Registered: false), state =>
                FromFiles(
                    state,
                    [.. files.Select(file => McpConfigFile.ReadServers(file, client.Format))],
                    client.MergesFiles
                )
            );
        }

        var name = InstallCommand.FormatClientName(kind);
        return Read(
            new ClientState(id, name, await IsInstalledAsync(), Registered: false),
            kind == ClientKind.Codex
                ? state => FromServers(state, CodexConfigFile.ReadServers(FindCodexFile(folders)))
                : state => FromClaudeCode(state, FindClaudeCodeFile(folders))
        );

        async Task<bool> IsInstalledAsync() =>
            (
                await ClientInstallerRegistry
                    .GetInstaller(kind)
                    .DetectAsync(resolveClientExe, CancellationToken.None)
            ).Found;
    }

    private static string FindCodexFile(UserFolders folders) =>
        Path.Combine(
            folders.CodexHome ?? Path.Combine(folders.UserProfile, ".codex"),
            "config.toml"
        );

    private static string FindClaudeCodeFile(UserFolders folders) =>
        Path.Combine(folders.ClaudeConfigDir ?? folders.UserProfile, ".claude.json");

    private static ClientState Read(ClientState state, Func<ClientState, ClientState> read)
    {
        try
        {
            return read(state);
        }
        catch (McpConfigFileException ex)
        {
            return state with { Registered = null, Error = ex.Reason };
        }
    }

    private static ClientState FromFiles(
        ClientState state,
        IReadOnlyList<IReadOnlyList<McpServerEntry>> files,
        bool merged
    )
    {
        var result = FromServers(state, files.SelectMany(servers => servers));
        return
            result.Registered == true
            && !merged
            && files.Any(servers => McpServerEntry.FindThisServer(servers) is null)
            ? result with
            {
                Limit = InSomeFiles,
            }
            : result;
    }

    // `claude mcp get` starts the server to check it, which is too slow for a list. The file has the
    // entries of the user, and those that `claude mcp add` makes for one folder by default.
    private static ClientState FromClaudeCode(ClientState state, string file)
    {
        var ofUser = FromServers(state, McpConfigFile.ReadServers(file, McpConfigFormat.Standard));
        if (ofUser.Registered == true)
        {
            return ofUser;
        }

        var ofFolders = FromServers(state, McpConfigFile.ReadServersOfFolders(file));
        return ofFolders.Registered == true ? ofFolders with { Limit = InOneFolder } : ofUser;
    }

    private static ClientState FromServers(ClientState state, IEnumerable<McpServerEntry> servers)
    {
        if (McpServerEntry.FindThisServer(servers) is not { } entry)
        {
            return state;
        }

        var accessMode = AccessModeParser.Parse([.. entry.Arguments], variable =>
            McpServerEntry.ReadString(entry.Environment?[variable])
        );
        var project = StartupOptionReader.ReadSingle([.. entry.Arguments], "--project").Value;
        return state with
        {
            Registered = true,
            ServerName = entry.Name,
            AccessMode = accessMode.IsValid ? McpAccessModeNames.ToName(accessMode.Mode) : null,
            TiaProject = ConfiguredProjectPath.Validate(project) is null ? project : null,
            ServerPath = entry.Program,
        };
    }
}
