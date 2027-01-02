using System.Runtime.Versioning;
using TiaMcpServer.Diagnostics;
using TiaMcpServer.Diagnostics.Checks;
using TiaMcpServer.Setup;
using TiaMcpServer.Tests.Diagnostics;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

/// <summary>
/// The checks and the JSON come from the real doctor, so a renamed check or evidence key fails here
/// instead of leaving the window without an answer.
/// </summary>
[SupportedOSPlatform("windows")] // Only for the registry double; the tests run everywhere.
public sealed class ComputerChecksTests
{
    private const string InstallRoot = @"C:\Program Files\Siemens\Automation\Portal V21";

    private readonly FakeApplicationInfoService _appInfo = new()
    {
        HostVersion = "4.9.0+0123abc",
        // A full path, as in the real program: Windows respells "/app" while the worker is checked.
        BaseDirectory = Path.GetFullPath("/app"),
    };
    private readonly FakeEnvironmentVariableService _environment = new();
    private readonly FakeRegistryService _registry = new();
    private readonly FakeFileSystemService _files = new();
    private readonly FakeWindowsIdentityService _identity = new();

    private List<CheckLine> Describe(params IDiagnosticCheck[] moreChecks)
    {
        IDiagnosticCheck[] checks =
        [
            new TiaPortalInstallationCheck(_environment, _registry, _files),
            new OpennessAssembliesCheck(_environment, _registry, _files),
            new OpennessGroupCheck(_identity),
            new OpennessWorkerCheck(_appInfo, _files),
            new HostWorkerVersionCheck(_appInfo, _files),
            .. moreChecks,
        ];
        var report = new DoctorRunner(_appInfo, checks).Run();
        var json = DoctorJsonRenderer.Render(report, verbose: true);
        return ComputerChecks.Describe(ServerReply.Parse<DoctorReply>(json)!);
    }

    private void AddWorker(bool complete)
    {
        var folder = Path.Combine(_appInfo.BaseDirectory, "openness-worker");
        var worker = Path.Combine(folder, "TiaMcpServer.OpennessWorker.exe");
        _files.AddFile(worker);
        _files.SetFileVersion(worker, "4.9.0");
        foreach (var file in complete ? OpennessWorkerCheck.RequiredCompanionFiles : [])
        {
            _files.AddFile(Path.Combine(folder, file));
        }
    }

