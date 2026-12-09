using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class TiaPortalSessionBindingGuidanceSourceTests
{
    [Fact]
    public void GuidanceStrings_NameBindProject()
    {
        // Source guard for user guidance, alongside source-linked session behavior tests.
        var source = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "TiaPortalSession.cs"
        );
        var methodStart = SourcePins.IndexOf(
            source,
            "public void ValidateExpectedSessionIdentity("
        );
        Assert.True(methodStart >= 0, "ValidateExpectedSessionIdentity method was not found.");
        var missingIdentityEnd = SourcePins.IndexOf(source, "var current =", methodStart);
        Assert.True(missingIdentityEnd > methodStart, "Missing-identity branch was not found.");
        var guidance = source.Substring(methodStart, missingIdentityEnd - methodStart);

        SourcePins.Contains("verified project binding", guidance);
        SourcePins.Contains("bind_project", guidance);
        SourcePins.Contains("open_project", guidance);
        Assert.True(
            SourcePins.IndexOf(guidance, "bind_project")
                < SourcePins.IndexOf(guidance, "open_project")
        );
        SourcePins.Contains("create_project", guidance);
        SourcePins.Contains("--project", guidance);
        SourcePins.DoesNotContain("get_project_status", guidance);

        foreach (
            var relativePath in new[]
            {
                "TiaMcpServer.OpennessWorker/Openness/Project/ProjectOpenGate.cs",
                "TiaMcpServer.FakeWorker/Program.cs",
            }
        )
        {
            var workerSource = SourcePins.Read(relativePath);
            SourcePins.Contains("ProjectOpenPolicy.NoProjectOpenMessage(", workerSource);
            SourcePins.DoesNotContain(
                "No project is open in TIA Portal. Open the intended project manually and retry.",
                workerSource
            );
            SourcePins.DoesNotContain(
                "Provide a projectPath argument or open a project in TIA Portal.",
                workerSource
            );
        }

        var lifecycle = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectLifecycleService.cs"
        );
        SourcePins.DoesNotContain(
            "Provide a projectPath argument or open a project in TIA Portal.",
            lifecycle
        );
        SourcePins.Contains("session.RequireStandaloneOwner().Project", lifecycle);
        SourcePins.Contains("ProjectOpenPolicy.NoProjectOpenMessage(", source);
        SourcePins.Contains("internal McpAccessMode AccessMode { get; }", source);
        SourcePins.Contains(
            "AccessMode = WorkerOperationAuthorization.ParseAccessMode(Environment.GetCommandLineArgs());",
            source
        );
        SourcePins.Contains(
            "WorkerOperationAuthorization.AllowsTiaConfirmations(AccessMode)",
            source
        );
        Assert.Equal(1, SourcePins.Count(source, "WorkerOperationAuthorization.ParseAccessMode("));
        var ownerStart = SourcePins.IndexOf(
            source,
            "internal StandaloneProjectOwner RequireStandaloneOwner()"
        );
        var ownerEnd = SourcePins.IndexOf(source, "public TiaPortal? TiaPortal", ownerStart);
        Assert.True(ownerStart >= 0 && ownerEnd > ownerStart);
        var owner = source.Substring(ownerStart, ownerEnd - ownerStart);
        SourcePins.Contains(
            "throw new InvalidOperationException(ProjectOpenPolicy.NoProjectOpenMessage(AccessMode))",
            owner
        );
        SourcePins.DoesNotContain("McpAccessMode.ReadWrite", owner);

        var clientSource = SourcePins.Read(
            "TiaMcpServer",
            "Worker",
            "OpennessWorkerClient.Binding.cs"
        );
        var refusalStart = SourcePins.IndexOf(
            clientSource,
            "An invalidated source can be re-grounded"
        );
        Assert.True(refusalStart >= 0);
        var refusalEnd = SourcePins.IndexOf(clientSource, "));", refusalStart);
        Assert.True(refusalEnd > refusalStart);
        var refusal = clientSource.Substring(refusalStart, refusalEnd - refusalStart);
        SourcePins.Contains("bind_project", refusal);
        Assert.True(
            SourcePins.IndexOf(refusal, "bind_project")
                < SourcePins.IndexOf(refusal, "open_project")
        );

        var gateCommentStart = SourcePins.IndexOf(
            clientSource,
            "Fail-closed gate for every project-scoped call, read or write."
        );
        var gateCommentEnd = SourcePins.IndexOf(
            clientSource,
            "public async Task<WorkerCallResult> RequireVerifiedBindingAsync()",
            gateCommentStart
        );
        Assert.True(gateCommentStart >= 0 && gateCommentEnd > gateCommentStart);
        var gateComment = clientSource.Substring(
            gateCommentStart,
            gateCommentEnd - gateCommentStart
        );
        SourcePins.Contains("bind_project", gateComment);
        Assert.True(
            SourcePins.IndexOf(gateComment, "bind_project")
                < SourcePins.IndexOf(gateComment, "open_project")
        );
    }
}
