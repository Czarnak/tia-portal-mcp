using System.Text.Json;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Safety;
using TiaMcpServer.OperationBatches;
using TiaMcpServer.Worker;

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

    /// <summary>Previews and prompting calls still plan. Full direct apply evaluates guards from explicit preparation.</summary>
    bool PlansBeforeApply(IReadOnlyList<TItem> items) => true;

    IEnumerable<string> CapabilityOperations(IReadOnlyList<TItem> items) => new[] { ToolName };

    string DescribeForConfirmation(
        IReadOnlyList<TItem> items,
        IReadOnlyList<ItemPlan<TEffect>> plans
    ) => ToolName;

    /// <summary>Validates the items and the access mode before any worker call.</summary>
    WriteValidation Validate(IReadOnlyList<TItem> items, McpAccessMode accessMode);

    /// <summary>Validates the entire call against the pinned binding before planning or execution.</summary>
    WriteToolError? ValidateBound(IReadOnlyList<TItem> items, ProjectBindingSnapshot binding) =>
        null;

    /// <summary>Checks full-mode direct admission under the pinned lease without building a descriptive plan.</summary>
    Task<DirectApplyPreparation> PrepareDirectApplyAsync(
        IReadOnlyList<TItem> items,
        ProjectBindingSnapshot binding,
        CancellationToken cancellationToken
    ) => Task.FromResult(DirectApplyPreparation.Ready);

    /// <summary>Resolves every item against fresh state; one plan per item, in order.</summary>
    Task<WritePlan<TEffect>> PlanAsync(IReadOnlyList<TItem> items);

    /// <summary>Pure: the guards the planned items fire. Plans align with items by index.</summary>
    IReadOnlyList<FiredGuard> EvaluateGuards(
        IReadOnlyList<TItem> items,
        IReadOnlyList<ItemPlan<TEffect>> plans
    );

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

public sealed record DirectApplyPreparation(WriteToolError? Error, IReadOnlyList<FiredGuard> Guards)
{
    public static DirectApplyPreparation Ready { get; } = new(null, Array.Empty<FiredGuard>());
}
