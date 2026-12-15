using System.Text.Json;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.Network;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;
using static TiaMcpServer.Tests.Plc.PlcGuardedWriteFixture;

namespace TiaMcpServer.Tests.Plc;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class PlcDirectApplyTests
{
    public static IEnumerable<object[]> Operations() =>
        from operation in PlcOperationCatalog.WriteOperationNames
        from mode in new[] { McpAccessMode.ReadWrite, McpAccessMode.Full }
        select new object[] { operation, mode };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task EveryWriteOperation_AppliesWithoutDescriptivePlanning(
        string operation,
        McpAccessMode mode
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(
            audit,
            "plc-write-roundtrip",
            mode
        );
        var request = await RequestAsync(
            fixture.Client,
            operation,
            async seed => Assert.True((await fixture.RunAsync(false, seed)).Success)
        );
        var auditCount = NetworkGuardedWriteMcpTests.AuditLines(audit.Path).Count();
        var before = requests.Methods().Length;
        var domain = new PlannerForbidden(new PlcWriteDomain(fixture.Client));

        var raw = await fixture.Runner.RunAsync(
            domain,
            new WriteCall<PlcOperationRequest>(new[] { request }, false)
        );

        var response = Document(raw);
        Assert.False(raw.IsError);
        Assert.Equal("applied", response.Phase);
        Assert.True(response.Success, JsonSerializer.Serialize(response));
        Assert.Empty(response.Effects);
        Assert.Equal("succeeded", Assert.Single(response.Batch!.Operations).Status);
        Assert.Equal(operation, response.Batch.Operations[0].Operation);
        Assert.True(response.Verification!.Success);
        Assert.Equal(auditCount + 1, NetworkGuardedWriteMcpTests.AuditLines(audit.Path).Count());
        Assert.DoesNotContain("list_tag_tables", requests.Methods().Skip(before));
        Assert.DoesNotContain("browse_project_tree_v3_snapshot", requests.Methods().Skip(before));
        Assert.DoesNotContain("read_cross_references", requests.Methods().Skip(before));
    }

    [Theory]
    [InlineData("create_type")]
    [InlineData("delete_type")]
    public async Task ReadOnlyDeniesTypeWriteBeforeWorkerDispatch(string operation)
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(
            audit,
            "plc-write-roundtrip",
            McpAccessMode.ReadOnly
        );
        var item = await RequestAsync(fixture.Client, operation, _ => Task.CompletedTask);
        var start = requests.Methods().Length;

        var response = await fixture.RunAsync(false, item);

