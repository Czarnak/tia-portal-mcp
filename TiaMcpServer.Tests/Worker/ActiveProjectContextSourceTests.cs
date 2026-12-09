using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

// Dispatch/lifecycle code remains net48 Siemens-facing; these guards complement session behavior tests.
public sealed class ActiveProjectContextSourceTests
{
    private static readonly string Root = RepositoryFiles.Root;

    private static string Read(string path) => SourcePins.Read("TiaMcpServer.OpennessWorker", path);

    private static string DispatchSource =>
        string.Join(
            "\n",
            new[] { "Program.cs", "Program.NetworkDispatch.cs", "Program.PlcDispatch.cs" }.Select(
                Read
            )
        );

    [Fact]
    public void ProjectDispatch_ResolvesOwnerAfterFreshIdentityCheck()
    {
        var body = SourcePins.Member(
            Read("Program.cs"),
            "private static WorkerResponse WithActiveContext("
        );
        SourcePins.Ordered(
            body,
            "ProjectOpenGate.Require(session.CurrentProjectPath, request.ProjectPath, _accessMode,",
            "allowRequestedNotOpen: false, allowNoProject: false",
            "ValidateExpectedAfterProjectResolution(",
            "session.ActiveContext is null || session.TiaPortal is null",
            "WorkerFailureCategories.WorkerOperationFailed",
            "ProjectOpenPolicy.NoProjectOpenMessage(_accessMode)",
            "return body(session)"
        );
        // Content writes and compile run on the ProjectBase root of any delivered container; the
        // capability gate in WithSession decides which container kinds reach a handler at all.
        SourcePins.DoesNotContain("WithProject(", DispatchSource);
        var root = SourcePins.Member(
            Read("Program.cs"),
            "private static WorkerResponse WithEngineeringRoot("
        );
        SourcePins.Contains(
            "WithActiveContext(request, session => body(session.EngineeringRoot!))",
            root
        );
        SourcePins.DoesNotContain("session.Project", DispatchSource);
        SourcePins.DoesNotContain("WithSubnetLifecycleProject(", DispatchSource);
        var vci = SourcePins.Member(Read("Program.cs"), "private static WorkerResponse WriteVci(");
        SourcePins.Contains(
            "WithActiveContext(request, session => Success(VciDispatch.Write(session.TiaPortal!",
            vci
        );
    }

    [Fact]
    public void SaveProject_DispatchesLocalSessionSaveAfterFreshIdentityCheck()
    {
        var body = SourcePins.Member(
            Read("Openness/Project/ProjectLifecycleService.cs"),
            "public static ProjectLifecycleResultInfo SaveProject("
        );
        SourcePins.Ordered(
            body,
            "EnsureRequestedContext(session, projectPath)",
            "Owner: LocalSessionOwner",
            "ValidateExpectedImmediatelyBeforeMutation(",
            "LocalSession.Save()",
            "LocalResult(\"save_project\"",
            "RequireStandaloneOwner().Project",
            "ValidateExpectedImmediatelyBeforeMutation(",
            "project.Save()"
        );
        SourcePins.DoesNotContain(".Close(", body);
        SourcePins.DoesNotContain(".CloseAndCommit(", body);
    }

    [Fact]
    public void StatusReadsUseActiveContextAndMutationRequiresStandaloneOwner()
    {
        var service = Read("Openness/Project/ProjectLifecycleService.cs");
        var read = SourcePins.Member(
            service,
            "private static ActiveProjectContext? ResolveProjectForRead("
        );
        SourcePins.Ordered(
            read,
            "session.EnsureConnected(",
            "ProjectOpenGate.Require(session.CurrentProjectPath, requestedProjectPath, mode,",
            "allowRequestedNotOpen: true, allowNoProject: true",
            "return session.ActiveContext"
        );
        SourcePins.DoesNotContain(".Open(", read);
        var resolve = SourcePins.Member(service, "private static void EnsureRequestedContext(");
        SourcePins.Ordered(
            resolve,
            "session.EnsureConnected(",
            "ProjectOpenGate.Require(session.CurrentProjectPath, projectPath, session.AccessMode,",
            "allowRequestedNotOpen: false, allowNoProject: true"
        );
        SourcePins.DoesNotContain(".Open(", resolve);
        SourcePins.DoesNotContain("McpAccessMode.ReadWrite", resolve);
        var mutation = SourcePins.Member(service, "private static Project EnsureProject(");
        SourcePins.Ordered(
            mutation,
            "EnsureRequestedContext(session, projectPath)",
            "RequireStandaloneOwner().Project"
        );
        SourcePins.DoesNotContain(".Open(", mutation);
    }

    [Fact]
    public void Create_RejectsLocalSourceBeforeAnySiemensCreate()
    {
        var body = SourcePins.Member(
            Read("Openness/Project/ProjectLifecycleService.cs"),
            "public static ProjectLifecycleResultInfo CreateProject("
        );
        SourcePins.Ordered(
            body,
            "session.ActiveContext is not null",
            "RequireStandaloneOwner()",
            "session.TiaPortal.Projects.Create("
        );
        SourcePins.Ordered(body, "RequireStandaloneOwner()", ".Create(typeof(Project)");
    }

    [Fact]
    public void LocalContext_HasNoUnconditionalTerminalAction()
    {
        var files = Directory
            .GetFiles(
                Path.Combine(Root, "TiaMcpServer.OpennessWorker"),
                "*.cs",
                SearchOption.AllDirectories
            )
            .Where(f =>
                !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
            );
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            SourcePins.DoesNotContain(".OpenServerProject(", source);
            SourcePins.DoesNotContain(".CloseAndCommit(", source);
            SourcePins.DoesNotContain("LocalSession.Close(", source);
            // LocalSession.Save() is reachable only through the guarded save_project lifecycle call.
            if (
                !file.EndsWith(
                    Path.Combine("Openness", "Project", "ProjectLifecycleService.cs"),
                    StringComparison.Ordinal
                )
            )
                SourcePins.DoesNotContain("LocalSession.Save(", source);
        }
        var lifecycle = Read("Openness/Project/ProjectLifecycleService.cs");
        Assert.Equal(1, SourcePins.Count(lifecycle, "LocalSession.Save("));
        SourcePins.Contains(
            "LocalSession.Save(",
            SourcePins.Member(lifecycle, "public static ProjectLifecycleResultInfo SaveProject(")
        );
        foreach (
            var file in new[]
            {
                "Openness/Project/ProjectLifecycleOwner.cs",
                "Openness/Project/LocalSessionOwner.cs",
            }
        )
        {
            var owner = Read(file);
            SourcePins.DoesNotContain("IDisposable", owner);
            SourcePins.DoesNotContain("void Save(", owner);
            SourcePins.DoesNotContain("void Close(", owner);
        }
        foreach (
            var method in new[]
            {
                "public void Disconnect(",
                "private void SubscribeToPortal(",
                "private bool ClearPortal(",
            }
        )
        {
            var cleanup = SourcePins.Member(Read("Openness/Project/TiaPortalSession.cs"), method);
            SourcePins.DoesNotContain(".Save(", cleanup);
            SourcePins.DoesNotContain(".Close(", cleanup);
            SourcePins.DoesNotContain(".CloseAndCommit(", cleanup);
        }
    }
}
