using TiaMcpServer.Cli;
using TiaMcpServer.Cli.Install;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class AppChoicesTests
{
    private const string OwnPath = @"C:\Tools\Łukasz\TiaMcpServer.exe";

    private static AppChoice App(
        bool found = true,
        bool? registered = false,
        string? mode = null,
        string? path = OwnPath,
        string? project = null,
        string? error = null,
        string? name = "tia-portal",
        string? limit = null
    ) =>
        new(
            new ClientState
            {
                Id = "codex",
                Name = "Codex",
                Found = found,
                Registered = registered,
                AccessMode = mode,
                ServerPath = path,
                TiaProject = project,
                Error = error,
                ServerName = registered == true ? name : null,
                Limit = limit,
            },
            OwnPath
        );

    private static ClientsReply ReadRealList()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var output = new StringWriter();
        var exitCode = ClientsCommand
            .RunAsync(
                ["--json"],
                output,
                TextWriter.Null,
                command => new(false, command, null, ExecutableKind.Native, "not found"),
                new UserFolders(root, root, root, CopilotHome: null)
            )
            .GetAwaiter()
            .GetResult();
        Assert.Equal(0, exitCode);
        return ServerReply.Parse<ClientsReply>(output.ToString())!;
    }

    [Fact]
    public void From_ShowsEveryAppOfInstall() =>
        Assert.Equal(
            [
                "Claude Desktop",
                "GitHub Copilot in VS Code",
                "Antigravity",
                "Codex",
                "Claude Code",
                "OpenCode",
                "MiMoCode",
            ],
            AppChoices.From(ReadRealList(), OwnPath).Select(app => app.State.Name)
        );

    [Fact]
    public void AccessChoices_AreTheModesOfTheServerFromLeastToMost() =>
        Assert.Equal(
            new[] { McpAccessMode.ReadOnly, McpAccessMode.ReadWrite, McpAccessMode.Full }.Select(
                McpAccessModeNames.ToName
            ),
            AccessChoice.All.Select(choice => choice.Mode)
        );

    [Fact]
    public void AppNotFound_CannotBeConnected()
    {
        var app = App(found: false);

        Assert.Equal("not found on this computer", app.Status);
        Assert.False(app.CanConnect);
        Assert.False(app.CanDisconnect);
    }

    [Fact]
    public void AppNotRegistered_CanOnlyBeConnected()
    {
        var app = App();

        Assert.Equal("not connected", app.Status);
        Assert.True(app.CanConnect);
        Assert.False(app.CanDisconnect);
    }

    [Theory]
    [InlineData("read-only", "connected: only read")]
    [InlineData("read-write", "connected: read and edit, asks first")]
    [InlineData("full", "connected: read and edit, without asking")]
    [InlineData(null, "connected")]
    public void RegisteredApp_SaysWhatTheAiMayDo(string? mode, string expected)
    {
        var app = App(registered: true, mode: mode, path: OwnPath.ToUpperInvariant());

        Assert.Equal(expected, app.Status);
        Assert.True(app.CanConnect);
        Assert.True(app.CanDisconnect);
    }

    // The app is connected, and the user must see that first. Which copy it starts comes second.
    [Theory]
    [InlineData("tia-mcp")]
    [InlineData(@"C:\Users\Łukasz\.dotnet\tools\tia-mcp.exe")]
    public void RegisteredThroughTheDotNetTool_IsConnected(string path)
    {
        var app = App(registered: true, mode: "full", path: path);

        Assert.Equal("connected through the .NET tool: read and edit, without asking", app.Status);
        Assert.True(app.CanDisconnect);
    }

    // This happens when the user moves the folder.
    [Fact]
    public void RegisteredWithAnotherCopy_SaysSo()
    {
        var app = App(registered: true, mode: "read-only", path: @"C:\Old\TiaMcpServer.exe");

        Assert.Equal("connected to another copy: only read", app.Status);
        Assert.True(app.CanDisconnect);
    }

    [Fact]
    public void FirstText_SaysThatConnectReplacesAnotherCopy()
    {
        var replaced = "start another copy of this program. Connect changes them to this one.";

        Assert.Contains(
            replaced,
            AppChoices.DescribeFirstStep([App(), App(registered: true, path: "tia-mcp")])
        );
        Assert.DoesNotContain(
            replaced,
            AppChoices.DescribeFirstStep([App(), App(registered: true)])
        );
    }

    [Fact]
    public void RegisteredInSomeFiles_AsksToConnectAgain()
    {
        var app = App(registered: true, mode: "read-only", limit: "some-files");

        Assert.Equal(
            "connected: only read. Not in all its settings files, select Connect to repair it.",
            app.Status
        );
        Assert.True(app.CanDisconnect);
    }

    // `claude mcp remove` needs the folder, which the window does not know.
    [Fact]
    public void RegisteredForOneFolder_CanOnlyBeConnected()
    {
        var app = App(registered: true, mode: "full", path: "tia-mcp", limit: "one-folder");

        Assert.Equal(
            "connected only in single folders. Select Connect to use it everywhere.",
            app.Status
        );
        Assert.True(app.CanConnect);
        Assert.False(app.CanDisconnect);
    }

    [Fact]
    public void RegisteredAppWithoutItsProgram_IsConnectedButCannotBeChanged()
    {
        var app = App(found: false, registered: true, mode: "read-only");

        Assert.Equal(
            "connected: only read. It cannot be changed here, because its own program was not found.",
            app.Status
        );
        Assert.False(app.CanConnect);
        Assert.False(app.CanDisconnect);
    }

    [Fact]
    public void UnreadableConfiguration_ShowsTheReason()
    {
        var app = App(registered: null, error: "It is not valid JSON. Line 1");

        Assert.Equal("its settings cannot be read", app.Status);
        Assert.Equal("its settings cannot be read. It is not valid JSON. Line 1", app.Message);
        Assert.True(app.CanConnect);
    }

    [Theory]
    [InlineData("read-write", null)]
    [InlineData("full", @"C:\My Projects\Line.ap21")]
    public void ConnectArguments_AreAcceptedByInstall(string mode, string? project)
    {
        var options = InstallCliParser.Parse(
            App(registered: true, project: project).ConnectArguments(mode)[1..]
        );

        Assert.True(options.Valid, options.ParseError);
        Assert.Equal(ClientKind.Codex, options.Client);
        Assert.Equal(mode, options.AccessMode);
        Assert.Equal(project, options.TiaProject);
        Assert.True(options.Json);
    }

    [Fact]
    public void Arguments_NameTheCommandFirst()
    {
        Assert.Equal("install", App().ConnectArguments("full")[0]);
        Assert.Equal("uninstall", App().DisconnectArguments()[0]);
    }

    [Fact]
    public void DisconnectArguments_AreAcceptedByUninstall()
    {
        var options = InstallCliParser.ParseUninstall(App().DisconnectArguments()[1..]);

        Assert.True(options.Valid, options.ParseError);
        Assert.Equal(ClientKind.Codex, options.Client);
        Assert.True(options.Json);
    }

    // Without the name, Connect would add a second entry, and Disconnect would find none.
    [Fact]
    public void EntryWithAnotherName_IsTheOneThatChanges()
    {
        var app = App(registered: true, path: "tia-mcp", name: "Meine Anlage");

        Assert.Equal(
            "Meine Anlage",
            InstallCliParser.Parse(app.ConnectArguments("full")[1..]).ServerName
        );
        Assert.Equal(
            "Meine Anlage",
            InstallCliParser.ParseUninstall(app.DisconnectArguments()[1..]).ServerName
        );
        Assert.DoesNotContain("Anlage", app.Status);
    }

    // The entry of a folder stays, and the new one for every folder gets the usual name.
    [Fact]
    public void EntryOfOneFolder_IsNotTheOneThatConnects()
    {
        var app = App(registered: true, name: "mine", limit: "one-folder");

        Assert.Equal(
            "tia-portal",
            InstallCliParser.Parse(app.ConnectArguments("full")[1..]).ServerName
        );
    }

    [Fact]
    public void FirstStart_TicksEveryAppThatWasFound()
    {
        AppChoice[] apps = [App(), App(found: false)];

        Assert.Equal([true, false], apps.Select(app => AppChoices.IsTickedAtStart(app, apps)));
    }

    // A later visit is usually about the access mode of the apps that are connected already.
    [Fact]
    public void LaterStart_TicksOnlyConnectedApps()
    {
        AppChoice[] apps = [App(), App(registered: true, mode: "full")];

        Assert.Equal([false, true], apps.Select(app => AppChoices.IsTickedAtStart(app, apps)));
    }

    [Fact]
    public void AccessModeAtStart_IsTheOneInUse()
    {
        Assert.Equal("read-only", AppChoices.AccessModeAtStart([App()]));
        Assert.Equal(
            "full",
            AppChoices.AccessModeAtStart([App(), App(registered: true, mode: "full")])
        );
    }

    // Connect gives one mode to every ticked app, so a guess must not raise any of them.
    [Fact]
    public void AccessModeAtStart_WithDifferentModes_IsReadOnly() =>
        Assert.Equal(
            "read-only",
            AppChoices.AccessModeAtStart([
                App(registered: true, mode: "full"),
                App(registered: true, mode: "read-write"),
            ])
        );
}
