using TiaMcpServer.Contracts.Hmi;
using TiaMcpServer.Hmi;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using Xunit;

namespace TiaMcpServer.Tests.Hmi;

public class HmiWriteBudgetTests
{
    [Theory]
    [InlineData(100_000, 3_000)]
    [InlineData(1_000, 20_000)]
    public void DiagnosticOmissionReportsEffectiveDocumentLimit(int itemLimit, int documentLimit)
    {
        var response = Response(1) with
        {
            Error = new("worker_operation_failed", new string('x', 6_000)),
        };
        var original = CanonicalJson.Serialize(response);

        var bounded = HmiWritePayloadBudget.Apply(response, itemLimit, documentLimit);

        Assert.Equal("diagnosticDetailsOmitted", bounded.Omission!.Reason);
        Assert.Equal(documentLimit, bounded.Omission.LimitChars);
        Assert.Equal(original.Length, bounded.Omission.OriginalChars);
        Assert.Equal("hmi_read", bounded.Omission.RetryTool);
        Assert.Equal(response.Batch!.Counts, bounded.Batch!.Counts);
        Assert.Equal(original, CanonicalJson.Serialize(response));
        Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentLimit);
    }

    [Theory]
    [InlineData('x', false)]
    [InlineData('\u0001', true)]
    public void AdmissionMeasuresEncodedIdentities(char character, bool exceeds)
    {
        var items = Enumerable
            .Range(0, 50)
            .Select(i =>
                HmiGuardedWriteDomainTests.Item(new string(character, 253) + i.ToString("D3"))
            )
            .ToArray();
        Assert.Equal(
            exceeds,
            HmiWritePayloadBudget.MeasureProtectedCore(items, preview: true) > 180000
        );
        Assert.Equal(exceeds, HmiWritePayloadBudget.MeasureProtectedCore(items) > 180000);
    }

    [Fact]
    public void ActualAdmissionDoesNotReservePreviewEffectsOrGuards()
    {
        var items = Enumerable
            .Range(0, 50)
            .Select(i =>
                HmiGuardedWriteDomainTests.Item(new string('\u0001', 230) + i.ToString("D3"))
            )
            .ToArray();
        Assert.InRange(HmiWritePayloadBudget.MeasureProtectedCore(items), 1, 180000);
        Assert.True(HmiWritePayloadBudget.MeasureProtectedCore(items, preview: true) > 180000);
    }

    [Theory]
    [InlineData("root")]
    [InlineData("guard")]
    [InlineData("failure")]
    [InlineData("cleanup")]
    public void OversizedDiagnosticIsCompactedEvenWhenDocumentFits(string location)
    {
        var large = new string('x', 61000);
        var response = Response(1);
        response = location switch
        {
            "root" => response with { Error = new("worker_operation_failed", large) },
            "guard" => response with
            {
                Guards = [new("hmi_state_unverifiable", "block", "0", large, null)],
            },
            "failure" => response with
            {
                Batch = StructuredOperationBatch.FromItems([
                    response.Batch!.Operations[0] with
                    {
                        Failure = new("worker_operation_failed", large),
                    },
                ]),
            },
            _ => response with
            {
                Batch = StructuredOperationBatch.FromItems([
                    response.Batch!.Operations[0] with
                    {
                        Result = CanonicalJson.ToElement(
                            new HmiWriteOutcomeInfo
                            {
                                ObjectName = "T",
                                Cleanup = "failed",
                                CleanupMessage = large,
                            }
                        ),
                    },
                ]),
            },
        };
        Assert.True(CanonicalJson.Serialize(response).Length < 180000);
        var result = HmiWritePayloadBudget.Apply(response);
        Assert.NotNull(result.Omission);
        Assert.DoesNotContain(large, CanonicalJson.Serialize(result));
        Assert.Equal("failed", result.Batch!.Operations[0].Status);
    }

    [Fact]
    public void FailedOversizedOutcomeAndAggregateEffectsKeepExecutionTruth()
    {
        var response = Response(8);
        var result = HmiWritePayloadBudget.Apply(response);
        Assert.True(CanonicalJson.Serialize(result).Length <= 180000);
        Assert.False(result.Success);
        Assert.Equal(response.Batch!.Counts, result.Batch!.Counts);
        Assert.Equal(
            response.Batch.Operations.Select(i => i.Status),
            result.Batch.Operations.Select(i => i.Status)
        );
        Assert.Equal(response.Verification!.Success, result.Verification!.Success);
        Assert.Contains(result.Effects, e => e.Omission is not null);
        Assert.Null(result.Batch.Operations[0].Result);
        Assert.NotNull(result.Batch.Operations[0].Omission);
    }

    [Fact]
    public void OrdinaryDiagnosticsAndOutcomeRemainIntact()
    {
        var response = Response(1) with
        {
            Error = new("worker_operation_failed", "ordinary diagnostic"),
        };
        Assert.Equal(
            CanonicalJson.Serialize(response),
            CanonicalJson.Serialize(HmiWritePayloadBudget.Apply(response))
        );
    }

    [Fact]
    public void ExistingOmissionStillMarksDeliveryIncompleteWithNullOptionalRoots()
    {
        var omission = new StructuredOperationOmission(
            "responseExceededDocumentCharLimit",
            2_000,
            3_000,
            "hmi_read",
            "Inspect current state."
        );
        var response = Response(1) with
        {
            Success = true,
            Batch = null,
            Verification = null,
            Effects = [new("a", null, omission)],
        };

        var bounded = HmiWritePayloadBudget.Apply(response);

        Assert.False(bounded.Success);
        Assert.Same(omission, bounded.Effects[0].Omission);
        Assert.False(((IWritePreviewResponse)bounded).HasRequiredPreviewEvidence);
        Assert.Null(bounded.Batch);
        Assert.Null(bounded.Verification);
    }

    [Fact]
    public void MalformedFailureWithOversizedDiagnosticStillProducesBoundedCanonicalResponse()
    {
        var item = HmiWritePayloadContract.Project(
            HmiGuardedWriteDomainTests.Item(),
            new TiaMcpServer.Worker.WorkerCallResult(
                false,
                "",
                "setter rejected",
                "worker_operation_failed",
                [new string('x', 61000)]
            )
            {
                HmiWriteOutcome = new()
                {
                    ObjectName = null!,
                    AppliedProperties = null!,
                    CleanupMessage = "secret",
                },
            }
        );
        var response = Response(1) with { Batch = StructuredOperationBatch.FromItems([item]) };
        var bounded = HmiWritePayloadBudget.Apply(response);
        var canonical = CanonicalJson.Serialize(bounded);
        Assert.True(canonical.Length <= 180000);
        Assert.False(bounded.Success);
        Assert.Equal("applied", bounded.Phase);
        Assert.Null(bounded.Error);
        Assert.NotNull(bounded.Omission);
        Assert.Equal("failed", bounded.Batch!.Operations[0].Status);
        Assert.Equal("protocol_error", bounded.Batch.Operations[0].Failure!.Category);
        Assert.Null(bounded.Batch.Operations[0].Result);
        Assert.DoesNotContain("secret", canonical);
    }

    [Fact]
    public void MaximalProtectedShapeFitsReservedCoreAndKeepsEveryIdentity()
    {
        var requests = Enumerable
            .Range(0, 50)
            .Select(i => HmiGuardedWriteDomainTests.Item(new string('x', 253) + i.ToString("D3")))
            .ToArray();
        var omission = new StructuredOperationOmission(
            StructuredOperationBatchPayloadBudget.DocumentLimitReason,
            180000,
            999999,
            "hmi_read",
            "Inspect current state with hmi_read; use smaller hmi_write calls to see every effect. Do not replay the write."
        );
        var effects = requests
            .Select(r => new HmiWriteEffectPresentation(r.OperationId, null, omission))
            .ToArray();
        WriteGuardReport[] Infos(HmiWriteOperationRequest i) =>
            [
                new("hmi_deletes_table_contents", "info", i.OperationId, "Table diagnostic", null),
                new(
                    "hmi_deletes_referenced_tag",
                    "info",
                    i.OperationId,
                    "Reference diagnostic",
                    null
                ),
            ];

        // A blocked plan never runs: every item may carry two blockers and two info guards (4N).
        var blockedGuards = requests
            .SelectMany(i =>
                Infos(i)
                    .Prepend(
                        new(
                            "hmi_state_unverifiable",
                            "block",
                            i.OperationId,
                            "Uncertain references",
                            null
                        )
                    )
                    .Prepend(
                        new(
                            "hmi_state_unverifiable",
                            "block",
                            i.OperationId,
                            "Incomplete evidence",
                            null
                        )
                    )
            )
            .ToArray();
        var blocked = new HmiGuardedWriteResponse(
            "hmi_write",
            HmiWriteContractVersion.Current,
            "blocked",
            false,
            new("guard_blocked", "Blocked by hmi_state_unverifiable."),
            blockedGuards
                .Where(g => g.Severity == "info")
                .Select(g => g.Message)
                .Distinct()
                .ToArray(),
            blockedGuards,
            effects,
            null,
            null,
            omission
        );
        Assert.Equal(200, blocked.Guards.Count);
        Assert.True(
            CanonicalJson.Serialize(blocked).Length
                <= HmiWritePayloadBudget.MeasureProtectedCore(requests, preview: true)
        );
        var boundedBlocked = HmiWritePayloadBudget.Apply(blocked);
        Assert.True(CanonicalJson.Serialize(boundedBlocked).Length <= 180000);
        Assert.Equal(
            requests.Select(r => r.OperationId),
            boundedBlocked.Effects.Select(e => e.OperationId)
        );

        WriteGuardReport[] guards =
        [
            new("partial_write", "info", requests[^1].OperationId, "Earlier writes remain", null),
        ];
        var items = requests
            .Select(
                (r, i) =>
                    new StructuredOperationItem(
                        r.OperationId,
                        r.Operation,
                        i == 49 ? "failed" : "succeeded",
                        null,
                        i == 49
                            ? new("engineering_rejected", "TIA Portal rejected the operation")
                            : null,
                        omission,
                        null,
                        []
                    )
            )
            .ToArray();
        var response = new HmiGuardedWriteResponse(
            "hmi_write",
            HmiWriteContractVersion.Current,
            "applied",
            false,
            null,
            [],
            guards,
            [],
            StructuredOperationBatch.FromItems(
                items,
                new(true, 999999, 180000, 50, 1, requests.Select(r => r.OperationId).ToArray())
            ),
            new(false, [], omission),
            omission
        );
        Assert.Single(response.Guards);
        Assert.True(
            CanonicalJson.Serialize(response).Length
                <= HmiWritePayloadBudget.MeasureProtectedCore(requests)
        );
        var bounded = HmiWritePayloadBudget.Apply(response);
        Assert.True(CanonicalJson.Serialize(bounded).Length <= 180000);
        Assert.Equal(
            items.Select(i => i.OperationId),
            bounded.Batch!.Operations.Select(i => i.OperationId)
        );
        Assert.Equal(response.Batch!.Counts, bounded.Batch.Counts);
    }

    internal static HmiGuardedWriteResponse Response(int count)
    {
        var items = Enumerable
            .Range(0, count)
            .Select(i => new StructuredOperationItem(
                i.ToString(),
                "create_tag",
                i == 0 ? "failed" : "succeeded",
                CanonicalJson.ToElement(
                    new HmiWriteOutcomeInfo
                    {
                        ObjectName = "T",
                        AppliedProperties =
                            i == 0 && count > 1 ? [new string('x', 61000)] : ["Name"],
                        Cleanup = "failed",
                    }
                ),
                i == 0 ? new("worker_operation_failed", "failed setter") : null,
                null,
                null,
                Array.Empty<string>()
            ))
            .ToArray();
        return new(
            "hmi_write",
            HmiWriteContractVersion.Current,
            "applied",
            false,
            null,
            [],
            [],
            items
                .Select(i => new HmiWriteEffectPresentation(
                    i.OperationId,
                    new(
                        "create_tag",
                        new("Tag", "H", "T", null, "Table", null),
                        [
                            new(
                                "comment[en-US]",
                                null,
                                new string('x', count > 1 ? 45000 : 1),
                                false
                            ),
                        ],
                        null,
                        null
                    ),
                    null
                ))
                .ToArray(),
            StructuredOperationBatch.FromItems(items),
            new(true, [], null),
            null
        );
    }
}
