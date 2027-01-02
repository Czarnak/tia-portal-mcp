using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class SupportReportTests
{
    private const string Secret = @"D:\Customer GmbH\Line4.ap21 of Łukasz on PC-7";

    private static DoctorReply Doctor(params DoctorCheck[] checks) =>
        new() { HostVersion = "4.9.0", Checks = [.. checks] };

    private static DoctorCheck Check(string id, string status, string message) =>
        new()
        {
            Id = id,
            Status = status,
            Message = message,
        };

    private static string Build(
        DoctorReply? doctor = null,
        ClientState? app = null,
        ActionResult? result = null
    ) =>
        SupportReport.Build(
            doctor,
            app is null ? [] : [new AppChoice(app, "a.exe")],
            result is null ? [] : [result],
            "Windows 11"
        );

    [Fact]
    public void Build_ContainsWhatHelpIsBasedOn()
    {
        var installation = Check("tia-portal-installation", "passed", "Found.");
        installation.Evidence = new()
        {
            ["selectedInstallationPath"] = @"C:\Siemens\Automation\Portal V21.1",
        };
        var report = Build(
            Doctor(installation, Check("openness-user-group", "failed", "Not a member.")),
            new()
            {
                Id = "codex",
                Name = "Codex",
                Found = true,
                Registered = false,
            },
            ChangeResult.DescribeConnect("Codex", new ServerAnswer(9, "", ""))
        );

        Assert.Equal(
            """
            TIA Portal MCP report
            Version: 4.9.0
            Windows: Windows 11
            TIA Portal: V21.1

            Checks
              passed  tia-portal-installation
              failed  openness-user-group

            AI apps
              Codex: not connected

            Last action
              connect Codex: exit code 9

            """,
            report,
            ignoreLineEndingDifferences: true
        );
    }

    // Users paste the report into a public GitHub issue, and every one of these texts can contain a
    // path, the name of a project or the name of a person.
    [Theory]
    [InlineData("tia-portal-installation")]
    [InlineData("openness-worker")]
    [InlineData("project-binding")]
    public void Build_LeavesOutWhatAProgramWroteAboutACheck(string id)
    {
        var check = Check(id, "failed", Secret);
        check.Remediation = Secret;
        check.Evidence = new() { ["selectedInstallationPath"] = Secret, [Secret] = Secret };

        AssertKeepsSecret($"failed  {id}", Build(Doctor(check)));
    }

    [Theory]
    [InlineData(true, null, "connected to another copy")]
    [InlineData(true, "some-files", "connected to another copy")]
    [InlineData(true, "one-folder", "connected only in single folders")]
    [InlineData(false, null, "not connected")]
    [InlineData(null, null, "its settings cannot be read")]
    public void Build_LeavesOutWhatTheSettingsOfAnAppContain(
        bool? registered,
        string? limit,
        string expected
    ) =>
        AssertKeepsSecret(
            $"Codex: {expected}",
            Build(
                app: new()
                {
                    Id = "codex",
                    Name = "Codex",
                    Found = true,
                    Registered = registered,
                    Limit = limit,
                    AccessMode = Secret,
                    TiaProject = Secret,
                    ServerPath = Secret,
                    ServerName = Secret,
                    Error = Secret,
                }
            )
        );

    [Fact]
    public void Build_LeavesOutTheMessageOfTheLastAction()
    {
        var output = $$"""{"message":{{System.Text.Json.JsonSerializer.Serialize(Secret)}}}""";

        AssertKeepsSecret(
            "connect Codex: exit code 9",
            Build(result: ChangeResult.DescribeConnect("Codex", new ServerAnswer(9, output, "")))
        );
        AssertKeepsSecret(
            "disconnect Codex: exit code -1",
            Build(
                result: ChangeResult.DescribeDisconnect("Codex", new ServerAnswer(-1, "", Secret))
            )
        );
        AssertKeepsSecret(
            "update: IOException",
            Build(result: UpdateTexts.DescribeFailure(new IOException(Secret)))
        );
    }

    private static void AssertKeepsSecret(string expected, string report)
    {
        Assert.Contains(expected, report, StringComparison.Ordinal);
        foreach (var part in new[] { @":\", "Customer", "Line4", "Łukasz", "PC-7" })
        {
            Assert.DoesNotContain(part, report, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Build_WithoutDoctorAnswer_SaysSo() => Assert.Contains("no answer", Build());

    // What is missing in the report stays on the screen, next to the reason.
    [Fact]
    public void DescribeCopy_ShowsTheMessagesThatAreNotInTheReport()
    {
        var text = SupportReport.DescribeCopy(
            Doctor(
                Check("openness-worker", "passed", "Worker found."),
                // Usual without a project, so it would only alarm the user.
                Check("project-binding", "warning", "No project is configured."),
                Check("host-worker-version", "failed", "The versions differ.")
            ),
            [new ActionResult("Codex was not connected. Not valid JSON.", "connect Codex: 9")]
        );

        Assert.StartsWith("The report is copied.", text, StringComparison.Ordinal);
        Assert.EndsWith(
            "from it first.\n\nThe versions differ.\n\nCodex was not connected. Not valid JSON.",
            text,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void DescribeCopy_WithoutMessages_AnnouncesNone() =>
        Assert.DoesNotContain("below", SupportReport.DescribeCopy(Doctor(), []));
}