    [Theory]
    [InlineData("Portal V21", "TIA Portal V21 with Openness found")]
    [InlineData("Portal V21.1", "TIA Portal V21.1 with Openness found")]
    public void ReadyComputer_ShowsThreeGoodLines(string folder, string expectedText)
    {
        _files.AddCompleteInstallation(@"C:\Program Files\Siemens\Automation\" + folder);
        AddWorker(complete: true);

        var lines = Describe();

        Assert.Equal(
            [
                expectedText,
                "TIA Portal MCP 4.9.0 is complete",
                "Your account is in the Siemens TIA Openness group",
            ],
            lines.Select(line => line.Text)
        );
        Assert.All(lines, line => Assert.True(line.IsGood));
        Assert.All(lines, line => Assert.Null(line.Hint));
        Assert.All(lines, line => Assert.Null(line.SidToAdd));
    }

    // The folder can have any name when a variable points to it.
    [Fact]
    public void InstallationWithAnotherFolderName_IsNamedWithoutVersion()
    {
        _environment.Set("TiaPortalLocation", @"D:\TIA");
        _files.AddCompleteInstallation(@"D:\TIA");

        Assert.Equal("TIA Portal with Openness found", Describe()[0].Text);
    }

    [Fact]
    public void NoTiaPortal_SaysWhatToInstall()
    {
        var line = Describe()[0];

        Assert.False(line.IsGood);
        Assert.Equal("TIA Portal V21 or V21.1 was not found", line.Text);
        Assert.Contains("Openness", line.Hint);
    }

    [Fact]
    public void TiaPortalWithoutOpenness_SaysWhatIsMissing()
    {
        _files.AddDirectory(InstallRoot);

        var line = Describe()[0];

        Assert.False(line.IsGood);
        Assert.Equal("TIA Openness is missing or incomplete", line.Text);
        Assert.Contains(InstallRoot, line.Hint);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IncompleteProgram_SaysToExtractEverything(bool hasWorker)
    {
        if (hasWorker)
        {
            AddWorker(complete: false);
        }

        var line = Describe()[1];

        Assert.False(line.IsGood);
        Assert.Equal("Some files of TIA Portal MCP are missing", line.Text);
        Assert.Contains("Install the program again", line.Hint);
    }

    [Fact]
    public void AccountNotInGroup_OffersToAddIt()
    {
        _identity.UserInfo = new(@"PC\Łukasz", "S-1-5-21-1-2-3-1001");
        _identity.Membership = new(GroupExists: true, IsMember: false, "S-1-5-21-1", null);

        var line = Describe()[2];

        Assert.False(line.IsGood);
        Assert.Equal("Your account is not in the Siemens TIA Openness group", line.Text);
        Assert.Contains("sign out", line.Hint);
        Assert.Equal("S-1-5-21-1-2-3-1001", line.SidToAdd);
    }

    [Fact]
    public void GroupDoesNotExist_DoesNotOfferToAddTheAccount()
    {
        _identity.Membership = new(GroupExists: false, IsMember: false, null, null);

        var line = Describe()[2];

        Assert.False(line.IsGood);
        Assert.Equal("The Siemens TIA Openness group does not exist", line.Text);
        Assert.Contains("TIA Portal setup", line.Hint);
        Assert.Null(line.SidToAdd);
    }

    [Fact]
    public void GroupCouldNotBeChecked_ShowsTheReason()
    {
        _identity.Membership = new(
            GroupExists: false,
            IsMember: false,
            null,
            "No domain controller"
        );

        var line = Describe()[2];

        Assert.False(line.IsGood);
        Assert.Contains("No domain controller", line.Hint);
        Assert.Null(line.SidToAdd);
    }

    // Anything else that doctor calls a failure stops the server too, so it must not stay hidden.
    [Fact]
    public void AnotherFailedCheck_GetsItsOwnLine()
    {
        var lines = Describe(new DotNetFrameworkCheck(_registry, _appInfo));

        Assert.Equal(4, lines.Count);
        Assert.False(lines[3].IsGood);
        Assert.Equal(".NET Framework 4.8 was not detected.", lines[3].Text);
        Assert.NotNull(lines[3].Hint);
    }

    [Fact]
    public void WarningOfAnotherCheck_IsNotShown()
    {
        var lines = Describe(
            new TiaPortalProcessCheck(
                new FakeProcessEnumerationService(),
                _appInfo,
                TiaMcpServer.Contracts.Safety.McpAccessMode.ReadOnly,
                hasConfiguredProjectBinding: false
            )
        );

        Assert.Equal(3, lines.Count);
    }

    [Fact]
    public void UnknownAccountId_DoesNotOfferToAddIt()
    {
        _identity.UserInfo = new(@"PC\user", "");
        _identity.Membership = new(GroupExists: true, IsMember: false, "S-1-5-21-1", null);

        Assert.Null(Describe()[2].SidToAdd);
    }

    // Explorer starts a program from inside a zip by extracting only that one file.
    [Fact]
    public async Task ProgramIsNotInTheFolder_SaysToExtractEverything()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var answer = await new ServerProgram(Path.Combine(folder, ServerProgram.FileName)).RunAsync(
            "doctor"
        );

        var line = ComputerChecks.DescribeNoAnswer(answer);

        Assert.False(line.IsGood);
        Assert.Equal("TiaMcpServer.exe did not answer", line.Text);
        Assert.Contains("Extract all files", line.Hint);
    }
}
