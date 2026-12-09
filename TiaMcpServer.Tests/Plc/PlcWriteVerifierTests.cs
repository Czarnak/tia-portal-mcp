using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Shared;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

/// <summary>The verifier against a bound plc-write-roundtrip FakeWorker; batches are built by hand.</summary>
[Collection(RealWorkerProcessCollection.Name)]
public sealed class PlcWriteVerifierTests
{
    private const string Scenario = "plc-write-roundtrip";

    private static StructuredOperationBatch Succeeded(params PlcOperationRequest[] items) =>
        StructuredOperationBatch.FromItems(
            items
                .Select(i => new StructuredOperationItem(
                    i.OperationId,
                    i.Operation,
                    OperationBatchStatus.Succeeded,
                    null,
                    null,
                    null,
                    null,
                    Array.Empty<string>()
                ))
                .ToArray()
        );

    /// <summary>
    /// Retains execution evidence, optionally invoking native mutations, then measures verification reads.
    /// </summary>
    private static async Task<(
        PlcWriteVerification Verification,
        string[] PostWriteMethods
    )> VerifyAsync(
        PlcGuardedWriteFixture fixture,
        FakeWorkerRequestLog requests,
        bool mutate,
        params PlcOperationRequest[] items
    )
    {
        var ledger = new PlcExecutionLedger();
        foreach (var item in items)
        {
            var result = mutate
                ? PlcWriteExecutionContract.Normalize(
                    item,
                    await PlcWorkerInvoker.InvokeWriteAsync(fixture.Client, item)
                )
                : ReportedSuccess(
                    new PlcWriteExecutionTargetInfo
                    {
                        Kind = "Tag",
                        DeviceName = "PLC_1",
                        PlcName = "PLC_2",
                        FolderPath = "/",
                        TableName = "Default tag table",
                        Name = item.Name,
                    }
                );
            Assert.True(result.Success, result.Error);
            ledger.Record(item, item, result);
        }
        var before = requests.Methods().Length;
        var verification = await PlcVerificationPolicy.VerifyAsync(
            fixture.Client,
            items,
            ledger,
            Succeeded(items)
        );
        return (verification, requests.Methods().Skip(before).ToArray());
    }

    [Fact]
    public async Task ContentVerificationReportsNewHashWithExactlyOneReExport()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var item = PlcGuardedWriteFixture.UpdateBlock(
            "content",
            "PLC_2/Main",
            await fixture.ReadHashAsync("PLC_2/Main", "xml")
        );

        var (verification, postWrite) = await VerifyAsync(fixture, requests, mutate: true, item);

