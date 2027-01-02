using System.Xml.Linq;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

public class ReleaseWorkflowTests
{
    [Fact]
    public void StandalonePublish_UsesResolvedPackageVersion()
    {
        var publishStep = ReadWorkflowStep("Publish Standalone Binary", "Publish Setup Window");

        Assert.Contains("/p:Version=$env:PACKAGE_VERSION", publishStep, StringComparison.Ordinal);
        Assert.Contains(
            "/p:PackageVersion=$env:PACKAGE_VERSION",
            publishStep,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "/p:InformationalVersion=$env:PACKAGE_VERSION",
            publishStep,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "/p:IncludeSourceRevisionInInformationalVersion=false",
            publishStep,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void NuGetPack_UsesExactResolvedInformationalVersion()
    {
        var packStep = ReadWorkflowStep("Build and Pack", "Verify tool package contents");

        Assert.Contains("/p:Version=$env:PACKAGE_VERSION", packStep, StringComparison.Ordinal);
        Assert.Contains(
            "/p:PackageVersion=$env:PACKAGE_VERSION",
            packStep,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "/p:InformationalVersion=$env:PACKAGE_VERSION",
            packStep,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "/p:IncludeSourceRevisionInInformationalVersion=false",
            packStep,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void ToolAndStandalonePublish_KeepDistinctDeploymentModels()
    {
        var packStep = ReadWorkflowStep("Build and Pack", "Verify tool package contents");
        Assert.DoesNotContain("-r win-x64", packStep, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            "--self-contained true",
            packStep,
            StringComparison.OrdinalIgnoreCase
        );

        var publishStep = ReadWorkflowStep("Publish Standalone Binary", "Publish Setup Window");
        Assert.Contains("-r win-x64", publishStep, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--self-contained true", publishStep, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/p:PackAsTool=false", publishStep, StringComparison.OrdinalIgnoreCase);
    }

    // The window starts the TiaMcpServer.exe of its own folder, so both have to be in the zip.
    [Fact]
    public void ReleaseZip_ContainsTheSetupWindowNextToTheServer()
    {
        var setupStep = ReadWorkflowStep("Publish Setup Window", "Zip Standalone Binary");
        Assert.Contains("TiaMcpServer.Setup/TiaMcpServer.Setup.csproj", setupStep);
        Assert.Contains("-o ./publish-bin", setupStep);
        Assert.Contains("/p:Version=$env:PACKAGE_VERSION", setupStep);

        var zipStep = ReadWorkflowStep("Zip Standalone Binary", "Create GitHub Release");
        Assert.Contains("./publish-bin/TiaMcpSetup.exe", zipStep);
    }

    [Fact]
    public void NuGetToolProject_UsesNet10FrameworkDependentToolLayout()
    {
        var projectPath = RepositoryFiles.Path("TiaMcpServer", "TiaMcpServer.csproj");
        var project = XDocument.Load(projectPath);
        var properties = project.Root?.Element("PropertyGroup");

        Assert.NotNull(properties);
        Assert.Equal("net10.0", properties!.Element("TargetFramework")?.Value);
        Assert.Equal("true", properties.Element("PackAsTool")?.Value, ignoreCase: true);
    }

    private static string ReadWorkflowStep(string stepName, string followingStepName)
    {
        var workflowPath = RepositoryFiles.Path(".github", "workflows", "publish.yml");
        var workflow = File.ReadAllText(workflowPath);
        var stepStart = workflow.IndexOf($"- name: {stepName}", StringComparison.Ordinal);
        var stepEnd = workflow.IndexOf(
            $"- name: {followingStepName}",
            stepStart,
            StringComparison.Ordinal
        );

        Assert.True(stepStart >= 0, $"{stepName} step is missing.");
        Assert.True(stepEnd > stepStart, $"{followingStepName} step must follow {stepName}.");
        return workflow[stepStart..stepEnd];
    }
}