        Assert.Equal("error", response.Phase);
        Assert.Equal(WorkerFailureCategories.AccessDenied, response.Error!.Category);
        Assert.Equal(start, requests.Methods().Length);
    }

    [Fact]
    public async Task UpdateType_AfterCreateViaAlias_RefusedAtApply()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        var create = await RequestAsync(fixture.Client, "create_type", _ => Task.CompletedTask);
        var update = new PlcOperationRequest
        {
            OperationId = "update",
            Operation = "update_type_content",
            TypePath = "PLC_1/Types/UDT_Fresh",
            ExpectedContentHash = ContentHashRules.Compute("source", create.Content!),
            Content = create.Content!,
        };

        var response = await fixture.RunAsync(false, create, update);

        Assert.Equal("applied", response.Phase);
        Assert.Null(response.Error);
        Assert.False(response.Success);
        Assert.Equal(
            new[] { "succeeded", "failed" },
            response.Batch!.Operations.Select(item => item.Status)
        );
        var failure = response.Batch.Operations[1].Failure!;
        Assert.Equal(WorkerFailureCategories.ValidationError, failure.Category);
        Assert.Contains("created earlier in this call", failure.Message);
        Assert.DoesNotContain("update_type_content", requests.Methods());
        Assert.Equal("contentHash", Assert.Single(response.Verification!.Operations).Check);
    }

    [Fact]
    public async Task InWorkTypeDeletionApplyReachesWorkerInsteadOfLibraryGuard()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        const string typePath = "Station_1/Types/UDT_InWork";
        var seeded = await fixture.RunAsync(
            false,
            new PlcOperationRequest
            {
                OperationId = "create",
                Operation = "create_type",
                TypePath = typePath,
                Content = "TYPE \"UDT_InWork\"\nSTRUCT\n    Enabled : Bool;\nEND_STRUCT;\nEND_TYPE",
            }
        );
        Assert.True(seeded.Success);
        var start = requests.Methods().Length;

        var response = await fixture.RunAsync(
            false,
            new PlcOperationRequest
            {
                OperationId = "delete",
                Operation = "delete_type",
                TypePath = typePath,
            }
        );

        Assert.Equal("applied", response.Phase);
        Assert.False(response.Success);
        Assert.Empty(response.Guards);
        var item = Assert.Single(response.Batch!.Operations);
        Assert.Equal(WorkerFailureCategories.EngineeringRejected, item.Failure!.Category);
        var methods = requests.Methods().Skip(start).ToArray();
        Assert.Single(methods, method => method == "delete_type");
        Assert.DoesNotContain("inspect_plc_write_target", methods);
        Assert.DoesNotContain("read_cross_references", methods);
        Assert.True((await fixture.Client.GetTypeContentAsync(typePath, format: "source")).Success);
    }

    [Fact]
    public async Task Preview_StillDescribesDependentEffectsWithoutMutation()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");

        var response = await fixture.RunAsync(
            true,
            CreateTable("table"),
            CreateTag("tag", "Fresh", table: "Valves")
        );

        Assert.True(response.Success);
        Assert.Equal("preview", response.Phase);
        Assert.Equal(
            new[] { "table", "tag" },
            response.Effects.Select(effect => effect.OperationId)
        );
        Assert.Equal("table", response.Effects[1].Effect!.DependsOn);
        Assert.Null(response.Batch);
        Assert.DoesNotContain("create_tag_table", requests.Methods());
        Assert.DoesNotContain("create_tag", requests.Methods());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchPreparationRefusal_IsOrderedItemFailureAndRetainsAppliedPrefix(
        bool hasPrefix
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        var patch = new PlcOperationRequest
        {
            OperationId = "patch",
            Operation = "patch_block_logic",
            BlockPath = "PLC_2/Main",
            Format = "xml",
            ExpectedContentHash = await fixture.ReadHashAsync("PLC_2/Main", "xml"),
            Edits = new[]
            {
                new PlcTextEdit { OldText = "anchor which is absent", NewText = "replacement" },
            },
        };
        var items = new List<PlcOperationRequest>();
        if (hasPrefix)
            items.Add(CreateTag("before", "Before"));
        items.Add(patch);
        items.Add(CreateTag("after", "After"));

        var raw = await fixture.RunRawAsync(false, items.ToArray());

        var response = Document(raw);
        Assert.False(raw.IsError);
        Assert.Equal("applied", response.Phase);
        Assert.False(response.Success);
        Assert.Null(response.Error);
        Assert.Equal(
            hasPrefix ? new[] { "succeeded", "failed", "skipped" } : new[] { "failed", "skipped" },
            response.Batch!.Operations.Select(item => item.Status)
        );
        Assert.Equal(
            WorkerFailureCategories.ValidationError,
            response.Batch.Operations[hasPrefix ? 1 : 0].Failure!.Category
        );
        Assert.DoesNotContain("update_block_logic", requests.Methods());
        Assert.DoesNotContain(
            response.Verification!.Operations,
            item => item.OperationId is "patch" or "after"
        );
        var inventory = await fixture.InventoryAsync();
        Assert.Equal(hasPrefix, inventory.Contains("Before", StringComparison.Ordinal));
        Assert.DoesNotContain("After", inventory);
        using var record = JsonDocument.Parse(
            Assert.Single(NetworkGuardedWriteMcpTests.AuditLines(audit.Path))
        );
        Assert.False(
            record
                .RootElement.GetProperty("items")[hasPrefix ? 1 : 0]
                .TryGetProperty("resolvedOperation", out _)
        );
    }

    [Fact]
    public async Task InvalidRequest_RejectsBeforeWorkerActivity()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        var before = requests.Methods();

        var response = await fixture.RunAsync(
            false,
            CreateTag("first", "First"),
            new PlcOperationRequest { OperationId = "bad", Operation = "create_tag" }
        );

        Assert.Equal("error", response.Phase);
        Assert.Equal(WorkerFailureCategories.ValidationError, response.Error!.Category);
        Assert.Equal(before, requests.Methods());
    }

    [Theory]
    [InlineData("block", "PLC_2/Blocks")]
    [InlineData("block", "PLC_2/Groups/Main")]
    [InlineData("block", "PLC_2//Main")]
    [InlineData("type", "PLC_2/Types")]
    [InlineData("type", "PLC_2/Groups/UDT")]
    [InlineData("type", "PLC_2//UDT")]
    public async Task MalformedLaterContentPath_RejectsWholeCallBeforeAnyMutation(
        string kind,
        string path
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        var malformed =
            kind == "block"
                ? new PlcOperationRequest
                {
                    OperationId = "bad",
                    Operation = "update_block_logic",
                    BlockPath = path,
                    Format = "source",
                    Content = "FUNCTION Main : Void\nBEGIN\nEND_FUNCTION",
                    ExpectedContentHash = "source:sha256:" + new string('0', 64),
                }
                : new PlcOperationRequest
                {
                    OperationId = "bad",
                    Operation = "update_type_content",
                    TypePath = path,
                    Format = "source",
                    Content = "TYPE UDT\nSTRUCT\nEND_STRUCT;\nEND_TYPE",
                    ExpectedContentHash = "source:sha256:" + new string('0', 64),
                };
        var before = requests.Methods();

        var raw = await fixture.RunRawAsync(
            false,
            CreateTag("first", "MustNotBeCreated"),
            malformed
        );

        var response = Document(raw);
        Assert.True(raw.IsError);
        Assert.Equal("error", response.Phase);
        Assert.Equal(WorkerFailureCategories.ValidationError, response.Error!.Category);
        Assert.Null(response.Batch);
        Assert.Equal(before, requests.Methods());
        Assert.DoesNotContain("MustNotBeCreated", await fixture.InventoryAsync());
    }

    internal static async Task<PlcOperationRequest> RequestAsync(
        OpennessWorkerClient client,
        string operation,
        Func<PlcOperationRequest, Task> seedAsync
    )
    {
        const string table = "Default tag table";
        if (operation == "delete_tag_table")
        {
            await seedAsync(CreateTable("seed", "Disposable"));
            return new()
            {
                OperationId = "write",
                Operation = operation,
                PlcName = "PLC_2",
                TableName = "Disposable",
            };
        }
        if (operation == "delete_type_group")
        {
            await seedAsync(
                new()
                {
                    OperationId = "seed",
                    Operation = "create_type_group",
                    TypePath = "Station_1/Types/Disposable",
                }
            );
            return new()
            {
                OperationId = "write",
                Operation = operation,
                TypePath = "Station_1/Disposable",
            };
        }
        if (operation is "update_block_logic" or "patch_block_logic")
        {
            var export = await client.GetBlockContentAsync("PLC_2/Main", format: "xml");
            Assert.True(export.Success);
            return operation == "update_block_logic"
                ? new()
                {
                    OperationId = "write",
                    Operation = operation,
                    BlockPath = "PLC_2/Main",
                    Format = "xml",
                    ExpectedContentHash = ContentHashRules.Compute("xml", export.Payload),
                    Content = export.Payload,
                }
                : new()
                {
                    OperationId = "write",
                    Operation = operation,
                    BlockPath = "PLC_2/Main",
                    Format = "xml",
                    ExpectedContentHash = ContentHashRules.Compute("xml", export.Payload),
                    Edits = new[]
                    {
                        new PlcTextEdit { OldText = export.Payload, NewText = export.Payload },
                    },
                };
        }
        if (operation == "update_type_content")
        {
            const string path = "Station_1/Types/UDT_Settings";
            var export = await client.GetTypeContentAsync(path, format: "xml");
            Assert.True(export.Success);
            return new()
            {
                OperationId = "write",
                Operation = operation,
                TypePath = path,
                Format = "xml",
                ExpectedContentHash = ContentHashRules.Compute("xml", export.Payload),
                Content = export.Payload,
            };
        }
        return operation switch
        {
            "create_tag_table" => CreateTable("write", "Disposable"),
            "create_tag" => CreateTag("write", "Fresh"),
            "update_tag" => new()
            {
                OperationId = "write",
                Operation = operation,
                PlcName = "PLC_2",
                TableName = table,
                Name = "Start",
                NewName = "Started",
            },
            "delete_tag" => new()
            {
                OperationId = "write",
                Operation = operation,
                PlcName = "PLC_2",
                TableName = table,
                Name = "Start",
            },
            "create_user_constant" => new()
            {
                OperationId = "write",
                Operation = operation,
                PlcName = "Station_1",
                TableName = table,
                Name = "FreshConstant",
                DataType = "Int",
                Value = "42",
            },
            "update_user_constant" => new()
            {
                OperationId = "write",
                Operation = operation,
                PlcName = "Station_1",
                TableName = table,
                Name = "MaxSpeed",
                Value = "200",
            },
            "delete_user_constant" => new()
            {
                OperationId = "write",
                Operation = operation,
                PlcName = "Station_1",
                TableName = table,
                Name = "MaxSpeed",
            },
            "create_block" => CreateBlock("write", "PLC_2/FreshBlock"),
            "delete_block" => new()
            {
                OperationId = "write",
                Operation = operation,
                BlockPath = "Station_1/Blocks/Motors/FB_Motor",
            },
            "create_block_group" => new()
            {
                OperationId = "write",
                Operation = operation,
                BlockPath = "PLC_2/FreshGroup",
            },
            "delete_block_group" => new()
            {
                OperationId = "write",
                Operation = operation,
                BlockPath = "Station_1/Blocks/Motors",
            },
            "create_type" => new()
            {
                OperationId = "write",
                Operation = operation,
                TypePath = "Station_1/Types/UDT_Fresh",
                Content = "TYPE \"UDT_Fresh\"\nSTRUCT\n    Enabled : Bool;\nEND_STRUCT;\nEND_TYPE",
            },
            "delete_type" => new()
            {
                OperationId = "write",
                Operation = operation,
                TypePath = "Station_1/Types/UDT_Settings",
            },
            "create_type_group" => new()
            {
                OperationId = "write",
                Operation = operation,
                TypePath = "Station_1/Types/FreshGroup",
            },
            _ => throw new InvalidOperationException(
                $"Missing direct-apply request for {operation}."
            ),
        };
    }

    private sealed class PlannerForbidden(
        IWriteDomain<
            PlcOperationRequest,
            PlcWriteEffect,
            PlcWriteVerification,
            PlcGuardedWriteResponse
        > inner
    )
        : IWriteDomain<
            PlcOperationRequest,
            PlcWriteEffect,
            PlcWriteVerification,
            PlcGuardedWriteResponse
        >
    {
        public string ToolName => inner.ToolName;
        public string ContractVersion => inner.ContractVersion;

        public bool PlansBeforeApply(IReadOnlyList<PlcOperationRequest> items) =>
            inner.PlansBeforeApply(items);

        public WriteValidation Validate(
            IReadOnlyList<PlcOperationRequest> items,
            McpAccessMode accessMode
        ) => inner.Validate(items, accessMode);

        public Task<WritePlan<PlcWriteEffect>> PlanAsync(
            IReadOnlyList<PlcOperationRequest> items
        ) => throw new InvalidOperationException("descriptive planner called during apply");

        public Task<ItemReplan<PlcWriteEffect>> ReplanAsync(PlcOperationRequest item) =>
            throw new InvalidOperationException("descriptive planner called during apply");

        public IReadOnlyList<FiredGuard> EvaluateGuards(
            IReadOnlyList<PlcOperationRequest> items,
            IReadOnlyList<ItemPlan<PlcWriteEffect>> plans
        ) => inner.EvaluateGuards(items, plans);

        public Task<WorkerCallResult> MutateAsync(PlcOperationRequest item) =>
            inner.MutateAsync(item);

        public bool? MayHaveMutated(PlcOperationRequest item, WorkerCallResult result) =>
            inner.MayHaveMutated(item, result);

        public JsonElement? ResolvedOperationForAudit(PlcOperationRequest item) =>
            inner.ResolvedOperationForAudit(item);

        public StructuredOperationItem Project(PlcOperationRequest item, WorkerCallResult result) =>
            inner.Project(item, result);

        public Task<PlcWriteVerification?> VerifyAsync(StructuredOperationBatch batch) =>
            inner.VerifyAsync(batch);

        public bool VerificationSucceeded(PlcWriteVerification? verification) =>
            inner.VerificationSucceeded(verification);

        public PlcGuardedWriteResponse Compose(
            WriteReport<PlcWriteEffect, PlcWriteVerification> report
        ) => inner.Compose(report);
    }
}
