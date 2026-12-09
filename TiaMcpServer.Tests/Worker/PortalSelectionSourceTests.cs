using System.Text.RegularExpressions;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Worker;

// These tests pin worker call boundaries that cannot execute in the net10 test process.
// Stub/source evidence does not qualify live Siemens attachment and detachment behavior.
public sealed class PortalSelectionSourceTests
{
    private static string Read(string file) => SourcePins.Read("TiaMcpServer.OpennessWorker", file);

    private static string Selection =>
        SourcePins.Member(
            Read("Openness/Project/TiaPortalSession.cs"),
            "public PortalProjectSelectionInfo SelectPortalProject(string? projectPath, int? requestedProcessId)"
        );

    [Fact]
    public void ListingRequestMatchesCatalogAndBothWorkerDispatches()
    {
        var host = SourcePins.Read("TiaMcpServer", "Worker", "OpennessWorkerClient.Binding.cs");
        var list = SourcePins.Member(host, "async Task<WorkerCallResult?> List()");
        var request = Regex.Match(list, "Method=\"([^\"]+)\"");
        Assert.True(request.Success);
        var operation = request.Groups[1].Value;
        Assert.Equal("list_tia_portal_processes", operation);
        Assert.True(OperationPolicyCatalog.IsAllowed(McpAccessMode.ReadOnly, operation));
        var workerDispatch = Regex.Match(
            Read("Program.cs"),
            "\"([^\"]+)\"=>ListPortalProcesses\\(request\\)"
        );
        Assert.True(workerDispatch.Success);
        Assert.Equal(operation, workerDispatch.Groups[1].Value);
        var fake = SourcePins.Read("TiaMcpServer.FakeWorker", "Program.cs");
        SourcePins.Contains($"if (currentMethod == \"{operation}\")", fake);
    }

    [Fact]
    public void ListingBypassesWithSession()
    {
        var body = SourcePins.Member(
            Read("Program.cs"),
            "private static WorkerResponse ListPortalProcesses("
        );
        SourcePins.Contains("Execute(", body);
        SourcePins.DoesNotContain("WithSession(", body);
        SourcePins.DoesNotContain("EnsureConnected(", body);
        SourcePins.Contains("TiaPortalProcessInventory.Read()", body);
    }

    [Fact]
    public void SelectionBypassesWithSession()
    {
        var body = SourcePins.Member(
            Read("Program.cs"),
            "private static WorkerResponse SelectPortalProject("
        );
        SourcePins.Contains("Execute(", body);
        SourcePins.DoesNotContain("WithSession(", body);
        SourcePins.DoesNotContain("EnsureConnected(", body);
        SourcePins.Contains("WorkerFailureCategories.ValidationError", body);
    }

    [Fact]
    public void SelectionValidatesSuppliedIdentityBeforeLookup()
    {
        var body = SourcePins.Member(
            Read("Program.cs"),
            "private static WorkerResponse SelectPortalProject("
        );
        var validationIndex = SourcePins.IndexOf(
            body,
            "ValidateExpectedSessionIdentityForRequest("
        );
        var lookupIndex = SourcePins.IndexOf(body, "_sharedSession.SelectPortalProject(");
        Assert.True(validationIndex >= 0 && lookupIndex > validationIndex);
        SourcePins.Contains("allowMissingExpectedIdentity: true", body);
        SourcePins.Contains("useCachedIdentity: true", body);
        var validation = SourcePins.Member(
            Read("Openness/Project/TiaPortalSession.cs"),
            "public void ValidateExpectedSessionIdentity("
        );
        SourcePins.Contains(
            "useCachedIdentity ? GetCachedSessionIdentity() : GetSessionIdentity()",
            validation
        );
    }

    [Fact]
    public void SelectPortalProjectNeverOpensClosesOrSaves()
    {
        SourcePins.DoesNotContain("OpenProject(", Selection);
        SourcePins.DoesNotContain(".Open(", Selection);
        SourcePins.DoesNotContain(".Close(", Selection);
        SourcePins.DoesNotContain(".Save", Selection);
    }

    [Fact]
    public void SelectPortalProjectDoesNotReuseSelectOpenProject()
    {
        SourcePins.DoesNotContain("SelectOpenProject(", Selection);
        SourcePins.Contains("SelectProjectIndex(", Selection);
        SourcePins.Contains("AdoptContext(", Selection);
    }

