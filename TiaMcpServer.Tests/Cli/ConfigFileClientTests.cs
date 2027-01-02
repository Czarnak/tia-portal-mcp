using System.Text.Json.Nodes;
using TiaMcpServer.Cli.Install;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

public sealed class ConfigFileClientTests : IDisposable
{
    private const string ClaudePackage = "Claude_pzs8sxrjxfjjc";

    private readonly string _root = Directory.CreateTempSubdirectory("tia-mcp-clients-").FullName;
    private readonly UserFolders _folders;

    public ConfigFileClientTests() =>
        _folders = new UserFolders(
            Path.Combine(_root, "profile"),
            Path.Combine(_root, "roaming"),
            Path.Combine(_root, "local"),
            CopilotHome: null
        );

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static ConfigFileClient Client(ClientKind client) => ConfigFileClients.Find(client)!;

    private static string CreateFolder(params string[] parts) =>
        Directory.CreateDirectory(Path.Combine(parts)).FullName;

    [Theory]
    [InlineData(ClientKind.ClaudeCode)]
    [InlineData(ClientKind.Codex)]
    [InlineData(ClientKind.OpenCode)]
    [InlineData(ClientKind.MiMoCode)]
    public void Find_ClientWithItsOwnCommand_ReturnsNull(ClientKind client) =>
        Assert.Null(ConfigFileClients.Find(client));

    [Theory]
    [InlineData(ClientKind.ClaudeDesktop)]
    [InlineData(ClientKind.Copilot)]
    [InlineData(ClientKind.Antigravity)]
    public void FindConfigFiles_AppNotInstalled_ReturnsNone(ClientKind client) =>
        Assert.Empty(Client(client).FindConfigFiles(_folders));

    // Which folder Claude Desktop reads depends on how it was installed, so all of them count.
    [Fact]
    public void ClaudeDesktop_FindConfigFiles_ReturnsEveryExistingFolder()
    {
        var classic = CreateFolder(_folders.AppData, "Claude");
        var store = CreateFolder(
            _folders.LocalAppData,
            "Packages",
            ClaudePackage,
            "LocalCache",
            "Roaming",
            "Claude"
        );
        var data = CreateFolder(
            _folders.LocalAppData,
            "Claude-Data",
            ClaudePackage.ToLowerInvariant()
        );

        var files = Client(ClientKind.ClaudeDesktop).FindConfigFiles(_folders);

        Assert.Equal(
            new[] { classic, store, data }.Select(folder =>
                Path.Combine(folder, "claude_desktop_config.json")
            ),
            files
        );
    }

    [Fact]
    public void ClaudeDesktop_FindConfigFiles_SkipsFoldersThatDoNotExist()
    {
        var classic = CreateFolder(_folders.AppData, "Claude");

        var files = Client(ClientKind.ClaudeDesktop).FindConfigFiles(_folders);

        Assert.Equal([Path.Combine(classic, "claude_desktop_config.json")], files);
    }

    // A user who has only VS Code may not have the Copilot folder yet.
    [Theory]
    [InlineData("roaming", "Code")]
    [InlineData("roaming", "Code - Insiders")]
    [InlineData("profile", ".copilot")]
    public void Copilot_FindConfigFiles_ReturnsUserFile(string root, string folder)
    {
        CreateFolder(_root, root, folder);

        var files = Client(ClientKind.Copilot).FindConfigFiles(_folders);

        Assert.Equal([Path.Combine(_folders.UserProfile, ".copilot", "mcp-config.json")], files);
    }

    [Fact]
    public void Copilot_FindConfigFiles_HonorsCopilotHome()
    {
        var home = CreateFolder(_root, "copilot home");

        var files = Client(ClientKind.Copilot)
            .FindConfigFiles(_folders with { CopilotHome = home });

        Assert.Equal([Path.Combine(home, "mcp-config.json")], files);
    }

    [Theory]
    [InlineData("roaming", "Antigravity")]
    [InlineData("profile", ".gemini/config")]
    [InlineData("profile", ".gemini/antigravity")]
    public void Antigravity_FindConfigFiles_ReturnsCurrentLocation(string root, string folder)
    {
        CreateFolder(_root, root, folder);

        var files = Client(ClientKind.Antigravity).FindConfigFiles(_folders);

        Assert.Equal(
            [Path.Combine(_folders.UserProfile, ".gemini", "config", "mcp_config.json")],
            files
        );
    }

    [Fact]
    public void Antigravity_FindConfigFiles_IncludesOlderFileInUse()
    {
        var older = CreateFolder(_folders.UserProfile, ".gemini", "antigravity");
        File.WriteAllText(Path.Combine(older, "mcp_config.json"), "{}");

        var files = Client(ClientKind.Antigravity).FindConfigFiles(_folders);

        Assert.Equal(
            [
                Path.Combine(_folders.UserProfile, ".gemini", "config", "mcp_config.json"),
                Path.Combine(older, "mcp_config.json"),
            ],
            files
        );
    }

    [Theory]
    [InlineData(
        ClientKind.ClaudeDesktop,
        """{"command":"server.exe","args":["--access-mode","full"]}"""
    )]
    [InlineData(
        ClientKind.Antigravity,
        """{"command":"server.exe","args":["--access-mode","full"]}"""
    )]
    [InlineData(
        ClientKind.Copilot,
        """{"type":"local","command":"server.exe","args":["--access-mode","full"],"tools":["*"]}"""
    )]
    public void BuildEntry_ReturnsTheFormatOfTheApp(ClientKind client, string expected)
    {
        var spec = new McpLaunchSpec("tia-portal", "server.exe", ["--access-mode", "full"]);

        var entry = Client(client).BuildEntry(spec);

        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expected), entry),
            $"Got {entry.ToJsonString()}"
        );
    }

    [Theory]
    [InlineData("claude-desktop", ClientKind.ClaudeDesktop)]
    [InlineData("copilot", ClientKind.Copilot)]
    [InlineData("github-copilot", ClientKind.Copilot)]
    [InlineData("Antigravity", ClientKind.Antigravity)]
    public void MapToClientKind_ConfigFileClients_ReturnsExpected(
        string alias,
        ClientKind expected
    ) => Assert.Equal(expected, ClientAliasResolver.MapToClientKind(alias));
}
