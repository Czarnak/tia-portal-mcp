using System.Text.Json;
using TiaMcpServer.Contracts.Block;
using TiaMcpServer.Contracts.CrossReferences;
using TiaMcpServer.Contracts.Plc;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Contracts.Worker;
using TiaMcpServer.CrossReferences;
using TiaMcpServer.Json;
using TiaMcpServer.ProjectTree;
using TiaMcpServer.Safety.Pipeline;
using TiaMcpServer.Worker;

namespace TiaMcpServer.Plc;

public sealed record PlcWritePlanResult(
    WritePlan<PlcWriteEffect> Plan,
    IReadOnlyDictionary<string, IReadOnlyList<FiredGuard>> Guards,
    IReadOnlyDictionary<string, PlcOperationRequest> ResolvedOperations
);

public sealed record PlcWriteReplanResult(
    ItemReplan<PlcWriteEffect> Replan,
    IReadOnlyList<FiredGuard> Guards,
    PlcOperationRequest? ResolvedOperation
);

/// <summary>
/// Describes plc_write previews from public reads only, each at most once per call: the tag inventory
/// (which also resolves the PLC), the project tree of a PLC only when one of its items needs it
/// (<see cref="PlcWorkingState.NeedsTree"/>), one export per content item and one cross-reference
/// read per type delete when the type did not come from an earlier item. Earlier items are
/// applied to a simulated state so later preview items carry <c>DependsOn</c>. Actual apply does
/// not use this planner or its replan helper; the execution domain resolves current items directly.
/// </summary>
public sealed class PlcWritePlanner(OpennessWorkerClient client)
{
    internal sealed record Evidence(PlcTagInventoryInfo? Inventory, WriteToolError? Error);

    private sealed record ItemOutcome(
        PlcWorkingState? State,
        PlcWriteEffect? Effect,
        IReadOnlyList<FiredGuard> Guards,
        IReadOnlyList<CheckedPrecondition> Preconditions,
        WriteToolError? Error,
        PlcOperationRequest? ResolvedOperation = null
    );

    /// <summary>The planning reads of one call: the inventory, each PLC's working state and which PLCs need a tree.</summary>
    private sealed class CallReads(
        PlcTagInventoryInfo inventory,
        IReadOnlyList<PlcOperationRequest> items
    )
    {
        public PlcTagInventoryInfo Inventory { get; } = inventory;

        public Dictionary<PlcTagInventoryPlcInfo, PlcWorkingState> States { get; } =
            new(ReferenceEqualityComparer.Instance);

        public HashSet<PlcTagInventoryPlcInfo> TreePlcs { get; } =
            new(
                items
                    .Where(PlcWorkingState.NeedsTree)
                    .Select(item => MatchPlc(item, inventory).Plc)
                    .OfType<PlcTagInventoryPlcInfo>(),
                ReferenceEqualityComparer.Instance
            );
    }

    public async Task<PlcWritePlanResult> PlanAsync(
        IReadOnlyList<PlcOperationRequest> items,
        PlcContentDiffBudget? budget = null
    )
    {
        budget ??= new PlcContentDiffBudget();
        var evidence = await ReadInventoryAsync(CommentTargets(items)).ConfigureAwait(false);
        if (evidence.Error is { } inventoryError)
            return Failed(inventoryError);
        var reads = new CallReads(evidence.Inventory!, items);
        var plans = new List<ItemPlan<PlcWriteEffect>>();
        var guards = new Dictionary<string, IReadOnlyList<FiredGuard>>(StringComparer.Ordinal);
        var resolved = new Dictionary<string, PlcOperationRequest>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var outcome = await ResolveAsync(item, reads, budget).ConfigureAwait(false);
            if (outcome.Error is { } error)
                return Failed(error);
            var effect = outcome.Effect
                ?? throw new InvalidOperationException(
                    $"Operation '{item.OperationId}' resolved without an effect or an error."
                );
            var dependsOn = outcome.State?.LastTouchedBy(effect.Target);
            if (outcome.ResolvedOperation is { } executionItem)
            {
                outcome.State?.Apply(executionItem);
                resolved[item.OperationId] = executionItem;
            }
            else if (item.Operation != "patch_block_logic")
                outcome.State?.Apply(item);
            // The effect stays known: the pipeline drops plans with a null effect.
            plans.Add(
                ItemPlan<PlcWriteEffect>.Resolved(
                    effect with
                    {
                        DependsOn = dependsOn,
                    },
                    outcome.Preconditions
                ) with
                {
                    DependsOn = dependsOn,
                }
            );
            guards[item.OperationId] = outcome.Guards;
        }

