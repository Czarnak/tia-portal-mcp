using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Vci;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Vci;
using TiaMcpServer.Worker;
using Xunit;

namespace TiaMcpServer.Tests.Vci;

public class VciWriteBudgetTests
{
    [Theory]
    [InlineData(100_000, 3_000)]
    [InlineData(1_000, 20_000)]
    public void DiagnosticOmissionReportsEffectiveDocumentLimit(int itemLimit, int documentLimit)
    {
        var response = new VciGuardedWriteResponse(
            "vci_write",
            VciWriteContractVersion.Current,
            "applied",
            true,
            new("worker_operation_failed", new string('x', 6_000)),
            [],
            [],
            [],
            StructuredOperationBatch.FromItems([
                new("a", "export", "succeeded", null, null, null, null, []),
            ]),
            new(true, [], null),
            null
        );
        var original = CanonicalJson.Serialize(response);

        var bounded = VciWritePayloadBudget.Apply(response, itemLimit, documentLimit);

        Assert.Equal("diagnosticDetailsOmitted", bounded.Omission!.Reason);
        Assert.Equal(documentLimit, bounded.Omission.LimitChars);
        Assert.Equal(original.Length, bounded.Omission.OriginalChars);
        Assert.Equal("vci_read", bounded.Omission.RetryTool);
        Assert.Equal(response.Batch!.Counts, bounded.Batch!.Counts);
        Assert.True(bounded.Verification!.Success);
        Assert.False(bounded.Success);
        Assert.Equal(original, CanonicalJson.Serialize(response));
        Assert.InRange(CanonicalJson.Serialize(bounded).Length, 0, documentLimit);
    }

    [Fact]
    public void ApplyAdmissionExcludesPreviewGuardsAndEffects()
    {
        using var client = new OpennessWorkerClient(new(null));
        var items = Enumerable
            .Range(0, 16)
            .Select(i => new VciOperationRequest
            {
                OperationId = new string('\u0001', 253) + i.ToString("D3"),
                Operation = "delete_workspace",
                WorkspaceName = "Fixture",
            })
            .ToArray();
        var validation = new VciWriteDomain(client, new()).Validate(items, McpAccessMode.Full);
        Assert.True(validation.IsValid);
        Assert.True(
            VciWritePayloadBudget.MeasureProtectedCore(items)
                <= StructuredOperationBatchPayloadBudget.MaxDocumentChars
        );
        Assert.True(
            VciWritePayloadBudget.MeasureProtectedCore(items, preview: true)
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        );
    }

    [Fact]
    public void OmissionsPreserveTrustedStatusesAndVerificationTruth()
    {
        var batch = StructuredOperationBatch.FromItems([
            new(
                "a",
                "export",
                OperationBatchStatus.Succeeded,
                CanonicalJson.ToElement(
                    new VciWriteOutcomeInfo { Notes = [new string('x', 10000)] }
                ),
                null,
                null,
                null,
                []
            ),
        ]);
        var response = new VciGuardedWriteResponse(
            "vci_write",
            VciWriteContractVersion.Current,
            WritePhases.Applied,
            true,
            null,
            [],
            [],
            [new("a", new("export", "Fixture", null, new string('x', 10000), 0, 0, 0), null)],
            batch,
            new(
                true,
                [
                    new WriteOperationVerification(
                        "a",
                        true,
                        WriteVerificationChecks.Trusted,
                        null,
                        null,
                        null
                    ),
                ],
                null
            ),
            null
        );
        var bounded = VciWritePayloadBudget.Apply(response, 1000, 5000);
        Assert.True(CanonicalJson.Serialize(bounded).Length <= 5000);
        Assert.False(bounded.Success);
        Assert.True(bounded.Verification!.Success);
        Assert.Equal("succeeded", bounded.Batch!.Operations[0].Status);
        Assert.Null(bounded.Batch.Operations[0].Result);
        Assert.Equal("vci_read", bounded.Batch.Operations[0].Omission!.RetryTool);
    }

    [Fact]
    public void DocumentOmissionKeepsEffectOrderAndDropsChecksBeforeEqualSizedEffects()
    {
        var response = new VciGuardedWriteResponse(
            "vci_write",
            VciWriteContractVersion.Current,
            "preview",
            true,
            null,
            [],
            [],
            [
                new("a", new("export", "Fixture", null, new string('x', 1_000), 0, 0, 0), null),
                new("b", new("export", "Fixture", null, new string('y', 1_000), 0, 0, 0), null),
            ],
            null,
            new(
                true,
                [
                    new WriteOperationVerification(
                        "a",
                        true,
                        WriteVerificationChecks.Trusted,
                        null,
                        null,
                        new string('v', 1_000)
                    ),
                ],
                null
            ),
            null
        );

        var bounded = VciWritePayloadBudget.Apply(response, maxDocumentChars: 2_500);

        Assert.Empty(bounded.Verification!.Operations);
        Assert.NotNull(bounded.Verification.Omission);
        Assert.Equal(new[] { "a", "b" }, bounded.Effects.Select(e => e.OperationId));
        Assert.Null(bounded.Effects[0].Effect);
        Assert.NotNull(bounded.Effects[1].Effect);
        Assert.False(bounded.Success);
        Assert.False(((IWritePreviewResponse)bounded).HasRequiredPreviewEvidence);
        Assert.True(bounded.Verification.Success);
    }

    [Fact]
    public void CompleteResponseWithNullOptionalRootsIsUnchanged()
    {
        var response = new VciGuardedWriteResponse(
            "vci_write",
            VciWriteContractVersion.Current,
            "preview",
            true,
            null,
            [],
            [],
            [],
            null,
            null,
            null
        );
        Assert.Equal(
            CanonicalJson.Serialize(response),
            CanonicalJson.Serialize(VciWritePayloadBudget.Apply(response))
        );
    }
}
