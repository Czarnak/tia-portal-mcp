using System.Text.Json;
using System.Text.Json.Nodes;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Plc;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Tests.Network;
using TiaMcpServer.Tests.TestSupport;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Plc;

[Collection(RealWorkerProcessCollection.Name)]
public sealed class PlcWriteBudgetTests
{
    private static readonly string Marker = "UNIQUE_EXCERPT_MARKER";

    private static PlcWriteEffect ContentEffect(string id)
    {
        var current = string.Join(
            "\n",
            Enumerable
                .Range(0, 60)
                .Select(i => $"{Marker} current {id} line {i} " + new string('a', 200))
        );
        var requested = string.Join(
            "\n",
            Enumerable
                .Range(0, 60)
                .Select(i => $"{Marker} requested {id} line {i} " + new string('b', 200))
        );
        return new PlcWriteEffect(
            "update_block_logic",
            new PlcTargetIdentity(
                "Block",
                "PLC_1",
                "Station_1",
                null,
                null,
                "Main",
                "PLC_1/Blocks/Main",
                null
            ),
            Array.Empty<PlcFieldChange>(),
            null,
            null,
            PlcContentDiff.Build(current, requested),
            null
        );
    }

    private static PlcGuardedWriteResponse Preview(params PlcWriteEffect[] effects) =>
        new(
            "plc_write",
            PlcWriteContractVersion.Current,
            "preview",
            true,
            null,
            Array.Empty<string>(),
            Array.Empty<WriteGuardReport>(),
            effects.Select((e, i) => new PlcWriteEffectPresentation("op" + i, e, null)).ToArray(),
            null,
            null,
            "per-operation",
            null,
            null
        );

    [Fact]
    public void PreviewReferenceCountsAgainstDocumentBudgetAndOnlyRequiresTheEffect()
    {
        var plain = Preview(ContentEffect("a"));
        var withReference = plain with { PreviewId = "wp1_" + new string('A', 43) };
        var plainLength = CanonicalJson.Serialize(plain).Length;
        var referenceLength = CanonicalJson.Serialize(withReference).Length;
        Assert.True(referenceLength > plainLength);

        var exact = PlcWritePayloadBudget.Apply(withReference, maxDocumentChars: referenceLength);
        Assert.Equal(withReference.PreviewId, exact.PreviewId);
        Assert.NotNull(Assert.Single(exact.Effects).Effect?.ContentDiff);

        var shortened = PlcWritePayloadBudget.Apply(withReference, maxDocumentChars: plainLength);
        Assert.Equal(withReference.PreviewId, shortened.PreviewId);
        Assert.Null(Assert.Single(shortened.Effects).Effect?.ContentDiff);
        Assert.False(shortened.Success);
        Assert.True(((IWritePreviewResponse)shortened).HasRequiredPreviewEvidence);
        Assert.InRange(CanonicalJson.Serialize(shortened).Length, 0, plainLength);

        var omitted = PlcWritePayloadBudget.Apply(withReference, maxItemChars: 50);
        Assert.Null(Assert.Single(omitted.Effects).Effect);
        Assert.False(((IWritePreviewResponse)omitted).HasRequiredPreviewEvidence);
    }

    [Fact]
    public void OversizedDiffEvidenceOmittedWhole()
    {
        // Item limit: the diff alone is dropped; the effect and its identity remain.
        var single = PlcWritePayloadBudget.Apply(Preview(ContentEffect("a")), maxItemChars: 4_000);
        var presented = Assert.Single(single.Effects);
        Assert.NotNull(presented.Effect);
        Assert.Null(presented.Effect!.ContentDiff);
        Assert.Equal("PLC_1/Blocks/Main", presented.Effect.Target.BlockPath);
        Assert.Equal(
            StructuredOperationBatchPayloadBudget.ItemLimitReason,
            presented.Omission!.Reason
        );
        Assert.Equal("plc_read", presented.Omission.RetryTool);
        Assert.False(single.Success);
        Assert.DoesNotContain(Marker, CanonicalJson.Serialize(single));

        // Document limit: whole diffs go first, largest first, until the document fits.
        var effects = Enumerable.Range(0, 4).Select(i => ContentEffect("d" + i)).ToArray();
        var original = CanonicalJson.Serialize(Preview(effects)).Length;
        var bounded = PlcWritePayloadBudget.Apply(
            Preview(effects),
            maxDocumentChars: original * 3 / 4
        );
        Assert.True(CanonicalJson.Serialize(bounded).Length <= original * 3 / 4);
        Assert.All(bounded.Effects, e => Assert.NotNull(e.Effect));
        Assert.Contains(
            bounded.Effects,
            e =>
                e.Effect!.ContentDiff is null
                && e.Omission!.Reason == StructuredOperationBatchPayloadBudget.DocumentLimitReason
        );
        Assert.Contains(
            bounded.Effects,
            e => e.Effect!.ContentDiff is not null && e.Omission is null
        );
    }

    private static PlcGuardedWriteResponse FailedImportResponse(StructuredOperationFailure failure)
    {
        var failed = new StructuredOperationItem(
            "content",
            "update_block_logic",
            OperationBatchStatus.Failed,
            null,
            failure,
            null,
            null,
            Array.Empty<string>()
        );
        return new PlcGuardedWriteResponse(
            "plc_write",
            PlcWriteContractVersion.Current,
            "applied",
            false,
            null,
            Array.Empty<string>(),
            Array.Empty<WriteGuardReport>(),
            Array.Empty<PlcWriteEffectPresentation>(),
            StructuredOperationBatch.FromItems(new[] { failed }),
            new(true, Array.Empty<PlcOperationVerification>(), null),
            "per-operation",
            null,
            null
        );
    }

    // A worker-projected outcome at its 48,000-character bound (#268).
    private static BlockImportOutcomeInfo MaximalProjectedOutcome()
    {
        var report = new CompileCheckReport
        {
            Scope = "plc",
            OverallState = "Error",
            TotalErrorCount = 200,
        };
        for (var plcIndex = 0; plcIndex < 8; plcIndex++)
        {
            var plc = new TiaMcpServer.Contracts.Plc.PlcCompileInfo
            {
                PlcName = "PLC_" + plcIndex,
                State = "Error",
                ErrorCount = plcIndex == 0 ? 200 : 0,
            };
            for (var index = 0; index < 25; index++)
                plc.Messages.Add(
                    new CompileMessageInfo
                    {
                        Description = new string('x', 150),
                        Path = "Network 1",
                        Severity = "Error",
                        Owner = "other",
                        Object = "Group/Helper (FC2)",
                    }
                );
            report.Plcs.Add(plc);
        }
        return TiaMcpServer.OpennessWorker.Openness.Block.BlockImportOutcomeProjection.Project(
            new BlockImportOutcomeInfo
            {
                ImportStage = "completed",
                ImportResultState = "success",
                TargetMutationCommitted = true,
                CompileStage = "failed",
                CompileReport = report,
                FinalReadStage = "succeeded",
                TargetPresent = true,
                ContentRelation = "unknown",
                TemporarySourceState = "not_applicable",
            }
        );
    }

