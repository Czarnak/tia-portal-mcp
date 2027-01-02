using System.Text.Json;
using System.Text.Json.Nodes;
using TiaMcpServer.Cli.Install;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

public sealed class UninstallCommandTests : IDisposable
{
    private sealed class FakeProcessRunner(NativeCommandResult result) : INativeProcessRunner
    {
        public List<NativeCommand> ExecutedCommands { get; } = new();

        public Task<NativeCommandResult> RunAsync(
            NativeCommand command,
            CancellationToken cancellationToken
        )
        {
            ExecutedCommands.Add(command);
            return Task.FromResult(result);
        }
    }

    private readonly string _root = Directory.CreateTempSubdirectory("tia-mcp-uninstall-").FullName;
    private readonly UserFolders _folders;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private FakeProcessRunner _runner = new(new(0, "Removed MCP server", string.Empty));

    public UninstallCommandTests() =>
        _folders = new UserFolders(
            Path.Combine(_root, "profile"),
            Path.Combine(_root, "roaming"),
            Path.Combine(_root, "local"),
            CopilotHome: null
        );

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<int> UninstallAsync(params string[] args) =>
        UninstallCommand.RunAsync(
            args,
            _runner,
            _output,
            _error,
            command => new(true, command, $"/tools/{command}.exe", ExecutableKind.Native, null),
            _folders
        );

