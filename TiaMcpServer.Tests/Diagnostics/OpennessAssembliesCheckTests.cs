using System.Runtime.Versioning;
using TiaMcpServer.Contracts.Installation;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Diagnostics;
using TiaMcpServer.Diagnostics.Checks;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

[SupportedOSPlatform("windows")]
public class OpennessAssembliesCheckTests
{
    [Fact]
    public void AllAssembliesPresent_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", @"C:\TIA\api");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\api");
        foreach (var asm in OpennessInstallCandidates.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(@"C:\TIA\api", asm));

        var check = new OpennessAssembliesCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("present", result.Message);
    }

    [Fact]
    public void ExistingApiDirectoryWithoutAllAssemblies_ReportsMissingAssemblies()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", @"C:\TIA\api");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\api");
        // Only add one of the required assemblies.
        fileSystem.AddFile(
            WindowsPath.Combine(@"C:\TIA\api", OpennessInstallCandidates.RequiredAssemblies[0])
        );

        var check = new OpennessAssembliesCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("Missing Openness assemblies", result.Message);
        Assert.Contains(OpennessInstallCandidates.RequiredAssemblies[1], result.Message);
        Assert.Equal(@"C:\TIA\api", result.Evidence!["selectedPath"]);
        Assert.NotNull(result.Remediation);
    }

    [Fact]
    public void TiaPortalLocationRootWithoutApiDirectory_ReportsMissingApiDirectory()
    {
        const string root = @"C:\Program Files\Siemens\Automation\Portal V21";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalLocation", root);
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("Openness API directory", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
        Assert.Equal("false", result.Evidence["apiDirectoryPresent"]);
        Assert.Contains("Openness option", result.Remediation);
    }

    [WindowsFact("registry")]
    public void RegistryRootWithoutApiDirectory_ReportsMissingApiDirectory()
    {
        const string root = @"C:\Program Files\Siemens\Automation\Portal V21";
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            @"SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V21",
            "INSTALLPATH",
            root
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("Openness API directory", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
        Assert.Equal("registry:Registry64", result.Evidence["selectedSource"]);
    }

    [WindowsFact("registry")]
    public void EarlyLocationRootAndLaterCompleteRegistry_UsesCompleteRegistryApi()
    {
        const string locationRoot = @"C:\TIA\Portal V21";
        const string registryRoot = @"D:\Siemens\Portal V21";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalLocation", locationRoot);
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            @"SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V21",
            "INSTALLPATH",
            registryRoot
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(locationRoot);
        fileSystem.AddDirectory(registryRoot);
        var registryApi = WindowsPath.Combine(registryRoot, @"PublicAPI\V21\net48");
        fileSystem.AddDirectory(registryApi);
        foreach (var assembly in OpennessInstallCandidates.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(registryApi, assembly));

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry:Registry64", result.Evidence!["selectedSource"]);
        Assert.Equal(registryApi, result.Evidence["selectedPath"]);
    }

    [WindowsFact("registry")]
    public void EarlyRegistryRootAndLaterCompleteRegistry_UsesCompleteRegistryApi()
    {
        const string registry64Root = @"C:\Siemens\Portal V21";
        const string registry32Root = @"D:\Siemens\Portal V21";
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        const string registryKey =
            @"SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V21";
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            registryKey,
            "INSTALLPATH",
            registry64Root
        );
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry32,
            registryKey,
            "INSTALLPATH",
            registry32Root
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(registry64Root);
        fileSystem.AddDirectory(registry32Root);
        var registry32Api = WindowsPath.Combine(registry32Root, @"PublicAPI\V21\net48");
        fileSystem.AddDirectory(registry32Api);
        foreach (var assembly in OpennessInstallCandidates.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(registry32Api, assembly));

        var result = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry:Registry32", result.Evidence!["selectedSource"]);
        Assert.Equal(registry32Api, result.Evidence["selectedPath"]);
    }

    [Fact]
    public void LeftoverV21FolderAndCompleteV211_UsesV211()
    {
        const string v211Root = @"C:\Program Files\Siemens\Automation\Portal V21.1";
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\Program Files\Siemens\Automation\Portal V21");
        fileSystem.AddCompleteInstallation(v211Root);

        var result = new OpennessAssembliesCheck(
            new FakeEnvironmentVariableService(),
            new FakeRegistryService(),
            fileSystem
        ).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains(v211Root, result.Message);
    }

    [Fact]
    public void AssembliesOfAnotherVersion_FailNamingTheRequiredFolder()
    {
        var result = RunWithBaseAssemblyVersion(new Version(21, 1, 0, 0));

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains(@"C:\TIA\api", result.Message);
        Assert.Contains("21.1.0.0", result.Message);
        Assert.Contains("21.0.0.0", result.Message);
        Assert.Contains(@"PublicAPI\V21\net48", result.Remediation);
        Assert.Contains("V21.1", result.Remediation);
    }

    [Theory]
    [InlineData("21.0.0.0")]
    [InlineData(null)]
    public void RequiredOrUnknownAssemblyVersion_ReturnsPassed(string? version)
    {
        var result = RunWithBaseAssemblyVersion(version is null ? null : new Version(version));

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal(version, result.Evidence!["assembly.Siemens.Engineering.Base.dll.version"]);
    }

    private static DiagnosticCheckResult RunWithBaseAssemblyVersion(Version? version)
    {
        const string api = @"C:\TIA\api";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", api);
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(api);
        foreach (var assembly in OpennessInstallCandidates.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(api, assembly));
        fileSystem.SetAssemblyVersion(
            WindowsPath.Combine(api, "Siemens.Engineering.Base.dll"),
            version
        );
        return new OpennessAssembliesCheck(env, new FakeRegistryService(), fileSystem).Run();
    }

    [Fact]
    public void NoInstallationFound_ReturnsFailed()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();

        var check = new OpennessAssembliesCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("No TIA Portal V21 or V21.1", result.Message);
    }
}
