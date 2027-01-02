using System.Text.Json;
using TiaMcpServer.Cli.Install;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

public sealed class ClientsCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("tia-mcp-list-").FullName;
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

    // Claude Desktop reads one of its folders and does not say which. The entry may have been made by
    // hand in the right one, so the connection is reported, together with the gap.
    [Fact]
    public async Task Json_OneConfigFileWithoutTheEntry_IsRegisteredInSomeFiles()
    {
        WriteFile(
            Config("--access-mode", "full"),
            _folders.LocalAppData,
            "Claude-Data",
            "claude_pzs8sxrjxfjjc",
            "claude_desktop_config.json"
        );
        Directory.CreateDirectory(Path.Combine(_folders.AppData, "Claude"));

        var client = await ReadClientAsync("claude-desktop");

        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("full", client.GetProperty("accessMode").GetString());
        Assert.Equal("some-files", client.GetProperty("limit").GetString());
    }

    [Fact]
    public async Task Json_UnreadableConfigFile_ReportsTheErrorAndOtherClients()
    {
        WriteFile("// mine", _folders.AppData, "Claude", "claude_desktop_config.json");

        var client = await ReadClientAsync("claude-desktop");

        Assert.Equal(JsonValueKind.Null, client.GetProperty("registered").ValueKind);
        Assert.Contains("not valid JSON", client.GetProperty("error").GetString());
    }

    // This is the entry of a user whose Codex was connected with the .NET tool. The command of Codex
    // is not used, because it also fails for reasons that have nothing to do with the entry.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Json_Codex_IsReadFromItsUserFile(bool ownConfigFolder)
    {
        _commands.Add("codex");
        var folder = Path.Combine(_folders.UserProfile, ".codex");
        if (ownConfigFolder)
        {
            folder = Path.Combine(_root, "own");
            _folders = _folders with { CodexHome = folder };
        }

        WriteFile(
            """
            model = "a-model-of-tomorrow"

            [mcp_servers.tia-portal]
            enabled = true
            command = "tia-mcp"
            args = ["--access-mode", "full"]
            """,
            folder,
            "config.toml"
        );

        var client = await ReadClientAsync("codex");

        Assert.Equal("Codex", client.GetProperty("name").GetString());
        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("full", client.GetProperty("accessMode").GetString());
        Assert.Equal("tia-mcp", client.GetProperty("serverPath").GetString());
        Assert.Equal("tia-portal", client.GetProperty("serverName").GetString());
        Assert.Equal(JsonValueKind.Null, client.GetProperty("limit").ValueKind);
    }

    [Theory]
    [InlineData(
        "[mcp_servers.tia-portal]\ncommand = 'C:\\a b\\a.exe'\nenv = { TIA_MCP_ACCESS_MODE = \"full\" }"
    )]
    [InlineData(
        "[mcp_servers.tia-portal]\ncommand = 'C:\\a b\\a.exe'\n[mcp_servers.tia-portal.env]\nTIA_MCP_ACCESS_MODE = \"full\""
    )]
    [InlineData(
        "mcp_servers.\"tia-portal\" = { command = \"C:\\\\a b\\\\a.exe\", args = [\n \"--access-mode\", # mine\n \"full\",\n] }"
    )]
    public async Task Json_Codex_UnderstandsEveryWayToWriteTheEntry(string toml)
    {
        _commands.Add("codex");
        WriteFile(toml, _folders.UserProfile, ".codex", "config.toml");

        var client = await ReadClientAsync("codex");

        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("full", client.GetProperty("accessMode").GetString());
        Assert.Equal(@"C:\a b\a.exe", client.GetProperty("serverPath").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mcp_servers = 5")]
    [InlineData("[mcp_servers.other]\ncommand = \"npx\"")]
    public async Task Json_CodexWithoutTheServer_IsNotRegistered(string? toml)
    {
        _commands.Add("codex");
        if (toml is not null)
        {
            WriteFile(toml, _folders.UserProfile, ".codex", "config.toml");
        }

        var client = await ReadClientAsync("codex");

        Assert.True(client.GetProperty("found").GetBoolean());
        Assert.False(client.GetProperty("registered").GetBoolean());
    }

    [Fact]
    public async Task Json_UnreadableCodexFile_IsUnknownWithTheReason()
    {
        _commands.Add("codex");
        WriteFile("[mcp_servers.tia-portal", _folders.UserProfile, ".codex", "config.toml");

        var client = await ReadClientAsync("codex");

        Assert.Equal(JsonValueKind.Null, client.GetProperty("registered").ValueKind);
        Assert.Contains("not valid TOML", client.GetProperty("error").GetString());
    }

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

        Assert.Equal("Claude Code", client.GetProperty("name").GetString());
        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("full", client.GetProperty("accessMode").GetString());
    }

    // `claude mcp add` without --scope makes an entry that applies to the current folder only.
    [Fact]
    public async Task Json_ClaudeCodeEntryOfOneFolder_IsReportedWithItsLimit()
    {
        _commands.Add("claude");
        WriteFile(
            """
            {"mcpServers":{"other":{"command":"npx"}},"projects":{
              "C:/empty":{"allowedTools":[]},
              "C:/line":{"mcpServers":{"tia-portal":{"command":"tia-mcp","args":["--access-mode","full"]}}}}}
            """,
            _folders.UserProfile,
            ".claude.json"
        );

        var client = await ReadClientAsync("claude-code");

        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("full", client.GetProperty("accessMode").GetString());
        Assert.Equal("one-folder", client.GetProperty("limit").GetString());
    }

    [Fact]
    public async Task Json_ClaudeCodeEntryOfTheUser_WinsOverTheOneOfAFolder()
    {
        _commands.Add("claude");
        WriteFile(
            """
            {"projects":{"C:/line":{"mcpServers":{"tia-portal":{"command":"a"}}}},
             "mcpServers":{"my-tia":{"command":"tia-mcp"}}}
            """,
            _folders.UserProfile,
            ".claude.json"
        );

        var client = await ReadClientAsync("claude-code");

        Assert.Equal("my-tia", client.GetProperty("serverName").GetString());
        Assert.Equal(JsonValueKind.Null, client.GetProperty("limit").ValueKind);
    }

    // The app works with the entry, also when its command-line program is not on PATH.
    [Fact]
    public async Task Json_RegisteredClientWithoutItsProgram_IsStillRegistered()
    {
        WriteFile(Config(), _folders.UserProfile, ".claude.json");

        var client = await ReadClientAsync("claude-code");

        Assert.False(client.GetProperty("found").GetBoolean());
        Assert.True(client.GetProperty("registered").GetBoolean());
    }

    [Theory]
    [InlineData("""{"command":"C:\\x\\TiaMcpServer.exe"}""", @"C:\x\TiaMcpServer.exe")]
    [InlineData(
        """{"command":"/home/me/.dotnet/tools/tia-mcp"}""",
        "/home/me/.dotnet/tools/tia-mcp"
    )]
    [InlineData("""{"command":"cmd","args":["/c","TIA-MCP.cmd"]}""", "TIA-MCP.cmd")]
    [InlineData("""{"command":"dnx","args":["TiaMcpServer","--yes"]}""", "TiaMcpServer")]
    [InlineData(
        """{"command":"C:\\Program Files\\dotnet\\dotnet.exe","args":["C:\\x\\TiaMcpServer.dll"]}""",
        @"C:\x\TiaMcpServer.dll"
    )]
    public async Task Json_EntryWithAnotherName_IsRecognisedByItsProgram(
        string entry,
        string expectedPath
    )
    {
        WriteFile(
            $$$"""{"mcpServers":{"first":{"command":"npx"},"Meine Anlage":{{{entry}}}}}""",
            _folders.AppData,
            "Claude",
            "claude_desktop_config.json"
        );

        var client = await ReadClientAsync("claude-desktop");

        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("Meine Anlage", client.GetProperty("serverName").GetString());
        Assert.Equal(expectedPath, client.GetProperty("serverPath").GetString());
    }

    [Theory]
    [InlineData("""{"command":"npx","args":["server-filesystem","C:\\work\\tia-mcp"]}""")]
    [InlineData("""{"command":"C:\\tia-mcp\\other.exe"}""")]
    [InlineData("""{"url":"https://example.com/tia-mcp"}""")]
    [InlineData("5")]
    public async Task Json_OtherServer_IsNotTakenForThisOne(string entry)
    {
        WriteFile(
            $$$"""{"mcpServers":{"other":{{{entry}}}}}""",
            _folders.AppData,
            "Claude",
            "claude_desktop_config.json"
        );

        var client = await ReadClientAsync("claude-desktop");

        Assert.False(client.GetProperty("registered").GetBoolean());
    }

    // `install` and the window use this name when none is given.
    [Fact]
    public async Task Json_SeveralEntries_PrefersTheUsualName()
    {
        WriteFile(
            """{"mcpServers":{"mine":{"command":"tia-mcp"},"tia-portal":{"command":"b"}}}""",
            _folders.AppData,
            "Claude",
            "claude_desktop_config.json"
        );

        var client = await ReadClientAsync("claude-desktop");

        Assert.Equal("tia-portal", client.GetProperty("serverName").GetString());
    }

    // Both apps accept comments, and keep the program and its arguments in one list.
    [Theory]
    [InlineData("opencode", "opencode.json")]
    [InlineData("opencode", "opencode.jsonc")]
    [InlineData("opencode", "config.json")]
    [InlineData("mimocode", "mimocode.json")]
    [InlineData("mimocode", "mimocode.jsonc")]
    [InlineData("mimocode", "config.json")]
    public async Task Json_OpenCodeFamily_IsReadFromItsUserFile(string id, string file)
    {
        _commands.Add("opencode");
        WriteFile(
            """
            {
              // mine
              "mcp": {
                "tia-portal": {
                  "type": "local",
                  "command": ["C:\\a b\\TiaMcpServer.exe", "--project", "C:\\P\\Line.ap21"],
                  "environment": { "TIA_MCP_ACCESS_MODE": "read-write" },
                },
              },
            }
            """,
            _folders.UserProfile,
            ".config",
            id,
            file
        );

        var client = await ReadClientAsync(id);

        Assert.True(client.GetProperty("found").GetBoolean());
        Assert.True(client.GetProperty("registered").GetBoolean());
        Assert.Equal("read-write", client.GetProperty("accessMode").GetString());
        Assert.Equal(@"C:\P\Line.ap21", client.GetProperty("tiaProject").GetString());
        Assert.Equal(@"C:\a b\TiaMcpServer.exe", client.GetProperty("serverPath").GetString());
    }

    // These apps merge their files, so one entry is enough, and the later file wins.
    [Fact]
    public async Task Json_OpenCodeWithSeveralFiles_ReportsTheStrongestEntry()
    {
        _commands.Add("opencode");
        var folder = Path.Combine(_folders.UserProfile, ".config", "opencode");
        WriteFile("""{"mcp":{"tia-portal":{"command":["weak"]}}}""", folder, "config.json");
        WriteFile("""{"mcp":{"tia-portal":{"command":["strong"]}}}""", folder, "opencode.json");
        WriteFile("{}", folder, "opencode.jsonc");

        var client = await ReadClientAsync("opencode");

        Assert.Equal("strong", client.GetProperty("serverPath").GetString());
        Assert.Equal(JsonValueKind.Null, client.GetProperty("limit").ValueKind);
    }

    [Fact]
    public async Task Json_OwnConfigFolderOfTheUser_IsUsed()
    {
        _folders = _folders with { XdgConfigHome = Path.Combine(_root, "xdg") };
        WriteFile(
            """{"mcp":{"tia-portal":{"command":["a"]}}}""",
            _folders.XdgConfigHome!,
            "mimocode",
            "mimocode.json"
        );

        var client = await ReadClientAsync("mimocode");

        Assert.True(client.GetProperty("registered").GetBoolean());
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

        WriteFile(
            """{"mcpServers":{"mine":{"command":"tia-mcp"}}}""",
            _folders.UserProfile,
            ".gemini",
            "antigravity",
            "mcp_config.json"
        );

        Assert.Equal(0, await RunAsync());

        var lines = _output.ToString().Split(Environment.NewLine);
        Assert.Contains("claude-desktop  registered (read-write)", lines);
        Assert.Contains("codex           not registered", lines);
        Assert.Contains("opencode        not registered", lines);
        Assert.Contains("claude-code     client not found", lines);
        Assert.Contains(
            "antigravity     registered as 'mine' (read-only), only in some of its files",
            lines
        );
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
