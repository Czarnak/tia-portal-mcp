using TiaMcpServer.Contracts.Json;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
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

    [Theory]
    [InlineData("create_type_group", PlcWriteMutationStates.Possible, false, false, true)]
    [InlineData("create_type_group", PlcWriteMutationStates.Possible, true, false, true)]
    [InlineData("create_type_group", PlcWriteMutationStates.Possible, true, true, true)]
    [InlineData("delete_type_group", PlcWriteMutationStates.Possible, true, false, false)]
    [InlineData("delete_type_group", PlcWriteMutationStates.None, true, true, true)]
    public async Task FailedTypeGroupWriteVerifiesDescendantUnlessItMayHaveDeletedIt(
        string groupOperation,
        string mutationState,
        bool includePriorGroup,
        bool hasLaterTarget,
        bool expectsReadBack
    )
    {
        const string groupPath = "Station_1/Types/G";
        const string typeSelector = "Station_1/UDT_Settings";
        const string format = "source";
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);

        // The short selector resolves the export; the scripted receipts supply the canonical hierarchy.
        var export = await fixture.Client.GetTypeContentAsync(typeSelector, format: format);
        Assert.True(export.Success, export.Error);
        var content = Assert.IsType<string>(export.Payload);
        var contentHash = ContentHashRules.Compute(format, content);
        var update = new PlcOperationRequest
        {
            OperationId = "update",
            Operation = "update_type_content",
            TypePath = typeSelector,
            Format = format,
            Content = content,
            ExpectedContentHash = contentHash,
        };
        var groupTarget = new PlcWriteExecutionTargetInfo
        {
            DeviceName = "Station_1",
            PlcName = "PLC_1",
            Kind = "TypeGroup",
            Name = "G",
            TypePath = "PLC_1/Types/G",
        };
        var ledger = new PlcExecutionLedger();
        var items = new List<PlcOperationRequest>();
        if (includePriorGroup)
        {
            var group = new PlcOperationRequest
            {
                OperationId = "group",
                Operation = "create_type_group",
                TypePath = groupPath,
            };
            items.Add(group);
            ledger.Record(group, group, ReportedSuccess(groupTarget));
        }
        items.Add(update);
        ledger.Record(
            update,
            update,
            ReportedSuccess(
                new PlcWriteExecutionTargetInfo
                {
                    DeviceName = groupTarget.DeviceName,
                    PlcName = groupTarget.PlcName,
                    Kind = "Type",
                    Name = "UDT_Settings",
                    TypePath = "PLC_1/Types/G/UDT_Settings",
                }
            )
        );

        var later = new PlcOperationRequest
        {
            OperationId = "later",
            Operation = groupOperation,
            TypePath = groupPath,
        };
        var failure = WorkerCallResult.Fail(
            WorkerFailureCategories.EngineeringRejected,
            "Group write failed."
        ) with
        {
            PlcWriteExecution = new()
            {
                Target = hasLaterTarget ? groupTarget : null,
                MutationState = mutationState,
            },
        };
        ledger.Record(later, later, failure);
        var batch = StructuredOperationBatch.FromItems(
            Succeeded(items.ToArray())
                .Operations.Append(PlcPayloadContract.ProjectWrite(later, failure))
                .ToArray()
        );
        items.Add(later);
        var before = requests.Methods().Length;

        var verification = await PlcVerificationPolicy.VerifyAsync(
            fixture.Client,
            items,
            ledger,
            batch
        );

        Assert.Equal(1, batch.Counts.Failed);
        Assert.Equal(
            WorkerFailureCategories.EngineeringRejected,
            batch.Operations[^1].Failure!.Category
        );
        Assert.True(verification.Success);
        Assert.DoesNotContain(verification.Operations, check =>
            check.OperationId == later.OperationId
        );
        if (includePriorGroup)
        {
            var groupCheck = Assert.Single(verification.Operations, check =>
                check.OperationId == "group"
            );
            Assert.Equal(
                mutationState == PlcWriteMutationStates.None ? "trusted" : "superseded",
                groupCheck.Check
            );
        }

        var check = Assert.Single(verification.Operations, result =>
            result.OperationId == update.OperationId
        );
        var postWrite = requests.Methods().Skip(before);
        if (expectsReadBack)
        {
            Assert.Equal("contentHash", check.Check);
            Assert.Equal(contentHash, check.ContentHash);
            Assert.True(Assert.IsType<PlcReadBackEvidence>(check.ReadBack).RawTextEqual);
            Assert.Equal(new[] { "get_type_content" }, postWrite);
        }
        else
        {
            Assert.Equal("superseded", check.Check);
            Assert.Null(check.ContentHash);
            Assert.Null(check.ReadBack);
            Assert.Empty(postWrite);
        }
    }

    [Fact]
    public async Task CreateTypeReExportsExactlyOnceAndDeleteTypeHasNoReadBack()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var create = new PlcOperationRequest
        {
            OperationId = "create",
            Operation = "create_type",
            TypePath = "Station_1/Types/UDT_Fresh",
            Content = "TYPE \"UDT_Fresh\"\nSTRUCT\n    Enabled : Bool;\nEND_STRUCT;\nEND_TYPE",
        };
        var delete = new PlcOperationRequest
        {
            OperationId = "delete",
            Operation = "delete_type",
            TypePath = create.TypePath,
        };

        var (created, createReads) = await VerifyAsync(fixture, requests, mutate: true, create);
        var (deleted, deleteReads) = await VerifyAsync(fixture, requests, mutate: true, delete);

        Assert.True(created.Success);
        var createCheck = Assert.Single(created.Operations);
        Assert.Equal("contentHash", createCheck.Check);
        Assert.Equal(ContentHashRules.Compute("source", create.Content!), createCheck.ContentHash);
        Assert.Equal(new[] { "get_type_content" }, createReads);
        Assert.True(deleted.Success);
        Assert.Equal("trusted", Assert.Single(deleted.Operations).Check);
        Assert.Empty(deleteReads);
    }

    [Fact]
    public async Task CreateThenDeleteSkipsSupersededTypeReadBack()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var create = new PlcOperationRequest
        {
            OperationId = "create",
            Operation = "create_type",
            TypePath = "Station_1/Types/UDT_Fresh",
            Content = "TYPE \"UDT_Fresh\"\nSTRUCT\n    Enabled : Bool;\nEND_STRUCT;\nEND_TYPE",
        };
        var delete = new PlcOperationRequest
        {
            OperationId = "delete",
            Operation = "delete_type",
            TypePath = "Station_1/UDT_Fresh",
        };

        var (verification, reads) = await VerifyAsync(
            fixture,
            requests,
            mutate: true,
            create,
            delete
        );

        Assert.True(verification.Success);
        Assert.Equal(
            new[] { "superseded", "trusted" },
            verification.Operations.Select(check => check.Check)
        );
        Assert.Empty(reads);
    }

    private const string TypePath = "Station_1/Types/UDT_Settings";

    [Fact]
    public async Task OtherNonContentOperations_StayTrusted()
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
        Assert.All(verification.Operations, o =>
        {
            Assert.Equal("trusted", o.Check);
            Assert.True(o.Success);
            Assert.Contains("without rejection", o.Message);
            Assert.Null(o.TagStateDifferences);
        });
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

    [Fact]
    public async Task UpdateTag_CompletedItem_GetsTagStateCheck()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);
        var update = Tag("update", "update_tag", "Start", i => i.ExternalWritable = false);

        var (verification, postWrite) = await VerifyAsync(fixture, requests, mutate: true, update);

        Assert.True(verification.Success);
        var check = Assert.Single(verification.Operations);
        Assert.Equal(("update", "tagState", true), (check.OperationId, check.Check, check.Success));
        Assert.Null(check.Expected);
        Assert.Null(check.Actual);
        Assert.Empty(check.TagStateDifferences!);
        Assert.Contains("0 difference(s)", check.Message);
        Assert.Empty(postWrite);
    }

    [Fact]
    public async Task UpdateTag_Superseded_StaysSuperseded()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, Scenario);

        var response = await fixture.RunAsync(false, Sequence("rename-use"));

        Assert.True(response.Success);
        Assert.Collection(
            response.Verification!.Operations,
            first =>
            {
                Assert.Equal("superseded", first.Check);
                Assert.Null(first.TagStateDifferences);
            },
            second => Assert.Equal("tagState", second.Check)
        );
    }

    [Fact]
    public async Task UpdateTag_Failed_HasNoVerificationEntry()
    {
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        var update = Tag("update", "update_tag", "Start", i => i.NewName = "Taken");
        var ledger = new PlcExecutionLedger();
        var rejection = WorkerCallResult.Fail(
            WorkerFailureCategories.PostconditionFailed,
            "Collision."
        );
        ledger.Record(update, update, rejection);
        var batch = StructuredOperationBatch.FromItems([
            PlcPayloadContract.ProjectWrite(update, rejection),
        ]);

        var verification = await PlcVerificationPolicy.VerifyAsync(client, [update], ledger, batch);

        Assert.Empty(verification.Operations);
    }

    [Fact]
    public async Task UpdateTag_FailedAfterEarlierSetters_ReportsAppliedAndUnappliedProperties()
    {
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        var create = Tag("create", "create_tag", "Start");
        var update = Tag("update", "update_tag", "Start", i =>
        {
            i.NewName = "Renamed";
            i.DataType = "Bool";
            i.ExternalAccessible = false;
        });
        var target = new PlcWriteExecutionTargetInfo
        {
            Kind = "Tag",
            DeviceName = "Station_1",
            PlcName = "PLC_1",
            FolderPath = "/",
            TableName = "Default tag table",
            Name = "Start",
        };
        var rejection = WorkerCallResult.Fail(
            WorkerFailureCategories.EngineeringRejected,
            "Rejected."
        ) with
        {
            PlcWriteExecution = new()
            {
                Target = target,
                MutationState = PlcWriteMutationStates.Possible,
                TagUpdate = new() { Before = State("Start"), Observed = State("Renamed") },
            },
        };
        var ledger = new PlcExecutionLedger();
        ledger.Record(create, create, ReportedSuccess(target));
        ledger.Record(update, update, rejection);
        var batch = StructuredOperationBatch.FromItems([
            Assert.Single(Succeeded(create).Operations),
            PlcPayloadContract.ProjectWrite(update, rejection),
        ]);

        var verification = await PlcVerificationPolicy.VerifyAsync(
            client,
            [create, update],
            ledger,
            batch
        );

        Assert.Collection(
            verification.Operations,
            first =>
            {
                Assert.Equal("superseded", first.Check);
                Assert.Contains("the final state is verified there", first.Message);
            },
            failed =>
            {
                Assert.Equal(("update", "tagState"), (failed.OperationId, failed.Check));
                Assert.Contains("engineering_rejected", failed.Message);
                Assert.Contains("applied: newName", failed.Message);
                Assert.Contains("not as requested: externalAccessible", failed.Message);
                Assert.Equal(
                    [
                        new("newName", "applied", "Renamed", "Start", "Renamed"),
                        new("externalAccessible", "mismatch", "false", "true", "true"),
                    ],
                    failed.TagStateDifferences!
                );
            }
        );

        static PlcTagStateInfo State(string name) =>
            new()
            {
                Name = name,
                DataTypeName = "Bool",
                LogicalAddress = "%I0.0",
                ExternalAccessible = true,
                ExternalVisible = true,
                ExternalWritable = true,
            };
    }

    [Fact]
    public async Task TagStateDifferences_NeverChangeVerificationSuccess()
    {
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        var update = Tag("update", "update_tag", "Start", i => i.ExternalWritable = true);
        var state = new PlcTagStateInfo
        {
            Name = "Start",
            DataTypeName = "Bool",
            LogicalAddress = "%I0.0",
            ExternalAccessible = false,
            ExternalVisible = false,
            ExternalWritable = false,
        };
        var payload = WorkerJson.SerializePayload(
            new TagMutationResultInfo
            {
                Operation = "update_tag",
                Before = state,
                Observed = state,
            }
        );
        var ledger = new PlcExecutionLedger();
        ledger.Record(update, update, WorkerCallResult.Ok(payload));

        var verification = await PlcVerificationPolicy.VerifyAsync(
            client,
            [update],
            ledger,
            Succeeded(update)
        );

        Assert.True(verification.Success);
        var check = Assert.Single(verification.Operations);
        Assert.True(check.Success);
        Assert.Equal("tagState", check.Check);
        var difference = Assert.Single(check.TagStateDifferences!);
        Assert.Equal(("externalWritable", "mismatch"), (difference.Property, difference.Kind));
    }

    [Fact]
    public async Task UpdateTag_ReadBackError_StaysTrustedAndSucceeds()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(
            audit,
            "plc-write-update-tag-read-back-error"
        );
        var update = Tag("update", "update_tag", "Start", i => i.ExternalWritable = false);

        var (verification, postWrite) = await VerifyAsync(fixture, requests, mutate: true, update);

        Assert.True(verification.Success);
        var check = Assert.Single(verification.Operations);
        Assert.Equal("trusted", check.Check);
        Assert.Contains("scripted tag read-back failure", check.Message);
        Assert.Null(check.TagStateDifferences);
        Assert.Empty(postWrite);
    }

    [Fact]
    public async Task UpdateTag_MissingLedgerState_StaysTrusted()
    {
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        var update = Tag("update", "update_tag", "Start", i => i.ExternalWritable = false);

        var verification = await PlcVerificationPolicy.VerifyAsync(
            client,
            [update],
            new PlcExecutionLedger(),
            Succeeded(update)
        );

        Assert.True(verification.Success);
        var check = Assert.Single(verification.Operations);
        Assert.Equal("trusted", check.Check);
        Assert.Contains("no read-back evidence", check.Message);
        Assert.Null(check.TagStateDifferences);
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