    [Fact]
    public void MaximalImportOutcomeFitsTheDefaultItemBudgetInASucceededTypeResult()
    {
        // Catches: the worker's outcome bound leaving no room for the enclosing type result.
        var outcome = MaximalProjectedOutcome();
        Assert.InRange(CanonicalJson.Serialize(outcome).Length, 40_000, 48_000);
        var typePath = "PLC_1/Types/" + new string('g', 1_000) + "/" + new string('t', 128);
        var result = new PlcTypeImportResult(
            true,
            "update_type_content",
            typePath,
            new string('t', 128),
            "source",
            true,
            0,
            outcome
        );
        var item = new StructuredOperationItem(
            "type",
            "update_type_content",
            OperationBatchStatus.Succeeded,
            CanonicalJson.ToElement(result),
            null,
            null,
            null,
            Array.Empty<string>()
        );
        var response = FailedImportResponse(
            new StructuredOperationFailure(WorkerFailureCategories.WorkerOperationFailed, "x")
        ) with
        {
            Success = true,
            Batch = StructuredOperationBatch.FromItems(new[] { item }),
        };

        var bounded = PlcWritePayloadBudget.Apply(
            response,
            maxItemChars: StructuredOperationBatchPayloadBudget.DefaultItemChars
        );

        var delivered = Assert.Single(bounded.Batch!.Operations);
        Assert.NotNull(delivered.Result);
        Assert.Null(delivered.Omission);
        Assert.Null(bounded.Omission);
    }

    [Fact]
    public void MaximalImportOutcomeOnAFailedItemWithMaximalEngineeringErrorFollowsOmitOutcome()
    {
        var engineeringError = new EngineeringErrorInfo
        {
            Type = "EngineeringTargetInvocationException",
            Message = new string('m', 4_000),
        };
        var response = FailedImportResponse(
            new StructuredOperationFailure(
                WorkerFailureCategories.EngineeringRejected,
                "TIA Portal rejected the operation.",
                MaximalProjectedOutcome(),
                engineeringError
            )
        );

        var bounded = PlcWritePayloadBudget.Apply(response, maxDocumentChars: 20_000);

        var item = Assert.Single(bounded.Batch!.Operations);
        Assert.Equal(engineeringError, item.Failure!.EngineeringError);
        Assert.Null(item.Failure.BlockImportOutcome);
        Assert.NotNull(item.Omission);
        Assert.True(CanonicalJson.Serialize(bounded).Length <= 20_000);
    }

