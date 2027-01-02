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

        var zipStep = ReadWorkflowStep("Zip Standalone Binary", "Build Installer");
        Assert.Contains("./publish-bin/TiaMcpSetup.exe", zipStep);
    }

    // The window looks for these three files when it looks for a new version.
    [Fact]
    public void Release_ContainsTheInstallerAndTheFilesForUpdates()
    {
        var installerStep = ReadWorkflowStep("Build Installer", "Create GitHub Release");
        Assert.Contains("./scripts/build-installer.ps1", installerStep);
        Assert.Contains("-AppFolder ./publish-bin", installerStep);
        Assert.Contains("-Version $env:PACKAGE_VERSION", installerStep);
        Assert.Contains("-OutputFolder ./installer", installerStep);

        var releaseStep = ReadWorkflowStep("Create GitHub Release");
        Assert.Contains("installer/TiaPortalMcp-win-Setup.exe", releaseStep);
        Assert.Contains(
            "installer/TiaPortalMcp-${{ steps.version.outputs.package_version }}-*.nupkg",
            releaseStep
        );
        Assert.Contains("installer/releases.win.json", releaseStep);
    }

    // Otherwise the window offers a beta to every user.
    [Fact]
    public void Release_OfAVersionWithASuffix_IsAPreRelease() =>
        Assert.Contains(
            "prerelease: ${{ contains(steps.version.outputs.package_version, '-') }}",
            ReadWorkflowStep("Create GitHub Release")
        );

    // Velopack finds an installed program by this name, and deletes the folder of the same name below
    // %LOCALAPPDATA% on uninstall. The audit log is in TiaMcpServer there.
    [Fact]
    public void Installer_KeepsItsNameAndIsNotInTheFolderOfTheAuditLog() =>
        Assert.Contains(
            "$packageId = 'TiaPortalMcp'",
            File.ReadAllText(RepositoryFiles.Path("scripts", "build-installer.ps1")),
            StringComparison.Ordinal
        );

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

    private static string ReadWorkflowStep(string stepName, string? followingStepName = null)
    {
        var workflowPath = RepositoryFiles.Path(".github", "workflows", "publish.yml");
        var workflow = File.ReadAllText(workflowPath);
        var stepStart = workflow.IndexOf($"- name: {stepName}", StringComparison.Ordinal);
        Assert.True(stepStart >= 0, $"{stepName} step is missing.");
        if (followingStepName is null)
        {
            return workflow[stepStart..];
        }

        var stepEnd = workflow.IndexOf(
            $"- name: {followingStepName}",
            stepStart,
            StringComparison.Ordinal
        );
        Assert.True(stepEnd > stepStart, $"{followingStepName} step must follow {stepName}.");
        return workflow[stepStart..stepEnd];
    }
}
