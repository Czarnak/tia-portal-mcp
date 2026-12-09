using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.Contracts.Vci;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Vci;

public sealed class VciWriteDomain(OpennessWorkerClient client, VciBreadcrumbLocation breadcrumb)
    : IWriteDomain<VciOperationRequest, VciWriteEffect, WriteVerification, VciGuardedWriteResponse>
{
    private readonly VciWritePlanner _planner = new(client);
    private readonly Dictionary<string, IReadOnlyList<FiredGuard>> _guards = new(
        StringComparer.Ordinal
    );
    private readonly Dictionary<string, string> _dependents = new(StringComparer.Ordinal);
    private readonly HashSet<string> _attempted = new(StringComparer.Ordinal);
    private IReadOnlyList<VciOperationRequest> _items = [];
    public string ToolName => "vci_write";
    public string ContractVersion => VciWriteContractVersion.Current;
    public bool ConfirmsEveryCall => false;

    public bool PlansBeforeApply(IReadOnlyList<VciOperationRequest> items) => false;

    public WriteValidation Validate(
        IReadOnlyList<VciOperationRequest> items,
        McpAccessMode accessMode
    ) =>
        WriteValidation.Compose(
            VciWriteCatalog.ValidateWrite(items),
            () => VciWritePayloadBudget.MeasureProtectedCore(items),
            () => VciWriteCatalog.ValidateAccessMode(items, accessMode),
            ToolName
        );

    public WriteToolError? ValidateBound(
        IReadOnlyList<VciOperationRequest> items,
        ProjectBindingSnapshot binding
    )
    {
        _items = items.ToArray();
        if (
            binding.ProjectPath is { } projectPath
            && items.Any(item =>
                item.Operation == "create_workspace"
                && item.RootPath is { } rootPath
                && ArchiveDirectoryGuard.IsWithinProjectFolder(rootPath, projectPath)
            )
        )
            return new(
                WorkerFailureCategories.ValidationError,
                "rootPath must not be inside the bound project's folder."
            );

        return null;
    }

    public async Task<WritePlan<VciWriteEffect>> PlanAsync(IReadOnlyList<VciOperationRequest> items)
    {
        if (
            VciWritePayloadBudget.MeasureProtectedCore(items, preview: true)
            > StructuredOperationBatchPayloadBudget.MaxDocumentChars
        )
            return WritePlan<VciWriteEffect>.Fail(
                WorkerFailureCategories.ValidationError,
                "The VCI preview exceeds the response budget. Use smaller vci_write calls."
            );

        var result = await _planner.PlanAsync(items).ConfigureAwait(false);
        foreach (var pair in result.Guards)
            _guards[pair.Key] = pair.Value;
        if (result.Plan.Success)
            foreach (var pair in result.Dependents)
                _dependents[pair.Key] = pair.Value;
        return result.Plan;
    }

    public IReadOnlyList<FiredGuard> EvaluateGuards(
        IReadOnlyList<VciOperationRequest> items,
        IReadOnlyList<ItemPlan<VciWriteEffect>> plans
    ) => items.SelectMany(i => _guards.GetValueOrDefault(i.OperationId) ?? []).ToArray();

    public Task<ItemReplan<VciWriteEffect>> ReplanAsync(VciOperationRequest item) =>
        throw new InvalidOperationException(
            "vci_write plans declare no dependencies; ReplanAsync must never be called."
        );

    public async Task<WorkerCallResult> MutateAsync(VciOperationRequest item)
    {
        _attempted.Add(item.OperationId);
        var requestId = Guid.NewGuid().ToString("N");
        WorkerCallResult result;
        VciLastAttemptedInfo? last;
        try
        {
            result = await client
                .WriteVciAsync(
                    VciMethods.ForOperation(item.Operation),
                    VciWriteCatalog.ToWorkerRequest(item, requestId, breadcrumb.Path)
                )
                .ConfigureAwait(false);
        }
        finally
        {
            last = VciBreadcrumbFile.Take(breadcrumb.Path, requestId);
        }
        if (
            result.FailureCategory
            is WorkerFailureCategories.WorkerTimeout
                or WorkerFailureCategories.WorkerCrashed
        )
            result = result with
            {
                Error =
                    result.Error
                    + (last is null ? "" : " lastAttempted: " + CanonicalJson.Serialize(last))
                    + " The leaf may still be completing inside TIA Portal; inspect with vci_read before retrying.",
            };
        return result;
    }

    public StructuredOperationItem Project(VciOperationRequest item, WorkerCallResult result) =>
        VciWritePayloadContract.Project(item, result);

    public async Task<WriteVerification?> VerifyAsync(StructuredOperationBatch batch) =>
        await new TrustedWriteVerifier<VciOperationRequest>(_items, new VciVerificationPolicy())
            .VerifyAsync(
                StructuredOperationBatch.FromItems(
                    batch.Operations.Where(o => _attempted.Contains(o.OperationId)).ToArray()
                )
            )
            .ConfigureAwait(false);

    public bool VerificationSucceeded(WriteVerification? verification) =>
        verification?.Success == true;

    public VciGuardedWriteResponse Compose(WriteReport<VciWriteEffect, WriteVerification> report)
    {
        var dependents = _items
            .Where(i => _dependents.ContainsKey(i.OperationId))
            .Select(i => i.OperationId + " after " + _dependents[i.OperationId])
            .ToArray();
        var dependencyWarning =
            dependents.Length == 0
                ? null
                : "Dependent operations ["
                    + string.Join(", ", dependents)
                    + "]: they rely on the earlier same-workspace item's plan; no inventory, counts or evidence guards are computed for them.";
        var warnings = dependencyWarning is null
            ? report.Warnings
            : report.Warnings.Append(dependencyWarning).ToArray();
        var response = VciWritePayloadBudget.Apply(
            new(
                ToolName,
                ContractVersion,
                report.Phase,
                report.Success,
                report.Error,
                warnings,
                report.Guards,
                report
                    .Effects.Select(e => new VciWriteEffectPresentation(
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
        return
            dependencyWarning is not null
            && !response.Warnings.Contains(dependencyWarning, StringComparer.Ordinal)
            ? response with
            {
                PreviewId = null,
            }
            : response;
    }
}
