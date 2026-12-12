using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

public sealed class PlcVerificationPolicy(
    OpennessWorkerClient client,
    PlcExecutionLedger ledger,
    PlcContentDiffBudget? budget = null
) : IWriteVerificationPolicy<PlcOperationRequest>
{
    internal const string TagState = "tagState";

    private readonly PlcContentDiffBudget _contentDiffBudget = budget ?? new();
    private readonly Dictionary<string, PlcReadBackEvidence> _readBack = new(
        StringComparer.Ordinal
    );

    public string ReadTool => "plc_read";

    public bool HasReadBack(PlcOperationRequest item) =>
        item.Operation is "update_block_logic" or "update_type_content" or "create_type";

    public static async Task<PlcWriteVerification> VerifyAsync(
        OpennessWorkerClient client,
        IReadOnlyList<PlcOperationRequest> items,
        PlcExecutionLedger ledger,
        StructuredOperationBatch batch,
        PlcContentDiffBudget? budget = null
    )
    {
        var policy = new PlcVerificationPolicy(client, ledger, budget);
        var verification = await new TrustedWriteVerifier<PlcOperationRequest>(items, policy)
            .VerifyAsync(batch)
            .ConfigureAwait(false);
        var result = PlcWriteVerification.From(verification, policy._readBack);
        if (!items.Any(item => item.Operation == "update_tag"))
            return result;

        var updates = items
            .Where(item => item.Operation == "update_tag")
            .ToDictionary(item => item.OperationId, StringComparer.Ordinal);
        return result with
        {
            Operations = result
                .Operations.Select(check =>
                    check.Check == WriteVerificationChecks.Trusted
                    && updates.TryGetValue(check.OperationId, out var item)
                        ? VerifyTagUpdate(check, item, ledger.UpdateTagState(item))
                        : check
                )
                .ToArray(),
        };
    }

    private static PlcOperationVerification VerifyTagUpdate(
        PlcOperationVerification check,
        PlcOperationRequest item,
        TagMutationResultInfo? state
    )
    {
        if (state is not { Before: { } before, Observed: { } observed })
        {
            var error = state?.ReadBackError ?? "no read-back evidence";
            return check with
            {
                Message =
                    $"Operation '{item.OperationId}': the Openness call completed without rejection; the tag could not be read back ({error}). Inspect it with plc_read.",
            };
        }

        var (differences, unreadableCount) = PlcTagStateComparison.Compare(item, before, observed);
        var unreadable =
            unreadableCount == 0 ? "" : $"; {unreadableCount} property(ies) unreadable";
        return check with
        {
            Check = TagState,
            TagStateDifferences = differences,
            Message =
                $"Operation '{item.OperationId}': the tag was read back after the update; {differences.Count} difference(s) from the request{unreadable}.",
        };
    }

    public bool MayHaveChanged(PlcOperationRequest item, StructuredOperationItem outcome) =>
        ledger.MayHaveChanged(item);

    /// <summary>Canonical execution keys, with a conservative prior-target match for uncertain dispatch.</summary>
    public IReadOnlyList<string> ObjectKeys(PlcOperationRequest item, bool asLater) =>
        ledger.ObjectKeys(item, asLater);

    public async Task<WriteOperationVerification> ReadBackAsync(
        PlcOperationRequest item,
        StructuredOperationFailure? failure
    )
    {
        // The caller's own path: the canonical path can be ambiguous across PLCs.
        var format = PlcFormatNames.Normalize(item.Operation, item.Format);
        var export =
            item.Operation == "update_block_logic"
                ? await client
                    .GetBlockContentAsync(item.BlockPath!, format: format)
                    .ConfigureAwait(false)
                : await client
                    .GetTypeContentAsync(item.TypePath!, format: format)
                    .ConfigureAwait(false);
        if (!export.Success || string.IsNullOrEmpty(export.Payload))
            return Fail(
                item,
                $"Operation '{item.OperationId}': the written content could not be re-exported ({(export.Success ? "the export was empty" : export.Error)})."
            );
        var hash = ContentHashes.Compute(format, export.Payload);
        _readBack[item.OperationId] = PlcReadBackComparison.Build(
            format,
            item.Content!,
            export.Payload,
            _contentDiffBudget
        );
        return new(
            item.OperationId,
            true,
            "contentHash",
            null,
            hash,
            failure is null
                ? null
                : $"Operation '{item.OperationId}' failed with {failure.Category}; the current content hash is reported."
        );
    }

    private static WriteOperationVerification Fail(PlcOperationRequest item, string message) =>
        new(item.OperationId, false, "contentHash", null, null, message);
}