    private string CreateClaudeDesktopConfig(string content)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_folders.AppData, "Claude")).FullName;
        var path = Path.Combine(folder, "claude_desktop_config.json");
        File.WriteAllText(path, content);
        return path;
    }

    private JsonElement OutputJson() => JsonDocument.Parse(_output.ToString()).RootElement;

    [Theory]
    [InlineData("claude-code", "claude", "mcp remove --scope user tia-portal")]
    [InlineData("codex", "codex", "mcp remove tia-portal")]
    public async Task RunAsync_ClientWithCommand_RunsItAndShowsItsAnswer(
        string client,
        string executable,
        string arguments
    )
    {
        var exitCode = await UninstallAsync(client);

        Assert.Equal(0, exitCode);
        var command = Assert.Single(_runner.ExecutedCommands);
        Assert.Equal($"/tools/{executable}.exe", command.ResolvedPath);
        Assert.Equal(arguments, string.Join(' ', command.Arguments));
        Assert.Contains("Removed MCP server", _output.ToString());
    }

    // `codex mcp remove` succeeds for an unknown name too, so its own answer has to reach the user.
    [Fact]
    public async Task RunAsync_Json_CarriesAnswerOfTheClient()
    {
        _runner = new(new(0, "No MCP server named 'tia-portal' found.\n", string.Empty));

        var exitCode = await UninstallAsync("codex", "--json");

        Assert.Equal(0, exitCode);
        Assert.True(OutputJson().GetProperty("success").GetBoolean());
        Assert.Equal(
            "No MCP server named 'tia-portal' found.",
            OutputJson().GetProperty("clientOutput").GetString()
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_ClientCommandFails_ReturnsExitCode6(bool json)
    {
        _runner = new(new(1, string.Empty, "No MCP server named \"tia-portal\" in user scope"));

        var exitCode = await UninstallAsync(json ? ["claude", "--json"] : ["claude"]);

        Assert.Equal(6, exitCode);
        if (json)
        {
            Assert.Equal(
                "client_command_failed",
                OutputJson().GetProperty("errorCode").GetString()
            );
        }
        else
        {
            Assert.Contains("No MCP server named", _error.ToString());
        }
    }

    // Neither app has a command that removes a server. They merge their files, so an entry that stays
    // in one of them would still be used.
    [Theory]
    [InlineData("opencode")]
    [InlineData("mimocode")]
    public async Task RunAsync_ClientWithoutRemoveCommand_IsRemovedFromEveryFile(string client)
    {
        var folder = Directory
            .CreateDirectory(Path.Combine(_folders.UserProfile, ".config", client))
            .FullName;
        string[] files =
        [
            Path.Combine(folder, "config.json"),
            Path.Combine(folder, $"{client}.json"),
            Path.Combine(folder, $"{client}.jsonc"),
        ];
        foreach (var file in files)
        {
            File.WriteAllText(
                file,
                """{"theme":"x","mcp":{"tia-portal":{"command":["a"]},"b":{}}}"""
            );
        }

        Assert.Equal(0, await UninstallAsync(client));

        Assert.Empty(_runner.ExecutedCommands);
        Assert.All(files, file =>
            Assert.True(
                JsonNode.DeepEquals(
                    JsonNode.Parse("""{"theme":"x","mcp":{"b":{}}}"""),
                    JsonNode.Parse(File.ReadAllText(file))
                )
            )
        );
    }

    [Fact]
    public async Task RunAsync_FileWithComments_IsNotChanged()
    {
        const string content = """{ /* mine */ "mcp": { "tia-portal": { "command": ["a"] } } }""";
        var folder = Directory
            .CreateDirectory(Path.Combine(_folders.UserProfile, ".config", "opencode"))
            .FullName;
        var path = Path.Combine(folder, "opencode.jsonc");
        File.WriteAllText(path, content);

        Assert.Equal(9, await UninstallAsync("opencode"));

        Assert.Equal(content, File.ReadAllText(path));
        Assert.Contains("Change the entry by hand.", _error.ToString());
    }

    [Fact]
    public async Task RunAsync_ClientNotFound_ReturnsExitCode4()
    {
        var exitCode = await UninstallCommand.RunAsync(
            ["codex"],
            _runner,
            _output,
            _error,
            command => new(false, command, null, ExecutableKind.Native, "not found"),
            _folders
        );

        Assert.Equal(4, exitCode);
        Assert.Contains("Codex CLI was not found", _error.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_DryRunWithCommand_ShowsItWithoutRunning(bool json)
    {
        var exitCode = await UninstallAsync(
            json ? ["codex", "--dry-run", "--json"] : ["codex", "--dry-run"]
        );

        Assert.Equal(0, exitCode);
        Assert.Empty(_runner.ExecutedCommands);
        Assert.Contains("remove", _output.ToString());
        Assert.Contains("/tools/codex.exe", _output.ToString());
    }

    [Fact]
    public async Task RunAsync_ConfigFileClient_RemovesOnlyTheNamedEntry()
    {
        var path = CreateClaudeDesktopConfig(
            """{"mcpServers":{"my-tia":{"command":"a"},"other":{"command":"b"}}}"""
        );

        var exitCode = await UninstallAsync("claude-desktop", "--name", "my-tia");

        Assert.Equal(0, exitCode);
        var servers = JsonNode.Parse(File.ReadAllText(path))!["mcpServers"]!.AsObject();
        Assert.Equal(["other"], servers.Select(server => server.Key));
        Assert.Contains("Removed 'my-tia' from Claude Desktop.", _output.ToString());
        Assert.Contains(".bak", _output.ToString());
        Assert.Empty(_runner.ExecutedCommands);
    }

    [Fact]
    public async Task RunAsync_ConfigFileClientNotRegistered_SaysNothingWasChanged()
    {
        var path = CreateClaudeDesktopConfig("{}");

        var exitCode = await UninstallAsync("claude-desktop");

        Assert.Equal(0, exitCode);
        Assert.Equal("{}", File.ReadAllText(path));
        Assert.Contains("is not registered with Claude Desktop", _output.ToString());
        Assert.DoesNotContain("Removed", _output.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_ConfigFileClientDryRun_ChangesNothing(bool json)
    {
        const string content = """{"mcpServers":{"tia-portal":{"command":"a"}}}""";
        var path = CreateClaudeDesktopConfig(content);

        var exitCode = await UninstallAsync(
            json ? ["claude-desktop", "--dry-run", "--json"] : ["claude-desktop", "--dry-run"]
        );

        Assert.Equal(0, exitCode);
        Assert.Equal(content, File.ReadAllText(path));
        if (json)
        {
            var file = Assert.Single(OutputJson().GetProperty("configFiles").EnumerateArray());
            Assert.Equal(path, file.GetProperty("path").GetString());
            Assert.True(file.GetProperty("changed").GetBoolean());
        }
        else
        {
            Assert.Contains("Dry run: no changes will be made.", _output.ToString());
            Assert.Contains(path, _output.ToString());
        }
    }

    [Fact]
    public async Task RunAsync_UnreadableConfiguration_ReturnsExitCode9()
    {
        CreateClaudeDesktopConfig("{ not json");

        Assert.Equal(9, await UninstallAsync("claude-desktop"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3, "unknown-client")]
    [InlineData(2, "codex", "--access-mode", "full")]
    [InlineData(2, "codex", "--access-mode=full")]
    [InlineData(2, "codex", "--server-path", "x")]
    [InlineData(2, "codex", "--tia-project", @"C:\a.ap21")]
    [InlineData(2, "codex", "--name")]
    public async Task RunAsync_InvalidArguments_ShowsUninstallUsage(
        int expectedExitCode,
        params string[] args
    )
    {
        var exitCode = await UninstallAsync(args);

        Assert.Equal(expectedExitCode, exitCode);
        Assert.Contains("Usage: tia-mcp uninstall", _error.ToString());
        Assert.DoesNotContain("tia-mcp install", _error.ToString());
        Assert.Empty(_runner.ExecutedCommands);
    }

    [Fact]
    public async Task RunAsync_Help_ReturnsZeroAndPrintsUsage()
    {
        Assert.Equal(0, await UninstallAsync("--help"));
        Assert.Contains("Usage: tia-mcp uninstall", _output.ToString());
    }

    // Without its own branch in Program, "uninstall" would start the MCP server and wait for input.
    [Fact]
    public async Task Program_Uninstall_RunsTheCommandInsteadOfTheServer()
    {
        var result = await StartupProcess.RunAsync(null, "uninstall", "--help");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Usage: tia-mcp uninstall", result.StandardOutput);
    }
}
