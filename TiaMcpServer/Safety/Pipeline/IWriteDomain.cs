using System.Text.Json;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Worker;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;

namespace TiaMcpServer.Safety.Pipeline;

/// <summary>
/// What a write domain supplies to the guarded pipeline: validation, a resolver (plan and re-plan),
/// a guard set, the mutation, the per-item projection, verification, and the response shape. The
/// pipeline owns the order, the binding gate and lease, guard decisions, and the audit.
/// </summary>
public interface IWriteDomain<TItem, TEffect, TVerification, TResponse>
    where TItem : IOperationBatchItem
{
    string ToolName { get; }

    string ContractVersion { get; }

    bool ConfirmsEveryCall => false;

    bool ConfirmsCall(IReadOnlyList<TItem> items) => ConfirmsEveryCall;

    /// <summary>Opting out is safe only for domains without acknowledge guards; previews and prompting calls still plan.</summary>
    bool PlansBeforeApply(IReadOnlyList<TItem> items) => true;

    IEnumerable<string> CapabilityOperations(IReadOnlyList<TItem> items) => new[] { ToolName };

    string DescribeForConfirmation(IReadOnlyList<TItem> items, IReadOnlyList<ItemPlan<TEffect>> plans) => ToolName;

    /// <summary>Validates the items and the access mode before any worker call.</summary>
    WriteValidation Validate(IReadOnlyList<TItem> items, McpAccessMode accessMode);

    /// <summary>Validates the entire call against the pinned binding before planning or execution.</summary>
    WriteToolError? ValidateBound(IReadOnlyList<TItem> items, ProjectBindingSnapshot binding) => null;

    /// <summary>Resolves every item against fresh state; one plan per item, in order.</summary>
    Task<WritePlan<TEffect>> PlanAsync(IReadOnlyList<TItem> items);

    /// <summary>Pure: the guards the planned items fire. Plans align with items by index.</summary>
    IReadOnlyList<FiredGuard> EvaluateGuards(IReadOnlyList<TItem> items, IReadOnlyList<ItemPlan<TEffect>> plans);

    /// <summary>Re-resolves one dependent item just before its own mutation.</summary>
    Task<ItemReplan<TEffect>> ReplanAsync(TItem item);

    Task<WorkerCallResult> MutateAsync(TItem item);

    /// <summary>Explicit execution evidence, or null to retain the existing projected-outcome rule.</summary>
    bool? MayHaveMutated(TItem item, WorkerCallResult result) => null;

    /// <summary>The exact input selected for an attempted mutation, when the domain resolves a public request.</summary>
    JsonElement? ResolvedOperationForAudit(TItem item) => null;

    /// <summary>Projects one item's worker result into its typed per-item result.</summary>
    StructuredOperationItem Project(TItem item, WorkerCallResult result);

    /// <summary>The post-write read, or null when the domain performs none.</summary>
    Task<TVerification?> VerifyAsync(StructuredOperationBatch batch);

    /// <summary>Whether the typed verification establishes the domain's required postcondition.</summary>
    bool VerificationSucceeded(TVerification? verification) => true;

    TResponse Compose(WriteReport<TEffect, TVerification> report);
}
