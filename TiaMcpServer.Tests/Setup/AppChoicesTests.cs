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
        string? error = null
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
                new NativeProcessRunner(),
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

    // The window cannot answer the questions of MiMoCode, and OpenCode cannot be disconnected.
    [Fact]
    public void From_ShowsTheFiveAppsThatNeedNoTerminal() =>
        Assert.Equal(
            ["Claude Desktop", "GitHub Copilot in VS Code", "Antigravity", "Codex", "Claude Code"],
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

    // This happens when the user moves the folder, or installed the .NET tool before.
    [Fact]
    public void RegisteredWithAnotherCopy_SaysSo()
    {
        var app = App(registered: true, mode: "full", path: @"C:\Old\TiaMcpServer.exe");

        Assert.Equal(
            "connected to another copy of this program. Select Connect to use this one.",
            app.Status
        );
        Assert.True(app.CanDisconnect);
    }

    [Fact]
    public void UnreadableConfiguration_ShowsTheReason()
    {
        var app = App(registered: null, error: "It is not valid JSON. Line 1");

        Assert.Equal("its settings cannot be read. It is not valid JSON. Line 1", app.Status);
        Assert.True(app.CanConnect);
    }

    [Fact]
    public void StateUnknown_StillAllowsToConnect()
    {
        var app = App(registered: null);

        Assert.Equal("connection unknown", app.Status);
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