        Assert.True(verification.Success);
        var check = Assert.Single(verification.Operations);
        Assert.Equal("contentHash", check.Check);
        Assert.Equal(ContentHashRules.Compute("xml", item.Content!), check.ContentHash);
        Assert.NotEqual(item.ExpectedContentHash, check.ContentHash);
        Assert.Equal(new[] { "get_block_content" }, postWrite);
    }

    [Fact]
    public async Task TypeContentVerificationReExportsTheTypeOnce()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var read = await PlcWorkerInvoker.InvokeReadAsync(
            fixture.Client,
            new PlcOperationRequest
            {
                OperationId = "r",
                Operation = "get_type_content",
                TypePath = TypePath,
            }
        );
        var hash = PlcPayloadContract
            .Project(
                new PlcOperationRequest
                {
                    OperationId = "r",
                    Operation = "get_type_content",
                    TypePath = TypePath,
                },
                read
            )
            .Result!.Value.GetProperty("contentHash")
            .GetString()!;
        var item = new PlcOperationRequest
        {
            OperationId = "type",
            Operation = "update_type_content",
            TypePath = TypePath,
            Content = "TYPE x",
            ExpectedContentHash = hash,
        };

        var (verification, postWrite) = await VerifyAsync(fixture, requests, mutate: true, item);

        Assert.True(
            verification.Success,
            string.Join("; ", verification.Operations.Select(o => o.Message))
        );
        Assert.Equal("contentHash", Assert.Single(verification.Operations).Check);
        Assert.Equal(new[] { "get_type_content" }, postWrite);
    }

    private const string TypePath = "Station_1/Types/UDT_Settings";

    [Fact]
    public async Task NonContentItemsAreTrustedWithoutAnyPostWriteRead()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var items = new[]
        {
            PlcGuardedWriteFixture.CreateTable("table"),
            PlcGuardedWriteFixture.CreateTag("tag", "Fresh"),
            new PlcOperationRequest
            {
                OperationId = "delete",
                Operation = "delete_tag",
                PlcName = "PLC_2",
                TableName = "Default tag table",
                Name = "Start",
            },
            PlcGuardedWriteFixture.CreateBlock("block", "PLC_2/FC_Fresh"),
        };

        var (verification, postWrite) = await VerifyAsync(fixture, requests, mutate: true, items);

        Assert.True(verification.Success);
        Assert.All(
            verification.Operations,
            o =>
            {
                Assert.Equal("trusted", o.Check);
                Assert.True(o.Success);
                Assert.Contains("without rejection", o.Message);
            }
        );
        Assert.Equal(4, verification.Operations.Count);
        Assert.Empty(postWrite);
    }

    [Fact]
    public async Task UnwrittenItemIsStillTrustedBecauseOnlyTheOpennessCallIsEvidence()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);

        var (verification, postWrite) = await VerifyAsync(
            fixture,
            requests,
            mutate: false,
            PlcGuardedWriteFixture.CreateTag("ghost", "Ghost")
        );

        Assert.True(verification.Success);
        Assert.Equal("trusted", Assert.Single(verification.Operations).Check);
        Assert.Empty(postWrite);
    }

    [Fact]
    public async Task ContentReExportFailureFailsVerification()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        // Empty_DB exports empty text, so the written content cannot be hashed.
        var item = PlcGuardedWriteFixture.UpdateBlock("content", "Station_1/Empty_DB", "unused");
        var ledger = new PlcExecutionLedger();
        ledger.Record(
            item,
            item,
            ReportedSuccess(
                new PlcWriteExecutionTargetInfo
                {
                    Kind = "Block",
                    DeviceName = "Station_1",
                    PlcName = "PLC_1",
                    Name = "Empty_DB",
                    BlockPath = "PLC_1/Blocks/Empty_DB",
                }
            )
        );

        var verification = await PlcVerificationPolicy.VerifyAsync(
            fixture.Client,
            new[] { item },
            ledger,
            Succeeded(item)
        );

        Assert.False(verification.Success);
        var check = Assert.Single(verification.Operations);
        Assert.Equal(("contentHash", false), (check.Check, check.Success));
        Assert.Contains("could not be re-exported", check.Message);
    }

    private static PlcOperationRequest Tag(
        string id,
        string operation,
        string name,
        Action<PlcOperationRequest>? set = null
    )
    {
        var item = new PlcOperationRequest
        {
            OperationId = id,
            Operation = operation,
            PlcName = "PLC_2",
            TableName = "Default tag table",
            Name = name,
        };
        if (operation == "create_tag")
            item.DataType = "Bool";
        set?.Invoke(item);
        return item;
    }

    public static TheoryData<string> Sequences =>
        new() { "create-delete", "create-update", "delete-recreate", "rename-use" };

    private static PlcOperationRequest[] Sequence(string name) =>
        name switch
        {
            "create-delete" => new[]
            {
                Tag("first", "create_tag", "Temp"),
                Tag("second", "delete_tag", "Temp"),
            },
            "create-update" => new[]
            {
                Tag("first", "create_tag", "Temp"),
                Tag("second", "update_tag", "Temp", i => i.DataType = "Int"),
            },
            "delete-recreate" => new[]
            {
                Tag("first", "delete_tag", "Start"),
                Tag("second", "create_tag", "Start"),
            },
            _ => new[]
            {
                Tag("first", "update_tag", "Start", i => i.NewName = "Go"),
                Tag("second", "update_tag", "Go", i => i.LogicalAddress = "%I0.7"),
            },
        };

    [Theory]
    [MemberData(nameof(Sequences))]
    public async Task SameObjectSequenceVerifiesEffectiveFinalState(string sequence)
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);

        var response = await fixture.RunAsync(false, Sequence(sequence));

        Assert.True(response.Success, System.Text.Json.JsonSerializer.Serialize(response));
        Assert.True(response.Verification!.Success);
        Assert.DoesNotContain(WriteExecution.VerificationFailureMessage, response.Warnings);
        var superseded = response.Verification.Operations[0];
        Assert.True(superseded.Success);
        Assert.Equal("superseded", superseded.Check);
        Assert.Contains("'second'", superseded.Message);
        Assert.NotEqual("superseded", response.Verification.Operations[1].Check);
    }

    [Theory]
    [InlineData(WorkerFailureCategories.StateChanged, "none", "trusted")]
    [InlineData(WorkerFailureCategories.StateChanged, "possible", "superseded")]
    [InlineData(WorkerFailureCategories.EngineeringRejected, "none", "trusted")]
    [InlineData(WorkerFailureCategories.EngineeringRejected, "possible", "superseded")]
    [InlineData(WorkerFailureCategories.PostconditionFailed, "possible", "superseded")]
    public async Task FailedNonContentItemIsOmittedAndPossibleMutationLeavesFinalStateUnverified(
        string category,
        string mutationState,
        string expectedCheck
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var create = Tag("create", "create_tag", "Temp");
        var update = Tag("update", "update_tag", "Temp", i => i.DataType = "Int");
        var created = PlcWriteExecutionContract.Normalize(
            create,
            await PlcWorkerInvoker.InvokeWriteAsync(fixture.Client, create)
        );
        Assert.True(created.Success, created.Error);
        var ledger = new PlcExecutionLedger();
        ledger.Record(create, create, created);
        ledger.Record(
            update,
            update,
            WorkerCallResult.Fail(category, "The update failed.") with
            {
                PlcWriteExecution = new()
                {
                    Target = created.PlcWriteExecution!.Target,
                    MutationState = mutationState,
                },
            }
        );
        var batch = StructuredOperationBatch.FromItems(
            new[]
            {
                new StructuredOperationItem(
                    "create",
                    "create_tag",
                    OperationBatchStatus.Succeeded,
                    null,
                    null,
                    null,
                    null,
                    Array.Empty<string>()
                ),
                new StructuredOperationItem(
                    "update",
                    "update_tag",
                    OperationBatchStatus.Failed,
                    null,
                    new StructuredOperationFailure(category, "The update failed."),
                    null,
                    null,
                    Array.Empty<string>()
                ),
            }
        );
        var before = requests.Methods().Length;

        var verification = await PlcVerificationPolicy.VerifyAsync(
            fixture.Client,
            new[] { create, update },
            ledger,
            batch
        );

        Assert.True(verification.Success);
        var check = Assert.Single(verification.Operations);
        Assert.Equal(("create", expectedCheck), (check.OperationId, check.Check));
        if (expectedCheck == "superseded")
        {
            Assert.Contains("not verified", check.Message);
            Assert.Contains("plc_read", check.Message);
            Assert.DoesNotContain("the final state is verified there", check.Message);
        }
        Assert.Equal(before, requests.Methods().Length);
    }

    private static WorkerCallResult ReportedSuccess(PlcWriteExecutionTargetInfo target) =>
        WorkerCallResult.Ok("unused") with
        {
            PlcWriteExecution = new() { Target = target, MutationState = "possible" },
        };

    [Fact]
    public async Task RejectedDuplicateSupersedesEarlierCreateAndStopsBeforeTheNextItem()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);

        var response = await fixture.RunAsync(
            false,
            Tag("create", "create_tag", "Temp"),
            Tag("duplicate", "create_tag", "Temp"),
            Tag("after", "create_tag", "After")
        );

        Assert.False(response.Success);
        Assert.Equal(
            new[] { "succeeded", "failed", "skipped" },
            response.Batch!.Operations.Select(o => o.Status)
        );
        Assert.Equal(
            WorkerFailureCategories.EngineeringRejected,
            response.Batch.Operations[1].Failure!.Category
        );
        var check = Assert.Single(response.Verification!.Operations);
        Assert.Equal(("create", "superseded"), (check.OperationId, check.Check));
        Assert.True(check.Success);
        Assert.Null(check.ContentHash);
        Assert.Contains("not verified", check.Message);
        Assert.Contains("plc_read", check.Message);
        var inventory = await fixture.InventoryAsync();
        Assert.Contains("Temp", inventory);
        Assert.DoesNotContain("After", inventory);
    }
}
