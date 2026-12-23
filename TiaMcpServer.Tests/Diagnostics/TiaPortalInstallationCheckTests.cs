using System.Runtime.Versioning;
using TiaMcpServer.Contracts.Installation;
using TiaMcpServer.Contracts.Paths;
using TiaMcpServer.Diagnostics;
using TiaMcpServer.Diagnostics.Checks;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Diagnostics;

[SupportedOSPlatform("windows")]
public class TiaPortalInstallationCheckTests
{
    [Fact]
    public void FoundViaEnvVar_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", @"C:\TIA\PublicAPI\V21\net48");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\PublicAPI\V21\net48");
        foreach (var asm in OpennessInstallCandidates.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(@"C:\TIA\PublicAPI\V21\net48", asm));

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("env:TiaPortalV21Dir", result.Message);
    }

    [Fact]
    public void ExistingApiDirectoryWithoutAssemblies_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", @"C:\TIA\PublicAPI\V21\net48");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\TIA\PublicAPI\V21\net48");

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("env:TiaPortalV21Dir", result.Message);
    }

    [Fact]
    public void TiaPortalLocationRootWithoutApiDirectory_ReturnsPassedWithRootEvidence()
    {
        const string root = @"C:\Program Files\Siemens\Automation\Portal V21";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalLocation", root);
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("env:TiaPortalLocation", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
        Assert.Equal(
            WindowsPath.Combine(root, @"PublicAPI\V21\net48"),
            result.Evidence["selectedPath"]
        );
    }

    [Fact]
    public void ApiFolderOverrideOfAnInstallationWithoutOpenness_StillFindsTheInstallation()
    {
        const string root = @"C:\Program Files\Siemens\Automation\Portal V21";
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", root + @"\PublicAPI\V21\net48");
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(root);

        var installation = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();
        var assemblies = new OpennessAssembliesCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, installation.Status);
        Assert.Contains(root, installation.Message);
        Assert.Equal(DiagnosticStatus.Failed, assemblies.Status);
        Assert.Contains("API directory was not found", assemblies.Message);
    }

    [Fact]
    public void NotFound_ReturnsFailed()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();
        // No directories or files added - nothing will be found

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Failed, result.Status);
        Assert.Contains("not found", result.Message);
        Assert.NotNull(result.Remediation);
    }

    [WindowsFact("registry")]
    [SupportedOSPlatform("windows")]
    public void FoundViaRegistry_ReturnsPassed()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        registry.SetStringValue(
            Microsoft.Win32.RegistryHive.LocalMachine,
            Microsoft.Win32.RegistryView.Registry64,
            @"SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V21",
            "INSTALLPATH",
            @"C:\Program Files\Siemens\Automation\Portal V21"
        );
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(@"C:\Program Files\Siemens\Automation\Portal V21");
        var apiPath = @"C:\Program Files\Siemens\Automation\Portal V21\PublicAPI\V21\net48";
        fileSystem.AddDirectory(apiPath);
        foreach (var asm in OpennessInstallCandidates.RequiredAssemblies)
            fileSystem.AddFile(WindowsPath.Combine(apiPath, asm));

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("registry:Registry64", result.Message);
    }

    [WindowsFact("registry")]
    public void RegistryRootWithoutApiDirectory_ReturnsPassedWithRootEvidence()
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

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Contains("registry:Registry64", result.Message);
        Assert.Equal(root, result.Evidence!["selectedInstallationPath"]);
    }

    [Fact]
    public void EarlyLocationRootAndLaterCompleteRegistry_SelectsEarlyInstallation()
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

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("env:TiaPortalLocation", result.Evidence!["selectedSource"]);
        Assert.Equal(locationRoot, result.Evidence["selectedInstallationPath"]);
    }

    [WindowsFact("registry")]
    public void EarlyRegistryRootAndLaterCompleteRegistry_SelectsCompleteInstallation()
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

        var result = new TiaPortalInstallationCheck(env, registry, fileSystem).Run();

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("registry:Registry32", result.Evidence!["selectedSource"]);
        Assert.Equal(registry32Root, result.Evidence["selectedInstallationPath"]);
    }

    [Fact]
    public void LeftoverV21FolderAndCompleteV211_SelectsV211()
    {
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(V21Root);
        fileSystem.AddCompleteInstallation(V211Root);

        var result = RunCheck(new FakeEnvironmentVariableService(), fileSystem);

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal($"TIA Portal detected at {V211Root} via default:V21.1.", result.Message);
        Assert.Equal(V211Root, result.Evidence!["selectedInstallationPath"]);
    }

    [Fact]
    public void LeftoverV21FolderOnly_IsStillReportedAsPresent()
    {
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddDirectory(V21Root);

        var result = RunCheck(new FakeEnvironmentVariableService(), fileSystem);

        Assert.Equal(DiagnosticStatus.Passed, result.Status);
        Assert.Equal("default", result.Evidence!["selectedSource"]);
    }

    [Fact]
    public void BothComplete_SelectsV21AndNamesV211WithTheSwitch()
    {
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddCompleteInstallation(V21Root);
        fileSystem.AddCompleteInstallation(V211Root);

        var result = RunCheck(new FakeEnvironmentVariableService(), fileSystem);

        Assert.Equal(V21Root, result.Evidence!["selectedInstallationPath"]);
        Assert.Contains($"{V211Root} is also complete", result.Message);
        Assert.Contains("set TiaPortalLocation to it", result.Message);
    }

    [Fact]
    public void BothComplete_TiaPortalLocationSelectsV211AndNamesV21()
    {
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalLocation", V211Root);
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddCompleteInstallation(V21Root);
        fileSystem.AddCompleteInstallation(V211Root);

        var result = RunCheck(env, fileSystem);

        Assert.Equal(V211Root, result.Evidence!["selectedInstallationPath"]);
        Assert.Contains($"{V21Root} is also complete", result.Message);
    }

    [Fact]
    public void TiaPortalV21DirOverride_SwitchSentenceSaysToClearIt()
    {
        // TiaPortalV21Dir has priority, so setting only TiaPortalLocation would not switch.
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", WindowsPath.Combine(V21Root, @"PublicAPI\V21\net48"));
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddCompleteInstallation(V21Root);
        fileSystem.AddCompleteInstallation(V211Root);

        var result = RunCheck(env, fileSystem);

        Assert.Contains("clear TiaPortalV21Dir and set TiaPortalLocation to it", result.Message);
    }

    [Fact]
    public void TiaPortalV21DirInsideTheOnlyInstallation_DoesNotNameItAsAnother()
    {
        var api = WindowsPath.Combine(V211Root, @"PublicAPI\V21.1\net48");
        var env = new FakeEnvironmentVariableService();
        env.Set("TiaPortalV21Dir", api);
        var fileSystem = new FakeFileSystemService();
        fileSystem.AddCompleteInstallation(V211Root);
        fileSystem.AddDirectory(api);
        fileSystem.AddFile(WindowsPath.Combine(api, "Siemens.Engineering.Base.dll"));
        fileSystem.AddFile(WindowsPath.Combine(api, "Siemens.Engineering.Step7.dll"));

        var result = RunCheck(env, fileSystem);

        Assert.Equal($"TIA Portal detected at {api} via env:TiaPortalV21Dir.", result.Message);
    }

    [Fact]
    public void NotFound_NamesBothVersionsAndTheExactApiFolder()
    {
        var result = RunCheck(new FakeEnvironmentVariableService(), new FakeFileSystemService());

        Assert.Contains("V21 or V21.1", result.Message);
        Assert.Contains("V21 or V21.1", result.Remediation);
        Assert.Contains(@"PublicAPI\V21\net48", result.Remediation);
    }

    private const string V21Root = @"C:\Program Files\Siemens\Automation\Portal V21";
    private const string V211Root = @"C:\Program Files\Siemens\Automation\Portal V21.1";

    private static DiagnosticCheckResult RunCheck(
        FakeEnvironmentVariableService env,
        FakeFileSystemService fileSystem
    ) => new TiaPortalInstallationCheck(env, new FakeRegistryService(), fileSystem).Run();

    [Fact]
    public void IncludesCandidateEvidence()
    {
        var env = new FakeEnvironmentVariableService();
        var registry = new FakeRegistryService();
        var fileSystem = new FakeFileSystemService();

        var check = new TiaPortalInstallationCheck(env, registry, fileSystem);
        var result = check.Run();

        Assert.NotNull(result.Evidence);
        // Should have at least the default candidate
        Assert.True(result.Evidence!.Count > 0);
    }
}
