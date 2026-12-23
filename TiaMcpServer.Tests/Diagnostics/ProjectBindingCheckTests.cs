using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Diagnostics;
using TiaMcpServer.Diagnostics.Checks;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

public class ProjectBindingCheckTests
{
    private const string ProjectPath = @"C:\Projects\Line.ap21";

    [Fact]
    public void CliExistingAbsoluteAp21Path_ReturnsWarningUntilLiveBindingIsVerified()
    {
        var env = new FakeEnvironmentVariableService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddFile(ProjectPath);
        var check = new ProjectBindingCheck(env, fileSystem, ProjectPath, McpAccessMode.ReadOnly);

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Contains("--project", result.Message);
        Assert.Contains(ProjectPath, result.Message);
        Assert.Contains("did not attach", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bool.FalseString, result.Evidence!["liveProjectMatchChecked"]);
    }

    [Fact]
    public void ExistingEnvironmentPath_ReturnsWarningUntilLiveBindingIsVerified()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TIA_MCP_PROJECT_PATH", ProjectPath);
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddFile(ProjectPath);
        var check = new ProjectBindingCheck(env, fileSystem, null, McpAccessMode.ReadOnly);

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Contains("TIA_MCP_PROJECT_PATH", result.Message);
    }

    [Fact]
    public void NoBinding_ReadOnly_ReturnsWarning()
    {
        var env = new FakeEnvironmentVariableService();
        var check = new ProjectBindingCheck(
            env,
            new FakeFileSystemService(),
            null,
            McpAccessMode.ReadOnly
        );

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Equal(
            "No project binding is configured. Project tools fail until bind_project binds an already-open project.",
            result.Message
        );
        Assert.NotNull(result.Remediation);
        Assert.Contains("bind_project", result.Remediation);
    }

    [Theory]
    [InlineData(McpAccessMode.ReadWrite, "Read-write")]
    [InlineData(McpAccessMode.Full, "Full")]
    public void Doctor_WritableWithoutProject_Warning(McpAccessMode mode, string label)
    {
        var env = new FakeEnvironmentVariableService();
        var check = new ProjectBindingCheck(env, new FakeFileSystemService(), null, mode);

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Contains(label, result.Message);
        Assert.Contains("bind_project", result.Remediation);
        Assert.Contains("--project", result.Remediation);
        Assert.True(
            result.Remediation!.IndexOf("bind_project", StringComparison.Ordinal)
                < result.Remediation.IndexOf("--project", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void CliPathTakesPrecedence()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TIA_MCP_PROJECT_PATH", @"C:\Other.ap21");
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddFile(ProjectPath);
        var check = new ProjectBindingCheck(env, fileSystem, ProjectPath, McpAccessMode.ReadOnly);

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Contains("--project", result.Message);
        Assert.DoesNotContain("TIA_MCP_PROJECT_PATH", result.Message);
    }

    [Fact]
    public void WhitespaceCliPath_TreatedAsUnboundReadOnlyWarning()
    {
        var env = new FakeEnvironmentVariableService();
        var check = new ProjectBindingCheck(
            env,
            new FakeFileSystemService(),
            "   ",
            McpAccessMode.ReadOnly
        );

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Contains("No project binding", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingProjectFile_ReturnsFailed()
    {
        var env = new FakeEnvironmentVariableService();
        var check = new ProjectBindingCheck(
            env,
            new FakeFileSystemService(),
            ProjectPath,
            McpAccessMode.ReadOnly
        );

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("does not exist", result.Message);
    }

    [Fact]
    public void RelativeProjectPath_ReturnsFailedBeforeFileSystemProbe()
    {
        var env = new FakeEnvironmentVariableService();
        var check = new ProjectBindingCheck(
            env,
            new FakeFileSystemService(),
            @"Projects\Line.ap21",
            McpAccessMode.ReadOnly
        );

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("not an absolute path", result.Message);
    }

    [Theory]
    [InlineData(@"C:\Projects\Line.ap21")]
    [InlineData(@"C:\Projects\Line.ap21_1")]
    [InlineData(@"C:\Projects\Local.amc21")]
    [InlineData(@"C:\Projects\Local.amc21_1")]
    public void EveryPathThatStartupAccepts_IsNotAFailure(string path)
    {
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddFile(path);
        var check = new ProjectBindingCheck(
            new FakeEnvironmentVariableService(),
            fileSystem,
            path,
            McpAccessMode.ReadOnly
        );

        var result = check.Run();

        Assert.Null(TiaMcpServer.Cli.ConfiguredProjectPath.Validate(path));
        Assert.Equal(DiagnosticStatus.Warning, result.Status);
        Assert.Contains("points to an existing project file", result.Message);
    }

    [Theory]
    [InlineData(@"C:\Projects\Line.zap21")]
    [InlineData(@"C:\Projects\Line.als21_1")]
    [InlineData(@"C:\Projects\Line.ap20")]
    [InlineData(@"C:\Projects\Line.ap21_2")]
    public void UnsupportedFileBinding_ReturnsFailed(string path)
    {
        var env = new FakeEnvironmentVariableService();
        var check = new ProjectBindingCheck(
            env,
            new FakeFileSystemService(),
            path,
            McpAccessMode.ReadOnly
        );

        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("is not a supported TIA Portal project file", result.Message);
    }

    [Fact]
    public void HasConfiguredBinding_UsesCliOrEnvironmentWithoutClaimingValidity()
    {
        var env = new FakeEnvironmentVariableService();

        Assert.False(ProjectBindingCheck.HasConfiguredBinding(env, null));
        Assert.True(ProjectBindingCheck.HasConfiguredBinding(env, ProjectPath));

        env.Set("TIA_MCP_PROJECT_PATH", ProjectPath);
        Assert.True(ProjectBindingCheck.HasConfiguredBinding(env, null));
    }
}
