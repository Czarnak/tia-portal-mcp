using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Hmi;

/// <summary>One guarded HMI call. Preview uses planned effects; apply verifies worker observations.</summary>
public sealed class HmiWriteDomain(OpennessWorkerClient client)
    : IWriteDomain<
        HmiWriteOperationRequest,
        HmiWriteEffect,
        WriteVerification,
        HmiGuardedWriteResponse
    >
{
    private readonly HmiWritePlanner _planner = new(client);
    private readonly Dictionary<string, IReadOnlyList<FiredGuard>> _guards = new(
        StringComparer.Ordinal
    );
    private readonly HmiVerificationPolicy _verification = new();

    public string ToolName => "hmi_write";

    public string ContractVersion => HmiWriteContractVersion.Current;

    public bool ConfirmsEveryCall => false;

    public bool PlansBeforeApply(IReadOnlyList<HmiWriteOperationRequest> items) => false;

    public WriteValidation Validate(
        IReadOnlyList<HmiWriteOperationRequest> items,
        McpAccessMode accessMode
    ) =>
        WriteValidation.Compose(
            HmiWriteCatalog.ValidateWrite(items),
            () => HmiWritePayloadBudget.MeasureProtectedCore(items),
            () => HmiWriteCatalog.ValidateAccessMode(items, accessMode),
            ToolName
        );

    public async Task<WritePlan<HmiWriteEffect>> PlanAsync(
        IReadOnlyList<HmiWriteOperationRequest> items
    )
    {
        if (
            HmiWritePayloadBudget.MeasureProtectedCore(items, preview: true)
            > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        )
            return WritePlan<HmiWriteEffect>.Fail(
                WorkerFailureCategories.ValidationError,
                "The HMI preview exceeds the response budget. Use smaller hmi_write calls."
            );

        var result = await _planner.PlanAsync(items).ConfigureAwait(false);
        if (!result.Plan.Success)
            return result.Plan;
        foreach (var item in items)
            _guards[item.OperationId] =
                result.Guards.GetValueOrDefault(item.OperationId) ?? Array.Empty<FiredGuard>();

        return result.Plan;
    }

    public IReadOnlyList<FiredGuard> EvaluateGuards(
        IReadOnlyList<HmiWriteOperationRequest> items,
        IReadOnlyList<ItemPlan<HmiWriteEffect>> plans
    ) =>
        items
            .SelectMany(item =>
                _guards.GetValueOrDefault(item.OperationId) ?? Array.Empty<FiredGuard>()
            )
            .ToArray();

    public Task<ItemReplan<HmiWriteEffect>> ReplanAsync(HmiWriteOperationRequest item) =>
        throw new InvalidOperationException(
            "hmi_write plans declare no dependencies; ReplanAsync must never be called."
        );

    public async Task<WorkerCallResult> MutateAsync(HmiWriteOperationRequest item)
    {
        var request = HmiWriteCatalog.ToWorkerRequest(item);
        if (item.Operation == "delete_tag_table")
            request.TagCandidates = _verification.TagCandidates();

        var result = HmiWriteExecutionContract.Normalize(
            item,
            await client
                .WriteHmiAsync(HmiOperationCatalog.WorkerMethod(item.Operation), request)
                .ConfigureAwait(false),
            request.TagCandidates
        );
        _verification.Record(item, result);
        return result;
    }

    public bool? MayHaveMutated(HmiWriteOperationRequest item, WorkerCallResult result) =>
        HmiWriteExecutionContract.MayHaveMutated(result);

    public StructuredOperationItem Project(
        HmiWriteOperationRequest item,
        WorkerCallResult result
    ) => HmiWritePayloadContract.Project(item, result);

    public async Task<WriteVerification?> VerifyAsync(StructuredOperationBatch batch) =>
        await new TrustedWriteVerifier<HmiWriteOperationRequest>(_verification.Items, _verification)
            .VerifyAsync(batch)
            .ConfigureAwait(false);

    public bool VerificationSucceeded(WriteVerification? verification) =>
        verification?.Success == true;

    public HmiGuardedWriteResponse Compose(WriteReport<HmiWriteEffect, WriteVerification> report) =>
        HmiWritePayloadBudget.Apply(
            new HmiGuardedWriteResponse(
                ToolName,
                ContractVersion,
                report.Phase,
                report.Success,
                report.Error,
                report.Warnings,
                report.Guards,
                report
                    .Effects.Select(e => new HmiWriteEffectPresentation(
                        e.OperationId,
                        e.Effect,
                        null
                    ))
                    .ToArray(),
                report.Batch,
                report.Verification,
                null
            )
            {
                PreviewId = report.PreviewId,
            }
        );
}
