using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Plc;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

// These tests qualify host admission and IPC dispatch. Native library state is exercised
// by the real-importer worker tests and the separately scoped native acceptance report.
[Collection(RealWorkerProcessCollection.Name)]
public sealed class PlcLibraryInstancePreviewTests
{
    private const string Scenario = "plc-write-roundtrip";
    private const string InspectMethod = "inspect_plc_write_target";
    private const string EditGuard = "plc_library_instance_edit";
    private const string DeleteGuard = "plc_library_test_instance_delete";

    [Theory]
    [InlineData("update_block_logic")]
    [InlineData("update_type_content")]
    [InlineData("patch_block_logic")]
    public async Task LinkedContentPreviewDescribesWithoutLibraryInspection(string operation)
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var item = await ContentRequestAsync(fixture, operation);

        var response = await fixture.RunAsync(true, item);

        Assert.Equal("preview", response.Phase);
        Assert.True(response.Success);
        Assert.Single(response.Effects);
        Assert.DoesNotContain(response.Guards, guard => guard.Id is EditGuard or DeleteGuard);
        Assert.DoesNotContain(InspectMethod, requests.Methods());
        Assert.Null(response.Batch);
        Assert.DoesNotContain(
            requests.Methods(),
            method => PlcOperationCatalog.WriteOperationNames.Contains(method)
        );
    }

    [Theory]
    [InlineData("delete_block", "Station_1/Blocks/Motors/FB_Motor")]
    [InlineData("delete_block_group", "Station_1/Blocks/Motors")]
    public async Task DeletionPreviewDescribesWithoutLibraryInspection(
        string operation,
        string path
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);

        var response = await fixture.RunAsync(
            true,
            new PlcOperationRequest
            {
                OperationId = "delete",
                Operation = operation,
                BlockPath = path,
            }
        );

        Assert.Equal("preview", response.Phase);
        Assert.True(response.Success);
        Assert.Single(response.Effects);
        Assert.DoesNotContain(response.Guards, guard => guard.Id is EditGuard or DeleteGuard);
        Assert.DoesNotContain(InspectMethod, requests.Methods());
        Assert.Null(response.Batch);
        Assert.DoesNotContain(
            requests.Methods(),
            method => PlcOperationCatalog.WriteOperationNames.Contains(method)
        );
    }

    [Theory]
    [InlineData("update_block_logic")]
    [InlineData("update_type_content")]
    [InlineData("patch_block_logic")]
    public async Task LinkedContentApplyReachesWorkerInsteadOfLibraryGuard(string operation)
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var item = await ContentRequestAsync(fixture, operation);

        var response = await fixture.RunAsync(false, item);

        var workerMethod = operation == "patch_block_logic" ? "update_block_logic" : operation;
        AssertSingleMutationDispatch(requests, workerMethod);
        Assert.DoesNotContain(InspectMethod, requests.Methods());
        Assert.DoesNotContain(response.Guards, guard => guard.Id is EditGuard or DeleteGuard);
        Assert.Equal("applied", response.Phase);
        Assert.True(response.Success);
        Assert.Equal("succeeded", Assert.Single(response.Batch!.Operations).Status);
    }

    [Theory]
    [InlineData("delete_block", "Station_1/Blocks/Motors/FB_Motor")]
    [InlineData("delete_block_group", "Station_1/Blocks/Motors")]
    public async Task InWorkDeletionApplyReachesWorkerInsteadOfLibraryGuard(
        string operation,
        string path
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);

        var response = await fixture.RunAsync(
            false,
            new PlcOperationRequest
            {
                OperationId = "delete",
                Operation = operation,
                BlockPath = path,
            }
        );

        AssertSingleMutationDispatch(requests, operation);
        Assert.DoesNotContain(InspectMethod, requests.Methods());
        Assert.DoesNotContain(response.Guards, guard => guard.Id is EditGuard or DeleteGuard);
        Assert.Equal("applied", response.Phase);
        Assert.True(response.Success);
        Assert.Equal("succeeded", Assert.Single(response.Batch!.Operations).Status);
    }

    [Fact]
    public async Task CreatedGroupDeletionPreviewRetainsDependencyWithoutInspection()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        const string path = "PLC_2/Blocks/PreviewOnly";

        var response = await fixture.RunAsync(
            true,
            new PlcOperationRequest
            {
                OperationId = "create",
                Operation = "create_block_group",
                BlockPath = path,
            },
            new PlcOperationRequest
            {
                OperationId = "delete",
                Operation = "delete_block_group",
                BlockPath = path,
            }
        );

        Assert.Equal("preview", response.Phase);
        Assert.True(response.Success);
        Assert.Equal("create", response.Effects[1].Effect!.DependsOn);
        Assert.DoesNotContain(response.Guards, guard => guard.Id is EditGuard or DeleteGuard);
        Assert.DoesNotContain(InspectMethod, requests.Methods());
        Assert.DoesNotContain(
            requests.Methods(),
            method => PlcOperationCatalog.WriteOperationNames.Contains(method)
        );
    }

    [Theory]
    [InlineData(McpAccessMode.ReadOnly)]
    [InlineData(McpAccessMode.ReadWrite)]
    [InlineData(McpAccessMode.Full)]
    public void RetiredInspectionIsNotAuthorizedInAnyMode(McpAccessMode mode)
    {
        Assert.False(OperationPolicyCatalog.IsAllowed(mode, InspectMethod));
        Assert.Equal(InspectMethod, ProjectCapabilityCatalog.OperationFor(InspectMethod));
        Assert.False(
            ProjectCapabilityCatalog.Supports(
                ProjectContainerKinds.StandaloneProject,
                InspectMethod
            )
        );
        Assert.False(
            ProjectCapabilityCatalog.Supports(ProjectContainerKinds.LocalSession, InspectMethod)
        );
        Assert.False(
            ProjectCapabilityCatalog.Supports(ProjectContainerKinds.ServerProject, InspectMethod)
        );
    }

    private static void AssertSingleMutationDispatch(
        FakeWorkerRequestLog requests,
        string workerMethod
    )
    {
        var methods = requests.Methods();
        Assert.True(
            methods.Count(method => method == workerMethod) == 1,
            $"Expected one '{workerMethod}' mutation dispatch; actual worker methods: {string.Join(", ", methods)}."
        );
    }

    private static async Task<PlcOperationRequest> ContentRequestAsync(
        PlcGuardedWriteFixture fixture,
        string operation
    )
    {
        var format = operation == "patch_block_logic" ? "source" : "xml";
        var block = operation != "update_type_content";
        const string blockPath = "PLC_2/Main";
        const string typePath = "Station_1/Types/UDT_Settings";
        var export = block
            ? await fixture.Client.GetBlockContentAsync(blockPath, format)
            : await fixture.Client.GetTypeContentAsync(typePath, format);
        Assert.True(export.Success, export.Error);
        var request = new PlcOperationRequest
        {
            OperationId = "write",
            Operation = operation,
            BlockPath = block ? blockPath : null,
            TypePath = block ? null : typePath,
            Format = format,
            ExpectedContentHash = ContentHashes.Compute(format, export.Payload),
            Content = operation == "patch_block_logic" ? null : export.Payload,
        };
        if (operation == "patch_block_logic")
            request.Edits =
            [
                new PlcTextEdit
                {
                    OldText = export.Payload,
                    NewText = "// dispatch control\n" + export.Payload,
                },
            ];
        return request;
    }
}
