using System.Text.Json;
using System.Text.Json.Nodes;
using TiaMcpServer.Cli.Install;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

/// <summary><c>install</c> for the apps whose configuration file it edits itself.</summary>
public sealed class ConfigFileInstallTests : IDisposable
{
    private sealed class UnusedProcessRunner : INativeProcessRunner
    {
        public Task<NativeCommandResult> RunAsync(
            NativeCommand command,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException($"No command may run, got {command.Executable}.");
    }

    private const string ServerPath = @"C:\Users\Łukasz\tia mcp\TiaMcpServer.exe";

    private readonly string _root = Directory.CreateTempSubdirectory("tia-mcp-install-").FullName;
    private readonly UserFolders _folders;
    private readonly StringWriter _output = new();
    private readonly StringWriter _error = new();

    public ConfigFileInstallTests() =>
        _folders = new UserFolders(
            Path.Combine(_root, "profile"),
            Path.Combine(_root, "roaming"),
            Path.Combine(_root, "local"),
            CopilotHome: null
        );

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private Task<int> InstallAsync(params string[] args) =>
        InstallCommand.RunAsync(
            args,
            new UnusedProcessRunner(),
            _output,
            _error,
            _ => ServerPath,
            command => throw new InvalidOperationException($"No lookup expected, got {command}."),
            _folders
        );

    private string CreateClaudeDesktop() =>
        Path.Combine(
            Directory.CreateDirectory(Path.Combine(_folders.AppData, "Claude")).FullName,
            "claude_desktop_config.json"
        );

    private string CreateClaudeDesktopFromStore() =>
        Path.Combine(
            Directory
                .CreateDirectory(
                    Path.Combine(_folders.LocalAppData, "Claude-Data", "claude_pzs8sxrjxfjjc")
                )
                .FullName,
            "claude_desktop_config.json"
        );

    private static JsonNode ReadServer(string path) =>
        JsonNode.Parse(File.ReadAllText(path))!["mcpServers"]!["tia-portal"]!;

    [Fact]
    public async Task RunAsync_ClaudeDesktop_WritesEntryAndSaysWhatToDoNext()
    {
        var path = CreateClaudeDesktop();

        var exitCode = await InstallAsync("claude-desktop");

        Assert.Equal(0, exitCode);
        Assert.Equal(ServerPath, ReadServer(path)["command"]!.GetValue<string>());
        Assert.Equal("""["--access-mode","read-only"]""", ReadServer(path)["args"]!.ToJsonString());
        var text = _output.ToString();
        Assert.Contains("Successfully registered 'tia-portal' with Claude Desktop.", text);
        Assert.Contains(path, text);
        Assert.Contains("start it again", text);
        Assert.Empty(_error.ToString());
    }

    [Theory]
    [InlineData("copilot", "roaming/Code", "profile/.copilot/mcp-config.json")]
    [InlineData("antigravity", "profile/.gemini/config", "profile/.gemini/config/mcp_config.json")]
    public async Task RunAsync_OtherConfigFileClient_WritesEntry(
        string client,
        string installedFolder,
        string expectedFile
    )
    {
        Directory.CreateDirectory(Path.Combine(_root, installedFolder));

        var exitCode = await InstallAsync(client, "--name", "my-tia");

        Assert.Equal(0, exitCode);
        var config = JsonNode.Parse(File.ReadAllText(Path.Combine(_root, expectedFile)))!;
        Assert.Equal(ServerPath, config["mcpServers"]!["my-tia"]!["command"]!.GetValue<string>());
    }

    // MiMoCode merges its files and the .jsonc one wins, so an entry in a weaker file has no effect.
    [Fact]
    public async Task RunAsync_MiMoCode_ChangesTheStrongestFile()
    {
        var folder = Directory
            .CreateDirectory(Path.Combine(_folders.UserProfile, ".config", "mimocode"))
            .FullName;
        var weaker = Path.Combine(folder, "mimocode.json");
        var stronger = Path.Combine(folder, "mimocode.jsonc");
        File.WriteAllText(weaker, "{}");
        File.WriteAllText(
            stronger,
            """
            {"mcp":{"tia-portal":{"type":"local","command":["tia-mcp"],"enabled":false,
              "environment":{"TiaPortalLocation":"D:\\V21.1"}}}}
            """
        );

        Assert.Equal(0, await InstallAsync("mimo", "--json"));

        Assert.Equal("{}", File.ReadAllText(weaker));
        var server = JsonNode.Parse(File.ReadAllText(stronger))!["mcp"]!["tia-portal"]!;
        Assert.Equal(
            [ServerPath, "--access-mode", "read-only"],
            server["command"]!.AsArray().Select(part => part!.GetValue<string>())
        );
        Assert.True(server["enabled"]!.GetValue<bool>());
        Assert.Equal(@"D:\V21.1", server["environment"]!["TiaPortalLocation"]!.GetValue<string>());
        var result = JsonDocument.Parse(_output.ToString()).RootElement;
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("Restart MiMoCode.", result.GetProperty("nextStep").GetString());
    }

    [Fact]
    public async Task RunAsync_MiMoCodeFileWithComments_IsNotChanged()
    {
        const string content = "{ // mine\n}";
        var folder = Directory
            .CreateDirectory(Path.Combine(_folders.UserProfile, ".config", "mimocode"))
            .FullName;
        var path = Path.Combine(folder, "mimocode.jsonc");
        File.WriteAllText(path, content);

        Assert.Equal(9, await InstallAsync("mimocode"));

        Assert.Equal(content, File.ReadAllText(path));
        Assert.Contains("Change the entry by hand.", _error.ToString());
    }

