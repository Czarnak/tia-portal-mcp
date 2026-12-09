using System.Text.Json;
using ModelContextProtocol.Protocol;
using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.ProjectLifecycle;
using TiaMcpServer.Safety;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Tools;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Project;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class LifecycleGuardedContractTests
{
    [Theory]
    [InlineData(nameof(ProjectWriteTools.OpenProject))]
    [InlineData(nameof(ProjectWriteTools.CreateProject))]
    [InlineData(nameof(ProjectWriteTools.SaveProject))]
    [InlineData(nameof(ProjectWriteTools.SaveProjectAs))]
    [InlineData(nameof(ProjectWriteTools.ArchiveProject))]
    [InlineData(nameof(ProjectWriteTools.CloseProject))]
    public void PublicLifecycleMethods_ExposeSingleCallStructuredContract(string methodName)
    {
        var method = typeof(ProjectWriteTools).GetMethod(methodName)!;
        Assert.Equal(typeof(Task<CallToolResult>), method.ReturnType);
        var inputs = method.GetParameters().Select(parameter => parameter.Name).ToArray();
        Assert.Contains("dryRun", inputs);
        Assert.DoesNotContain("acknowledge", inputs);
        Assert.DoesNotContain("options", inputs);
        Assert.DoesNotContain("confirm", inputs);
    }

    [Fact]
    public void LifecyclePayload_WritesRequiredNullMembers()
    {
        using var document = JsonDocument.Parse(
            WorkerJson.SerializePayload(
                new ProjectLifecycleResultInfo { Operation = "close_project" }
            )
        );
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("projectPath").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.RootElement.GetProperty("project").ValueKind);
    }

    [Fact]
    public void NoProjectVerification_RequiresWritableMode_WithoutRequiringAProjectIdentity()
    {
        Assert.False(
            OperationPolicyCatalog.RequiresExpectedSessionIdentity("get_basic_project_status")
        );
        Assert.Equal(
            WorkerFailureCategories.AccessDenied,
            new OperationAccessPolicy(McpAccessMode.ReadOnly)
                .Authorize("get_basic_project_status")!
                .FailureCategory
        );
        Assert.Null(
            new OperationAccessPolicy(McpAccessMode.ReadWrite).Authorize("get_basic_project_status")
        );
        Assert.Null(
            new OperationAccessPolicy(McpAccessMode.Full).Authorize("get_basic_project_status")
        );
        foreach (
            var mutation in new[]
            {
                "save_project",
                "save_project_as",
                "archive_project",
                "close_project",
            }
        )
            Assert.True(OperationPolicyCatalog.RequiresExpectedSessionIdentity(mutation));
    }

    [Theory]
    [InlineData("open_project")]
    [InlineData("create_project")]
    [InlineData("save_project")]
    [InlineData("save_project_as")]
    [InlineData("archive_project")]
    [InlineData("close_project")]
    public async Task Full_Lifecycle_RejectsPlannerEntry(string operation)
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        var source = operation == "create_project" ? null : fixture.SourcePath;
        using var ui = new FakeWorkerUiOpenProject(source);
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            binding: new ProjectSessionBinding(source)
        );
        var item = new LifecycleWriteItem(operation)
        {
            ProjectPath = fixture.DestinationPath,
            ForceRebind = true,
            ProjectDirectory = fixture.Root,
            ProjectName = "Created",
            TargetDirectory = fixture.Root,
            TargetName = "Copy",
            ArchiveDirectory = fixture.ArchiveDirectory,
            ArchiveName = "Archive",
            SaveBeforeArchive = false,
            SaveBeforeClose = false,
        };
        var domain = new PlannerExcludingDomain(new LifecycleWriteDomain(client, item));

        var result = await LifecycleTestCalls
            .Execution(client, audit)
            .RunAsync(
                domain,
                new WriteCall<LifecycleWriteItem>([item], false),
                bindingStrategy: new LifecycleBindingStrategy(client)
            );

        LifecycleTestCalls.Succeeded(CanonicalToolDocument.Read(result));
        Assert.Equal(WorkerDispatchState.Sent, domain.MutationDispatch);
    }

    [Fact]
    public async Task Full_CreateNotSent_StillReportsAnAttemptedResult()
    {
        using var fixture = new LifecycleProtocolFixture();
        using var audit = new TempAuditDirectory();
        using var client = FakeWorkerClients.Create(
            McpAccessMode.Full,
            workerPath: Path.Combine(fixture.Root, "missing-worker.exe")
        );
        var item = new LifecycleWriteItem("create_project")
        {
            ProjectDirectory = fixture.Root,
            ProjectName = "Created",
        };
        var domain = new PlannerExcludingDomain(new LifecycleWriteDomain(client, item));

        var result = await LifecycleTestCalls
            .Execution(client, audit)
            .RunAsync(
                domain,
                new WriteCall<LifecycleWriteItem>([item], false),
                bindingStrategy: new LifecycleBindingStrategy(client)
            );

        var document = CanonicalToolDocument.Read(result);
        Assert.Equal(WorkerDispatchState.NotSent, domain.MutationDispatch);
        Assert.False(result.IsError);
        Assert.False(document.GetProperty("success").GetBoolean());
        LifecycleTestCalls.Phase(document, "applied");
        Assert.Equal(JsonValueKind.Null, document.GetProperty("error").ValueKind);
        Assert.Equal(JsonValueKind.Null, document.GetProperty("effects").ValueKind);
        Assert.Equal("failed", document.GetProperty("result").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, document.GetProperty("verification").ValueKind);
        Assert.Equal(ProjectBindingSnapshot.UnboundState, client.BindingSnapshot.State);
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "Created")));
        Assert.Equal(1, LifecycleTestCalls.AuditCount(audit));
    }

    private sealed class PlannerExcludingDomain(
        IWriteDomain<
            LifecycleWriteItem,
            LifecycleEffects,
            StandaloneToolOutcome<ProjectStatusInfo>,
            LifecycleWriteResponse
        > domain
    )
        : IWriteDomain<
            LifecycleWriteItem,
            LifecycleEffects,
            StandaloneToolOutcome<ProjectStatusInfo>,
            LifecycleWriteResponse
        >
    {
        public WorkerDispatchState? MutationDispatch { get; private set; }
        public string ToolName => domain.ToolName;
        public string ContractVersion => domain.ContractVersion;
        public bool ConfirmsEveryCall => domain.ConfirmsEveryCall;

        public bool ConfirmsCall(IReadOnlyList<LifecycleWriteItem> items) =>
            domain.ConfirmsCall(items);

        public bool PlansBeforeApply(IReadOnlyList<LifecycleWriteItem> items) =>
            domain.PlansBeforeApply(items);

        public IEnumerable<string> CapabilityOperations(IReadOnlyList<LifecycleWriteItem> items) =>
            domain.CapabilityOperations(items);

        public string DescribeForConfirmation(
            IReadOnlyList<LifecycleWriteItem> items,
            IReadOnlyList<ItemPlan<LifecycleEffects>> plans
        ) => domain.DescribeForConfirmation(items, plans);

        public WriteValidation Validate(
            IReadOnlyList<LifecycleWriteItem> items,
            McpAccessMode mode
        ) => domain.Validate(items, mode);

        public WriteToolError? ValidateBound(
            IReadOnlyList<LifecycleWriteItem> items,
            ProjectBindingSnapshot binding
        ) => domain.ValidateBound(items, binding);

        public Task<DirectApplyPreparation> PrepareDirectApplyAsync(
            IReadOnlyList<LifecycleWriteItem> items,
            ProjectBindingSnapshot binding,
            CancellationToken cancellationToken
        ) => domain.PrepareDirectApplyAsync(items, binding, cancellationToken);

        public Task<WritePlan<LifecycleEffects>> PlanAsync(
            IReadOnlyList<LifecycleWriteItem> items
        ) => throw new InvalidOperationException("Full lifecycle execution reached PlanAsync.");

        public IReadOnlyList<FiredGuard> EvaluateGuards(
            IReadOnlyList<LifecycleWriteItem> items,
            IReadOnlyList<ItemPlan<LifecycleEffects>> plans
        ) => domain.EvaluateGuards(items, plans);

        public Task<ItemReplan<LifecycleEffects>> ReplanAsync(LifecycleWriteItem item) =>
            throw new InvalidOperationException("Full lifecycle execution reached ReplanAsync.");

        public async Task<WorkerCallResult> MutateAsync(LifecycleWriteItem item)
        {
            var result = await domain.MutateAsync(item);
            MutationDispatch = result.DispatchState;
            return result;
        }

        public bool? MayHaveMutated(LifecycleWriteItem item, WorkerCallResult result) =>
            domain.MayHaveMutated(item, result);

        public JsonElement? ResolvedOperationForAudit(LifecycleWriteItem item) =>
            domain.ResolvedOperationForAudit(item);

        public StructuredOperationItem Project(LifecycleWriteItem item, WorkerCallResult result) =>
            domain.Project(item, result);

        public Task<StandaloneToolOutcome<ProjectStatusInfo>?> VerifyAsync(
            StructuredOperationBatch batch
        ) => domain.VerifyAsync(batch);

        public bool VerificationSucceeded(StandaloneToolOutcome<ProjectStatusInfo>? verification) =>
            domain.VerificationSucceeded(verification);

        public LifecycleWriteResponse Compose(
            WriteReport<LifecycleEffects, StandaloneToolOutcome<ProjectStatusInfo>> report
        ) => domain.Compose(report);
    }
}
