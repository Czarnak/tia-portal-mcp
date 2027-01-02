using System.Text.Json.Nodes;
using TiaMcpServer.Cli.Install;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Cli;

public sealed class McpConfigFileTests : IDisposable
{
    private readonly string _directory = Directory
        .CreateTempSubdirectory("tia-mcp-config-")
        .FullName;

    private string ConfigPath => Path.Combine(_directory, "mcp_config.json");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static JsonObject Entry(string command = @"C:\tia\TiaMcpServer.exe") =>
        new() { ["command"] = command, ["args"] = new JsonArray("--access-mode", "read-only") };

    private JsonNode ReadConfig() => JsonNode.Parse(File.ReadAllText(ConfigPath))!;

    private string[] Backups() => Directory.GetFiles(_directory, "*.bak");

    [Fact]
    public void PlanSet_MissingFile_CreatesFolderAndEntry()
    {
        var path = Path.Combine(_directory, "new folder", "mcp_config.json");

        var backup = McpConfigFile
            .PlanSet(path, McpConfigFormat.Standard, "tia-portal", Entry())
            .Apply();

        var server = JsonNode.Parse(File.ReadAllText(path))!["mcpServers"]!["tia-portal"]!;
        Assert.Equal(@"C:\tia\TiaMcpServer.exe", server["command"]!.GetValue<string>());
        Assert.Equal("read-only", server["args"]![1]!.GetValue<string>());
        Assert.Null(backup);
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void PlanSet_ExistingFile_KeepsOtherServersAndSettings()
    {
        File.WriteAllText(
            ConfigPath,
            """{"theme":"dark","mcpServers":{"other":{"command":"npx","args":["x"]}}}"""
        );

        McpConfigFile.PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry()).Apply();

        var config = ReadConfig();
        Assert.Equal("dark", config["theme"]!.GetValue<string>());
        Assert.Equal("npx", config["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.NotNull(config["mcpServers"]!["tia-portal"]);
    }

    [Fact]
    public void PlanSet_ExistingFile_KeepsOriginalInBackup()
    {
        const string original = """{ "mcpServers": {  } }""";
        File.WriteAllText(ConfigPath, original);

        var backup = McpConfigFile
            .PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry())
            .Apply();

        Assert.Equal([backup!], Backups());
        Assert.Equal(original, File.ReadAllText(backup!));
    }

    // The guide tells V21.1 users to set TiaPortalLocation in env, so an update must not drop it.
    [Fact]
    public void PlanSet_ExistingEntry_UpdatesLaunchAndKeepsUserSettings()
    {
        File.WriteAllText(
            ConfigPath,
            """
            {"mcpServers":{"tia-portal":{"command":"tia-mcp","args":["--read-only"],
              "env":{"TiaPortalLocation":"D:\\Portal V21.1"},"tools":["plc_read"]}}}
            """
        );
        var entry = Entry();
        entry["tools"] = new JsonArray("*");

        McpConfigFile.PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", entry).Apply();

        var server = ReadConfig()["mcpServers"]!["tia-portal"]!;
        Assert.Equal(@"C:\tia\TiaMcpServer.exe", server["command"]!.GetValue<string>());
        Assert.Equal(2, server["args"]!.AsArray().Count);
        Assert.Equal(@"D:\Portal V21.1", server["env"]!["TiaPortalLocation"]!.GetValue<string>());
        Assert.Equal("plc_read", server["tools"]![0]!.GetValue<string>());
    }

    [Fact]
    public void PlanSet_ExistingRemoteEntry_IsReplacedCompletely()
    {
        File.WriteAllText(
            ConfigPath,
            """{"mcpServers":{"tia-portal":{"url":"http://localhost:1","headers":{}}}}"""
        );

        McpConfigFile.PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry()).Apply();

        Assert.True(JsonNode.DeepEquals(Entry(), ReadConfig()["mcpServers"]!["tia-portal"]));
    }

    [Fact]
    public void PlanSet_SameEntryAgain_ChangesNothing()
    {
        McpConfigFile.PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry()).Apply();

        var second = McpConfigFile.PlanSet(
            ConfigPath,
            McpConfigFormat.Standard,
            "tia-portal",
            Entry()
        );

