using System.Text.Json;
using TiaMcpServer.Cli.Install;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

public sealed class ClientsCommandTests : IDisposable
{
    private sealed class FakeProcessRunner : INativeProcessRunner
    {
        public NativeCommandResult Result { get; set; } = new(1, "", "No MCP server found");
        public List<NativeCommand> ExecutedCommands { get; } = [];

        public Task<NativeCommandResult> RunAsync(
            NativeCommand command,
            CancellationToken cancellationToken
        )
        {
            ExecutedCommands.Add(command);
            return Task.FromResult(Result);
        }
    }

    private readonly string _root = Directory.CreateTempSubdirectory("tia-mcp-list-").FullName;
    private readonly FakeProcessRunner _runner = new();
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();
    private readonly HashSet<string> _commands = [];
    private UserFolders _folders;

    public ClientsCommandTests() =>
        _folders = new UserFolders(
            Path.Combine(_root, "profile"),
            Path.Combine(_root, "roaming"),
            Path.Combine(_root, "local"),
            CopilotHome: null
        );

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<int> RunAsync(params string[] args) =>
        ClientsCommand.RunAsync(
            args,
            _runner,
            _output,
            _error,
            command =>
                _commands.Contains(command)
                    ? new(true, command, $"/tools/{command}.exe", ExecutableKind.Native, null)
                    : new(false, command, null, ExecutableKind.Native, "not found"),
            _folders
        );

    private async Task<JsonElement> ReadClientAsync(string id)
    {
        Assert.Equal(0, await RunAsync("--json"));
        return JsonDocument
            .Parse(_output.ToString())
            .RootElement.GetProperty("clients")
            .EnumerateArray()
            .Single(client => client.GetProperty("id").GetString() == id);
    }