    [Fact]
    public async Task RunAsync_SecondInstall_UpdatesEntryAndNamesBackup()
    {
        var path = CreateClaudeDesktop();
        await InstallAsync("claude-desktop");

        var exitCode = await InstallAsync(
            "claude-desktop",
            "--access-mode",
            "full",
            "--tia-project",
            @"C:\Projects\Line.ap21"
        );

        Assert.Equal(0, exitCode);
        Assert.Equal(
            ["--access-mode", "full", "--project", @"C:\Projects\Line.ap21"],
            ReadServer(path)["args"]!.AsArray().Select(argument => argument!.GetValue<string>())
        );
        var backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.bak"));
        Assert.Contains(backup, _output.ToString());
    }

    [Fact]
    public async Task RunAsync_Json_ReportsFilesAndBackups()
    {
        var path = CreateClaudeDesktop();
        File.WriteAllText(path, "{}");

        var exitCode = await InstallAsync("claude-desktop", "--json");

        Assert.Equal(0, exitCode);
        var result = JsonDocument.Parse(_output.ToString()).RootElement;
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal("ClaudeDesktop", result.GetProperty("client").GetString());
        Assert.Equal("tia-portal", result.GetProperty("serverName").GetString());
        Assert.Equal("read-only", result.GetProperty("accessMode").GetString());
        Assert.Equal(ServerPath, result.GetProperty("serverPath").GetString());
        var file = Assert.Single(result.GetProperty("configFiles").EnumerateArray());
        Assert.Equal(path, file.GetProperty("path").GetString());
        Assert.True(file.GetProperty("changed").GetBoolean());
        Assert.Equal("{}", File.ReadAllText(file.GetProperty("backup").GetString()!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_DryRun_ShowsFileAndEntryWithoutWriting(bool json)
    {
        var path = CreateClaudeDesktop();

        var exitCode = await InstallAsync(
            json ? ["claude-desktop", "--dry-run", "--json"] : ["claude-desktop", "--dry-run"]
        );

        Assert.Equal(0, exitCode);
        Assert.False(File.Exists(path));
        if (json)
        {
            var result = JsonDocument.Parse(_output.ToString()).RootElement;
            Assert.True(result.GetProperty("dryRun").GetBoolean());
            var file = Assert.Single(result.GetProperty("configFiles").EnumerateArray());
            Assert.Equal(path, file.GetProperty("path").GetString());
            Assert.True(file.GetProperty("changed").GetBoolean());
            Assert.Equal(
                ServerPath,
                result.GetProperty("entry").GetProperty("command").GetString()
            );
        }
        else
        {
            Assert.Contains("Dry run: no changes will be made.", _output.ToString());
            Assert.Contains(path, _output.ToString());
            Assert.Contains("--access-mode", _output.ToString());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_AppNotInstalled_ReturnsExitCode4(bool json)
    {
        var exitCode = await InstallAsync(json ? ["antigravity", "--json"] : ["antigravity"]);

        Assert.Equal(4, exitCode);
        if (json)
        {
            var result = JsonDocument.Parse(_output.ToString()).RootElement;
            Assert.Equal("client_not_found", result.GetProperty("errorCode").GetString());
        }
        else
        {
            Assert.Contains("Antigravity was not found", _error.ToString());
        }
    }

    // All files are read before the first one is written, so one bad file changes nothing at all.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_OneUnreadableFile_ReturnsExitCode9AndChangesNothing(bool json)
    {
        var good = CreateClaudeDesktop();
        var bad = CreateClaudeDesktopFromStore();
        File.WriteAllText(good, "{}");
        File.WriteAllText(bad, "{ not json");

        var exitCode = await InstallAsync(json ? ["claude-desktop", "--json"] : ["claude-desktop"]);

        Assert.Equal(9, exitCode);
        Assert.Equal("{}", File.ReadAllText(good));
        Assert.Equal("{ not json", File.ReadAllText(bad));
        if (json)
        {
            var result = JsonDocument.Parse(_output.ToString()).RootElement;
            Assert.False(result.GetProperty("success").GetBoolean());
            Assert.Equal("config_file_not_changed", result.GetProperty("errorCode").GetString());
            Assert.Contains(bad, result.GetProperty("message").GetString());
        }
        else
        {
            Assert.Contains(bad, _error.ToString());
        }
    }

    // A folder in place of the file makes the write itself fail, on every operating system.
    [Fact]
    public async Task RunAsync_WriteFails_ReturnsExitCode9AndNamesFilesAlreadyChanged()
    {
        var first = CreateClaudeDesktop();
        var second = CreateClaudeDesktopFromStore();
        Directory.CreateDirectory(second);

        var exitCode = await InstallAsync("claude-desktop");

        Assert.Equal(9, exitCode);
        Assert.NotNull(ReadServer(first));
        Assert.Contains(first, _error.ToString());
        Assert.Contains(second, _error.ToString());
    }

    [Fact]
    public async Task RunAsync_Help_ListsConfigFileClients()
    {
        await InstallAsync("--help");

        Assert.Contains("claude-desktop", _output.ToString());
        Assert.Contains("copilot", _output.ToString());
        Assert.Contains("antigravity", _output.ToString());
        Assert.Contains("9  ", _output.ToString());
    }
}