    [Fact]
    public void DisconnectUnsubscribesBeforeRelease()
    {
        var body = SourcePins.Member(
            Read("Openness/Project/TiaPortalSession.cs"),
            "public void Disconnect("
        );
        var release = SourcePins.IndexOf(body, "portal?.Dispose()");
        Assert.True(release >= 0);
        foreach (
            var before in new[]
            {
                "Notification -=",
                "Confirmation -=",
                "Disposed -=",
                "SetActiveContext(null)",
                "_selectedProjectPath = null",
                "ClearPortal(portal, unexpectedDisposal: false)",
            }
        )
            Assert.True(
                SourcePins.IndexOf(body, before) >= 0 && SourcePins.IndexOf(body, before) < release,
                before
            );
        Assert.True(
            SourcePins.IndexOf(body, "ClearPortal(") < SourcePins.IndexOf(body, "Disposed -=")
        );
        SourcePins.Contains(
            "SetPortalHandle(null, null)",
            SourcePins.Member(
                Read("Openness/Project/TiaPortalSession.cs"),
                "private bool ClearPortal("
            )
        );
    }

    [Fact]
    public void GuardRunsBeforeDisconnect()
    {
        var disconnect = SourcePins.Member(
            Read("Openness/Project/TiaPortalSession.cs"),
            "public void Disconnect("
        );
        var guardIndex = SourcePins.IndexOf(disconnect, "EvaluatePortalDetach(_tiaPortal)");
        var clearIndex = SourcePins.IndexOf(disconnect, "ClearPortal(");
        Assert.True(guardIndex >= 0 && clearIndex > guardIndex);
    }

    [Fact]
    public void DetachGuardInspectsAttachedProjectsWithoutChangingSelectedHandle()
    {
        var guard = SourcePins.Member(
            Read("Openness/Project/TiaPortalSession.cs"),
            "private static string? EvaluatePortalDetach("
        );
        SourcePins.Contains("ReadAttachedProjectModifiedStates(portal)", guard);
        SourcePins.Contains("ReadAttachedLocalSessionPresence(portal)", guard);
        SourcePins.Contains("PortalDetachGuard.EvaluateProjects(", guard);
        var read = SourcePins.Member(
            Read("Openness/Project/TiaPortalSession.cs"),
            "private static IReadOnlyList<bool?>? ReadAttachedProjectModifiedStates("
        );
        SourcePins.Contains("portal.Projects", read);
        SourcePins.Contains("catch (Exception", read);
        SourcePins.Contains("return null", read);
        SourcePins.DoesNotContain("AdoptProject(", read);
        SourcePins.DoesNotContain("Project =", read);
    }

    [Fact]
    public void TargetOwnerSelectionPrecedesSourceDisconnect()
    {
        var selection = Selection;
        var readIndex = SourcePins.IndexOf(selection, "ReadOpenContexts(target)");
        var selectIndex = SourcePins.IndexOf(selection, "SelectProjectIndex(", readIndex);
        var detachIndex = SourcePins.IndexOf(selection, "Disconnect()");
        Assert.True(readIndex >= 0 && selectIndex > readIndex && detachIndex > selectIndex);
        SourcePins.Contains(
            "WorkerFailureCategories.TargetNotFound",
            selection.Substring(selectIndex, detachIndex - selectIndex)
        );
    }

    [Fact]
    public void ConnectAndListingShareInventory()
    {
        SourcePins.Contains(
            "TiaPortalProcessInventory.Read()",
            SourcePins.Member(Read("Openness/Project/TiaPortalSession.cs"), "public void Connect(")
        );
        var inventory = Read("Openness/Project/TiaPortalProcessInventory.cs");
        SourcePins.Contains("TiaPortal.GetProcesses()", inventory);
        SourcePins.DoesNotContain(".Attach()", inventory);
    }

    [Fact]
    public void MainDisposesSharedSessionAfterLoop()
    {
        var body = SourcePins.Member(Read("Program.cs"), "private static void Main(");
        SourcePins.Contains("finally", body);
        Assert.True(
            SourcePins.IndexOf(body, "_sharedSession.Dispose()")
                > SourcePins.IndexOf(body, "Console.In.ReadLine()")
        );
    }
}