    private static void WriteFile(string content, params string[] parts)
    {
        var path = Path.Combine(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Config(params string[] arguments) =>
        JsonSerializer.Serialize(
            new Dictionary<string, object>
            {
                ["mcpServers"] = new Dictionary<string, object>
                {
                    ["tia-portal"] = new { command = @"C:\Łukasz\a.exe", args = arguments },
                },
            }
        );

    [Fact]
    public async Task Json_ListsEverySupportedClientOnce()
    {
        Assert.Equal(0, await RunAsync("--json"));

        var root = JsonDocument.Parse(_output.ToString()).RootElement;
        Assert.Equal("tia-portal", root.GetProperty("serverName").GetString());
        var kinds = root.GetProperty("clients")
            .EnumerateArray()
            .Select(client =>
                ClientAliasResolver.MapToClientKind(client.GetProperty("id").GetString()!)!.Value
            )
            .ToList();
        Assert.Equal(Enum.GetValues<ClientKind>().Order(), kinds.Order());
    }

    // The window reads this through a pipe, where Windows may use a legacy code page.
    [Fact]
    public async Task Json_IsPlainAscii()
    {
        WriteFile(Config(), _folders.AppData, "Claude", "claude_desktop_config.json");

        await RunAsync("--json");

        Assert.Contains("ukasz", _output.ToString());
        Assert.All(_output.ToString(), character => Assert.InRange(character, '\0', '\u007f'));
    }

    [Theory]
    [InlineData("claude-desktop")]
    [InlineData("codex")]
    [InlineData("claude-code")]
    public async Task Json_ClientNotInstalled_IsNotFound(string id)
    {
        var client = await ReadClientAsync(id);

        Assert.False(client.GetProperty("found").GetBoolean());
        Assert.False(client.GetProperty("registered").GetBoolean());
        Assert.Empty(_runner.ExecutedCommands);
    }

    [Fact]
    public async Task Json_RegisteredInConfigFile_ReportsHowTheServerStarts()
    {
        WriteFile(
            Config("--access-mode", "read-write", "--project", @"C:\P\Line.ap21"),
            _folders.AppData,
            "Claude",
            "claude_desktop_config.json"
        );

        var client = await ReadClientAsync("claude-desktop");

        Assert.Equal("Claude Desktop", client.GetProperty("name").GetString());
        Assert.True(client.GetProperty("found").GetBoolean());
        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("read-write", client.GetProperty("accessMode").GetString());
        Assert.Equal(@"C:\P\Line.ap21", client.GetProperty("tiaProject").GetString());
        Assert.Equal(@"C:\Łukasz\a.exe", client.GetProperty("serverPath").GetString());
    }

    // `install` refuses such a path, and the server does not start with it. Repeating it would keep
    // the user from repairing the entry.
    [Fact]
    public async Task Json_InvalidProjectOfTheEntry_IsLeftOut()
    {
        WriteFile(
            Config("--project", "Line.ap21"),
            _folders.AppData,
            "Claude",
            "claude_desktop_config.json"
        );

        var client = await ReadClientAsync("claude-desktop");

        Assert.Equal(JsonValueKind.Null, client.GetProperty("tiaProject").ValueKind);
    }

    // The server starts read-only when nothing else is configured.
    [Fact]
    public async Task Json_EntryWithoutAccessMode_IsReadOnly()
    {
        WriteFile(Config(), _folders.UserProfile, ".gemini", "config", "mcp_config.json");

        var client = await ReadClientAsync("antigravity");

        Assert.Equal("read-only", client.GetProperty("accessMode").GetString());
    }

    [Fact]
    public async Task Json_AccessModeInEnvOfTheEntry_IsReported()
    {
        WriteFile(
            """{"mcpServers":{"tia-portal":{"command":"a","env":{"TIA_MCP_ACCESS_MODE":"full"}}}}""",
            _folders.UserProfile,
            ".copilot",
            "mcp-config.json"
        );

        var client = await ReadClientAsync("copilot");

        Assert.Equal("full", client.GetProperty("accessMode").GetString());
    }

    // Claude Desktop reads one of its folders. A new one without the entry means that the app may
    // not see the server any more, so it must not look registered.
    [Fact]
    public async Task Json_OneConfigFileWithoutTheEntry_IsNotRegistered()
    {
        WriteFile(Config(), _folders.AppData, "Claude", "claude_desktop_config.json");
        Directory.CreateDirectory(
            Path.Combine(_folders.LocalAppData, "Claude-Data", "claude_pzs8sxrjxfjjc")
        );

        var client = await ReadClientAsync("claude-desktop");

        Assert.True(client.GetProperty("found").GetBoolean());
        Assert.False(client.GetProperty("registered").GetBoolean());
    }

    [Fact]
    public async Task Json_UnreadableConfigFile_ReportsTheErrorAndOtherClients()
    {
        WriteFile("// mine", _folders.AppData, "Claude", "claude_desktop_config.json");

        var client = await ReadClientAsync("claude-desktop");

        Assert.Equal(JsonValueKind.Null, client.GetProperty("registered").ValueKind);
        Assert.Contains("not valid JSON", client.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Json_Codex_IsAskedThroughItsCommand()
    {
        _commands.Add("codex");
        _runner.Result = new(
            0,
            """{"name":"tia-portal","transport":{"type":"stdio","command":"C:\\a.exe","args":["--access-mode","full"],"env":null}}""",
            "WARNING: something else"
        );

        var client = await ReadClientAsync("codex");

        var command = Assert.Single(_runner.ExecutedCommands);
        Assert.Equal("/tools/codex.exe", command.ResolvedPath);
        Assert.Equal("mcp get tia-portal --json", string.Join(' ', command.Arguments));
        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("full", client.GetProperty("accessMode").GetString());
        Assert.Equal(@"C:\a.exe", client.GetProperty("serverPath").GetString());
    }

    [Fact]
    public async Task Json_CodexWithoutTheServer_IsNotRegistered()
    {
        _commands.Add("codex");

        var client = await ReadClientAsync("codex");

        Assert.True(client.GetProperty("found").GetBoolean());
        Assert.False(client.GetProperty("registered").GetBoolean());
    }

    [Fact]
    public async Task Json_CodexAnswerIsNotJson_IsUnknown()
    {
        _commands.Add("codex");
        _runner.Result = new(0, "tia-portal: enabled", "");

        var client = await ReadClientAsync("codex");

        Assert.Equal(JsonValueKind.Null, client.GetProperty("registered").ValueKind);
    }

    // `claude mcp get` starts the server to check it, so the file of the client is read instead.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Json_ClaudeCode_IsReadFromItsUserFile(bool ownConfigFolder)
    {
        _commands.Add("claude");
        var folder = _folders.UserProfile;
        if (ownConfigFolder)
        {
            folder = Path.Combine(_root, "own");
            _folders = _folders with { ClaudeConfigDir = folder };
        }

        WriteFile(Config("--access-mode", "full"), folder, ".claude.json");

        var client = await ReadClientAsync("claude-code");

        Assert.Empty(_runner.ExecutedCommands);
        Assert.Equal("Claude Code", client.GetProperty("name").GetString());
        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("full", client.GetProperty("accessMode").GetString());
    }

    [Theory]
    [InlineData("opencode", "opencode")]
    [InlineData("mimocode", "mimo")]
    public async Task Json_ClientThatCannotBeAsked_IsUnknown(string id, string command)
    {
        _commands.Add(command);

        var client = await ReadClientAsync(id);

        Assert.True(client.GetProperty("found").GetBoolean());
        Assert.Equal(JsonValueKind.Null, client.GetProperty("registered").ValueKind);
    }

    [Fact]
    public async Task Text_SaysTheStateOfEachClient()
    {
        _commands.Add("codex");
        _commands.Add("opencode");
        WriteFile(
            Config("--access-mode", "read-write"),
            _folders.AppData,
            "Claude",
            "claude_desktop_config.json"
        );

        Assert.Equal(0, await RunAsync());

        var lines = _output.ToString().Split(Environment.NewLine);
        Assert.Contains("claude-desktop  registered (read-write)", lines);
        Assert.Contains("codex           not registered", lines);
        Assert.Contains("opencode        unknown", lines);
        Assert.Contains("claude-code     client not found", lines);
    }

    [Fact]
    public async Task Help_ShowsUsage()
    {
        Assert.Equal(0, await RunAsync("--help"));
        Assert.Contains("tia-mcp clients", _output.ToString());
    }

    [Fact]
    public async Task UnknownArgument_IsRefused()
    {
        Assert.Equal(2, await RunAsync("codex"));
        Assert.Contains("'codex'", _error.ToString());
    }
}
