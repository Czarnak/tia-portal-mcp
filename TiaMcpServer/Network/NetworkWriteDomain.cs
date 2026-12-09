using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Network;

/// <summary>One instance per call. Retains observations without introducing another execution loop.</summary>
public sealed class NetworkWriteDomain(OpennessWorkerClient client)
    : IWriteDomain<
        NetworkOperationRequest,
        NetworkWriteEffect,
        WriteVerification,
        NetworkGuardedWriteResponse
    >
{
    private readonly NetworkWritePlanner _planner = new(client);
    private readonly NetworkExecutionLedger _ledger = new();
    private int _protectedCoreChars;
    public string ToolName => "network_write";
    public string ContractVersion => NetworkWriteContractVersion.Current;
    public bool ConfirmsEveryCall => false;

    public bool PlansBeforeApply(IReadOnlyList<NetworkOperationRequest> items) => false;

    public WriteValidation Validate(
        IReadOnlyList<NetworkOperationRequest> items,
        McpAccessMode accessMode
    ) =>
        WriteValidation.Compose(
            NetworkOperationCatalog.ValidateWrite(items),
            () =>
            {
                _protectedCoreChars = NetworkWritePayloadBudget.MeasureProtectedCore(items);
                return NetworkWritePayloadBudget.MeasureAdmissionCore(items, _protectedCoreChars);
            },
            () => NetworkOperationCatalog.ValidateAccessMode(items, accessMode),
            ToolName
        );

    public async Task<WritePlan<NetworkWriteEffect>> PlanAsync(
        IReadOnlyList<NetworkOperationRequest> items
    )
    {
        // Admission reserved only the actual-apply shape; refuse an unfit preview before the snapshot read.
        if (
            NetworkWritePayloadBudget.MeasurePreviewCore(items)
            > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        )
            return PreviewTooLarge();

        var plan = await _planner.PlanAsync(items).ConfigureAwait(false);
        if (
            plan.Success
            && NetworkWritePayloadBudget.MeasurePreparedCore(items, plan.Items)
                > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        )
            return PreviewTooLarge();
        return plan;
    }

    private static WritePlan<NetworkWriteEffect> PreviewTooLarge() =>
        WritePlan<NetworkWriteEffect>.Fail(
            WorkerFailureCategories.ValidationError,
            "The Network preview exceeds the response budget. Use smaller network_write calls."
        );

    public IReadOnlyList<FiredGuard> EvaluateGuards(
        IReadOnlyList<NetworkOperationRequest> items,
        IReadOnlyList<ItemPlan<NetworkWriteEffect>> plans
    )
    {
        var guards = new List<FiredGuard>();
        for (var i = 0; i < items.Count; i++)
        {
            var effect = plans[i].Effect;
            if (effect?.Operation == "delete_subnet" && effect.ConnectionsComplete != true)
                guards.Add(
                    new(
                        NetworkGuardDefinitions.Unverifiable,
                        items[i].OperationId,
                        "Required Network consequence inventory is unavailable. Inspect current hardware state."
                    )
                );
            else if (effect?.Operation == "delete_subnet" && effect.AffectedNodes.Count > 0)
                guards.Add(
                    new(
                        NetworkGuardDefinitions.ConnectedDelete,
                        items[i].OperationId,
                        $"Deleting the selected subnet removes connections for {effect.AffectedNodes.Count} nodes; devices and nodes remain. Inspect the operation's effect for exact identities."
                    )
                );
        }
        return guards;
    }

    public Task<ItemReplan<NetworkWriteEffect>> ReplanAsync(NetworkOperationRequest item) =>
        throw new InvalidOperationException(
            "network_write plans declare no dependencies; ReplanAsync must never be called."
        );

    public async Task<WorkerCallResult> MutateAsync(NetworkOperationRequest item)
    {
        // Admission already refused unfit configure items; this stays as a defensive backstop.
        var result = NetworkWritePayloadBudget.CanAdmitConfigureOutcome(item, _protectedCoreChars)
            ? NetworkWriteExecutionContract.Normalize(
                item,
                await NetworkWorkerInvoker.InvokeWriteAsync(client, item).ConfigureAwait(false)
            )
            : WorkerCallResult.Fail(
                WorkerFailureCategories.ValidationError,
                $"Operation '{item.OperationId}': the possible Network recovery result exceeds the response budget. Use smaller network_write calls."
            ) with
            {
                DispatchState = WorkerDispatchState.NotSent,
            };
        _ledger.Record(item, result);
        return result;
    }

    public bool? MayHaveMutated(NetworkOperationRequest item, WorkerCallResult result) =>
        NetworkWriteExecutionContract.MayHaveMutated(result);

    public StructuredOperationItem Project(NetworkOperationRequest item, WorkerCallResult result) =>
        NetworkPayloadContract.Project(item, result);

    public async Task<WriteVerification?> VerifyAsync(StructuredOperationBatch batch) =>
        await new TrustedWriteVerifier<NetworkOperationRequest>(
            _ledger.Items,
            new NetworkVerificationPolicy(_ledger)
        )
            .VerifyAsync(batch)
            .ConfigureAwait(false);

    public bool VerificationSucceeded(WriteVerification? verification) =>
        verification?.Success == true;

    public NetworkGuardedWriteResponse Compose(
        WriteReport<NetworkWriteEffect, WriteVerification> report
    ) =>
        NetworkWritePayloadBudget.Apply(
            new(
                ToolName,
                ContractVersion,
                report.Phase,
                report.Success,
                report.Error,
                report.Warnings,
                report.Guards,
                report
                    .Effects.Select(e => new NetworkWriteEffectPresentation(
                        e.OperationId,
                        e.Effect,
                        null
                    ))
                    .ToArray(),
                report.Batch,
                report.Verification
            )
            {
                PreviewId = report.PreviewId,
            }
        );
}