        Assert.False(second.Changed);
        Assert.Null(second.Apply());
        Assert.Empty(Backups());
    }

    [Fact]
    public void PlanSet_WithoutApply_DoesNotTouchTheFile()
    {
        File.WriteAllText(ConfigPath, "{}");

        var edit = McpConfigFile.PlanSet(
            ConfigPath,
            McpConfigFormat.Standard,
            "tia-portal",
            Entry()
        );

        Assert.True(edit.Changed);
        Assert.Equal("{}", File.ReadAllText(ConfigPath));
        Assert.Empty(Backups());
    }

    // Antigravity creates the file empty before the first server is added.
    [Theory]
    [InlineData("")]
    [InlineData(" \r\n")]
    [InlineData("""{"mcpServers":null}""")]
    public void PlanSet_NoServersYet_AddsEntry(string content)
    {
        File.WriteAllText(ConfigPath, content);

        McpConfigFile.PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry()).Apply();

        Assert.NotNull(ReadConfig()["mcpServers"]!["tia-portal"]);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("""{"mcpServers":[]}""")]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("{} // a comment that rewriting would lose")]
    public void PlanSet_UnreadableConfiguration_IsRefusedAndLeftAlone(string content)
    {
        File.WriteAllText(ConfigPath, content);

        var error = Assert.Throws<McpConfigFileException>(() =>
            McpConfigFile.PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry())
        );

        Assert.Contains(ConfigPath, error.Message);
        Assert.Equal(content, File.ReadAllText(ConfigPath));
        Assert.Empty(Backups());
    }

    // Windows does not name the file in every such error, for example when another app locks it.
    [Fact]
    public void Apply_FileCannotBeReplaced_NamesItAndLeavesNoTemporaryFile()
    {
        var edit = McpConfigFile.PlanSet(
            ConfigPath,
            McpConfigFormat.Standard,
            "tia-portal",
            Entry()
        );
        Directory.CreateDirectory(ConfigPath);

        var error = Assert.Throws<McpConfigFileException>(() => edit.Apply());

        Assert.Contains(ConfigPath, error.Message);
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public void Apply_FolderCannotBeCreated_NamesTheFile()
    {
        var notAFolder = Path.Combine(_directory, ".copilot");
        File.WriteAllText(notAFolder, "");
        var path = Path.Combine(notAFolder, "mcp-config.json");

        var error = Assert.Throws<McpConfigFileException>(() =>
            McpConfigFile.PlanSet(path, McpConfigFormat.Standard, "tia-portal", Entry()).Apply()
        );

        Assert.Contains(path, error.Message);
    }

    [WindowsFact("mandatory file locks")]
    public void PlanSet_FileLockedByAnotherApp_NamesIt()
    {
        File.WriteAllText(ConfigPath, "{}");
        using var locked = File.Open(ConfigPath, FileMode.Open, FileAccess.Read, FileShare.None);

        var error = Assert.Throws<McpConfigFileException>(() =>
            McpConfigFile.PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry())
        );

        Assert.Contains(ConfigPath, error.Message);
    }

    [Fact]
    public void PlanSet_PolishUserName_StaysReadableAndHasNoByteOrderMark()
    {
        const string command = @"C:\Users\Łukasz Żółć\tia mcp\TiaMcpServer.exe";

        McpConfigFile
            .PlanSet(ConfigPath, McpConfigFormat.Standard, "tia-portal", Entry(command))
            .Apply();

        Assert.Contains("Łukasz Żółć", File.ReadAllText(ConfigPath));
        Assert.Equal((byte)'{', File.ReadAllBytes(ConfigPath)[0]);
        Assert.Equal(
            command,
            ReadConfig()["mcpServers"]!["tia-portal"]!["command"]!.GetValue<string>()
        );
    }

    [Fact]
    public void PlanRemove_ExistingEntry_RemovesOnlyThatEntry()
    {
        File.WriteAllText(
            ConfigPath,
            """{"theme":"dark","mcpServers":{"tia-portal":{"command":"a"},"other":{"command":"b"}}}"""
        );

        var backup = McpConfigFile
            .PlanRemove(ConfigPath, McpConfigFormat.Standard, "tia-portal")
            .Apply();

        var config = ReadConfig();
        Assert.Null(config["mcpServers"]!["tia-portal"]);
        Assert.Equal("b", config["mcpServers"]!["other"]!["command"]!.GetValue<string>());
        Assert.Equal("dark", config["theme"]!.GetValue<string>());
        Assert.Contains("tia-portal", File.ReadAllText(backup!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"mcpServers":{"other":{}}}""")]
    public void PlanRemove_NotRegistered_ChangesNothing(string? content)
    {
        if (content is not null)
        {
            File.WriteAllText(ConfigPath, content);
        }

        var edit = McpConfigFile.PlanRemove(ConfigPath, McpConfigFormat.Standard, "tia-portal");

        Assert.False(edit.Changed);
        Assert.Null(edit.Apply());
        Assert.Equal(content is not null, File.Exists(ConfigPath));
    }
}