    [Fact]
    public void FailureImportOutcomeOmittedWholeBeforeDocumentOverflow()
    {
        var outcome = new BlockImportOutcomeInfo
        {
            ImportStage = "completed",
            ImportResultState = "success",
            TargetMutationCommitted = true,
            CompileStage = "unavailable",
            FinalReadStage = "unavailable",
            TemporarySourceState = "not_applicable",
            ContentRelation = new string('r', 5_000),
        };
        var response = FailedImportResponse(
            new StructuredOperationFailure(
                WorkerFailureCategories.WorkerOperationFailed,
                "Compile failed.",
                outcome
            )
        );

        var bounded = PlcWritePayloadBudget.Apply(response, maxDocumentChars: 3_000);

        var item = Assert.Single(bounded.Batch!.Operations);
        Assert.Equal("failed", item.Status);
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, item.Failure!.Category);
        Assert.Null(item.Failure.BlockImportOutcome);
        Assert.Equal(
            StructuredOperationBatchPayloadBudget.DocumentLimitReason,
            item.Omission!.Reason
        );
        Assert.True(CanonicalJson.Serialize(bounded).Length <= 3_000);
    }

    [Fact]
    public void FailureImportOutcomeYieldsToDocumentLimitWhileEngineeringErrorStays()
    {
        var outcome = new BlockImportOutcomeInfo
        {
            ImportStage = "unknown",
            ImportResultState = "unavailable",
            TargetMutationCommitted = null,
            CompileStage = "unavailable",
            FinalReadStage = "succeeded",
            TargetPresent = true,
            TemporarySourceState = "not_applicable",
            ContentRelation = new string('r', 5_000),
        };
        var engineeringError = new EngineeringErrorInfo
        {
            Type = "EngineeringTargetInvocationException",
            Message = "The block import was rejected.",
        };
        var response = FailedImportResponse(
            new StructuredOperationFailure(
                WorkerFailureCategories.EngineeringRejected,
                "TIA Portal rejected the operation.",
                outcome,
                engineeringError
            )
        );

        var bounded = PlcWritePayloadBudget.Apply(response, maxDocumentChars: 3_000);

        var item = Assert.Single(bounded.Batch!.Operations);
        Assert.Equal("failed", item.Status);
        Assert.Equal(WorkerFailureCategories.EngineeringRejected, item.Failure!.Category);
        Assert.Equal(engineeringError, item.Failure.EngineeringError);
        Assert.Null(item.Failure.BlockImportOutcome);
        Assert.Equal(
            StructuredOperationBatchPayloadBudget.DocumentLimitReason,
            item.Omission!.Reason
        );
        Assert.True(CanonicalJson.Serialize(bounded).Length <= 3_000);
    }

    private static PlcGuardedWriteResponse WithDiagnostics(
        string phase,
        bool success,
        WriteToolError? error,
        params WriteGuardReport[] guards
    ) =>
        new(
            "plc_write",
            PlcWriteContractVersion.Current,
            phase,
            success,
            error,
            Array.Empty<string>(),
            guards,
            Array.Empty<PlcWriteEffectPresentation>(),
            null,
            null,
            "per-operation",
            null,
            null
        );

    [Fact]
    public void MultiErrorValidationMessageDeliveredIntactWhenWithinBudget()
    {
        var message = string.Join(
            "\n",
            Enumerable.Range(0, 4).Select(i => $"Operation 'op{i}': " + new string('e', 300))
        );
        Assert.True(message.Length > 512);

        var bounded = PlcWritePayloadBudget.Apply(
            WithDiagnostics("error", false, new(WorkerFailureCategories.ValidationError, message))
        );

        Assert.Equal(message, bounded.Error!.Message);
        Assert.Null(bounded.Omission);
    }

    [Fact]
    public void AppliedResponseWithLongGuardMessageKeepsSuccess()
    {
        var guard = new WriteGuardReport(
            "plc_deletes_group_contents",
            "info",
            "op0",
            new string('g', 2_000),
            null
        );

        var bounded = PlcWritePayloadBudget.Apply(WithDiagnostics("applied", true, null, guard));

        Assert.True(bounded.Success);
        Assert.Null(bounded.Omission);
        Assert.Equal(guard.Message, Assert.Single(bounded.Guards).Message);
    }

    [Fact]
    public void OverBudgetDocumentStillCompactsDiagnostics()
    {
        var guard = new WriteGuardReport(
            "plc_deletes_group_contents",
            "info",
            "op0",
            new string('g', 2_000),
            null
        );

        var bounded = PlcWritePayloadBudget.Apply(
            WithDiagnostics("applied", true, null, guard),
            maxDocumentChars: 1_000
        );

        Assert.DoesNotContain("ggggg", Assert.Single(bounded.Guards).Message);
        Assert.Equal("diagnosticDetailsOmitted", bounded.Omission!.Reason);
        Assert.False(bounded.Success);
    }

    [Theory]
    [InlineData(100_000, 3_000)]
    [InlineData(1_000, 100_000)]
    public void DiagnosticOmissionReportsEffectiveDocumentLimit(int itemLimit, int documentLimit)
    {
        var response = WithDiagnostics(
            "applied",
            true,
            new("worker_operation_failed", new string('x', 6_000))
        ) with
        {
            // PLC enters compaction on oversized values, rather than on diagnostic messages alone.
            Effects = [new("op0", ContentEffect("a"), null)],
        };
        var original = CanonicalJson.Serialize(response);

        var bounded = PlcWritePayloadBudget.Apply(response, itemLimit, documentLimit);

        Assert.Equal("diagnosticDetailsOmitted", bounded.Omission!.Reason);
        Assert.Equal(documentLimit, bounded.Omission.LimitChars);
        Assert.Equal(original.Length, bounded.Omission.OriginalChars);
        Assert.Equal("plc_read", bounded.Omission.RetryTool);
        Assert.False(bounded.Success);
        Assert.Equal(original, CanonicalJson.Serialize(response));
        Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentLimit);
    }

    [Fact]
    public async Task ProtectedCoreOverDocumentLimitRejectedBeforeWorker()
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        var before = requests.Methods().Length;
        // U+0001 remains escaped to six characters in every identity copy.
        var items = Enumerable
            .Range(0, 50)
            .Select(i =>
                PlcGuardedWriteFixture.CreateTag(
                    i.ToString("D3") + new string('\u0001', 253),
                    "Tag" + i
                )
            )
            .ToArray();
        Assert.Equal(50, items.Select(item => item.OperationId).Distinct().Count());
        Assert.All(items, item => Assert.Equal(256, item.OperationId.Length));
        Assert.True(
            PlcWritePayloadBudget.MeasureProtectedCore(items)
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        );

        var response = await fixture.RunAsync(false, items);

        Assert.Equal("error", response.Phase);
        Assert.Equal(WorkerFailureCategories.ValidationError, response.Error!.Category);
        Assert.Contains("smaller plc_write calls", response.Error.Message);
        Assert.Equal(before, requests.Methods().Length);
        Assert.Single(NetworkGuardedWriteMcpTests.AuditLines(audit.Path));
    }

    [Theory]
    [InlineData('<')]
    [InlineData('\u4e00')]
    public void ProtectedCoreWithLiteralIdentitiesIsAdmitted(char identityCharacter)
    {
        var items = Enumerable
            .Range(0, 50)
            .Select(i =>
                PlcGuardedWriteFixture.CreateTag(
                    i.ToString("D3") + new string(identityCharacter, 253),
                    "Tag" + i
                )
            )
            .ToArray();
        Assert.Equal(50, items.Select(item => item.OperationId).Distinct().Count());
        Assert.All(items, item => Assert.Equal(256, item.OperationId.Length));
        Assert.True(
            PlcWritePayloadBudget.MeasureProtectedCore(items)
                <= StructuredOperationBatchPayloadBudget.MaxDocumentChars
        );
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));
        Assert.True(new PlcWriteDomain(client).Validate(items, McpAccessMode.ReadWrite).IsValid);
    }

    [Fact]
    public async Task EligibleLargeBase_ShortPatchRetainsExecutionWhenDiffIsOmitted()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        const string path = "PLC_2/Main";
        var content =
            "<Document>\n<Network>old</Network>\n<!--"
            + new string('x', 45_000)
            + "-->\n</Document>\n";
        var seeded = await fixture.Client.UpdateBlockLogicAsync(
            path,
            content,
            format: "xml",
            expectedContentHash: await fixture.ReadHashAsync(path, "xml")
        );
        Assert.True(seeded.Success, seeded.Error);
        var hash = await fixture.ReadHashAsync(path, "xml");
        var patch = new PlcOperationRequest
        {
            OperationId = "patch",
            Operation = "patch_block_logic",
            BlockPath = path,
            ExpectedContentHash = hash,
            Edits =
            [
                new PlcTextEdit
                {
                    OldText = "<Network>old</Network>",
                    NewText = "<Network>new</Network>",
                },
            ],
        };
        // The DTO retains ordinary explicit-null members; measure reduction against the base.
        Assert.True(CanonicalJson.Serialize(patch).Length < content.Length / 10);

        var preview = await fixture.RunAsync(true, patch);
        Assert.True(preview.Success, CanonicalJson.Serialize(preview));
        var effect = Assert.Single(preview.Effects).Effect!;
        var diff = effect.ContentDiff!;
        Assert.Equal(1, diff.CurrentChangedLineCount);
        Assert.Equal(1, diff.RequestedChangedLineCount);
        var preservedSize = CanonicalJson.Serialize(effect with { ContentDiff = null }).Length;
        var bounded = PlcWritePayloadBudget.Apply(preview, maxItemChars: preservedSize + 1);
        Assert.Null(Assert.Single(bounded.Effects).Effect!.ContentDiff);
        Assert.NotNull(Assert.Single(bounded.Effects).Omission);
        Assert.False(bounded.Success);

        // A shortened preview is diagnostic delivery, not an execution-admission restriction.
        var response = await fixture.RunAsync(false, patch);

        Assert.True(response.Success, CanonicalJson.Serialize(response));
        Assert.Empty(response.Effects);
        var execution = Assert.Single(response.Batch!.Operations);
        Assert.Equal("patch_block_logic", execution.Operation);
        Assert.Equal("succeeded", execution.Status);
        Assert.True(response.Verification!.Success);
        var check = Assert.Single(response.Verification.Operations);
        Assert.True(check.Success);
        Assert.Equal(await fixture.ReadHashAsync(path, "xml"), check.ContentHash);
    }

    [Fact]
    public async Task ContentAboveReadBudget_StillAllowsFreshHashReplacementAndPatch()
    {
        using var audit = new TempAuditDirectory();
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        const string path = "PLC_2/Main";
        Assert.Equal(
            StructuredOperationBatchPayloadBudget.DefaultItemChars,
            StructuredOperationBatchPayloadBudget.MaxItemChars
        );
        var content =
            "<Document>\n<Network>old</Network>\n<!--"
            + new string('x', 75_000)
            + "-->\n</Document>\n";
        var seeded = await fixture.Client.UpdateBlockLogicAsync(
            path,
            content,
            format: "xml",
            expectedContentHash: await fixture.ReadHashAsync(path, "xml")
        );
        Assert.True(seeded.Success, seeded.Error);
        var readRequest = new PlcOperationRequest
        {
            OperationId = "large",
            Operation = "get_block_content",
            BlockPath = path,
            Format = "xml",
        };

        var delivered = await PlcReadTools.PlcRead(fixture.Client, [readRequest]);

        var readRoot = CanonicalToolDocument.Read(delivered);
        Assert.False(delivered.IsError == true);
        Assert.False(readRoot.GetProperty("success").GetBoolean());
        var omitted = Assert.Single(
            readRoot.GetProperty("batch").GetProperty("operations").EnumerateArray()
        );
        Assert.Equal("omitted", omitted.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, omitted.GetProperty("result").ValueKind);
        Assert.Equal(
            "plc_read",
            omitted.GetProperty("omission").GetProperty("retryTool").GetString()
        );

        // Obtain a hash from the complete raw export, before the public delivery budget is applied.
        var complete = await fixture.Client.GetBlockContentAsync(path, format: "xml");
        Assert.True(complete.Success, complete.Error);
        Assert.Equal(content, complete.Payload);
        Assert.True(complete.Payload.Length > StructuredOperationBatchPayloadBudget.MaxItemChars);
        var projected = PlcPayloadContract.Project(readRequest, complete);
        var completeHash = projected.Result!.Value.GetProperty("contentHash").GetString()!;
        var replacement = content.Replace(
            "<Network>old</Network>",
            "<Network>replacement</Network>",
            StringComparison.Ordinal
        );

        var replaced = await fixture.RunAsync(
            false,
            new PlcOperationRequest
            {
                OperationId = "replace",
                Operation = "update_block_logic",
                BlockPath = path,
                Format = "xml",
                Content = replacement,
                ExpectedContentHash = completeHash,
            }
        );

        Assert.True(replaced.Success, CanonicalJson.Serialize(replaced));
        Assert.Empty(replaced.Effects);
        Assert.Equal("succeeded", Assert.Single(replaced.Batch!.Operations).Status);
        Assert.True(replaced.Verification!.Success);
        var replacementHash = Assert.Single(replaced.Verification.Operations).ContentHash!;
        Assert.Equal(await fixture.ReadHashAsync(path, "xml"), replacementHash);

        var patched = await fixture.RunAsync(
            false,
            new PlcOperationRequest
            {
                OperationId = "patch",
                Operation = "patch_block_logic",
                BlockPath = path,
                Format = "xml",
                ExpectedContentHash = replacementHash,
                Edits =
                [
                    new PlcTextEdit
                    {
                        OldText = "<Network>replacement</Network>",
                        NewText = "<Network>patched</Network>",
                    },
                ],
            }
        );

        Assert.True(patched.Success, CanonicalJson.Serialize(patched));
        Assert.Empty(patched.Effects);
        Assert.Equal("succeeded", Assert.Single(patched.Batch!.Operations).Status);
        Assert.True(patched.Verification!.Success);
        var patchedHash = Assert.Single(patched.Verification.Operations).ContentHash!;
        Assert.Equal(await fixture.ReadHashAsync(path, "xml"), patchedHash);
        using (
            var record = JsonDocument.Parse(
                NetworkGuardedWriteMcpTests.AuditLines(audit.Path).Last()
            )
        )
        {
            var resolved = record
                .RootElement.GetProperty("items")[0]
                .GetProperty("resolvedOperation");
            var executionContent = resolved.GetProperty("content").GetString()!;
            Assert.True(
                executionContent.Length > StructuredOperationBatchPayloadBudget.MaxItemChars
            );
            Assert.Contains("<Network>patched</Network>", executionContent);
            Assert.DoesNotContain("<Network>replacement</Network>", executionContent);
        }

        var stale = await fixture.RunRawAsync(
            false,
            new PlcOperationRequest
            {
                OperationId = "stale",
                Operation = "update_block_logic",
                BlockPath = path,
                Format = "xml",
                Content = replacement,
                ExpectedContentHash = replacementHash,
            }
        );

        var refused = PlcGuardedWriteFixture.Document(stale);
        Assert.False(stale.IsError == true);
        Assert.Equal("applied", refused.Phase);
        Assert.False(refused.Success);
        Assert.Null(refused.Error);
        Assert.Equal(
            WorkerFailureCategories.StateChanged,
            Assert.Single(refused.Batch!.Operations).Failure!.Category
        );
        Assert.Empty(refused.Verification!.Operations);
        Assert.DoesNotContain(
            refused.Guards,
            guard => guard.Id == WriteGuardCatalog.PartialWriteGuardId
        );
        Assert.Equal(patchedHash, await fixture.ReadHashAsync(path, "xml"));
    }

    private static CompileCheckReport SharedReport(int detailChars) =>
        new()
        {
            Plcs =
            [
                new()
                {
                    PlcName = "PLC_1",
                    State = "Success",
                    DiagnosticNotes = [Marker + new string('c', detailChars)],
                },
            ],
        };

    private static PlcGuardedWriteResponse SharedResponse(
        CompileCheckReport? report,
        StructuredOperationFailure? failure = null
    ) =>
        WithDiagnostics("applied", true, null) with
        {
            CompilationMode = "shared-per-plc",
            SharedCompilations =
            [
                new(
                    "PLC_1",
                    ["one", "two"],
                    failure is null ? "succeeded" : "unavailable",
                    report,
                    failure,
                    null
                ),
            ],
            Verification = new(
                true,
                [new("one", true, "contentHash", null, "verified-hash", "verified-hash", null)],
                null
            ),
        };

    [Fact]
    public void OversizedCompileReport_OmittedBeforeVerificationChecks()
    {
        var outcome = new BlockImportOutcomeInfo
        {
            ContentRelation = "OUTCOME_MARKER" + new string('r', 5_000),
        };
        var failed = new StructuredOperationItem(
            "failed",
            "update_block_logic",
            OperationBatchStatus.Failed,
            null,
            new(WorkerFailureCategories.WorkerOperationFailed, "Mutation failed.", outcome),
            null,
            null,
            []
        );
        var response = SharedResponse(SharedReport(12_000)) with
        {
            Effects = [new("one", ContentEffect("one"), null)],
            Batch = StructuredOperationBatch.FromItems([failed]),
        };
        // Leave room for omission records, while requiring the diff and report to yield.
        var withoutLargeValues = response with
        {
            Effects =
            [
                response.Effects[0] with
                {
                    Effect = response.Effects[0].Effect! with { ContentDiff = null },
                },
            ],
            SharedCompilations = [response.SharedCompilations![0] with { Report = null }],
        };
        var documentLimit = CanonicalJson.Serialize(withoutLargeValues).Length + 1_500;

        var bounded = PlcWritePayloadBudget.Apply(response, maxDocumentChars: documentLimit);

        var compilation = Assert.Single(bounded.SharedCompilations!);
        Assert.Null(compilation.Report);
        Assert.Equal(
            StructuredOperationBatchPayloadBudget.DocumentLimitReason,
            compilation.Omission!.Reason
        );
        Assert.Equal("compile_check", compilation.Omission.RetryTool);
        Assert.Null(Assert.Single(bounded.Effects).Effect!.ContentDiff);
        Assert.NotNull(Assert.Single(bounded.Batch!.Operations).Failure!.BlockImportOutcome);
        Assert.Equal("verified-hash", Assert.Single(bounded.Verification!.Operations).ContentHash);
        Assert.Null(bounded.Verification.Omission);
        Assert.True(bounded.Verification.Success);
        Assert.False(bounded.Success);
        Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentLimit);
    }

    [Fact]
    public void CompileReportOverItemLimit_OmittedWholeWithOmissionRecord()
    {
        var response = SharedResponse(SharedReport(12_000));
        var original = CanonicalJson.Serialize(response);
        var reportChars = CanonicalJson.Serialize(response.SharedCompilations![0].Report).Length;

        var bounded = PlcWritePayloadBudget.Apply(response, maxItemChars: 2_000);

        var compilation = Assert.Single(bounded.SharedCompilations!);
        Assert.Null(compilation.Report);
        Assert.Equal("succeeded", compilation.Stage);
        Assert.Equal(new[] { "one", "two" }, compilation.OperationIds);
        Assert.Equal(
            StructuredOperationBatchPayloadBudget.ItemLimitReason,
            compilation.Omission!.Reason
        );
        Assert.Equal(2_000, compilation.Omission.LimitChars);
        Assert.Equal(reportChars, compilation.Omission.OriginalChars);
        Assert.Equal("compile_check", compilation.Omission.RetryTool);
        Assert.Contains(
            "selector",
            compilation.Omission.Guidance,
            StringComparison.OrdinalIgnoreCase
        );
        Assert.False(bounded.Success);
        Assert.True(bounded.Verification!.Success);
        Assert.Equal("verified-hash", Assert.Single(bounded.Verification.Operations).ContentHash);
        Assert.DoesNotContain(Marker, CanonicalJson.Serialize(bounded));
        Assert.Equal(original, CanonicalJson.Serialize(response));
    }

    [Theory]
    [InlineData(100_000, 2_000)]
    [InlineData(1_000, 100_000)]
    public void Compact_SummarizesCompileFailureMessages(int itemLimit, int documentLimit)
    {
        var response = SharedResponse(
            null,
            new(WorkerFailureCategories.WorkerOperationFailed, Marker + new string('f', 6_000))
        );

        var bounded = PlcWritePayloadBudget.Apply(response, itemLimit, documentLimit);

        var failure = Assert.Single(bounded.SharedCompilations!).Failure!;
        Assert.Equal(WorkerFailureCategories.WorkerOperationFailed, failure.Category);
        Assert.Equal(
            "Diagnostic details omitted. Inspect current state with plc_read.",
            failure.Message
        );
        Assert.Equal(
            StructuredOperationBatchPayloadBudget.DiagnosticOmissionReason,
            bounded.Omission!.Reason
        );
        Assert.Equal(documentLimit, bounded.Omission.LimitChars);
        Assert.False(bounded.Success);
        Assert.Equal("verified-hash", Assert.Single(bounded.Verification!.Operations).ContentHash);
        Assert.DoesNotContain(Marker, CanonicalJson.Serialize(bounded));
        Assert.Contains(Marker, CanonicalJson.Serialize(response));
        Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentLimit);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ProtectedCore_ReservesSharedCompilationEntries(
        bool escapedSelector,
        bool malformedPath
    )
    {
        var selector = escapedSelector ? "PLC_" + new string('\u0001', 100) : "PLC_1";
        var blockPath = selector + (malformedPath ? "/Blocks" : "/Main");
        var items = Enumerable
            .Range(0, 2)
            .Select(i => new PlcOperationRequest
            {
                OperationId = i + new string('\u0001', 255),
                Operation = "update_block_logic",
                Format = "source",
                BlockPath = blockPath,
                Content = "source",
                ExpectedContentHash = "source:sha256:" + new string('a', 64),
            })
            .ToArray();
        var perOperation = items
            .Select(item => new PlcOperationRequest
            {
                OperationId = item.OperationId,
                Operation = item.Operation,
                Format = "xml",
                BlockPath = item.BlockPath,
                Content = item.Content,
                ExpectedContentHash = item.ExpectedContentHash,
            })
            .ToArray();
        // The call will group into one selector at runtime, but admission reserves one entry per import.
        var minimumEntry = new PlcSharedCompilation(
            malformedPath ? blockPath : selector,
            [items[0].OperationId],
            "unavailable",
            null,
            new(
                new string('x', 64),
                "Diagnostic details omitted. Inspect current state with plc_read."
            ),
            new(
                StructuredOperationBatchPayloadBudget.DocumentLimitReason,
                int.MaxValue,
                int.MaxValue,
                "compile_check",
                ""
            )
        );
        var minimumReserved = 2 * CanonicalJson.Serialize(minimumEntry).Length;

        var addedReservation =
            PlcWritePayloadBudget.MeasureProtectedCore(items)
            - PlcWritePayloadBudget.MeasureProtectedCore(perOperation);

        Assert.True(
            addedReservation >= minimumReserved,
            $"Reserved {addedReservation} characters; expected at least {minimumReserved}."
        );
    }

    [Fact]
    public void ProtectedCore_LargeSharedSelectorsAreRejectedBeforeWorker()
    {
        var selector = "PLC_" + new string('p', 4_000);
        var items = Enumerable
            .Range(0, 50)
            .Select(i => new PlcOperationRequest
            {
                OperationId = "op" + i,
                Operation = "update_block_logic",
                Format = "source",
                BlockPath = selector + "/Main",
                Content = "source",
                ExpectedContentHash = "source:sha256:" + new string('a', 64),
            })
            .ToArray();
        using var client = new OpennessWorkerClient(new ProjectSessionBinding(null));

        Assert.True(
            PlcWritePayloadBudget.MeasureProtectedCore(items)
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        );
        Assert.False(new PlcWriteDomain(client).Validate(items, McpAccessMode.ReadWrite).IsValid);
    }

    [Theory]
    [InlineData("PLC_2//Main")]
    [InlineData("PLC_2/Blocks")]
    [InlineData("PLC_2/Groups/Main")]
    public async Task ProtectedCore_MalformedSourcePaths_KeepCanonicalValidationError(
        string blockPath
    )
    {
        using var audit = new TempAuditDirectory();
        using var requests = new FakeWorkerRequestLog(audit.Path);
        using var fixture = await PlcGuardedWriteFixture.CreateAsync(audit, "plc-write-roundtrip");
        var before = requests.Methods().Length;
        var hash = "source:sha256:" + new string('a', 64);

        var raw = await fixture.RunRawAsync(
            false,
            PlcGuardedWriteFixture.UpdateBlock("bad", blockPath, hash, "source"),
            PlcGuardedWriteFixture.UpdateBlock("valid", "PLC_2/Main", hash, "source")
        );

        var response = PlcGuardedWriteFixture.Document(raw);
        Assert.True(raw.IsError);
        Assert.Equal("error", response.Phase);
        Assert.Equal(WorkerFailureCategories.ValidationError, response.Error!.Category);
        Assert.Equal("shared-per-plc", response.CompilationMode);
        Assert.Null(response.SharedCompilations);
        Assert.DoesNotContain("update_block_logic", requests.Methods().Skip(before));
        Assert.DoesNotContain("compile_check", requests.Methods().Skip(before));
    }

    [Fact]
    public void NonEligibleCall_BudgetBehaviorUnchanged()
    {
        var response = WithDiagnostics("applied", true, null);

        var bounded = PlcWritePayloadBudget.Apply(response);

        Assert.Equal("per-operation", bounded.CompilationMode);
        Assert.Null(bounded.SharedCompilations);
        var document = JsonNode.Parse(CanonicalJson.Serialize(bounded))!.AsObject();
        document.Remove("compilationMode");
        document.Remove("sharedCompilations");
        Assert.Equal(
            """{"batch":null,"contractVersion":"3.1","effects":[],"error":null,"guards":[],"omission":null,"phase":"applied","success":true,"tool":"plc_write","verification":null,"warnings":[]}""",
            document.ToJsonString()
        );
    }

    [Fact]
    public void FiftyUpdateTagsWithSixDifferences_FitDefaultBudget()
    {
        var source = TagStateResponse(50);

        var bounded = PlcWritePayloadBudget.Apply(source);

        Assert.True(bounded.Success);
        Assert.Null(bounded.Verification!.Omission);
        Assert.Equal(50, bounded.Verification.Operations.Count);
        Assert.All(
            bounded.Verification.Operations,
            check => Assert.Equal(6, check.TagStateDifferences!.Count)
        );
        Assert.InRange(
            CanonicalJson.Serialize(bounded).Length,
            1,
            StructuredOperationBatchPayloadBudget.MaxDocumentChars
        );
    }

    [Fact]
    public void OmittedChecks_DropTagStateWhole()
    {
        var source = TagStateResponse(1);
        var check = Assert.Single(source.Verification!.Operations);
        var itemLimit = CanonicalJson.Serialize(check.TagStateDifferences).Length;

        var bounded = PlcWritePayloadBudget.Apply(source, maxItemChars: itemLimit);

        Assert.False(bounded.Success);
        Assert.True(bounded.Verification!.Success);
        Assert.Empty(bounded.Verification.Operations);
        Assert.NotNull(bounded.Verification.Omission);
        Assert.DoesNotContain("tagStateDifferences", CanonicalJson.Serialize(bounded));
        Assert.Equal(
            OperationBatchStatus.Succeeded,
            Assert.Single(bounded.Batch!.Operations).Status
        );
    }

    private static PlcGuardedWriteResponse TagStateResponse(int count)
    {
        PlcTagStateDifference[] differences =
        [
            new("newName", "mismatch", "Target", "Source", "Source"),
            new("dataType", "mismatch", "Word", "Byte", "Byte"),
            new("logicalAddress", "mismatch", "%MW20", "%MB10", "%MB10"),
            new("externalAccessible", "unrequestedChange", null, "false", "true"),
            new("externalVisible", "unrequestedChange", null, "false", "true"),
            new("externalWritable", "mismatch", "true", "false", "false"),
        ];
        var checks = Enumerable
            .Range(0, count)
            .Select(i =>
            {
                var id = $"tag{i}";
                return new PlcOperationVerification(
                    id,
                    true,
                    "tagState",
                    null,
                    null,
                    null,
                    $"Operation '{id}': the tag was read back after the update; 6 difference(s) from the request."
                )
                {
                    TagStateDifferences = differences,
                };
            })
            .ToArray();
        return WithDiagnostics("applied", true, null) with
        {
            Verification = new(true, checks, null),
            Batch = StructuredOperationBatch.FromItems(
                checks
                    .Select(check => new StructuredOperationItem(
                        check.OperationId,
                        "update_tag",
                        OperationBatchStatus.Succeeded,
                        null,
                        null,
                        null,
                        null,
                        []
                    ))
                    .ToArray()
            ),
        };
    }

    private static PlcGuardedWriteResponse ReadBackResponse(
        int count = 1,
        bool escaped = false,
        string? submitted = null,
        string? observed = null,
        bool exhausted = false
    )
    {
        var budget = exhausted
            ? new PlcContentDiffBudget { RemainingLines = 0, RemainingChars = 0 }
            : new();
        var operations = Enumerable
            .Range(0, count)
            .Select(index =>
            {
                var before =
                    submitted
                    ?? string.Join(
                        "\n",
                        Enumerable
                            .Range(0, 12)
                            .Select(line =>
                                $"submitted {index}:{line} "
                                + new string(escaped ? '\u0001' : 's', 180)
                            )
                    );
                var after =
                    observed
                    ?? string.Join(
                        "\n",
                        Enumerable
                            .Range(0, 12)
                            .Select(line =>
                                $"observed {index}:{line} "
                                + new string(escaped ? '\u0002' : 'o', 180)
                            )
                    );
                var id = escaped ? index.ToString("D3") + new string('\u0001', 253) : "op" + index;
                var hash =
                    "source:sha256:"
                    + Convert.ToHexStringLower(
                        System.Security.Cryptography.SHA256.HashData(
                            System.Text.Encoding.UTF8.GetBytes(after)
                        )
                    );
                return new PlcOperationVerification(id, true, "contentHash", null, hash, hash, null)
                {
                    ReadBack = PlcReadBackComparison.Build("source", before, after, budget),
                };
            })
            .ToArray();
        var batch = StructuredOperationBatch.FromItems(
            operations
                .Select(operation => new StructuredOperationItem(
                    operation.OperationId,
                    "update_block_logic",
                    OperationBatchStatus.Succeeded,
                    null,
                    null,
                    null,
                    null,
                    []
                ))
                .ToArray()
        );
        return WithDiagnostics("applied", true, null) with
        {
            Verification = new(true, operations, null),
            Batch = batch,
        };
    }

    private static void AssertReadBackPreservesHashes(
        PlcGuardedWriteResponse source,
        PlcGuardedWriteResponse bounded
    )
    {
        Assert.True(source.Success);
        Assert.False(bounded.Success);
        Assert.True(bounded.Verification!.Success);
        Assert.Equal(
            source.Verification!.Operations.Select(o => o.ContentHash),
            bounded.Verification.Operations.Select(o => o.ContentHash)
        );
        Assert.Equal(
            source.Verification.Operations.Select(o => o.Actual),
            bounded.Verification.Operations.Select(o => o.Actual)
        );
        Assert.All(bounded.Verification.Operations, o => Assert.True(o.Success));
        Assert.All(
            bounded.Batch!.Operations,
            o => Assert.Equal(OperationBatchStatus.Succeeded, o.Status)
        );
    }

    [Fact]
    public void ReadBackExcerptsYieldBeforeContentHashes()
    {
        var source = ReadBackResponse();
        const int itemLimit = 2_500;
        Assert.True(CanonicalJson.Serialize(source.Verification!.Operations).Length > itemLimit);

        var bounded = PlcWritePayloadBudget.Apply(source, maxItemChars: itemLimit);

        AssertReadBackPreservesHashes(source, bounded);
        var comparison = Assert.Single(bounded.Verification!.Operations).ReadBack!;
        Assert.NotNull(comparison.Omission);
        Assert.Empty(comparison.Submitted.Excerpt.Lines);
        Assert.Empty(comparison.Observed.Excerpt.Lines);
        Assert.Null(bounded.Verification.Omission);
        Assert.InRange(
            CanonicalJson.Serialize(bounded.Verification.Operations).Length,
            0,
            itemLimit
        );
    }

    [Fact]
    public void AggregateReadBackOverflowCompactsExcerpts()
    {
        var source = ReadBackResponse(10);
        var itemLimit = CanonicalJson.Serialize(source.Verification!.Operations).Length / 2;
        Assert.All(
            source.Verification.Operations,
            o => Assert.True(CanonicalJson.Serialize(o.ReadBack).Length < itemLimit)
        );
        Assert.True(CanonicalJson.Serialize(source.Verification.Operations).Length > itemLimit);

        var bounded = PlcWritePayloadBudget.Apply(source, maxItemChars: itemLimit);

        AssertReadBackPreservesHashes(source, bounded);
        Assert.Contains(bounded.Verification!.Operations, o => o.ReadBack?.Omission is not null);
        Assert.Contains(
            bounded.Verification.Operations,
            o => o.ReadBack?.Submitted.Excerpt.Lines.Count > 0
        );
        Assert.All(bounded.Verification.Operations, o => Assert.NotNull(o.ReadBack));
        Assert.Null(bounded.Verification.Omission);
        Assert.InRange(
            CanonicalJson.Serialize(bounded.Verification.Operations).Length,
            0,
            itemLimit
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadBackSummariesYieldBeforeChecks(bool documentLimit)
    {
        var source = ReadBackResponse(10, exhausted: true);
        var checks = source
            .Verification!.Operations.Select(o => o with { ReadBack = null })
            .ToArray();
        var checkChars = CanonicalJson.Serialize(checks).Length;
        var summaryChars = CanonicalJson.Serialize(source.Verification.Operations).Length;
        var itemLimit = (checkChars + summaryChars) / 2;
        Assert.InRange(itemLimit, checkChars + 1, summaryChars - 1);

        var documentChars = CanonicalJson.Serialize(source).Length - summaryChars + itemLimit + 500;
        var bounded = documentLimit
            ? PlcWritePayloadBudget.Apply(source, maxDocumentChars: documentChars)
            : PlcWritePayloadBudget.Apply(source, maxItemChars: itemLimit);

        AssertReadBackPreservesHashes(source, bounded);
        Assert.Contains(bounded.Verification!.Operations, o => o.ReadBack is null);
        Assert.NotNull(bounded.Verification.Omission);
        if (documentLimit)
            Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentChars);
        else
            Assert.InRange(
                CanonicalJson.Serialize(bounded.Verification.Operations).Length,
                0,
                itemLimit
            );
    }

    [Fact]
    public void NestedReadBackOmissionChangesOnlyDeliverySuccess()
    {
        var source = ReadBackResponse();
        var withoutReadBack = source with
        {
            Verification = source.Verification! with
            {
                Operations = source
                    .Verification.Operations.Select(o => o with { ReadBack = null })
                    .ToArray(),
            },
        };
        var documentLimit = CanonicalJson.Serialize(withoutReadBack).Length + 2_500;

        var bounded = PlcWritePayloadBudget.Apply(source, maxDocumentChars: documentLimit);

        AssertReadBackPreservesHashes(source, bounded);
        Assert.Contains(bounded.Verification!.Operations, o => o.ReadBack?.Omission is not null);
        Assert.Null(bounded.Omission);
        Assert.Null(bounded.Verification.Omission);
        Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentLimit);
    }

    [Fact]
    public void ReadBackBudgetingDoesNotMutateExecutionResponse()
    {
        var source = ReadBackResponse(10);
        var original = CanonicalJson.Serialize(source);
        var itemLimit = CanonicalJson.Serialize(source.Verification!.Operations).Length / 2;

        var bounded = PlcWritePayloadBudget.Apply(source, maxItemChars: itemLimit);

        AssertReadBackPreservesHashes(source, bounded);
        Assert.Equal(original, CanonicalJson.Serialize(source));
        Assert.Contains(
            source.Verification.Operations,
            o => o.ReadBack!.Submitted.Excerpt.Lines.Count > 0
        );
        Assert.Contains(
            source.Verification.Operations,
            o => o.ReadBack!.Observed.Excerpt.Lines.Count > 0
        );
        Assert.All(
            source.Verification.Operations,
            o =>
            {
                Assert.Null(o.ReadBack!.Omission);
            }
        );
        Assert.Null(source.Verification.Omission);
        Assert.Equal(
            CanonicalJson.Serialize(bounded),
            CanonicalJson.Serialize(PlcWritePayloadBudget.Apply(bounded, maxItemChars: itemLimit))
        );
    }

    [Fact]
    public void ReadBackOmissionAccountsForRetainedAndAlreadyOmittedText()
    {
        var submitted = new string('s', 1_600);
        var observed = new string('o', 1_700);
        var source = ReadBackResponse(submitted: submitted, observed: observed);
        var originalComparison = Assert.Single(source.Verification!.Operations).ReadBack!;
        Assert.True(originalComparison.Submitted.Excerpt.OmittedCharacterCount > 0);
        Assert.True(originalComparison.Observed.Excerpt.OmittedCharacterCount > 0);

        var bounded = PlcWritePayloadBudget.Apply(source, maxItemChars: 1_800);

        AssertReadBackPreservesHashes(source, bounded);
        var comparison = Assert.Single(bounded.Verification!.Operations).ReadBack!;
        Assert.NotNull(comparison.Omission);
        Assert.Equal(submitted.Length, comparison.Submitted.Excerpt.OmittedCharacterCount);
        Assert.Equal(observed.Length, comparison.Observed.Excerpt.OmittedCharacterCount);
        Assert.Equal(1, comparison.Submitted.Excerpt.OmittedLineCount);
        Assert.Equal(1, comparison.Observed.Excerpt.OmittedLineCount);
        Assert.Equal(originalComparison.BudgetExhausted, comparison.BudgetExhausted);
        Assert.Equal(
            originalComparison.Submitted.Excerpt.BudgetExhausted,
            comparison.Submitted.Excerpt.BudgetExhausted
        );
        Assert.Equal(
            originalComparison.Observed.Excerpt.BudgetExhausted,
            comparison.Observed.Excerpt.BudgetExhausted
        );
        Assert.Equal(
            CanonicalJson.Serialize(originalComparison).Length,
            comparison.Omission!.OriginalChars
        );
    }

    [Fact]
    public void ReadBackUsesEncodedSizesAndEffectiveLimits()
    {
        var source = ReadBackResponse(escaped: true);
        var comparison = Assert.Single(source.Verification!.Operations).ReadBack!;
        Assert.Equal(256, Assert.Single(source.Verification.Operations).OperationId.Length);
        Assert.True(
            CanonicalJson.Serialize(comparison).Length
                > comparison.Submitted.CharacterCount + comparison.Observed.CharacterCount
        );
        const int itemLimit = 6_000;
        const int documentLimit = 10_000;

        var bounded = PlcWritePayloadBudget.Apply(source, itemLimit, documentLimit);

        AssertReadBackPreservesHashes(source, bounded);
        Assert.Contains(bounded.Verification!.Operations, o => o.ReadBack?.Omission is not null);
        Assert.InRange(
            CanonicalJson.Serialize(bounded.Verification.Operations).Length,
            0,
            itemLimit
        );
        Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentLimit);

        // This collection disables parallelization, as do the existing configured-budget tests.
        var oldItemLimit = StructuredOperationBatchPayloadBudget.MaxItemChars;
        var oldDocumentLimit = StructuredOperationBatchPayloadBudget.MaxDocumentChars;
        var large = ReadBackResponse(20, escaped: true);
        Assert.True(
            CanonicalJson.Serialize(large.Verification!.Operations).Length
                > StructuredOperationBatchPayloadBudget.DefaultItemChars
        );
        try
        {
            StructuredOperationBatchPayloadBudget.Configure(300_000, 500_000);
            Assert.Equal(
                CanonicalJson.Serialize(large),
                CanonicalJson.Serialize(PlcWritePayloadBudget.Apply(large))
            );
            var defaultBounded = PlcWritePayloadBudget.Apply(
                large,
                StructuredOperationBatchPayloadBudget.DefaultItemChars,
                StructuredOperationBatchPayloadBudget.DefaultDocumentChars
            );
            AssertReadBackPreservesHashes(large, defaultBounded);
            Assert.Contains(
                defaultBounded.Verification!.Operations,
                o => o.ReadBack?.Omission is not null
            );
            Assert.InRange(
                CanonicalJson.Serialize(defaultBounded.Verification.Operations).Length,
                0,
                StructuredOperationBatchPayloadBudget.DefaultItemChars
            );
        }
        finally
        {
            StructuredOperationBatchPayloadBudget.Configure(oldItemLimit, oldDocumentLimit);
        }
    }
}
