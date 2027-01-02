using TiaMcpServer.Setup;
using Xunit;

namespace TiaMcpServer.Tests.Setup;

public sealed class SupportReportTests
{
    private static string Hide(string text, string user = "Łukasz", string computer = "PC-7") =>
        SupportReport.HidePersonalNames(text, @"C:\Users\Łukasz", user, computer);

    [Fact]
    public void Build_ContainsWhatHelpIsBasedOn()
    {
        var doctor = new DoctorReply
        {
            HostVersion = "4.9.0",
            Checks =
            [
                new()
                {
                    Id = "openness-worker",
                    Status = "passed",
                    Message = "Worker found.",
                },
                new()
                {
                    Id = "openness-user-group",
                    Status = "failed",
                    Message = "Not a member.",
                },
            ],
        };
        AppChoice[] apps =
        [
            new(
                new()
                {
                    Id = "codex",
                    Name = "Codex",
                    Found = true,
                    Registered = false,
                },
                "a.exe"
            ),
        ];

        var report = SupportReport.Build(doctor, apps, "Codex was not connected.", "Windows 11");

        Assert.Contains("Version: 4.9.0", report);
        Assert.Contains("Windows 11", report);
        Assert.Contains("passed  openness-worker: Worker found.", report);
        Assert.Contains("failed  openness-user-group: Not a member.", report);
        Assert.Contains("Codex: not connected", report);
        Assert.Contains("Codex was not connected.", report);
    }

    // The report goes into a public GitHub issue.
    [Fact]
    public void Build_LeavesOutTheProject()
    {
        var doctor = new DoctorReply
        {
            Checks =
            [
                new()
                {
                    Id = "project-binding",
                    Status = "failed",
                    Message = @"Does not exist: D:\Customer GmbH\Line4.ap21",
                },
            ],
        };
        AppChoice[] apps =
        [
            new(
                new()
                {
                    Name = "Codex",
                    Found = true,
                    Registered = true,
                    TiaProject = @"D:\Customer GmbH\Line4.ap21",
                },
                "a.exe"
            ),
        ];

        var report = SupportReport.Build(doctor, apps, "", "Windows 11");

        Assert.Contains("failed  project-binding", report);
        Assert.DoesNotContain("Customer", report);
        Assert.DoesNotContain("Line4", report);
    }

    [Fact]
    public void Build_WithoutDoctorAnswer_SaysSo() =>
        Assert.Contains("no answer", SupportReport.Build(null, [], "", "Windows 11"));

    [Theory]
    [InlineData(@"Found at C:\Users\Łukasz\tia\a.exe", @"Found at %USERPROFILE%\tia\a.exe")]
    [InlineData(@"c:\users\łukasz\a.exe", @"%USERPROFILE%\a.exe")]
    [InlineData(@"D:\Łukasz\a.exe", @"D:\<user>\a.exe")]
    [InlineData(@"PC-7\Łukasz", @"<computer>\<user>")]
    public void HidePersonalNames_ReplacesThem(string text, string expected) =>
        Assert.Equal(expected, Hide(text));

    // A user called "tia" must not turn "TIA Portal" into nonsense.
    [Fact]
    public void HidePersonalNames_KeepsTheNameInsideOtherWords() =>
        Assert.Equal("Initialized", Hide("Initialized", user: "tia"));

    [Fact]
    public void HidePersonalNames_IgnoresEmptyNames() =>
        Assert.Equal("text", SupportReport.HidePersonalNames("text", "", "", ""));
}
