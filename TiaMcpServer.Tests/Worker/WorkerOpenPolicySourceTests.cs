using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

public sealed class WorkerOpenPolicySourceTests
{
    [Fact]
    public void WorkerSource_OnlyOpenAndCreateCallOpenProject()
    {
        var service = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Project",
            "ProjectLifecycleService.cs"
        );
        var open = SourcePins.IndexOf(
            service,
            "public static ProjectLifecycleResultInfo OpenProject("
        );
        var save = SourcePins.IndexOf(
            service,
            "public static ProjectLifecycleResultInfo SaveProject("
        );
        Assert.True(open >= 0 && save > open);
        SourcePins.DoesNotContain("session.OpenProject(", service.Substring(0, open));
        SourcePins.DoesNotContain("session.OpenProject(", service.Substring(save));
        SourcePins.Contains(
            "ProjectOpenGate.Require(session.CurrentProjectPath, projectPath, session.AccessMode,",
            service.Substring(save)
        );
        SourcePins.DoesNotContain("ProjectOpenPolicy.Decide", service);
    }

    [Fact]
    public void WorkerSource_EnsureRequestedProjectOpen_NeverOpens()
    {
        // The net48 worker is compiled with Siemens stubs but cannot run in this test process.
        var body = SourcePins.Between(
            SourcePins.Read("TiaMcpServer.OpennessWorker", "Program.cs"),
            "private static WorkerResponse? EnsureRequestedProjectOpen(",
            "private static void ValidateExpectedAfterProjectResolution("
        );
        SourcePins.DoesNotContain("session.OpenProject(", body);
        SourcePins.Contains(
            "ProjectOpenGate.Require(session.CurrentProjectPath, requestedProjectPath, _accessMode,",
            body
        );
        SourcePins.Contains("allowRequestedNotOpen: false, allowNoProject: false", body);
        SourcePins.Contains("catch (WorkerOperationException exception)", body);
        SourcePins.Contains("return Failure(exception.FailureCategory, exception.Message)", body);
        Assert.Equal(1, SourcePins.Count(body, "catch ("));
        SourcePins.DoesNotContain("ProjectOpenPolicy.Decide", body);
        SourcePins.DoesNotContain("ProjectOpenDecision.", body);
    }
}
