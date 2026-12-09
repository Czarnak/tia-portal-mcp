using TiaMcpServer.Contracts.Library;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Library;

// The net48 dispatch is Siemens-facing; like ActiveProjectContextSourceTests, these pins guard its routing.
public sealed class LibraryWorkerDispatchTests
{
    private static readonly string Program = SourcePins.Read(
        "TiaMcpServer.OpennessWorker",
        "Program.cs"
    );

    private static string Handler(string name) =>
        SourcePins.Member(Program, $"private static WorkerResponse {name}(WorkerRequest request)");

    [Fact]
    public void EveryLibraryMethod_RoutesThroughWithActiveContext()
    {
        SourcePins.Contains(
            "var m when LibraryReadMethods.All.Contains(m, StringComparer.Ordinal) => ReadLibrary(request),",
            Program
        );
        var body = Handler("ReadLibrary");
        SourcePins.Contains(
            "=> WithActiveContext(request, session => Success(LibraryReader.Read(",
            body
        );
        SourcePins.Contains("session.TiaPortal!, session.EngineeringRoot!, request.Method,", body);
        SourcePins.Contains("LibraryReader.SharedSnapshots", body);
        SourcePins.DoesNotContain("WithEngineeringRoot", body);
    }

    [Fact]
    public void NullLibraryQuery_ThrowsValidationError() =>
        SourcePins.Contains(
            "request.LibraryQuery ?? throw new WorkerOperationException(WorkerFailureCategories.ValidationError,",
            Handler("ReadLibrary")
        );

    [Theory]
    [InlineData("PlanLibraryWrite", "LibraryWritePlanReader.Plan")]
    [InlineData("WriteLibrary", "LibraryWriter.Write")]
    public void LibraryWrites_UseWithActiveContextAndRequiredRequest(string handler, string callee)
    {
        var body = Handler(handler);
        SourcePins.Contains($"=> WithActiveContext(request, session => Success({callee}(", body);
        SourcePins.Contains("session.TiaPortal!, session.EngineeringRoot!, request.Method,", body);
        SourcePins.Contains(
            "request.LibraryWrite ?? throw new WorkerOperationException(WorkerFailureCategories.ValidationError,",
            body
        );
        SourcePins.DoesNotContain("SharedSnapshots", body);
        SourcePins.Contains(
            handler == "PlanLibraryWrite"
                ? "LibraryWriteMethods.GlobalPlan or LibraryWriteMethods.ProjectPlan => PlanLibraryWrite(request),"
                : "var m when LibraryWriteMethods.All.Contains(m, StringComparer.Ordinal) => WriteLibrary(request),",
            Program
        );
    }

    [Fact]
    public void Dispatch_EveryTypeMethodReachesWriter()
    {
        SourcePins.Contains(
            "var m when LibraryWriteMethods.All.Contains(m, StringComparer.Ordinal) => WriteLibrary(request),",
            Program
        );
        var writer = SourcePins.Read(
            "TiaMcpServer.OpennessWorker",
            "Openness",
            "Library",
            "LibraryWriter.cs"
        );
        SourcePins.Contains(
            "if (LibraryWriteMethods.TypeOperations.Contains(item.Operation))",
            writer
        );
        SourcePins.Contains(
            "return LibraryTypeWriter.Write(portal, project, method, item);",
            writer
        );
        foreach (var operation in LibraryWriteMethods.TypeOperations)
            Assert.Contains("library_project_" + operation, LibraryWriteMethods.All);
    }

    [Fact]
    public void Dispatch_MetadataMethodsUseExistingGlobalWriterRoute()
    {
        SourcePins.Contains(
            "var m when LibraryWriteMethods.All.Contains(m, StringComparer.Ordinal) => WriteLibrary(request),",
            Program
        );
        foreach (var operation in new[] { "set_comments", "set_languages" })
        {
            var item = new LibraryWriteRequestInfo { Operation = operation, Scope = "global" };
            Assert.Equal("library_global_" + operation, LibraryWriteMethods.ForItem(item));
            Assert.Equal(LibraryWriteMethods.GlobalPlan, LibraryWriteMethods.PlanFor(item));
            Assert.DoesNotContain("library_project_" + operation, LibraryWriteMethods.All);
        }
    }

    [Fact]
    public void Capability_ProjectAndGlobalTypeMethods()
    {
        foreach (
            var method in LibraryWriteMethods.All.Where(x =>
                LibraryWriteMethods.TypeOperations.Any(operation =>
                    x.EndsWith("_" + operation, StringComparison.Ordinal)
                )
            )
        )
        {
            var global = method.StartsWith("library_global_", StringComparison.Ordinal);
            Assert.Equal(
                global ? "library_write" : "library_project_write",
                ProjectCapabilityCatalog.OperationFor(method)
            );
            Assert.True(
                ProjectCapabilityCatalog.Supports(ProjectContainerKinds.StandaloneProject, method)
            );
            Assert.Equal(
                global,
                ProjectCapabilityCatalog.Supports(ProjectContainerKinds.LocalSession, method)
            );
            Assert.Equal(
                OperationCapability.ProjectMutation,
                OperationPolicyCatalog.GetCapability(method)
            );
        }
    }
}
