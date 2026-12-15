using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

/// <summary>
/// PLC previews use the descriptive planner. Actual writes prepare current items and retain
/// execution identity independently, under the shared pinned binding lease.
/// </summary>
public sealed class PlcWriteDomain(OpennessWorkerClient client)
    : IWriteDomain<
        PlcOperationRequest,
        PlcWriteEffect,
        PlcWriteVerification,
        PlcGuardedWriteResponse
    >
{
    private readonly PlcWritePlanner _planner = new(client);
    private readonly PlcContentDiffBudget _contentDiffBudget = new();
    private readonly Dictionary<string, IReadOnlyList<FiredGuard>> _guards = new(
        StringComparer.Ordinal
    );
    private readonly PlcExecutionLedger _ledger = new();
    private readonly Dictionary<string, JsonElement> _attemptedInputs = new(StringComparer.Ordinal);
    private readonly PlcSharedCompilationTracker _compilationTracker = new();
    private IReadOnlySet<string> _deferred = new HashSet<string>(StringComparer.Ordinal);
    private IReadOnlyList<PlcSharedCompilation>? _sharedCompilations;

    public string ToolName => "plc_write";

    public string ContractVersion => PlcWriteContractVersion.Current;

    public bool ConfirmsEveryCall => false;

    public bool PlansBeforeApply(IReadOnlyList<PlcOperationRequest> items) => false;

    public WriteValidation Validate(
        IReadOnlyList<PlcOperationRequest> items,
        McpAccessMode accessMode
    )
    {
        _ledger.Clear();
        _attemptedInputs.Clear();
        _guards.Clear();
        _deferred = PlcSharedCompilationPolicy.DeferredOperationIds(items);
        return WriteValidation.Compose(
            PlcOperationCatalog.ValidateWrite(items),
            () => PlcWritePayloadBudget.MeasureProtectedCore(items),
            () => PlcOperationCatalog.ValidateAccessMode(items, accessMode),
            ToolName
        );
    }

    public async Task<WritePlan<PlcWriteEffect>> PlanAsync(IReadOnlyList<PlcOperationRequest> items)
    {
        var result = await _planner.PlanAsync(items, _contentDiffBudget).ConfigureAwait(false);
        if (!result.Plan.Success)
            return result.Plan;
        for (var i = 0; i < items.Count; i++)
        {
            _guards[items[i].OperationId] = result.Guards.GetValueOrDefault(items[i].OperationId)
                ?? Array.Empty<FiredGuard>();
        }

        return result.Plan;
    }

    public IReadOnlyList<FiredGuard> EvaluateGuards(
        IReadOnlyList<PlcOperationRequest> items,
        IReadOnlyList<ItemPlan<PlcWriteEffect>> plans
    ) =>
        items
            .SelectMany(item =>
                _guards.GetValueOrDefault(item.OperationId) ?? Array.Empty<FiredGuard>()
            )
            .ToArray();

    public Task<ItemReplan<PlcWriteEffect>> ReplanAsync(PlcOperationRequest item) =>
        throw new InvalidOperationException("PLC actual writes do not use descriptive replanning.");

    public async Task<WorkerCallResult> MutateAsync(PlcOperationRequest item)
    {
        if ((_ledger.EarlierCreatedBlock(item) ?? _ledger.EarlierCreatedType(item)) is { } created)
        {
            var message =
                created.Kind == "Type"
                    ? "a PLC data type created earlier in this call cannot be replaced. Read the created type before a separate content write."
                    : "a block created earlier in this call cannot be replaced or patched. Read the created block before a separate content write.";
            var refusal = PlcWriteExecutionContract.PreparationFailure(
                WorkerFailureCategories.ValidationError,
                $"Operation '{item.OperationId}': {message}",
                created
            );
            _ledger.Record(item, item, refusal);
            return refusal;
        }

        var executionItem = item;
        if (item.Operation == "patch_block_logic")
        {
            var preparation = await PlcPatchExecutionPreparation
                .PrepareAsync(client, item)
                .ConfigureAwait(false);
            if (preparation.Failure is { } refusal)
            {
                _ledger.Record(item, item, refusal);
                return refusal;
            }
            executionItem = preparation.Operation!;
        }
        if (item.Operation == "patch_block_logic")
            _attemptedInputs[item.OperationId] = CanonicalJson.ToElement(executionItem);
        var result = PlcWriteExecutionContract.Normalize(
            item,
            await PlcWorkerInvoker
                .InvokeWriteAsync(
                    client,
                    executionItem,
                    deferCompilation: _deferred.Contains(item.OperationId)
                )
                .ConfigureAwait(false)
        );
        _ledger.Record(item, executionItem, result);
        _compilationTracker.Record(executionItem, result);
        return result;
    }

    public bool? MayHaveMutated(PlcOperationRequest item, WorkerCallResult result) =>
        PlcWriteExecutionContract.MayHaveMutated(result);

    public StructuredOperationItem Project(PlcOperationRequest item, WorkerCallResult result)
    {
        var projected = PlcPayloadContract.ProjectWrite(_ledger.ExecutionItem(item), result) with
        {
            Operation = item.Operation,
        };
        return
            projected.Status == OperationBatchStatus.Succeeded
            && SingletonObClass(item) is { } singleton
            ? projected with
            {
                Warnings = projected
                    .Warnings.Append(SingletonObCompileWarning(singleton))
                    .ToArray(),
            }
            : projected;
    }

    /// <summary>
    /// Apply reads no OB inventory, so it cannot tell whether a singleton number was already held.
    /// Block-only creation compilation does not detect a duplicate; only a whole-PLC compile does.
    /// </summary>
    public static string SingletonObCompileWarning(string eventClass) =>
        $"OB event class '{eventClass}' allows one OB per PLC. Creation compiled only the new block, which does not detect a duplicate; run compile_check for the whole PLC to confirm multiplicity.";

    private static string? SingletonObClass(PlcOperationRequest item) =>
        item.Operation == "create_block"
        && string.Equals(item.BlockType, "OB", StringComparison.OrdinalIgnoreCase)
        && ObEventClasses.TryGet(item.ObEventClass ?? ObEventClasses.Default, out var cls)
        && cls.IsSingleton
            ? cls.Name
            : null;

    public JsonElement? ResolvedOperationForAudit(PlcOperationRequest item) =>
        _attemptedInputs.TryGetValue(item.OperationId, out var snapshot) ? snapshot : null;

    public async Task<PlcWriteVerification?> VerifyAsync(StructuredOperationBatch batch)
    {
        if (_deferred.Count > 0)
            _sharedCompilations = await _compilationTracker
                .CompileAsync(plc => client.CompileCheckAsync(null, plc), batch)
                .ConfigureAwait(false);
        var items = _ledger.VerificationItems;
        var ids = items.Select(item => item.OperationId).ToHashSet(StringComparer.Ordinal);
        return await PlcVerificationPolicy
            .VerifyAsync(
                client,
                items,
                _ledger,
                StructuredOperationBatch.FromItems(
                    batch.Operations.Where(item => ids.Contains(item.OperationId)).ToArray()
                ),
                _contentDiffBudget
            )
            .ConfigureAwait(false);
    }

    public bool VerificationSucceeded(PlcWriteVerification? verification) =>
        verification?.Success == true;

    public PlcGuardedWriteResponse Compose(
        WriteReport<PlcWriteEffect, PlcWriteVerification> report
    ) =>
        PlcWritePayloadBudget.Apply(
            new PlcGuardedWriteResponse(
                ToolName,
                ContractVersion,
                report.Phase,
                report.Success,
                report.Error,
                report.Warnings,
                report.Guards,
                report
                    .Effects.Select(e => new PlcWriteEffectPresentation(
                        e.OperationId,
                        e.Effect,
                        null
                    ))
                    .ToArray(),
                report.Batch,
                report.Verification,
                _deferred.Count > 0 ? "shared-per-plc" : "per-operation",
                _sharedCompilations,
                null
            )
            {
                PreviewId = report.PreviewId,
            }
        );
}