        return new PlcWritePlanResult(WritePlan<PlcWriteEffect>.Ok(plans), guards, resolved);
    }

    /// <summary>Re-reads real state for one dependent item just before its own mutation, with that item's read set.</summary>
    public async Task<PlcWriteReplanResult> ReplanAsync(
        PlcOperationRequest item,
        PlcContentDiffBudget? budget = null
    )
    {
        budget ??= new PlcContentDiffBudget();
        var evidence = await ReadInventoryAsync(CommentTargets([item])).ConfigureAwait(false);
        var outcome = evidence.Error is { } inventoryError
            ? new ItemOutcome(
                null,
                null,
                Array.Empty<FiredGuard>(),
                Array.Empty<CheckedPrecondition>(),
                inventoryError
            )
            : await ResolveAsync(item, new CallReads(evidence.Inventory!, new[] { item }), budget)
                .ConfigureAwait(false);
        return outcome.Error is { } error
            ? new PlcWriteReplanResult(
                ItemReplan<PlcWriteEffect>.Fail(error.Category, error.Message),
                Array.Empty<FiredGuard>(),
                null
            )
            : new PlcWriteReplanResult(
                ItemReplan<PlcWriteEffect>.Ok(
                    ItemPlan<PlcWriteEffect>.Resolved(outcome.Effect!, outcome.Preconditions)
                ),
                outcome.Guards,
                outcome.ResolvedOperation
            );
    }

    private async Task<ItemOutcome> ResolveAsync(
        PlcOperationRequest item,
        CallReads reads,
        PlcContentDiffBudget budget
    )
    {
        var inventory = reads.Inventory;
        var (plc, matchError) = MatchPlc(item, inventory);
        if (
            matchError is { Category: WorkerFailureCategories.TargetNotFound }
            && !inventory.IsComplete
        )
        {
            // The PLC may be one whose discovery failed: unverifiable, never absent.
            var hidden = new FiredGuard(
                PlcGuardDefinitions.StateUnverifiable,
                item.OperationId,
                $"{matchError.Message} The tag inventory is incomplete, so the PLC may exist but cannot be verified."
            );
            return new ItemOutcome(
                null,
                PlcWorkingState.Unresolved(item, PlcSelector(item) ?? string.Empty, null),
                new[] { hidden },
                Array.Empty<CheckedPrecondition>(),
                null
            );
        }

        if (matchError is not null)
            return Fail(matchError);
        if (!reads.States.TryGetValue(plc!, out var state))
        {
            ProjectTreeObservation? tree = null;
            if (reads.TreePlcs.Contains(plc!))
            {
                var (read, treeError) = await ReadTreeAsync(plc!).ConfigureAwait(false);
                if (treeError is not null)
                    return Fail(treeError);
                tree = read;
            }

            reads.States[plc!] = state = PlcWorkingState.Create(plc!, inventory.IsComplete, tree);
        }

        // A public patch has no working-state or worker name. Resolve its fresh base first,
        // then feed the same internal update request to every existing execution seam.
        if (item.Operation == "patch_block_logic")
            return await ResolvePatchAsync(item, state, plc!, inventory.IsComplete, budget)
                .ConfigureAwait(false);

        var resolution = state.Resolve(item);
        if (resolution.Error is not null)
            return Fail(resolution.Error);
        var effect = resolution.Effect!;
        if (item.Operation == "delete_type" && !resolution.HasUnverifiedTarget)
            return await ResolveTypeUsageAsync(item, state, effect, resolution.Guards)
                .ConfigureAwait(false);
        if (
            item.Operation == "update_block_logic"
            || item.Operation == "update_type_content" && !resolution.HasUnverifiedTarget
        )
            return await ResolveContentAsync(item, state, effect, resolution.Guards, budget)
                .ConfigureAwait(false);
        return new ItemOutcome(
            state,
            effect,
            resolution.Guards,
            Array.Empty<CheckedPrecondition>(),
            null
        );
    }

    private async Task<ItemOutcome> ResolveTypeUsageAsync(
        PlcOperationRequest item,
        PlcWorkingState state,
        PlcWriteEffect effect,
        IReadOnlyList<FiredGuard> guards
    )
    {
        var typePath = effect.Target.TypePath!;
        if (state.CreatedInCall(typePath))
            return DescribeTypeDeletion(item, state, effect, guards, new(0, true, []));

        var read = await client
            .ReadCrossReferencesAsync(
                selector: new() { PlcType = new() { TypePath = typePath } },
                filter: CrossReferenceFilterNames.AllObjects,
                maxResults: null
            )
            .ConfigureAwait(false);
        if (!read.Success)
        {
            if (
                read.FailureCategory
                is WorkerFailureCategories.TargetNotFound
                    or WorkerFailureCategories.TargetAmbiguous
            )
                return Fail(
                    new(read.FailureCategory!, $"Operation '{item.OperationId}': {read.Error}")
                );

            var unverifiable = new FiredGuard(
                PlcGuardDefinitions.StateUnverifiable,
                item.OperationId,
                $"Operation '{item.OperationId}': references to type '{typePath}' could not be read ({read.Error})."
            );
            return new ItemOutcome(state, effect, guards.Append(unverifiable).ToArray(), [], null);
        }

        CrossReferenceReport report;
        try
        {
            report = CrossReferencePayloadContract.Decode(read);
            if (
                report.Target
                    is not {
                        PlcType.TypePath: var reportedPath,
                        Path.Count: 0,
                        Hmi: null,
                        Member: null,
                    }
                || !string.Equals(reportedPath, typePath, StringComparison.Ordinal)
                || report.Filter != CrossReferenceFilterNames.AllObjects
                || report.OwnerQueryCount != 1
                || report.SuccessfulOwnerQueryCount is not (0 or 1)
            )
                throw new JsonException();
        }
        catch (Exception error)
            when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            return Fail(
                new(
                    WorkerFailureCategories.ProtocolError,
                    $"Operation '{item.OperationId}': type references did not match their typed payload contract."
                )
            );
        }

        var (users, complete) = CrossReferenceUsers.Collect(
            report,
            referenceTypes: null,
            includeChildSources: false
        );
        var listed = users
            .Take(PlcTypeUsers.MaxListed)
            .Select(user => new PlcReference(
                user.Name,
                user.TypeName,
                user.Path,
                user.ReferenceTypes
            ))
            .ToArray();
        return DescribeTypeDeletion(
            item,
            state,
            effect,
            guards,
            new(users.Count, complete, listed)
        );
    }

    private static ItemOutcome DescribeTypeDeletion(
        PlcOperationRequest item,
        PlcWorkingState state,
        PlcWriteEffect effect,
        IReadOnlyList<FiredGuard> guards,
        PlcTypeUsers users
    )
    {
        var message = $"Operation '{item.OperationId}': Deleting type '{item.TypePath}' removes it";
        if (users.Total > 0)
        {
            var qualifier = users.Complete ? string.Empty : "at least ";
            message +=
                $"; {qualifier}{users.Total} objects reference it directly and are left inconsistent; the effect lists them";
        }
        var deletion = new FiredGuard(
            PlcGuardDefinitions.DeletesType,
            item.OperationId,
            message + "."
        );
        var fired = guards.Append(deletion);
        if (!users.Complete)
            fired = fired.Append(
                new FiredGuard(
                    PlcGuardDefinitions.StateUnverifiable,
                    item.OperationId,
                    $"Operation '{item.OperationId}': the cross-reference report for type '{item.TypePath}' is incomplete."
                )
            );

        return new ItemOutcome(
            state,
            effect with
            {
                Removes = effect.Removes! with { Users = users },
            },
            fired.ToArray(),
            [],
            null
        );
    }

    private async Task<ItemOutcome> ResolvePatchAsync(
        PlcOperationRequest requested,
        PlcWorkingState state,
        PlcTagInventoryPlcInfo plc,
        bool inventoryComplete,
        PlcContentDiffBudget budget
    )
    {
        var format = PlcFormatNames.Normalize(requested.Operation, requested.Format);
        var export = await client
            .GetBlockContentAsync(requested.BlockPath!, format: format)
            .ConfigureAwait(false);
        var guards = inventoryComplete
            ? Array.Empty<FiredGuard>()
            : new[]
            {
                new FiredGuard(
                    PlcGuardDefinitions.StateUnverifiable,
                    requested.OperationId,
                    $"The tag inventory is incomplete, so the state of PLC '{plc.PlcName}' cannot be verified. Inspect the list_tag_tables messages."
                ),
            };
        var effect = PlcWorkingState.Unresolved(requested, plc.PlcName, plc.DeviceName);
        var failure = CheckExport(requested, state, effect, guards, export);
        if (failure is not null)
            return failure;

        var check = ContentHashes.Check(requested.ExpectedContentHash, format, export.Payload!);
        if (!check.Success)
            return Fail(
                new(check.ErrorCategory!, $"Operation '{requested.OperationId}': {check.Message}")
            );
        // Keep the descriptive guarded plan, but never cache executable input while the
        // inventory cannot establish the PLC's complete state.
        if (!inventoryComplete)
            return new ItemOutcome(state, effect, guards, new[] { check.Evidence! }, null);
        string content;
        try
        {
            content = PlcBlockLogicPatch.Apply(format, export.Payload!, requested.Edits!);
        }
        catch (ArgumentException ex)
        {
            return Fail(
                new(
                    WorkerFailureCategories.ValidationError,
                    $"Operation '{requested.OperationId}': {ex.Message}"
                )
            );
        }

        var executionItem = new PlcOperationRequest
        {
            OperationId = requested.OperationId,
            Operation = "update_block_logic",
            BlockPath = requested.BlockPath,
            Format = format,
            ExpectedContentHash = requested.ExpectedContentHash,
            Content = content,
        };
        var resolution = state.Resolve(executionItem);
        if (resolution.Error is not null)
            return Fail(resolution.Error);
        var (current, replacement) = PlcContentDiffSides.Select(format, export.Payload!, content);
        return new ItemOutcome(
            state,
            resolution.Effect! with
            {
                Operation = requested.Operation,
                ContentDiff = PlcContentDiff.Build(current, replacement, budget),
            },
            resolution.Guards,
            new[] { check.Evidence! },
            null,
            executionItem
        );
    }

    /// <summary>Exports the target in the write's format: the hash check and the diff evidence.</summary>
    private async Task<ItemOutcome> ResolveContentAsync(
        PlcOperationRequest item,
        PlcWorkingState state,
        PlcWriteEffect effect,
        IReadOnlyList<FiredGuard> guards,
        PlcContentDiffBudget budget
    )
    {
        var format = PlcFormatNames.Normalize(item.Operation, item.Format);
        var export =
            item.Operation == "update_block_logic"
                ? await client
                    .GetBlockContentAsync(item.BlockPath!, format: format)
                    .ConfigureAwait(false)
                : await client
                    .GetTypeContentAsync(effect.Target.TypePath!, format: format)
                    .ConfigureAwait(false);
        var failure = CheckExport(item, state, effect, guards, export);
        if (failure is not null)
            return failure;

        var check = ContentHashes.Check(item.ExpectedContentHash, format, export.Payload);
        if (!check.Success)
            return Fail(
                new(check.ErrorCategory!, $"Operation '{item.OperationId}': {check.Message}")
            );
        var (current, requested) = PlcContentDiffSides.Select(
            format,
            export.Payload,
            item.Content!
        );
        return new ItemOutcome(
            state,
            effect with
            {
                ContentDiff = PlcContentDiff.Build(current, requested, budget),
            },
            guards,
            new[] { check.Evidence! },
            null
        );
    }

    private static ItemOutcome? CheckExport(
        PlcOperationRequest item,
        PlcWorkingState state,
        PlcWriteEffect effect,
        IReadOnlyList<FiredGuard> guards,
        WorkerCallResult export
    )
    {
        if (
            !export.Success
            && export.FailureCategory
                is WorkerFailureCategories.TargetNotFound
                    or WorkerFailureCategories.TargetAmbiguous
        )
            return Fail(
                new(export.FailureCategory!, $"Operation '{item.OperationId}': {export.Error}")
            );
        if (export.Success && !string.IsNullOrEmpty(export.Payload))
            return null;
        // Unreadable content is never hashed: an empty export is not "unchanged" evidence.
        var unverifiable = new FiredGuard(
            PlcGuardDefinitions.StateUnverifiable,
            item.OperationId,
            $"Operation '{item.OperationId}': the current content could not be exported ({(export.Success ? "the export was empty" : export.Error)}), so expectedContentHash cannot be checked."
        );
        return new ItemOutcome(
            state,
            effect,
            guards.Append(unverifiable).ToArray(),
            Array.Empty<CheckedPrecondition>(),
            null
        );
    }

    /// <summary>D5: the selector matches a software or device name among every PLC, case-insensitively.</summary>
    private static (PlcTagInventoryPlcInfo? Plc, WriteToolError? Error) MatchPlc(
        PlcOperationRequest item,
        PlcTagInventoryInfo inventory
    )
    {
        string? selector;
        try
        {
            selector = PlcSelector(item);
        }
        catch (ArgumentException ex)
        {
            return (
                null,
                new(
                    WorkerFailureCategories.ValidationError,
                    $"Operation '{item.OperationId}': {ex.Message}"
                )
            );
        }

        var matches = inventory
            .Plcs.Where(plc =>
                selector is null
                || PlcNameRules.Comparer.Equals(plc.PlcName, selector)
                || PlcNameRules.Comparer.Equals(plc.DeviceName, selector)
            )
            .ToArray();
        var described = selector is null ? "An omitted PLC name" : $"PLC '{selector}'";
        return matches.Length switch
        {
            1 => (matches[0], null),
            0 => (
                null,
                new(
                    WorkerFailureCategories.TargetNotFound,
                    $"Operation '{item.OperationId}': {described} matches no PLC in the project."
                )
            ),
            _ => (
                null,
                new(
                    WorkerFailureCategories.TargetAmbiguous,
                    $"Operation '{item.OperationId}': {described} matches {matches.Length} PLCs ({string.Join(", ", matches.Select(m => $"'{m.PlcName}' on device '{m.DeviceName}'"))}). Name the PLC software uniquely."
                )
            ),
        };
    }

    /// <exception cref="ArgumentException">The block or type path is malformed.</exception>
    private static string? PlcSelector(PlcOperationRequest item) =>
        item.BlockPath is not null ? BlockAddress.Parse(item.BlockPath).PlcName
        : item.TypePath is not null ? PlcTypeAddress.Parse(item.TypePath).PlcName
        : item.PlcName;

    // Include original names for rename chains. Creates have no prior text.
    internal static PlcCommentTarget[]? CommentTargets(IReadOnlyList<PlcOperationRequest> items)
    {
        static bool NeedsText(PlcOperationRequest item) =>
            item.Comment is not null && item.Operation is "update_tag" or "update_user_constant";

        if (!items.Any(NeedsText))
            return null;
        return items
            .Where(item =>
                NeedsText(item) || (item.Operation == "update_tag" && item.NewName is not null)
            )
            .Select(item => new PlcCommentTarget(item.PlcName, item.TableName!, item.Name!))
            .Distinct()
            .ToArray();
    }

    internal async Task<Evidence> ReadInventoryAsync(PlcCommentTarget[]? targets = null)
    {
        var request = new PlcOperationRequest
        {
            OperationId = "plan",
            Operation = "list_tag_tables",
        };
        var projected = PlcPayloadContract.ProjectPreviewInventory(
            request,
            await client
                .ListTagTablesAsync(plcName: null, commentTargets: targets)
                .ConfigureAwait(false),
            targets
        );
        return projected.Result is { } result
            ? new Evidence(
                CanonicalJson.Deserialize<PlcTagInventoryInfo>(result.GetRawText()),
                null
            )
            : new Evidence(
                null,
                new(
                    projected.Failure?.Category ?? WorkerFailureCategories.WorkerOperationFailed,
                    $"The PLC tag inventory could not be read: {projected.Failure?.Message}"
                )
            );
    }

    internal async Task<(ProjectTreeObservation? Tree, WriteToolError? Error)> ReadTreeAsync(
        PlcTagInventoryPlcInfo plc
    )
    {
        if (string.IsNullOrWhiteSpace(plc.DeviceName))
            return (
                null,
                new(
                    WorkerFailureCategories.WorkerOperationFailed,
                    $"The device of PLC '{plc.PlcName}' could not be identified, so its project tree cannot be read."
                )
            );
        var selector = new[]
        {
            new ProjectTreeSelectorSegment
            {
                NodeType = ProjectTreeNodeTypes.Device,
                Name = plc.DeviceName,
            },
            new ProjectTreeSelectorSegment
            {
                NodeType = ProjectTreeNodeTypes.PlcSoftware,
                Name = plc.PlcName,
            },
        };
        var call = await client
            .BrowseProjectTreeV3SnapshotAsync(startSelector: selector)
            .ConfigureAwait(false);
        if (!call.WorkerResult.Success)
            return (
                null,
                new(
                    call.WorkerResult.FailureCategory
                        ?? WorkerFailureCategories.WorkerOperationFailed,
                    $"The project tree of PLC '{plc.PlcName}' could not be read: {call.WorkerResult.Error}"
                )
            );
        try
        {
            return (
                ProjectTreeWorkerPayloadContract.Decode(call.WorkerResult, selector, null),
                null
            );
        }
        catch (ProjectTreeProtocolException ex)
        {
            return (null, new(ex.Category, ex.Message));
        }
    }

    private static ItemOutcome Fail(WriteToolError error) =>
        new(null, null, Array.Empty<FiredGuard>(), Array.Empty<CheckedPrecondition>(), error);

    private static PlcWritePlanResult Failed(WriteToolError error) =>
        new(
            WritePlan<PlcWriteEffect>.Fail(error.Category, error.Message),
            new Dictionary<string, IReadOnlyList<FiredGuard>>(),
            new Dictionary<string, PlcOperationRequest>()
        );
}
